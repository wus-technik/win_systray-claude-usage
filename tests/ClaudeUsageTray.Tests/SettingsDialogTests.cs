using System.Drawing;
using System.Windows.Forms;
using ClaudeUsageTray.Core;
using ClaudeUsageTray.Tray;
using Xunit;

namespace ClaudeUsageTray.Tests;

/// <summary>The dialog is a thin shell over ThresholdRules, so these cover the shell's own promises:
/// that it never touches the live settings, that an invalid pair is unreachable through the spinners,
/// and that a failed save keeps it open.</summary>
[Collection(WinFormsCollection.Name)]
public class SettingsDialogTests : IDisposable
{
    private readonly List<SettingsDialog> _open = [];

    public void Dispose() { foreach (var dialog in _open) dialog.Dispose(); }

    /// <summary>Shown offscreen: Button.PerformClick() is a no-op while a form has never been shown,
    /// because an unrealized control cannot take focus.</summary>
    private SettingsDialog Dialog(Settings settings, Func<Settings, bool>? save = null,
        bool runAtStartup = true, bool desktopSource = false,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? componentNames = null,
        UpdateOptions? updateOptions = null, bool canRunAtStartup = true,
        Func<Rectangle>? workingArea = null)
    {
        var dialog = new SettingsDialog(settings, canRunAtStartup, runAtStartup,
            save ?? (_ => true), updateOptions ?? TestUpdateOptions.Inert(), desktopSource,
            componentNames ?? new Dictionary<string, IReadOnlyList<string>>(),
            // Roomy unless a test says otherwise, so no result depends on the runner's own screen.
            workingArea: workingArea ?? (() => new Rectangle(0, 0, 4000, 4000)));
        _open.Add(dialog);
        dialog.StartPosition = FormStartPosition.Manual;
        dialog.Location = new System.Drawing.Point(-4000, -4000);
        dialog.Show();
        return dialog;
    }

    private static NumericUpDown Spinner(SettingsDialog dialog, string name)
        => (NumericUpDown)dialog.Controls.Find(name, searchAllChildren: true).Single();

    [Fact]
    public void DraftMirrorsTheSettingsItOpenedWith()
    {
        var settings = new Settings
        {
            DisplayMode = DisplayMode.FiveHour,
            Thresholds = new Thresholds { Orange = 30, Red = 60 },
            StalenessMinutes = 5,
            PaceColors = false,
            ConfigPathOverride = @"C:\alt\.claude.json",
        };
        var draft = Dialog(settings).Draft();

        Assert.Equal(DisplayMode.FiveHour, draft.DisplayMode);
        Assert.Equal(30, draft.Thresholds.Orange);
        Assert.Equal(60, draft.Thresholds.Red);
        Assert.Equal(5, draft.StalenessMinutes);
        Assert.False(draft.PaceColors);
        // Not editable here, but it must survive the round trip rather than being dropped on Save.
        Assert.Equal(@"C:\alt\.claude.json", draft.ConfigPathOverride);
    }

    [Fact]
    public void EditingNeverTouchesTheLiveSettings()
    {
        var settings = new Settings { Thresholds = new Thresholds { Orange = 30, Red = 60 } };
        var dialog = Dialog(settings);

        Spinner(dialog, "orange").Value = 10;
        Spinner(dialog, "red").Value = 90;
        Spinner(dialog, "staleness").Value = 99;

        Assert.Equal(30, settings.Thresholds.Orange);
        Assert.Equal(60, settings.Thresholds.Red);
        Assert.Equal(15, settings.StalenessMinutes);
        // ...while the draft does carry the edits.
        Assert.Equal(10, dialog.Draft().Thresholds.Orange);
        Assert.Equal(90, dialog.Draft().Thresholds.Red);
    }

    [Fact]
    public void NeitherSpinnerCanReachTheOther()
    {
        // The invariant is enforced by the ranges, not by validating on Save: each spinner stops one
        // step short of the other, so neither the arrows nor typed text can produce an invalid pair.
        var dialog = Dialog(new Settings { Thresholds = new Thresholds { Orange = 50, Red = 85 } });
        var orange = Spinner(dialog, "orange");
        var red = Spinner(dialog, "red");

        Assert.Equal(84, orange.Maximum);
        Assert.Equal(51, red.Minimum);

        orange.Value = orange.Maximum;
        Assert.Equal(85, red.Value);
        Assert.Equal(85, red.Minimum); // red is now pinned right above orange
        Assert.True(ThresholdRules.IsValidPair(
            dialog.Draft().Thresholds.Orange, dialog.Draft().Thresholds.Red));
    }

    [Fact]
    public void TheRangesMoveWithEachEdit()
    {
        var dialog = Dialog(new Settings { Thresholds = new Thresholds { Orange = 50, Red = 85 } });
        var orange = Spinner(dialog, "orange");
        var red = Spinner(dialog, "red");

        red.Value = 60;
        Assert.Equal(59, orange.Maximum);

        orange.Value = 20;
        Assert.Equal(21, red.Minimum);
    }

    [Fact]
    public void EveryReachableSpinnerPairIsValid()
    {
        var dialog = Dialog(new Settings());
        var orange = Spinner(dialog, "orange");
        var red = Spinner(dialog, "red");

        // Walk both spinners across their whole range in both directions; the pair must never break.
        foreach (var target in new[] { 100, 0, 100, 0 })
        {
            orange.Value = Math.Clamp(target, (int)orange.Minimum, (int)orange.Maximum);
            red.Value = Math.Clamp(target, (int)red.Minimum, (int)red.Maximum);
            var thresholds = dialog.Draft().Thresholds;
            Assert.True(ThresholdRules.IsValidPair(thresholds.Orange, thresholds.Red),
                $"({thresholds.Orange}, {thresholds.Red}) after driving both to {target}");
        }
    }

    [Fact]
    public void AFileLoadedInvalidPairIsClampedRatherThanShownAsIs()
    {
        // Settings.Load normalizes, but a caller could hand over anything; the spinners must still
        // open on a valid pair rather than throwing on an out-of-range assignment.
        var dialog = Dialog(new Settings { Thresholds = new Thresholds { Orange = 90, Red = 50 } });
        var thresholds = dialog.Draft().Thresholds;
        Assert.True(ThresholdRules.IsValidPair(thresholds.Orange, thresholds.Red));
    }

    [Fact]
    public void ResetRestoresTheDefaults()
    {
        var dialog = Dialog(new Settings
        {
            Thresholds = new Thresholds { Orange = 10, Red = 20 },
            StalenessMinutes = 99,
        });

        Button(dialog, "reset").PerformClick();

        var draft = dialog.Draft();
        Assert.Equal(ThresholdRules.DefaultOrange, draft.Thresholds.Orange);
        Assert.Equal(ThresholdRules.DefaultRed, draft.Thresholds.Red);
        Assert.Equal(ThresholdRules.DefaultStalenessMinutes, draft.StalenessMinutes);
    }

    [Fact]
    public void ResetLeavesTheDisplayModeAlone()
    {
        // "Reset to defaults" is about the colours; silently switching which icons are shown would be
        // a surprising side effect.
        var dialog = Dialog(new Settings { DisplayMode = DisplayMode.SevenDay });
        Button(dialog, "reset").PerformClick();
        Assert.Equal(DisplayMode.SevenDay, dialog.Draft().DisplayMode);
    }

    [Fact]
    public void SaveClosesTheDialog()
    {
        var dialog = Dialog(new Settings(), save: _ => true);
        Button(dialog, "save").PerformClick();
        Assert.True(dialog.IsDisposed || !dialog.Visible);
    }

    [Fact]
    public void AFailedSaveKeepsTheDialogOpenAndSaysSo()
    {
        var dialog = Dialog(new Settings(), save: _ => false);

        Button(dialog, "save").PerformClick();

        Assert.False(dialog.IsDisposed);
        var error = dialog.Controls.Find("error", searchAllChildren: true).Single();
        Assert.True(error.Visible);
        Assert.Contains("could not be saved", error.Text);
    }

    [Fact]
    public void SavePassesTheEditedValuesOn()
    {
        Settings? saved = null;
        var dialog = Dialog(new Settings(), save: edited => { saved = edited; return true; });

        Spinner(dialog, "orange").Value = 25;
        Button(dialog, "save").PerformClick();

        Assert.Equal(25, saved!.Thresholds.Orange);
    }

    [Fact]
    public void TheStartupCheckboxShowsTheRegistryStateNotTheSavedPreference()
    {
        // A preference the registry refused (GPO-locked HKCU) is still in the file. The checkbox has
        // to show what is actually registered, or it lies about a state it failed to reach.
        var dialog = Dialog(new Settings { RunAtStartup = true }, runAtStartup: false);
        var startup = (CheckBox)dialog.Controls.Find("startup", searchAllChildren: true).Single();
        Assert.False(startup.Checked);
        Assert.False(dialog.Draft().RunAtStartup);
    }

    private static Button Button(SettingsDialog dialog, string name)
        => (Button)dialog.Controls.Find(name, searchAllChildren: true).Single();

    private static TabControl Tabs(SettingsDialog dialog)
        => (TabControl)dialog.Controls.Find("tabs", searchAllChildren: true).Single();

    /// <summary>The name of the tab page a control sits on, or null when it is outside the tabs.</summary>
    private static string? PageOf(SettingsDialog dialog, string control)
    {
        var found = dialog.Controls.Find(control, searchAllChildren: true).Single();
        for (var parent = found.Parent; parent is not null; parent = parent.Parent)
            if (parent is TabPage page) return page.Name;
        return null;
    }

    [Fact]
    public void DesktopStaleness_RoundTripsThroughTheDraft()
    {
        var dialog = Dialog(new Settings { DesktopStalenessHours = 6, DesktopHistoryPathOverride = @"C:\alt\h.json" });
        Assert.Equal(6, Spinner(dialog, "desktopStaleness").Value);

        Spinner(dialog, "desktopStaleness").Value = 12;
        var draft = dialog.Draft();
        Assert.Equal(12, draft.DesktopStalenessHours);
        Assert.Equal(@"C:\alt\h.json", draft.DesktopHistoryPathOverride); // file-only, carried through untouched
    }

    [Fact]
    public void DesktopStaleness_SpinnerRangeIsOneToOneSixtyEight()
    {
        var spinner = Spinner(Dialog(new Settings()), "desktopStaleness");
        Assert.Equal(1, spinner.Minimum);
        Assert.Equal(168, spinner.Maximum);
    }

    [Fact]
    public void Reset_RestoresDesktopStaleness()
    {
        var dialog = Dialog(new Settings { DesktopStalenessHours = 48 });
        Button(dialog, "reset").PerformClick();
        Assert.Equal(ThresholdRules.DefaultDesktopStalenessHours, dialog.Draft().DesktopStalenessHours);
    }

    [Fact]
    public void DesktopStaleness_DoesNotTouchTheLiveSettings()
    {
        var live = new Settings { DesktopStalenessHours = 3 };
        Spinner(Dialog(live), "desktopStaleness").Value = 24;
        Assert.Equal(3, live.DesktopStalenessHours);
    }

    private static CheckBox WatchOpenAi(SettingsDialog d) => Find<CheckBox>(d, "watchOpenAi")!;
    private static TextBox OpenAiComponents(SettingsDialog d) => Find<TextBox>(d, "openAiComponents")!;

    private static T? Find<T>(Control root, string name) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T match && match.Name == name) return match;
            if (Find<T>(c, name) is { } nested) return nested;
        }
        return null;
    }

    [Fact]
    public void OpenAiCheckbox_ReflectsSettings_AndDrivesTheDraft()
    {
        var settings = new Settings();
        settings.StatusSources["openai"] = new StatusSourceSettings { Enabled = true, Components = ["codex"] };
        var dialog = Dialog(settings);

        Assert.True(WatchOpenAi(dialog).Checked);
        Assert.Equal("codex", OpenAiComponents(dialog).Text);

        OpenAiComponents(dialog).Text = "codex, login";
        var draft = dialog.Draft();
        Assert.True(draft.StatusSources["openai"]!.Enabled);
        Assert.Equal(["codex", "login"], draft.StatusSources["openai"]!.Components);
    }

    [Fact]
    public void ComponentsField_IsOnlyEnabledWhileWatching()
    {
        var dialog = Dialog(new Settings());
        Assert.False(WatchOpenAi(dialog).Checked);
        Assert.False(OpenAiComponents(dialog).Enabled);

        WatchOpenAi(dialog).Checked = true;
        Assert.True(OpenAiComponents(dialog).Enabled);
    }

    [Fact]
    public void UncheckedOpenAi_KeepsTheTypedFilterForNextTime()
    {
        var dialog = Dialog(new Settings());
        WatchOpenAi(dialog).Checked = true;
        OpenAiComponents(dialog).Text = "codex";
        WatchOpenAi(dialog).Checked = false;

        var draft = dialog.Draft();
        Assert.False(draft.StatusSources["openai"]!.Enabled);
        Assert.Equal(["codex"], draft.StatusSources["openai"]!.Components);
    }

    private static CheckBox WatchClaude(SettingsDialog d) => Find<CheckBox>(d, "watchClaude")!;
    private static TextBox ClaudeComponents(SettingsDialog d) => Find<TextBox>(d, "claudeComponents")!;

    /// <summary>Claude is on by default and watches everything: blank = all, literally — the box
    /// shows exactly what is stored, and DefaultComponents is empty.</summary>
    [Fact]
    public void ClaudeWatch_DefaultsToOnAndBlank()
    {
        var dialog = Dialog(new Settings());
        Assert.True(WatchClaude(dialog).Checked);
        Assert.Equal("", ClaudeComponents(dialog).Text);
        Assert.True(ClaudeComponents(dialog).Enabled);
    }

    [Fact]
    public void ClaudeCheckbox_ReflectsSettings_AndDrivesTheDraft()
    {
        var settings = new Settings();
        settings.StatusSources["claude"] = new StatusSourceSettings { Enabled = true, Components = ["Claude Code"] };
        var dialog = Dialog(settings);

        Assert.True(WatchClaude(dialog).Checked);
        Assert.Equal("Claude Code", ClaudeComponents(dialog).Text);

        ClaudeComponents(dialog).Text = "Claude Code, api.anthropic.com";
        var draft = dialog.Draft();
        Assert.True(draft.StatusSources["claude"]!.Enabled);
        Assert.Equal(["Claude Code", "api.anthropic.com"], draft.StatusSources["claude"]!.Components);
    }

    /// <summary>Unchecking disables rather than clears, so turning the page off and on again keeps
    /// both the typed filter and the notify choice.</summary>
    [Fact]
    public void UncheckedClaude_DisablesItsFieldsWithoutClearingThem()
    {
        var dialog = Dialog(new Settings());
        ClaudeComponents(dialog).Text = "Claude Code";
        Check(dialog, "notifyClaude").Checked = true;

        WatchClaude(dialog).Checked = false;
        Assert.False(ClaudeComponents(dialog).Enabled);
        Assert.False(Check(dialog, "notifyClaude").Enabled);
        Assert.Equal("Claude Code", ClaudeComponents(dialog).Text);
        Assert.True(Check(dialog, "notifyClaude").Checked);

        var draft = dialog.Draft();
        Assert.False(draft.StatusSources["claude"]!.Enabled);
        Assert.Equal(["Claude Code"], draft.StatusSources["claude"]!.Components);
        Assert.True(draft.StatusSources["claude"]!.Notify);
    }

    [Fact]
    public void ClaudeComponents_SaveExactlyTheTypedTokens()
    {
        var dialog = Dialog(new Settings());
        ClaudeComponents(dialog).Text = " Claude Code ,, Cowork ";
        Assert.Equal(["Claude Code", "Cowork"], dialog.Draft().StatusSources["claude"]!.Components);
    }

    /// <summary>A hand-written six-name filter must survive an untouched open/save round trip: the
    /// dialog is now the owner of all three fields, so a bug here silently rewrites settings.json.</summary>
    [Fact]
    public void HandWrittenClaudeFilter_SurvivesAnUntouchedRoundTrip()
    {
        string[] six =
        [
            "claude.ai", "Claude Console (platform.claude.com)", "Claude API (api.anthropic.com)",
            "Claude Code", "Claude Cowork", "Claude for Government",
        ];
        var settings = new Settings();
        settings.StatusSources["claude"] = new StatusSourceSettings
            { Enabled = true, Notify = false, Components = [.. six] };

        var draft = Dialog(settings).Draft();
        Assert.Equal(six, draft.StatusSources["claude"]!.Components);
        Assert.True(draft.StatusSources["claude"]!.Enabled);
        Assert.False(draft.StatusSources["claude"]!.Notify);
    }

    /// <summary>"Reset to defaults" is scoped to the colour thresholds and staleness. Which status
    /// pages are watched is a preference of the same kind as the display mode, not a colour.</summary>
    [Fact]
    public void ResetLeavesTheClaudeSourceAlone()
    {
        var settings = new Settings();
        settings.StatusSources["claude"] = new StatusSourceSettings { Enabled = false, Components = ["Claude Code"] };
        var dialog = Dialog(settings);
        Button(dialog, "reset").PerformClick();

        Assert.False(WatchClaude(dialog).Checked);
        Assert.Equal("Claude Code", ClaudeComponents(dialog).Text);
    }

    /// <summary>"Reset to defaults" is scoped to the colour thresholds and staleness (see
    /// ResetLeavesTheDisplayModeAlone). Which status pages are watched is a preference of the same
    /// kind as the display mode, not a colour.</summary>
    [Fact]
    public void ResetLeavesTheOpenAiSourceAlone()
    {
        var settings = new Settings();
        settings.StatusSources["openai"] = new StatusSourceSettings { Enabled = true, Components = ["codex"] };
        var dialog = Dialog(settings);
        Button(dialog, "reset").PerformClick();

        Assert.True(WatchOpenAi(dialog).Checked);
        Assert.Equal("codex", OpenAiComponents(dialog).Text);
    }

    private static ComboBox Combo(SettingsDialog d, string name) => Find<ComboBox>(d, name)!;
    private static CheckBox Check(SettingsDialog d, string name) => Find<CheckBox>(d, name)!;

    [Fact]
    public void Notifications_ReflectSettings_AndDriveTheDraft()
    {
        var settings = new Settings { UsageNotifications = new UsageNotificationSettings { Enabled = false, Level = NotifyLevel.Orange } };
        settings.StatusSources["claude"] = new StatusSourceSettings { Enabled = true, Notify = false, Components = [] };
        settings.StatusSources["openai"] = new StatusSourceSettings { Enabled = true, Notify = false, Components = ["codex"] };
        var dialog = Dialog(settings);

        Assert.False(Check(dialog, "notifyUsage").Checked);
        Assert.Equal("Orange and red", Combo(dialog, "notifyLevel").SelectedItem);
        Assert.False(Check(dialog, "notifyClaude").Checked);
        Assert.False(Check(dialog, "notifyOpenAi").Checked);

        Check(dialog, "notifyUsage").Checked = true;
        Combo(dialog, "notifyLevel").SelectedIndex = 0;   // "Red only"
        Check(dialog, "notifyClaude").Checked = true;
        Check(dialog, "notifyOpenAi").Checked = true;

        var draft = dialog.Draft();
        Assert.True(draft.UsageNotifications.Enabled);
        Assert.Equal(NotifyLevel.Red, draft.UsageNotifications.Level);
        Assert.True(draft.StatusSources["claude"]!.Notify);
        Assert.True(draft.StatusSources["openai"]!.Notify);
        Assert.Equal(["codex"], draft.StatusSources["openai"]!.Components);   // untouched by the notify edit

        // The live settings were never touched.
        Assert.False(settings.UsageNotifications.Enabled);
        Assert.False(settings.StatusSources["openai"]!.Notify);
    }

    [Fact]
    public void Notifications_DefaultsRoundTripUnchanged()
    {
        // The three copy paths (Draft rebuilds openai, Clone copies field by field, ApplySettings
        // copies across) each silently drop a field they were not taught about.
        var draft = Dialog(new Settings()).Draft();
        Assert.True(draft.UsageNotifications.Enabled);
        Assert.Equal(NotifyLevel.Red, draft.UsageNotifications.Level);
        Assert.True(draft.StatusSources["claude"]!.Notify);
        Assert.True(draft.StatusSources["openai"]!.Notify);
    }

    [Fact]
    public void OpenAiNotify_IsOnlyEnabledWhileWatching_ButKeepsItsValue()
    {
        var dialog = Dialog(new Settings());
        Assert.False(Check(dialog, "notifyOpenAi").Enabled);
        WatchOpenAi(dialog).Checked = true;
        Assert.True(Check(dialog, "notifyOpenAi").Enabled);
        Check(dialog, "notifyOpenAi").Checked = false;
        WatchOpenAi(dialog).Checked = false;
        Assert.False(dialog.Draft().StatusSources["openai"]!.Notify);   // the choice survives the off cycle
    }

    [Fact]
    public void LevelIsOnlyEnabledWhileUsageNotificationsAreOn()
    {
        var dialog = Dialog(new Settings());
        Assert.True(Combo(dialog, "notifyLevel").Enabled);
        Check(dialog, "notifyUsage").Checked = false;
        Assert.False(Combo(dialog, "notifyLevel").Enabled);
    }

    [Fact]
    public void ResetLeavesNotificationsAlone()
    {
        var dialog = Dialog(new Settings { UsageNotifications = new UsageNotificationSettings { Enabled = false, Level = NotifyLevel.Orange } });
        Button(dialog, "reset").PerformClick();
        Assert.False(dialog.Draft().UsageNotifications.Enabled);
        Assert.Equal(NotifyLevel.Orange, dialog.Draft().UsageNotifications.Level);
    }

    [Fact]
    public void WithoutADesktopSource_TheClaudeDesktopGroupIsAbsent()
    {
        // The invariant: a Claude Code user is never shown a setting that does nothing for them.
        var dialog = Dialog(new Settings());
        Assert.Null(Find<TextBox>(dialog, "weeklyAnchor"));
    }

    [Fact]
    public void WithADesktopSource_TheAnchorFieldShowsTheCanonicalValue()
    {
        var dialog = Dialog(new Settings { WeeklyResetAnchor = "Thu 03:00" }, desktopSource: true);
        Assert.Equal("Thu 03:00", Find<TextBox>(dialog, "weeklyAnchor")!.Text);
    }

    [Fact]
    public void ValidAnchor_ReachesTheDraftCanonicalised()
    {
        var dialog = Dialog(new Settings(), desktopSource: true);
        Find<TextBox>(dialog, "weeklyAnchor")!.Text = "thu 3:00";
        Assert.Equal("Thu 03:00", dialog.Draft().WeeklyResetAnchor);
    }

    [Fact]
    public void BlankAnchor_ClearsTheSetting()
    {
        var dialog = Dialog(new Settings { WeeklyResetAnchor = "Thu 03:00" }, desktopSource: true);
        Find<TextBox>(dialog, "weeklyAnchor")!.Text = "  ";
        Assert.Null(dialog.Draft().WeeklyResetAnchor);
    }

    [Fact]
    public void UnparseableAnchor_ShowsAnErrorAndKeepsTheStoredValue()
    {
        // Silently nulling what they typed would look like the field simply does not work.
        var dialog = Dialog(new Settings { WeeklyResetAnchor = "Thu 03:00" }, desktopSource: true);
        Find<TextBox>(dialog, "weeklyAnchor")!.Text = "Donnerstag";
        Assert.True(Find<Label>(dialog, "weeklyAnchorError")!.Visible);
        Assert.Equal("Thu 03:00", dialog.Draft().WeeklyResetAnchor);
    }

    [Fact]
    public void AnchorSurvivesADialogOpenedWithoutADesktopSource()
    {
        // A CLI-source dialog must not wipe an anchor the user set while on desktop data.
        var dialog = Dialog(new Settings { WeeklyResetAnchor = "Thu 03:00" });
        Assert.Equal("Thu 03:00", dialog.Draft().WeeklyResetAnchor);
    }

    private static Label Hint(SettingsDialog d, string name) => Find<Label>(d, name)!;

    /// <summary>Clicking the link that carries this component name. LinkLabel raises LinkClicked
    /// only from a real mouse hit, so the test drives the same handler the mouse would.</summary>
    private static void ClickLink(SettingsDialog dialog, string hintName, string component)
    {
        var hint = (LinkLabel)Hint(dialog, hintName);
        Click(hint, hint.Links.Cast<LinkLabel.Link>().Single(l => (string?)l.LinkData == component));
    }

    private static readonly Dictionary<string, IReadOnlyList<string>> TwoPages = new()
    {
        ["claude"] = ["claude.ai", "Claude Code"],
        ["openai"] = ["Codex", "Sora"],
    };

    [Theory]
    [InlineData("claudeComponentsHint", "claudeComponents", "Claude Code")]
    [InlineData("openAiComponentsHint", "openAiComponents", "Sora")]
    public void ClickingANameInThePageListAddsItToTheFilter(string hint, string box, string component)
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: TwoPages);

        ClickLink(dialog, hint, component);

        Assert.Equal(component, Find<TextBox>(dialog, box)!.Text);
    }

    /// <summary>Two clicks build the comma-separated list the user would otherwise have typed, and
    /// the draft carries it — the box is not decorative.</summary>
    [Fact]
    public void ClickingTwoNamesFiltersOnBoth()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: TwoPages);

        ClickLink(dialog, "claudeComponentsHint", "Claude Code");
        ClickLink(dialog, "claudeComponentsHint", "claude.ai");

        Assert.Equal("Claude Code, claude.ai", Find<TextBox>(dialog, "claudeComponents")!.Text);
        Assert.Equal(["Claude Code", "claude.ai"], dialog.Draft().StatusSources["claude"]!.Components);
    }

    [Fact]
    public void ClickingANameTheFilterAlreadyHasLeavesItAlone()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: TwoPages);

        ClickLink(dialog, "claudeComponentsHint", "Claude Code");
        ClickLink(dialog, "claudeComponentsHint", "Claude Code");

        Assert.Equal("Claude Code", Find<TextBox>(dialog, "claudeComponents")!.Text);
    }

    /// <summary>The links are shortcuts into the box beside them, so they are dead exactly when that
    /// box is: an unwatched source has no filter to fill.</summary>
    [Fact]
    public void TheLinksAreDeadWhileTheSourceIsNotWatched()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching(claude: false) }, componentNames: TwoPages);
        var hint = Hint(dialog, "claudeComponentsHint");

        Assert.False(hint.Enabled);

        Find<CheckBox>(dialog, "watchClaude")!.Checked = true;
        Assert.True(hint.Enabled);
    }

    /// <summary>Mouse shortcuts, not tab stops: a page list runs to a dozen names, and walking every
    /// one of them with Tab would bury the controls between them. The box stays the keyboard path.
    /// </summary>
    [Fact]
    public void TheLinksStayOutOfTheKeyboardWalk()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: TwoPages);

        Assert.False(Hint(dialog, "claudeComponentsHint").TabStop);
        Assert.False(Hint(dialog, "openAiComponentsHint").TabStop);
    }

    private static Dictionary<string, StatusSourceSettings?> Watching(bool claude = true, bool openAi = true)
        => new(StringComparer.OrdinalIgnoreCase)
        {
            // Components explicitly empty: a null list means "registry default", and OpenAI's
            // default filter is not empty, which would hide what a click appended.
            ["claude"] = new StatusSourceSettings { Enabled = claude, Components = [] },
            ["openai"] = new StatusSourceSettings { Enabled = openAi, Components = [] },
        };

    [Fact]
    public void Hint_ListsTheSuppliedNames()
    {
        var dialog = Dialog(new Settings(), componentNames: new Dictionary<string, IReadOnlyList<string>>
        {
            ["claude"] = ["claude.ai", "Claude Code", "Claude Cowork"],
        });
        Assert.Equal("Page lists: claude.ai, Claude Code, Claude Cowork",
            Hint(dialog, "claudeComponentsHint").Text);
    }

    /// <summary>Nothing fetched yet — including the case the cache exists for: the user opened the
    /// dialog to re-enable a source the monitor holds no entry for. Both branches of HintFor: a
    /// missing key (openai) and a present-but-empty list (claude, as a "components": [] payload
    /// would produce).</summary>
    [Fact]
    public void Hint_FallsBackWhenNoNamesAreKnown()
    {
        var dialog = Dialog(new Settings(), componentNames: new Dictionary<string, IReadOnlyList<string>>
        {
            ["claude"] = [],
        });
        Assert.Equal("Page lists: not fetched yet", Hint(dialog, "claudeComponentsHint").Text);
        Assert.Equal("Page lists: not fetched yet", Hint(dialog, "openAiComponentsHint").Text);
    }

    /// <summary>The caption is a reference, not a prefill: it never reaches the box or the draft.
    /// Blank = all stays literally true.</summary>
    [Fact]
    public void Hint_NeverPrefillsTheBox()
    {
        var dialog = Dialog(new Settings(), componentNames: new Dictionary<string, IReadOnlyList<string>>
        {
            ["claude"] = ["claude.ai", "Claude Code"],
        });
        Assert.Equal("", ClaudeComponents(dialog).Text);
        Assert.Empty(dialog.Draft().StatusSources["claude"]!.Components!);
    }

    /// <summary>GDI+ caps the measurable character ranges of one StringFormat at 32, and a LinkLabel
    /// spends one per link: a page listing more components than that made the dialog throw.</summary>
    [Fact]
    public void APageWithThirtySixComponentsOpensAndEveryNameIsALink()
    {
        var names = Enumerable.Range(1, 36).Select(i => $"Component {i:00}").ToArray();
        var dialog = Dialog(new Settings { StatusSources = Watching() },
            componentNames: new Dictionary<string, IReadOnlyList<string>> { ["openai"] = names });
        Tabs(dialog).SelectedTab = (TabPage)dialog.Controls.Find("status", searchAllChildren: true).Single();
        dialog.PerformLayout();

        var links = HintLabels(dialog, "openAiComponentsHint")
            .SelectMany(label => label.Links.Cast<LinkLabel.Link>().Select(link => (label, link)))
            .ToList();
        Assert.Equal(names, links.Select(l => (string)l.link.LinkData!));

        var (late, lateLink) = links[^1];
        Click(late, lateLink);
        Assert.Equal("Component 36", Find<TextBox>(dialog, "openAiComponents")!.Text);
    }

    /// <summary>Component names are the page's own text and have no length limit we control.</summary>
    [Fact]
    public void LongComponentNamesStayInsideThePage()
    {
        var names = Enumerable.Range(1, 36)
            .Select(i => $"Component {i:00} " + string.Concat(Enumerable.Repeat("with a long name ", 6)).Trim())
            .ToArray();
        var dialog = Dialog(new Settings { StatusSources = Watching() },
            componentNames: new Dictionary<string, IReadOnlyList<string>> { ["openai"] = names },
            workingArea: SmallScreen);
        var status = (TabPage)dialog.Controls.Find("status", searchAllChildren: true).Single();
        Tabs(dialog).SelectedTab = status;

        Assert.True(dialog.Height <= SmallScreen().Height,
            $"dialog is {dialog.Height} px, screen {SmallScreen().Height}");
        var labels = HintLabels(dialog, "openAiComponentsHint").ToList();
        Assert.All(labels, label => Assert.True(label.Width <= 320, $"{label.Name} is {label.Width} px wide"));
        AssertScrollsVertically(status);
    }

    private static Rectangle SmallScreen() => new(0, 0, 1280, 500);

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ThirtySix() =>
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["openai"] = Enumerable.Range(1, 36).Select(i => $"Component {i:00}").ToArray(),
        };

    private static TabPage PageNamed(SettingsDialog d, string name)
        => (TabPage)d.Controls.Find(name, searchAllChildren: true).Single();

    private static void AssertScrollsVertically(TabPage page)
    {
        Assert.True(page.VerticalScroll.Visible, $"{page.Name} has no vertical scrollbar");
        Assert.False(page.HorizontalScroll.Visible, $"{page.Name} has a horizontal scrollbar");
        var content = page.Controls[0];
        Assert.True(content.Width >= content.PreferredSize.Width && content.Right <= page.ClientSize.Width,
            $"{page.Name}: content {content.Bounds}, needs {content.PreferredSize.Width}, client {page.ClientSize}");
    }

    private static void AssertButtonsInside(SettingsDialog dialog, Rectangle area)
    {
        Assert.True(dialog.Height <= area.Height, $"dialog is {dialog.Height} px, screen {area.Height}");
        foreach (var name in new[] { "reset", "cancel", "save" })
        {
            var button = Button(dialog, name);
            var bounds = dialog.RectangleToClient(button.Parent!.RectangleToScreen(button.Bounds));
            Assert.True(dialog.ClientRectangle.Contains(bounds),
                $"{name} at {bounds}, client {dialog.ClientRectangle}");
        }
    }

    [Fact]
    public void OnASmallScreenThePageScrollsAndTheButtonsStayInside()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: ThirtySix(),
            workingArea: SmallScreen);
        var status = PageNamed(dialog, "status");
        Tabs(dialog).SelectedTab = status;

        AssertButtonsInside(dialog, SmallScreen());
        AssertScrollsVertically(status);
    }

    /// <summary>Short enough that every page scrolls, the widest one included: the status page has
    /// width to spare, so it alone would not show a scrollbar eating into the content.</summary>
    [Fact]
    public void AScrollbarCostsTheWidestPageNoContent()
    {
        var area = new Rectangle(0, 0, 1280, 250);
        var dialog = Dialog(new Settings(), workingArea: () => area);
        var tabs = Tabs(dialog);

        AssertButtonsInside(dialog, area);
        foreach (TabPage page in tabs.TabPages)
        {
            tabs.SelectedTab = page;
            AssertScrollsVertically(page);
        }
    }

    /// <summary>Driven through window messages, so it covers what a real click does on the way: a
    /// LinkLabel takes focus on mouse down, and a scrolling page would jump to show the focused label,
    /// moving the link out from under the pointer.</summary>
    [Theory]
    [InlineData("Component 36")] // the very end of the list
    [InlineData("Component 30")] // the end of the tall first label, whose top is scrolled out of view
    public void ANameFarDownCanBeScrolledToAndClicked(string component)
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: ThirtySix(),
            // Short enough that, scrolled to the end, the first label starts above the viewport.
            workingArea: () => new Rectangle(0, 0, 1280, 330));
        var status = PageNamed(dialog, "status");
        Tabs(dialog).SelectedTab = status;
        var label = HintLabels(dialog, "openAiComponentsHint")
            .Single(l => l.Links.Cast<LinkLabel.Link>().Any(x => (string?)x.LinkData == component));

        // Far enough to show the last line, then read where the scrolling really ended up.
        status.AutoScrollPosition = new Point(0, 100_000);
        var scrolled = status.AutoScrollPosition;
        var point = PointOn(label, component);
        Assert.True(status.ClientRectangle.Contains(status.PointToClient(label.PointToScreen(point))),
            $"{component} cannot be scrolled into view");

        var position = (nint)((point.Y << 16) | point.X);
        SendMessage(label.Handle, 0x0200 /* WM_MOUSEMOVE */, 0, position);
        SendMessage(label.Handle, 0x0201 /* WM_LBUTTONDOWN */, 1, position);
        SendMessage(label.Handle, 0x0202 /* WM_LBUTTONUP */, 0, position);

        Assert.Equal(scrolled, status.AutoScrollPosition);
        Assert.Equal(component, Find<TextBox>(dialog, "openAiComponents")!.Text);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    /// <summary>A pixel of the label that hits the named link.</summary>
    private static Point PointOn(LinkLabel label, string component)
    {
        var hit = typeof(LinkLabel).GetMethod("PointInLink",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        for (int y = label.Height - 2; y >= 0; y -= 3)
            for (int x = 1; x < label.Width; x += 3)
                if (hit.Invoke(label, [x, y]) is LinkLabel.Link link && (string?)link.LinkData == component)
                    return new Point(x, y);
        throw new InvalidOperationException($"no pixel of {label.Name} hits {component}");
    }

    [Fact]
    public void WhenEverythingFitsNothingScrollsAndTheSizeIsThePagesOwn()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: ThirtySix());
        var tabs = Tabs(dialog);
        var inset = tabs.Size - tabs.DisplayRectangle.Size;
        var pages = tabs.TabPages.Cast<TabPage>().ToList();

        Assert.Equal(pages.Max(p => p.Controls[0].PreferredSize.Height + p.Padding.Vertical) + inset.Height,
            tabs.Height);
        // No room set aside for a scrollbar: the widest page, or the tab headers if those are wider.
        var headers = Enumerable.Range(0, tabs.TabCount).Sum(i => tabs.GetTabRect(i).Width);
        Assert.Equal(Math.Max(headers,
                pages.Max(p => p.Controls[0].PreferredSize.Width + p.Padding.Horizontal) + inset.Width),
            tabs.Width);
        foreach (var page in pages)
        {
            tabs.SelectedTab = page;
            Assert.False(page.VerticalScroll.Visible, $"{page.Name} scrolls");
            Assert.False(page.HorizontalScroll.Visible, $"{page.Name} scrolls sideways");
        }
    }

    private const int WmMouseWheel = 0x020A;

    /// <summary>One notch towards the user: next item in a combo, one down in a spinner.</summary>
    private static void WheelDown(Control target)
        => SendMessage(target.Handle, WmMouseWheel, unchecked((nint)(int)0xFF880000), 0);

    /// <summary>A dialog with every page built and each wheel-sensitive control away from its ends.</summary>
    private SettingsDialog WheelDialog(Rectangle area)
    {
        var dialog = new SettingsDialog(new Settings(), true, true, _ => true, TestUpdateOptions.Inert(),
            desktopSource: false, new Dictionary<string, IReadOnlyList<string>>(),
            CodexState.Available, () => area);
        _open.Add(dialog);
        dialog.StartPosition = FormStartPosition.Manual;
        dialog.Location = new Point(-4000, -4000);
        dialog.Show();
        foreach (var (name, value) in new[] { ("red", 80), ("orange", 40), ("staleness", 30), ("desktopStaleness", 24) })
            Spinner(dialog, name).Value = value;
        return dialog;
    }

    private static string ValueOf(Control control) => control is ComboBox combo
        ? combo.SelectedIndex.ToString()
        : ((NumericUpDown)control).Value.ToString();

    /// <summary>The control's own window, then its children: a spinner's edit box and arrows are what
    /// the pointer is really over.</summary>
    public static TheoryData<string, string, int> WheelTargets()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var (page, name) in new[] { ("status", "notifyLevel"), ("codex", "codexNotifyLevel") })
            data.Add(page, name, -1);
        foreach (var (page, name) in new[] { ("appearance", "orange"), ("appearance", "red"),
                     ("general", "staleness"), ("general", "desktopStaleness") })
            foreach (var child in new[] { -1, 0, 1 })
                data.Add(page, name, child);
        return data;
    }

    [Theory]
    [MemberData(nameof(WheelTargets))]
    public void OnAScrollingPageTheWheelScrollsAndChangesNothing(string pageName, string name, int child)
    {
        var dialog = WheelDialog(new Rectangle(0, 0, 1280, 220));
        var page = PageNamed(dialog, pageName);
        Tabs(dialog).SelectedTab = page;
        AssertScrollsVertically(page);
        var control = Find<Control>(dialog, name)!;
        var before = ValueOf(control);
        // From the top: focus may have scrolled the page already, which must not count as the wheel.
        page.AutoScrollPosition = Point.Empty;
        Assert.Equal(0, page.AutoScrollPosition.Y);

        WheelDown(child < 0 ? control : control.Controls[child]);

        Assert.Equal(before, ValueOf(control));
        Assert.True(page.AutoScrollPosition.Y < 0, $"{pageName} did not scroll: {page.AutoScrollPosition}");
    }

    [Theory]
    [MemberData(nameof(WheelTargets))]
    public void OnAPageWithoutAScrollbarTheWheelChangesTheValueAsBefore(string pageName, string name, int child)
    {
        var dialog = WheelDialog(new Rectangle(0, 0, 4000, 4000));
        var page = PageNamed(dialog, pageName);
        Tabs(dialog).SelectedTab = page;
        var control = Find<Control>(dialog, name)!;
        var before = ValueOf(control);

        WheelDown(child < 0 ? control : control.Controls[child]);

        Assert.NotEqual(before, ValueOf(control));
    }

    [Fact]
    public void WithTheListOpenTheWheelStaysInTheList()
    {
        var dialog = WheelDialog(new Rectangle(0, 0, 1280, 220));
        var page = PageNamed(dialog, "status");
        Tabs(dialog).SelectedTab = page;
        var combo = Combo(dialog, "notifyLevel");
        page.ScrollControlIntoView(combo);
        var scrolled = page.AutoScrollPosition;
        combo.DroppedDown = true;

        WheelDown(combo);

        Assert.Equal(scrolled, page.AutoScrollPosition);
        combo.DroppedDown = false;
    }

    /// <summary>A dialog positioned by the app, not by hand, on a screen the test can change.</summary>
    private SettingsDialog OnScreen(Func<Rectangle> area, bool desktopSource = false)
    {
        var dialog = Dialog(new Settings(), save: _ => false, workingArea: area, desktopSource: desktopSource);
        dialog.StartPosition = FormStartPosition.CenterScreen;
        return dialog;
    }

    /// <summary>The error line grows the window before the refit looks at it.</summary>
    [Fact]
    public void AFailedSaveDoesNotLeaveTheWindowOverTheBottomEdge()
    {
        var area = new Rectangle(-6000, -6000, 1600, 4000);
        var dialog = OnScreen(() => area);
        area.Height = dialog.Height + 100; // room for the line, so nothing is capped
        dialog.Location = new Point(area.Left + 10, area.Bottom - dialog.Height);

        Button(dialog, "save").PerformClick();

        Assert.True(area.Contains(dialog.Bounds), $"dialog at {dialog.Bounds}, screen {area}");
    }

    [Fact]
    public void ARefitThatChangesNoSizeLeavesADraggedWindowWhereItIs()
    {
        var area = new Rectangle(-6000, -6000, 1600, 4000);
        var dialog = OnScreen(() => area);
        Button(dialog, "save").PerformClick(); // the error line is in place from here on
        var dragged = new Point(area.Left - 100, area.Top + 10);
        dialog.Location = dragged;

        Button(dialog, "save").PerformClick();

        Assert.Equal(dragged, dialog.Location);
    }

    private static void Raise(SettingsDialog dialog, string method)
        => typeof(Form).GetMethod(method,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(dialog, [EventArgs.Empty]);

    /// <summary>Win+Shift+Arrow moves the window without a size-move loop.</summary>
    [Fact]
    public void AMoveWithoutADragToAShorterScreenRefits()
    {
        var area = new Rectangle(-6000, -6000, 1600, 4000);
        var dialog = OnScreen(() => area);

        area = new Rectangle(-6000, -6000, 1600, 300);
        dialog.Location = new Point(area.Left + 20, area.Top + 20);
        Application.DoEvents();

        Assert.True(area.Contains(dialog.Bounds), $"dialog at {dialog.Bounds}, screen {area}");
    }

    [Fact]
    public void ADragIsNotInterruptedByARefit()
    {
        var area = new Rectangle(-6000, -6000, 1600, 4000);
        var dialog = OnScreen(() => area);
        var size = dialog.Size;

        Raise(dialog, "OnResizeBegin");
        area = new Rectangle(-6000, -6000, 1600, 300);
        dialog.Location = new Point(area.Left + 20, area.Top + 20);
        Application.DoEvents();
        Assert.Equal(size, dialog.Size);

        Raise(dialog, "OnResizeEnd");
        Assert.True(dialog.Height <= area.Height, $"dialog is {dialog.Height} px, screen {area.Height}");
    }

    /// <summary>The refits after opening (a found update, the anchor error, a failed save) each add
    /// something; none of it may push the window past the screen.</summary>
    [Fact]
    public void TheCapHoldsThroughTheRefitsAfterOpening()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: ThirtySix(),
            workingArea: SmallScreen, desktopSource: true, save: _ => false,
            updateOptions: FindsUpdate("1.10.0-beta.12"));
        var tabs = Tabs(dialog);

        tabs.SelectedTab = PageNamed(dialog, "about");
        Button(dialog, "checkUpdates").PerformClick();
        AssertButtonsInside(dialog, SmallScreen());

        tabs.SelectedTab = PageNamed(dialog, "general");
        Find<TextBox>(dialog, "weeklyAnchor")!.Text = "Donnerstag";
        AssertButtonsInside(dialog, SmallScreen());

        Button(dialog, "save").PerformClick();
        Assert.True(Find<Label>(dialog, "error")!.Visible);
        AssertButtonsInside(dialog, SmallScreen());

        var status = PageNamed(dialog, "status");
        tabs.SelectedTab = status;
        AssertScrollsVertically(status);
    }

    /// <summary>Moving to another screen of the same DPI raises no DPI change.</summary>
    [Fact]
    public void AfterAMoveToAnotherScreenTheWindowFitsThatScreen()
    {
        var area = new Rectangle(0, 0, 4000, 4000);
        var dialog = Dialog(new Settings { StatusSources = Watching() }, componentNames: ThirtySix(),
            workingArea: () => area);
        var uncapped = dialog.Size;
        void EndMove() => typeof(Form).GetMethod("OnResizeEnd",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(dialog, [EventArgs.Empty]);

        area = SmallScreen();
        EndMove();
        Assert.True(dialog.Height <= area.Height, $"dialog is {dialog.Height} px, screen {area.Height}");

        area = new Rectangle(0, 0, 4000, 4000);
        EndMove();
        Assert.Equal(uncapped, dialog.Size);
    }

    /// <summary>CenterScreen places the window by its size before the tabs are fitted, so a tall one
    /// would hang off the bottom. Only the handle is created; nothing is shown.</summary>
    [Fact]
    public void ACappedDialogOpensWhollyOnItsScreen()
    {
        var area = new Rectangle(-6000, -6000, 1280, 500);
        var dialog = new SettingsDialog(new Settings(), false, false, _ => true, TestUpdateOptions.Inert(),
            desktopSource: false, ThirtySix(), workingArea: () => area);
        _open.Add(dialog);
        dialog.CreateControl();
        _ = dialog.Handle;

        Assert.True(area.Contains(dialog.Bounds), $"dialog at {dialog.Bounds}, screen {area}");
    }

    /// <summary>"&amp;" is part of a name, not a mnemonic marker: read as one it disappears from the
    /// caption and shifts every later link by a character.</summary>
    [Fact]
    public void AnAmpersandInAComponentNameIsShown()
    {
        var dialog = Dialog(new Settings { StatusSources = Watching() },
            componentNames: new Dictionary<string, IReadOnlyList<string>> { ["openai"] = ["Files & Uploads"] });

        Assert.All(HintLabels(dialog, "openAiComponentsHint"), label => Assert.False(label.UseMnemonic));
    }

    /// <summary>The hint's labels in reading order: the named one and whatever continues it.</summary>
    private static IEnumerable<LinkLabel> HintLabels(SettingsDialog d, string name)
        => Hint(d, name).Parent!.Controls.OfType<LinkLabel>()
            .Where(label => label.Name.StartsWith(name, StringComparison.Ordinal));

    private static void Click(LinkLabel label, LinkLabel.Link link)
        => typeof(LinkLabel)
            .GetMethod("OnLinkClicked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(label, [new LinkLabelLinkClickedEventArgs(link)]);

    [Fact]
    public void TheSettingsAreSplitAcrossFourTabs()
    {
        var tabs = Tabs(Dialog(new Settings()));

        Assert.Equal(
            new[] { "general", "appearance", "status", "about" },
            tabs.TabPages.Cast<TabPage>().Select(page => page.Name));
        Assert.Equal(
            new[] { "General", "Appearance", "Status", "About" },
            tabs.TabPages.Cast<TabPage>().Select(page => page.Text));
    }

    /// <summary>One representative control per group, which is what catches a control landing on the
    /// wrong page while the sections are moved.</summary>
    [Theory]
    [InlineData("general", "modeFive")]
    [InlineData("general", "startup")]
    [InlineData("general", "staleness")]
    [InlineData("general", "desktopStaleness")]
    [InlineData("appearance", "orange")]
    [InlineData("appearance", "red")]
    [InlineData("appearance", "paceColors")]
    [InlineData("appearance", "preview")]
    [InlineData("status", "watchClaude")]
    [InlineData("status", "claudeComponents")]
    [InlineData("status", "watchOpenAi")]
    [InlineData("status", "openAiComponents")]
    [InlineData("status", "notifyUsage")]
    [InlineData("status", "notifyLevel")]
    [InlineData("status", "notifyClaude")]
    [InlineData("status", "notifyOpenAi")]
    [InlineData("about", "creator")]
    [InlineData("about", "installedVersion")]
    [InlineData("about", "updateStatus")]
    [InlineData("about", "checkUpdates")]
    [InlineData("about", "updateNow")]
    [InlineData("about", "betaReleases")]
    public void EverySettingSitsOnItsOwnTab(string page, string control)
    {
        Assert.Equal(page, PageOf(Dialog(new Settings()), control));
    }

    [Fact]
    public void TheErrorAndTheButtonsStayOutsideTheTabs()
    {
        // Save must be reachable from every page, and a failed save has to be readable from the page
        // the user was on when they pressed it.
        var dialog = Dialog(new Settings());

        Assert.Null(PageOf(dialog, "error"));
        Assert.Null(PageOf(dialog, "save"));
        Assert.Null(PageOf(dialog, "cancel"));
        Assert.Null(PageOf(dialog, "reset"));
    }

    [Fact]
    public void TheWeeklyAnchorAppearsOnGeneralOnlyForTheDesktopSource()
    {
        Assert.Empty(Dialog(new Settings()).Controls.Find("weeklyAnchor", searchAllChildren: true));
        Assert.Equal("general", PageOf(Dialog(new Settings(), desktopSource: true), "weeklyAnchor"));
    }

    /// <summary>The dialog shapes whose pages differ in content: the desktop-only group, the
    /// "installed app only" note that replaces a usable Run at startup box, and the About page's
    /// two update states (the not-installed status line is the longer of the two).</summary>
    private SettingsDialog Variant(bool desktopSource, bool canRunAtStartup, bool installed)
        => Dialog(new Settings(), desktopSource: desktopSource, canRunAtStartup: canRunAtStartup,
            updateOptions: installed
                ? TestUpdateOptions.Inert() with
                    { InstalledVersion = "0.6.0", IsInstalled = true, InitialState = UpdateAvailability.Unknown }
                : TestUpdateOptions.Inert());

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void EveryPageFitsWithoutScrolling(bool desktopSource, bool canRunAtStartup, bool installed)
    {
        var tabs = Tabs(Variant(desktopSource, canRunAtStartup, installed));

        foreach (TabPage page in tabs.TabPages)
        {
            var needed = page.Controls[0].PreferredSize;
            Assert.True(needed.Height + page.Padding.Vertical <= tabs.DisplayRectangle.Height,
                $"{page.Name} needs {needed.Height} px, has {tabs.DisplayRectangle.Height}");
            Assert.True(needed.Width + page.Padding.Horizontal <= tabs.DisplayRectangle.Width,
                $"{page.Name} needs {needed.Width} px, has {tabs.DisplayRectangle.Width}");
        }
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void TheTabStripFitsWithoutScrollArrows(bool desktopSource, bool canRunAtStartup, bool installed)
    {
        // Multiline is off, so a TabControl narrower than its own headers grows scroll arrows rather
        // than wrapping. The pages happen to be wider today; nothing but this holds that true.
        var tabs = Tabs(Variant(desktopSource, canRunAtStartup, installed));
        var headers = Enumerable.Range(0, tabs.TabPages.Count).Sum(index => tabs.GetTabRect(index).Width);

        Assert.True(headers <= tabs.Width, $"headers {headers} px, control {tabs.Width} px");
    }

    /// <summary>Installed, nothing found yet, and one check that reports a long version — the About
    /// page's status label only grows once that lands.</summary>
    private static UpdateOptions FindsUpdate(string version) => TestUpdateOptions.Inert() with
    {
        InstalledVersion = "0.6.0",
        IsInstalled = true,
        InitialState = UpdateAvailability.Unknown,
        CheckNow = () => Task.FromResult<(UpdateAvailability, string?, string?)>(
            (UpdateAvailability.UpdateReady, version, null)),
    };

    /// <summary>The page rectangle a control occupies, whatever grid it sits in.</summary>
    private static Rectangle OnPage(TabPage page, Control control)
        => page.RectangleToClient(control.Parent!.RectangleToScreen(control.Bounds));

    /// <summary>The measurement happens once, at handle creation; "0.6.0" → "1.10.0-beta.12 ready to
    /// install" is several times wider, and the page is a fixed-size Dock.Fill with no scrollbar, so
    /// without a re-fit the surplus is simply cut off — starting with Update now, the rightmost
    /// control, on the one path that installs updates.</summary>
    [Fact]
    public void AnUpdateFoundAfterOpeningDoesNotPushUpdateNowOffThePage()
    {
        var dialog = Dialog(new Settings(), updateOptions: FindsUpdate("1.10.0-beta.12"));
        var about = (TabPage)dialog.Controls.Find("about", searchAllChildren: true).Single();
        Tabs(dialog).SelectedTab = about;

        Button(dialog, "checkUpdates").PerformClick();

        var updateNow = OnPage(about, Button(dialog, "updateNow"));
        Assert.True(about.ClientRectangle.Contains(updateNow),
            $"updateNow at {updateNow}, page client {about.ClientRectangle}");
    }

    /// <summary>Same class of bug on General: the anchor error is hidden while the page is measured,
    /// so a page sized without it has to grow when the user types something unparseable.</summary>
    [Fact]
    public void TheWeeklyAnchorErrorDoesNotPushTheGeneralPageOverItsHeight()
    {
        var dialog = Dialog(new Settings(), desktopSource: true);
        var tabs = Tabs(dialog);
        var general = (TabPage)dialog.Controls.Find("general", searchAllChildren: true).Single();
        tabs.SelectedTab = general;

        Find<TextBox>(dialog, "weeklyAnchor")!.Text = "Donnerstag";

        Assert.True(Find<Label>(dialog, "weeklyAnchorError")!.Visible);
        var needed = general.Controls[0].PreferredSize;
        Assert.True(needed.Height + general.Padding.Vertical <= tabs.DisplayRectangle.Height,
            $"general needs {needed.Height} px, has {tabs.DisplayRectangle.Height}");
        Assert.True(general.ClientRectangle.Contains(OnPage(general, Find<Label>(dialog, "weeklyAnchorError")!)),
            "the error label is cut off");
    }

    [Fact]
    public void TheTabsAreShorterThanTheSectionsStacked()
    {
        // The whole point of the tabs: the height comes from the tallest page, not from the sum.
        // Measured on the tab control, not the form — the form's chrome, padding and button row are
        // constant overhead that has nothing to do with the stacking.
        var tabs = Tabs(Dialog(new Settings()));
        var stacked = tabs.TabPages.Cast<TabPage>().Sum(page => page.Controls[0].PreferredSize.Height);

        Assert.True(tabs.Height < stacked, $"tabs {tabs.Height} px, sections stacked {stacked} px");
    }

    [Fact]
    public void SwitchingTabsDoesNotResizeTheWindow()
    {
        // A dialog that jumps under the pointer is worse than a page with slack at the bottom.
        var dialog = Dialog(new Settings());
        var tabs = Tabs(dialog);
        var size = dialog.Size;

        foreach (TabPage page in tabs.TabPages)
        {
            tabs.SelectedTab = page;
            Assert.Equal(size, dialog.Size);
        }
    }

    /// <summary>Tab has to walk each page in reading order, so the dialog never needs the mouse.
    /// Asserted by walking the real traversal, not by comparing TabIndex values: indices are only
    /// ever compared among siblings, so two controls in different containers can have a sane-looking
    /// pair of numbers and still be reached in the wrong order.</summary>
    [Theory]
    [InlineData(false, (object)new[] { "modeFive", "modeSeven", "modeBoth", "startup", "staleness", "desktopStaleness" })]
    [InlineData(true, (object)new[] { "modeFive", "modeSeven", "modeBoth", "startup", "staleness", "desktopStaleness", "weeklyAnchor" })]
    [InlineData(false, (object)new[] { "orange", "red", "paceColors" })]
    [InlineData(false, (object)new[] { "watchClaude", "claudeComponents", "watchOpenAi", "openAiComponents",
        "notifyUsage", "notifyLevel", "notifyClaude", "notifyOpenAi" })]
    [InlineData(false, (object)new[] { "creator", "checkUpdates", "updateNow", "betaReleases" })]
    public void FocusRunsInReadingOrderOnEachPage(bool desktopSource, string[] expected)
    {
        // Installed, with a staged update: only then are checkUpdates, updateNow and betaReleases
        // (About page) enabled at once, so the walk can reach all of them. OpenAi watched: otherwise
        // openAiComponents and notifyOpenAi stay disabled (unchecked is the default) and drop out of
        // the walk entirely. Neither setting affects the other two pages' controls.
        var settings = new Settings();
        settings.StatusSources["openai"] = new StatusSourceSettings { Enabled = true, Components = ["codex"] };
        var dialog = Dialog(settings, desktopSource: desktopSource,
            updateOptions: TestUpdateOptions.Inert() with { IsInstalled = true, InitialState = UpdateAvailability.UpdateReady });
        var page = (TabPage)dialog.Controls.Find(PageOf(dialog, expected[0])!, searchAllChildren: true).Single();
        Tabs(dialog).SelectedTab = page; // a non-selected TabPage is Visible=false, so its children's
                                          // CanSelect is false and the walk below would see none of them.

        var walked = new List<string>();
        for (var control = page.GetNextControl(page, forward: true);
             control is not null;
             control = page.GetNextControl(control, forward: true))
            if (control.CanSelect) walked.Add(control.Name);

        // The whole selectable walk, not the expected names filtered out of it: a focusable control
        // landing between two of them is exactly the regression this is here to catch.
        Assert.Equal(expected, walked);
    }

    [Fact]
    public void TheButtonsAreReachedInOrder()
    {
        var dialog = Dialog(new Settings());
        var row = dialog.Controls.Find("save", searchAllChildren: true).Single().Parent!;

        var walked = new List<string>();
        for (var control = row.GetNextControl(row, forward: true);
             control is not null;
             control = row.GetNextControl(control, forward: true))
            if (control.CanSelect) walked.Add(control.Name);

        Assert.Equal(new[] { "reset", "cancel", "save" }, walked);
    }

    /// <summary>Saving unrelated settings must not make a status-default decision.</summary>
    [Fact]
    public void UntouchedSave_KeepsStatusSourcesUndecided()
    {
        Settings? saved = null;
        var dialog = Dialog(new Settings(), save: edited => { saved = edited; return true; });
        Button(dialog, "save").PerformClick();
        Assert.NotNull(saved);
        Assert.Null(saved.StatusSources["openai"]!.Enabled);
        Assert.Null(saved.StatusSources["claude"]!.Enabled);
    }
}
