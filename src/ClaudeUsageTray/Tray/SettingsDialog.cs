using System.Diagnostics;
using System.Runtime.InteropServices;
using ClaudeUsageTray.Core;

namespace ClaudeUsageTray.Tray;

/// <summary>Modeless settings window: display mode, startup, colour thresholds, pace colouring and
/// staleness. Modeless rather than modal because a modal dialog with no owner window would swallow
/// clicks on the tray icon that opened it, leaving the app looking hung.
///
/// A thin shell over <see cref="ThresholdRules"/>: every value is edited on a clone, so Cancel costs
/// nothing, and the invariant is enforced by wiring the two spinners' ranges to each other rather
/// than by validating on Save — an invalid pair is unreachable, so it can never silently snap back
/// to the defaults behind the user's back.</summary>
public sealed class SettingsDialog : Form
{
    /// <summary>Sample fill for the preview. Above the pace floor and inside the default orange
    /// band, so moving either threshold across it visibly changes the colour.</summary>
    private const int PreviewPercent = 60;

    /// <summary>Sample elapsed fraction for the preview: half the period gone, which puts the sample
    /// slightly ahead of the clock and so shows a pace verdict rather than nothing.</summary>
    private const double PreviewElapsedFraction = 0.5;

    private readonly Settings _draft;
    private readonly CodexState _codexState;
    // Null is no decision. Saving an unrelated page preserves it; even a checkbox toggled back to
    // its initial value is a deliberate answer, so track edits rather than just comparing values.
    private bool? _loadedClaudeEnabled;
    private bool? _loadedOpenAiEnabled;
    private bool _claudeWatchEdited;
    private bool _openAiWatchEdited;
    private readonly bool _canRunAtStartup;
    private readonly Func<Settings, bool> _save;
    private readonly Func<Rectangle> _workingArea;

    private readonly RadioButton _modeFive = new() { Name = "modeFive", Text = "5-hour window only", AutoSize = true };
    private readonly RadioButton _modeSeven = new() { Name = "modeSeven", Text = "7-day window only", AutoSize = true };
    private readonly RadioButton _modeBoth = new() { Name = "modeBoth", Text = "Both", AutoSize = true };
    private readonly RadioButton _codexModeFive = new() { Name = "codexModeFive", Text = "5-hour window only", AutoSize = true };
    private readonly RadioButton _codexModeSeven = new() { Name = "codexModeSeven", Text = "7-day window only", AutoSize = true };
    private readonly RadioButton _codexModeBoth = new() { Name = "codexModeBoth", Text = "Both", AutoSize = true };
    private readonly CheckBox _codexNotify = new()
        { Name = "codexNotify", Text = "Notify when a Codex limit turns", AutoSize = true };
    private readonly ComboBox _codexNotifyLevel = new PageComboBox()
        { Name = "codexNotifyLevel", DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly CheckBox _startup = new() { Name = "startup", Text = "Run at startup", AutoSize = true };
    private readonly NumericUpDown _orange = new PageSpinner() { Name = "orange", Minimum = 0, Maximum = 99, Width = 60 };
    private readonly NumericUpDown _red = new PageSpinner() { Name = "red", Minimum = 1, Maximum = 100, Width = 60 };
    private readonly CheckBox _paceColors = new() { Name = "paceColors", Text = "Colour by pace (usage against time elapsed)", AutoSize = true };
    private readonly NumericUpDown _staleness = new PageSpinner() { Name = "staleness", Minimum = 0, Maximum = 1440, Width = 60 };
    private readonly NumericUpDown _desktopStaleness = new PageSpinner() { Name = "desktopStaleness", Minimum = 1, Maximum = 168, Width = 60 };
    private readonly TextBox _weeklyAnchor = new() { Name = "weeklyAnchor", Width = 120 };
    private readonly Label _weeklyAnchorError = new()
    {
        Name = "weeklyAnchorError",
        Text = "Use a weekday and a time, e.g. Thu 03:00.",
        AutoSize = true,
        ForeColor = Color.Firebrick,
        Visible = false,
    };
    private readonly bool _desktopSource;
    private readonly Panel _preview = new() { Name = "preview", Width = UsageBar.DefaultWidth, Height = UsageBar.DefaultHeight };
    private readonly Label _previewCaption = new() { Name = "previewCaption", AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly Label _error = new() { Name = "error", AutoSize = true, ForeColor = Color.Firebrick, Visible = false };
    // A LinkLabel, so the creator doubles as the way to the project page. Still a Label as far as
    // the grid — and the tests — are concerned.
    private readonly LinkLabel _creator = new() { Name = "creator", AutoSize = true };
    private readonly Label _installedVersion = new() { Name = "installedVersion", AutoSize = true };
    private readonly Label _updateStatus = new() { Name = "updateStatus", AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly Button _updateNow = new() { Name = "updateNow", Text = "Update now", AutoSize = true };
    // The glyph is the control; AccessibleName carries the meaning, since a screen reader reads
    // neither a dingbat nor a tooltip as a name.
    private readonly Button _checkUpdates = new()
    {
        Name = "checkUpdates",
        Text = "⟳",
        AccessibleName = "Check for updates",
        AutoSize = false,
        Size = new Size(26, 25),
        FlatStyle = FlatStyle.Standard,
        Font = new Font("Segoe UI Symbol", 10f),
    };
    private readonly CheckBox _betaReleases = new()
    {
        Name = "betaReleases",
        Text = "Use beta releases (pre-release builds, may be unstable)",
        AutoSize = true,
    };
    private readonly CheckBox _watchClaude = new()
        { Name = "watchClaude", Text = "Watch Claude status", AutoSize = true };
    private readonly TextBox _claudeComponents = new() { Name = "claudeComponents", Width = 240 };
    private readonly Label _claudeComponentsCaption = new()
        { Text = "Components (comma-separated, blank = all)", AutoSize = true };
    private readonly CheckBox _watchOpenAi = new()
        { Name = "watchOpenAi", Text = "Watch OpenAI status", AutoSize = true };
    private readonly TextBox _openAiComponents = new() { Name = "openAiComponents", Width = 240 };
    private readonly Label _openAiComponentsCaption = new()
        { Text = "Components (comma-separated, blank = all)", AutoSize = true };
    // Mouse shortcuts into the box above, not tab stops: a page list runs to a dozen names, and
    // walking every one of them with Tab would bury the controls between them.
    // Containers: a long page list is split over several link labels (see ComponentHint).
    private readonly TableLayoutPanel _claudeComponentsHint = HintPanel();
    private readonly TableLayoutPanel _openAiComponentsHint = HintPanel();
    private readonly CheckBox _notifyUsage = new()
        { Name = "notifyUsage", Text = "Notify when a limit turns", AutoSize = true };
    private readonly ComboBox _notifyLevel = new PageComboBox()
        { Name = "notifyLevel", DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly CheckBox _notifyClaude = new()
        { Name = "notifyClaude", Text = "Notify when Claude platform status changes", AutoSize = true };
    private readonly CheckBox _notifyOpenAi = new()
        { Name = "notifyOpenAi", Text = "Notify when OpenAI platform status changes", AutoSize = true };
    private readonly TabControl _tabs = new() { Name = "tabs", Margin = new Padding(0, 0, 0, 4) };

    /// <summary>Combo rows in NotifyLevel order, so SelectedIndex casts straight to the enum.</summary>
    private static readonly string[] LevelLabels = ["Red only", "Orange and red"];
    private readonly UpdateOptions _updates;
    private UpdateAvailability _updateState;
    private string? _releaseNotes;
    private string? _latestVersion;
    private bool _suspendSync;
    /// <summary>The size of the area the last fit was made for, and of the window it left.</summary>
    private Size _fittedArea;
    private Size _fittedSize;
    private bool _moving;

    /// <param name="settings">The live settings. Cloned immediately; never mutated by this form.</param>
    /// <param name="canRunAtStartup">False outside the installed app, where there is no launcher to register.</param>
    /// <param name="runAtStartup">Whether the launcher is actually registered, read from the registry
    /// rather than taken from <paramref name="settings"/>: a preference the registry refused is still
    /// in the file, and the checkbox must not claim a state it never reached.</param>
    /// <param name="save">Applies the edited settings, returning false if persisting them failed — the
    /// dialog then stays open and says so rather than closing on a read-only profile.</param>
    /// <param name="updates">Version and update state; see <see cref="UpdateOptions"/>.</param>
    /// <param name="desktopSource">Whether the Claude Desktop history is the active source right
    /// now. Frozen at open time on purpose: SourceSelection.Choose can flip on any 30 s tick, and a
    /// group that vanishes under an open dialog — discarding a half-typed anchor — is worse than one
    /// that is briefly out of date.</param>
    /// <param name="componentNames">Every component each page currently lists, keyed by source id —
    /// the greyed caption under each watch-filter box. Frozen at open time for the same reason
    /// <paramref name="desktopSource"/> is, and supplied from TrayApp's own cache rather than read
    /// live: StatusMonitor holds no entry for a disabled source, which is exactly the case where the
    /// user has opened this dialog to turn a page back on and narrow it. A missing or empty entry
    /// reads "not fetched yet".</param>
    /// <param name="codexState">Availability at open time; the Codex page follows the data.</param>
    /// <param name="workingArea">The area the window must stay within; defaults to the working area
    /// of the screen it is on. For tests.</param>
    public SettingsDialog(Settings settings, bool canRunAtStartup, bool runAtStartup,
        Func<Settings, bool> save, UpdateOptions updates, bool desktopSource,
        IReadOnlyDictionary<string, IReadOnlyList<string>> componentNames,
        CodexState codexState = CodexState.Unknown, Func<Rectangle>? workingArea = null)
    {
        _workingArea = workingArea ?? (() => Screen.FromHandle(Handle).WorkingArea);
        _draft = Clone(settings);
        _codexState = codexState;
        _canRunAtStartup = canRunAtStartup;
        _save = save;
        _desktopSource = desktopSource;
        _updates = updates;
        _updateState = updates.InitialState;
        _latestVersion = updates.LatestVersion;
        _releaseNotes = updates.InitialReleaseNotes;
        FillHint(_claudeComponentsHint, "claudeComponentsHint", _claudeComponents,
            componentNames, StatusSourceRegistry.Claude.Id);
        FillHint(_openAiComponentsHint, "openAiComponentsHint", _openAiComponents,
            componentNames, StatusSourceRegistry.OpenAi.Id);

        Text = AppInfo.Window("Settings");
        Icon = AppIcon.Value;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        Controls.Add(BuildLayout());
        LoadFrom(_draft, _canRunAtStartup && runAtStartup);
        WireLiveSync();
        RefreshUpdateSection();
    }

    // ---- layout ----

    private Control BuildLayout()
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };

        // The error label and the buttons stay outside the tabs: Save has to be reachable from every
        // page, and a failed save has to be readable from whichever page the user was on.
        layout.Controls.Add(BuildTabs());
        layout.Controls.Add(_error);
        layout.Controls.Add(BuildButtons());
        return layout;
    }

    /// <summary>Pages grouped by what a user changes together, not by the order the sections
    /// were written in. Notifications sits with Platform status because two of its three controls are
    /// per-source status toggles; the beta ring sits with About because it steers the updater
    /// directly above it.</summary>
    private Control BuildTabs()
    {
        _tabs.TabPages.Add(Page("general", "General", BuildGeneralPage()));
        _tabs.TabPages.Add(Page("appearance", "Appearance", BuildAppearancePage()));
        _tabs.TabPages.Add(Page("status", "Status", BuildStatusPage()));
        if (_codexState == CodexState.Available)
            _tabs.TabPages.Add(Page("codex", "Codex", BuildCodexPage()));
        _tabs.TabPages.Add(Page("about", "About", BuildAboutPage()));
        return _tabs;
    }

    /// <summary>A TabControl never sizes itself to its pages, so the form would otherwise inherit the
    /// designer default. Measured once the handle exists, because DisplayRectangle — the inset the tab
    /// strip and borders cost — is only meaningful then.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitTabsToLargestPage();
    }

    /// <summary>The app is PerMonitorV2, and WinForms rescales the fixed size it was given without
    /// rescaling the pages' preferred sizes by exactly the same factor — font rounding and the hint
    /// labels' fixed wrap width both drift. Deferred, so it runs after that scaling, not during it.
    /// This is the top-level form's hook: Windows sends WM_DPICHANGED here. DpiChangedAfterParent is
    /// the *child* control's hook and never reaches an ownerless form, so hanging the re-measure off
    /// it would silently never run.</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (IsHandleCreated) BeginInvoke(() => FitTabsToLargestPage());
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        base.OnResizeBegin(e);
        _moving = true;
    }

    /// <summary>A move to another screen of the same DPI raises no DPI change, so the end of a move
    /// is where a different working area shows up.</summary>
    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        _moving = false;
        RefitIfAreaChanged();
    }

    /// <summary>For moves without a drag, such as Win+Shift+Arrow, which raise no ResizeEnd. Deferred,
    /// so the window is not resized in the middle of being moved.</summary>
    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (!_moving && !_fittedArea.IsEmpty && IsHandleCreated) BeginInvoke(RefitIfAreaChanged);
    }

    private void RefitIfAreaChanged()
    {
        if (!_moving && WindowState == FormWindowState.Normal && _workingArea().Size != _fittedArea)
            FitTabsToLargestPage();
    }

    /// <summary>Fixed at the largest page, not re-measured per tab: the height then comes from the
    /// tallest group rather than the sum of all of them, and switching tabs never resizes the window.
    /// Capped so that the window stays within its screen; a page that then does not fit scrolls, and
    /// the buttons below the tabs stay where they are.
    ///
    /// <paramref name="growOnly"/> for the re-fits that follow content appearing after the window is
    /// already on screen (a found update, the anchor error): the page must not clip, but a dialog
    /// that shrinks back under the pointer mid-session is worse than one a few pixels too wide. Only
    /// the handle-creation and DPI fits size absolutely.</summary>
    private void FitTabsToLargestPage(bool growOnly = false)
    {
        var content = Size.Empty;
        foreach (TabPage page in _tabs.TabPages)
        {
            var needed = page.Controls[0].PreferredSize;
            content = new Size(
                Math.Max(content.Width, needed.Width + page.Padding.Horizontal),
                Math.Max(content.Height, needed.Height + page.Padding.Vertical));
        }

        var inset = _tabs.Size - _tabs.DisplayRectangle.Size;
        var wanted = content + inset;
        if (growOnly) wanted.Height = Math.Max(wanted.Height, _tabs.Height);

        // Everything that is not the tabs: window frame, padding, error line and button row.
        var area = _workingArea();
        _fittedArea = area.Size;
        var chrome = Height - ClientSize.Height + Padding.Vertical
            + _tabs.Parent!.PreferredSize.Height - _tabs.Height;
        wanted.Height = DialogFit.Height(wanted.Height, chrome, area.Height);
        // A scrolling page gives up this much of its width, which would otherwise cover content.
        if (content.Height > wanted.Height - inset.Height)
            wanted.Width += SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi);

        _tabs.Size = growOnly
            ? new Size(Math.Max(wanted.Width, _tabs.Width), wanted.Height)
            : wanted;

        // Multiline is off: a control narrower than its own headers grows scroll arrows instead of
        // wrapping. The pages are the wider of the two today, but only measuring keeps that true.
        // GetTabRect needs the strip to exist, which it does not yet when the form's handle is being
        // created — realize it here rather than leaving the check to a hook that may never run.
        // If it still has no handle the guard is skipped rather than guessed at: the width then stands
        // as measured, and a control narrower than its headers would show scroll arrows.
        _tabs.CreateControl();
        if (_tabs.IsHandleCreated)
        {
            int headers = 0;
            for (int index = 0; index < _tabs.TabPages.Count; index++) headers += _tabs.GetTabRect(index).Width;
            if (headers > _tabs.Width) _tabs.Width = headers;
        }

        // Compared with the last fit, not with the size on entry: a shown error line has already
        // grown the window by then. An unchanged window stays wherever the user dragged it.
        if (Size != _fittedSize) KeepOnScreen(area);
        _fittedSize = Size;
    }

    /// <summary>CenterScreen placed the window by the size it had before the fit, so a tall one can
    /// hang over an edge. A position set by hand is left alone.</summary>
    private void KeepOnScreen(Rectangle area)
    {
        if (StartPosition == FormStartPosition.Manual) return;
        Location = new Point(
            DialogFit.Position(Left, Width, area.Left, area.Width),
            DialogFit.Position(Top, Height, area.Top, area.Height));
    }

    private static TabPage Page(string name, string text, Control content)
    {
        // Top, not Fill: a filled child never exceeds its page, so there would be nothing to scroll.
        content.Dock = DockStyle.Top;
        var page = new ScrollPage
        {
            Text = text,
            Name = name,
            Padding = new Padding(8),
            AutoScroll = true,
            UseVisualStyleBackColor = true,
        };
        page.Controls.Add(content);
        return page;
    }

    /// <summary>A tab page that stays put when a hint label takes focus. A LinkLabel does so on mouse
    /// down, and scrolling to show it would move the link away before the button comes up. The hint
    /// labels are the ones outside the Tab walk, so whatever the keyboard reaches still scrolls into
    /// view.</summary>
    private sealed class ScrollPage : TabPage
    {
        protected override Point ScrollToControl(Control activeControl)
            => activeControl is LinkLabel { TabStop: false }
                ? AutoScrollPosition
                : base.ScrollToControl(activeControl);
    }

    /// <summary>A wheel tick over a combo or spinner changes its value, so scrolling a page would edit
    /// whatever passed under the pointer. While the control's page has a scrollbar, the tick goes to
    /// the page instead; true when it did.</summary>
    private static bool ScrolledPage(Control control, ref Message message)
    {
        if (message.Msg != WmMouseWheel) return false;

        var parent = control.Parent;
        while (parent is not (null or ScrollPage)) parent = parent.Parent;
        if (parent is not ScrollPage { VerticalScroll.Visible: true } page) return false;

        SendMessage(page.Handle, message.Msg, message.WParam, message.LParam);
        message.Result = 0;
        return true;
    }

    private const int WmMouseWheel = 0x020A;

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    private sealed class PageComboBox : ComboBox
    {
        protected override void WndProc(ref Message m)
        {
            // An open list is what the wheel is meant for. The message is tested first: DroppedDown
            // itself sends one to this window, so asking on every message would recurse.
            if (m.Msg == WmMouseWheel && !DroppedDown && ScrolledPage(this, ref m)) return;
            base.WndProc(ref m);
        }
    }

    /// <summary>The edit box and arrows inside pass their wheel messages up to this window, so this
    /// one override covers them.</summary>
    private sealed class PageSpinner : NumericUpDown
    {
        protected override void WndProc(ref Message m)
        {
            if (!ScrolledPage(this, ref m)) base.WndProc(ref m);
        }
    }

    /// <summary>An empty page body, sized to its content. The pages differ only in what goes in.</summary>
    private static TableLayoutPanel PagePanel() => new()
    {
        ColumnCount = 1,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
    };

    private Control BuildGeneralPage()
    {
        var page = PagePanel();

        page.Controls.Add(Heading("Tray icons"));
        page.Controls.Add(Indent(_modeFive));
        page.Controls.Add(Indent(_modeSeven));
        page.Controls.Add(Indent(_modeBoth));

        _startup.Enabled = _canRunAtStartup;
        page.Controls.Add(Indent(_startup));
        if (!_canRunAtStartup)
        {
            page.Controls.Add(Indent(new Label
            {
                Text = "Available only in the installed app.",
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
            }));
        }

        page.Controls.Add(Heading("Refresh"));
        page.Controls.Add(Spinners(
            ("Treat data as stale after", _staleness, "minutes"),
            ("Claude Desktop history stale after", _desktopStaleness, "hours")));

        // Only while the desktop history is the live source: a Claude Code user puzzling over a
        // setting that does nothing for them is the far more common outcome than the reverse.
        if (_desktopSource)
        {
            page.Controls.Add(Heading("Claude Desktop"));
            page.Controls.Add(Indent(new Label
            {
                Text = "Weekly reset (read it off Claude's own UI), e.g. Thu 03:00",
                AutoSize = true,
            }));
            page.Controls.Add(Indent(_weeklyAnchor));
            page.Controls.Add(Indent(_weeklyAnchorError));
        }

        SetOrder(_modeFive, _modeSeven, _modeBoth, _startup, _staleness, _desktopStaleness, _weeklyAnchor);
        return page;
    }

    private Control BuildAppearancePage()
    {
        var page = PagePanel();

        page.Controls.Add(Heading("Colour thresholds"));
        page.Controls.Add(Spinners(("Orange at", _orange, "%"), ("Red above", _red, "%")));
        page.Controls.Add(Indent(_paceColors));
        if (_desktopSource)
        {
            page.Controls.Add(Indent(new Label
            {
                Text = "Needs a reset time; without one the plain thresholds decide.",
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
            }));
        }
        page.Controls.Add(Indent(_preview));
        page.Controls.Add(Indent(_previewCaption));

        SetOrder(_orange, _red, _paceColors);
        return page;
    }

    private Control BuildStatusPage()
    {
        var page = PagePanel();

        // Both pages, each with its own watch filter. The notify checkboxes stay under
        // Notifications, where the two of them already sit together.
        page.Controls.Add(Heading("Platform status"));
        page.Controls.Add(Indent(_watchClaude));
        page.Controls.Add(Indent(_claudeComponentsCaption));
        page.Controls.Add(Indent(_claudeComponents));
        page.Controls.Add(Indent(_claudeComponentsHint));
        page.Controls.Add(Indent(_watchOpenAi));
        page.Controls.Add(Indent(_openAiComponentsCaption));
        page.Controls.Add(Indent(_openAiComponents));
        page.Controls.Add(Indent(_openAiComponentsHint));

        page.Controls.Add(Heading("Notifications"));
        _notifyLevel.Items.AddRange(LevelLabels);
        var usageRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(16, 0, 0, 2) };
        _notifyUsage.Margin = new Padding(0, 4, 4, 0);
        _notifyLevel.Margin = new Padding(0);
        usageRow.Controls.Add(_notifyUsage);
        usageRow.Controls.Add(_notifyLevel);
        SetOrder(_notifyUsage, _notifyLevel);
        page.Controls.Add(usageRow);
        page.Controls.Add(Indent(_notifyClaude));
        page.Controls.Add(Indent(_notifyOpenAi));

        // usageRow, not the two controls inside it: they sit one level down and get their own run above.
        SetOrder(_watchClaude, _claudeComponents, _watchOpenAi, _openAiComponents,
            usageRow, _notifyClaude, _notifyOpenAi);
        return page;
    }

    /// <summary>Codex has its own badge mode and notification switch. The radios share this
    /// page's container, independently of Claude's radios on General.</summary>
    private Control BuildCodexPage()
    {
        var page = PagePanel();
        page.Controls.Add(Heading("Codex badges"));
        page.Controls.Add(Indent(_codexModeFive));
        page.Controls.Add(Indent(_codexModeSeven));
        page.Controls.Add(Indent(_codexModeBoth));
        page.Controls.Add(Indent(new Label
        {
            Text = "Codex badges are rounded squares; Claude's are circles.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
        }));
        page.Controls.Add(Heading("Notifications"));
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(16, 0, 0, 2) };
        _codexNotify.Margin = new Padding(0, 4, 4, 0);
        _codexNotifyLevel.Margin = new Padding(0);
        row.Controls.Add(_codexNotify);
        row.Controls.Add(_codexNotifyLevel);
        SetOrder(_codexNotify, _codexNotifyLevel);
        page.Controls.Add(row);
        SetOrder(_codexModeFive, _codexModeSeven, _codexModeBoth, row);
        return page;
    }

    private Control BuildAboutPage()
    {
        var page = PagePanel();

        page.Controls.Add(Heading("About"));
        page.Controls.Add(BuildAbout());

        // Which ring the updater follows belongs next to the update controls it changes. Disabled
        // outside the installed app for the same reason those are: there is nothing to update.
        _betaReleases.Enabled = _updates.IsInstalled;
        page.Controls.Add(Indent(_betaReleases));

        SetOrder(_creator, _checkUpdates, _updateNow, _betaReleases);
        return page;
    }

    private static Label Heading(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 4),
    };

    private static Control Indent(Control inner)
    {
        inner.Margin = new Padding(16, inner.Margin.Top, 0, inner.Margin.Bottom);
        return inner;
    }

    /// <summary>An ascending run in reading order, over the children of **one** container. TabIndex
    /// is only ever compared among siblings, so a nested row gets its own run rather than continuing
    /// its parent's — a single run spanning both would reach the nested row last.
    ///
    /// The indices assigned here tie with the auto-assigned ones of the siblings left out (the About
    /// grid's "Installed" label, the General page's headings). That is safe only because every one of
    /// those is a Label, which traversal skips; a tie with something selectable would order by
    /// z-order instead.</summary>
    private static void SetOrder(params Control[] controls)
    {
        for (int index = 0; index < controls.Length; index++) controls[index].TabIndex = index;
    }

    /// <summary>The page's own component names, each one a link that adds it to the filter beside it.
    /// Still never a prefill: the box shows exactly what is stored until the user clicks a name, so
    /// "blank = all" stays literally true for anyone who clicks nothing.</summary>
    private static void FillHint(TableLayoutPanel panel, string name, TextBox box,
        IReadOnlyDictionary<string, IReadOnlyList<string>> names, string sourceId)
    {
        var pieces = ComponentHint.For(names.TryGetValue(sourceId, out var list) ? list : null);
        foreach (var piece in pieces)
        {
            var hint = new LinkLabel
            {
                Name = panel.Controls.Count == 0 ? name : name + panel.Controls.Count,
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                ForeColor = SystemColors.GrayText,
                UseMnemonic = false, // an "&" in a page's component name is just text
                Margin = Padding.Empty,
                Text = piece.Text,
            };
            // Setting Text gives the label one link over the whole caption; the names replace it.
            hint.Links.Clear();
            foreach (var link in piece.Links) hint.Links.Add(link.Start, link.Length, link.Name);
            // After the links, not before: adding one turns TabStop back on.
            hint.TabStop = false;
            hint.LinkClicked += (_, e) => box.Text = ComponentFilter.Append(box.Text, (string)e.Link!.LinkData!);
            panel.Controls.Add(hint);
        }
    }

    /// <summary>Holds one page's hint labels, flush against each other so they read as one list, and
    /// enables or disables them together.</summary>
    private static TableLayoutPanel HintPanel()
    {
        var panel = PagePanel();
        panel.Margin = Padding.Empty;
        return panel;
    }

    /// <summary>Labelled spinners with their units trailing. Every spinner passed in one call shares
    /// a grid, so their boxes line up in a column however wide the labels are — two rows built as two
    /// separate grids would each size to their own label and land the boxes a few pixels apart.</summary>
    private static Control Spinners(params (string Label, NumericUpDown Spinner, string Unit)[] rows)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 3,
            RowCount = rows.Length,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(16, 0, 0, 2),
        };
        for (int row = 0; row < rows.Length; row++)
        {
            var (label, spinner, unit) = rows[row];
            grid.Controls.Add(new Label
            {
                Text = label, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 5, 6, 2),
            }, 0, row);
            grid.Controls.Add(spinner, 1, row);
            grid.Controls.Add(new Label
            {
                Text = unit, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(6, 5, 0, 2),
            }, 2, row);
        }
        return grid;
    }

    /// <summary>Creator, version, update state and the two controls that act on it — refresh checks,
    /// Update now installs — in a single grid so the three values line up under each other.</summary>
    private Control BuildAbout()
    {
        _installedVersion.Text = _updates.InstalledVersion;
        _creator.Text = AppInfo.CreatorForLabel;
        _creator.Click += (_, _) => OpenUrl(AppInfo.ProjectUrl);
        new ToolTip().SetToolTip(_creator, AppInfo.ProjectUrl);
        _checkUpdates.Click += async (_, _) => await CheckForUpdatesAsync();
        _updateNow.Click += (_, _) => ApplyUpdate();
        new ToolTip().SetToolTip(_checkUpdates, "Check for updates");

        var grid = new TableLayoutPanel
        {
            ColumnCount = 4,
            RowCount = 3,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(16, 0, 0, 2),
        };
        grid.Controls.Add(new Label { Text = "Created by", AutoSize = true, Margin = new Padding(0, 3, 8, 2) }, 0, 0);
        grid.Controls.Add(_creator, 1, 0);
        grid.Controls.Add(new Label { Text = "Installed", AutoSize = true, Margin = new Padding(0, 3, 8, 2) }, 0, 1);
        grid.Controls.Add(_installedVersion, 1, 1);
        grid.Controls.Add(new Label { Text = "Updates", AutoSize = true, Margin = new Padding(0, 3, 8, 0) }, 0, 2);
        _updateStatus.Margin = new Padding(0, 3, 8, 0);
        grid.Controls.Add(_updateStatus, 1, 2);
        grid.Controls.Add(_checkUpdates, 2, 2);
        grid.Controls.Add(_updateNow, 3, 2);
        return grid;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* no browser, or a dead link: neither is worth taking the dialog down for */ }
    }

    /// <summary>One check, and nothing else — finding an update must not start installing one. Runs on
    /// the UI thread up to the await and back on it afterwards, so the labels are only ever touched
    /// from one thread.</summary>
    private async Task CheckForUpdatesAsync()
    {
        if (!VersionDisplay.CanCheck(_updateState, _updates.IsInstalled)) return;

        _updateState = UpdateAvailability.Checking;
        _latestVersion = null;
        _releaseNotes = null;
        RefreshUpdateSection();

        var (state, latest, notes) = await _updates.CheckNow();
        if (IsDisposed || Disposing) return; // closed while the feed was answering

        _updateState = state;
        _latestVersion = latest;
        _releaseNotes = ReleaseNotes.Format(notes);
        RefreshUpdateSection();
    }

    /// <summary>Installs what a check already found: show what is changing, then restart. Only
    /// reachable while an update is staged, so it never has to check first.</summary>
    private void ApplyUpdate()
    {
        if (!VersionDisplay.CanApply(_updateState, _updates.IsInstalled)) return;

        var question = _latestVersion is { Length: > 0 } version
            ? $"Version {version} is ready. Restart now to install it?"
            : "An update is ready. Restart now to install it?";
        if (!_updates.Confirm(question, _releaseNotes)) return; // stays staged; the menu can still apply it

        // Save first: the restart does not come back, and throwing away half-finished edits to install
        // an update would be a nasty surprise. A failed save cancels the restart rather than losing them.
        if (!Commit(closeOnSuccess: false)) return;
        _updates.RestartToApply();
    }

    private void RefreshUpdateSection()
    {
        _updateStatus.Text = VersionDisplay.Describe(_updateState, _latestVersion);
        _checkUpdates.Enabled = VersionDisplay.CanCheck(_updateState, _updates.IsInstalled);
        _updateNow.Enabled = VersionDisplay.CanApply(_updateState, _updates.IsInstalled);
        // Grey means "nothing to do here", which is wrong for something waiting to be installed.
        _updateStatus.ForeColor = _updateState switch
        {
            UpdateAvailability.UpdateReady => SystemColors.ControlText,
            UpdateAvailability.Failed => Color.Firebrick,
            _ => SystemColors.GrayText,
        };
        // The status line grows here — "up to date" against "1.10.0-beta.12 ready to install" — and
        // the About page was measured against whatever it said at open time. Without this the surplus
        // is cut off, Update now first, on the one path that installs updates.
        if (IsHandleCreated) FitTabsToLargestPage(growOnly: true);
    }

    private Control BuildButtons()
    {
        var reset = new Button { Name = "reset", Text = "Reset to defaults", AutoSize = true };
        var cancel = new Button { Name = "cancel", Text = "Cancel", AutoSize = true };
        var save = new Button { Name = "save", Text = "Save", AutoSize = true };

        // Defaults for the thresholds and staleness only: the display mode and startup preference are
        // not what "reset the colours to defaults" means, and silently unregistering the launcher
        // would be a surprising side effect of a button about colours.
        reset.Click += (_, _) => ResetThresholdsToDefaults();
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) => Commit();

        // Enter and Esc come from these two, so the dialog never needs the mouse.
        AcceptButton = save;
        CancelButton = cancel;

        var row = new TableLayoutPanel
        {
            ColumnCount = 3,
            RowCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 12, 0, 0),
            Dock = DockStyle.Fill,
        };
        // Push Cancel/Save to the right; Reset stays left, away from them.
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(reset, 0, 0);
        row.Controls.Add(cancel, 1, 0);
        row.Controls.Add(save, 2, 0);

        SetOrder(reset, cancel, save);
        return row;
    }

    // ---- state ----

    private void LoadFrom(Settings source, bool runAtStartup)
    {
        _suspendSync = true;
        _codexModeFive.Checked = source.CodexDisplayMode == DisplayMode.FiveHour;
        _codexModeSeven.Checked = source.CodexDisplayMode == DisplayMode.SevenDay;
        _codexModeBoth.Checked = source.CodexDisplayMode == DisplayMode.Both;
        _codexNotifyLevel.Items.AddRange(LevelLabels);
        _codexNotify.Checked = source.CodexNotifications.Enabled;
        _codexNotifyLevel.SelectedIndex = IndexOf(source.CodexNotifications.Level);
        _codexNotifyLevel.Enabled = _codexNotify.Checked;
        _modeFive.Checked = source.DisplayMode == DisplayMode.FiveHour;
        _modeSeven.Checked = source.DisplayMode == DisplayMode.SevenDay;
        _modeBoth.Checked = source.DisplayMode == DisplayMode.Both;
        _startup.Checked = runAtStartup;
        _paceColors.Checked = source.PaceColors;
        // Null is resolved at startup (Program.cs) against the installed channel; falling back to
        // false here only covers a dialog constructed straight from a file, as the tests do.
        _betaReleases.Checked = source.UseBetaReleases ?? false;
        var claude = source.StatusSources.GetValueOrDefault("claude");
        _loadedClaudeEnabled = claude?.Enabled;
        _claudeWatchEdited = false;
        _watchClaude.Checked = claude?.Enabled ?? StatusSourceRegistry.Claude.EnabledByDefault;
        _claudeComponents.Text = ComponentFilter.Format(
            claude?.Components ?? [.. StatusSourceRegistry.Claude.DefaultComponents]);
        _claudeComponents.Enabled = _watchClaude.Checked;
        _claudeComponentsHint.Enabled = _watchClaude.Checked;
        _notifyClaude.Checked = claude?.Notify ?? true;
        _notifyClaude.Enabled = _watchClaude.Checked;
        var openAi = source.StatusSources.GetValueOrDefault("openai");
        _loadedOpenAiEnabled = openAi?.Enabled;
        _openAiWatchEdited = false;
        _watchOpenAi.Checked = openAi?.Enabled
            ?? (StatusSourceRegistry.OpenAi.EnabledByDefault || _codexState == CodexState.Available);
        _openAiComponents.Text = ComponentFilter.Format(
            openAi?.Components ?? [.. StatusSourceRegistry.OpenAi.DefaultComponents]);
        _openAiComponents.Enabled = _watchOpenAi.Checked;
        _openAiComponentsHint.Enabled = _watchOpenAi.Checked;
        _notifyUsage.Checked = source.UsageNotifications.Enabled;
        _notifyLevel.SelectedIndex = IndexOf(source.UsageNotifications.Level);
        _notifyLevel.Enabled = _notifyUsage.Checked;
        _notifyOpenAi.Checked = openAi?.Notify ?? true;
        _notifyOpenAi.Enabled = _watchOpenAi.Checked;
        _weeklyAnchor.Text = source.WeeklyResetAnchor ?? "";
        _suspendSync = false;
        SetThresholds(source.Thresholds.Orange, source.Thresholds.Red, source.StalenessMinutes,
            source.DesktopStalenessHours);
    }

    private void ResetThresholdsToDefaults()
    {
        _paceColors.Checked = new Settings().PaceColors;
        SetThresholds(ThresholdRules.DefaultOrange, ThresholdRules.DefaultRed,
            ThresholdRules.DefaultStalenessMinutes, ThresholdRules.DefaultDesktopStalenessHours);
    }

    private void SetThresholds(int orange, int red, int stalenessMinutes, int desktopStalenessHours)
    {
        // The two spinners constrain each other, so a straight assignment could be clipped by a range
        // still describing the previous pair. Widen both, assign, then let the sync re-narrow them.
        _suspendSync = true;
        _orange.Maximum = 99;
        _red.Minimum = 1;
        (orange, red) = ThresholdRules.Clamp(orange, red);
        _orange.Value = orange;
        _red.Value = red;
        _staleness.Value = Math.Clamp(stalenessMinutes, (int)_staleness.Minimum, (int)_staleness.Maximum);
        _desktopStaleness.Value = Math.Clamp(desktopStalenessHours,
            (int)_desktopStaleness.Minimum, (int)_desktopStaleness.Maximum);
        _suspendSync = false;
        SyncRangesAndPreview();
    }

    private void WireLiveSync()
    {
        _orange.ValueChanged += (_, _) => SyncRangesAndPreview();
        _red.ValueChanged += (_, _) => SyncRangesAndPreview();
        _paceColors.CheckedChanged += (_, _) => SyncRangesAndPreview();
        _watchClaude.CheckedChanged += (_, _) =>
        {
            if (!_suspendSync) _claudeWatchEdited = true;
            _claudeComponents.Enabled = _watchClaude.Checked;
            _claudeComponentsHint.Enabled = _watchClaude.Checked;
            _notifyClaude.Enabled = _watchClaude.Checked;   // disabled, not unchecked: the choice survives
        };
        _watchOpenAi.CheckedChanged += (_, _) =>
        {
            if (!_suspendSync) _openAiWatchEdited = true;
            _openAiComponents.Enabled = _watchOpenAi.Checked;
            _openAiComponentsHint.Enabled = _watchOpenAi.Checked;
            _notifyOpenAi.Enabled = _watchOpenAi.Checked;   // disabled, not unchecked: the choice survives
        };
        _codexNotify.CheckedChanged += (_, _) => _codexNotifyLevel.Enabled = _codexNotify.Checked;
        _notifyUsage.CheckedChanged += (_, _) => _notifyLevel.Enabled = _notifyUsage.Checked;
        _weeklyAnchor.TextChanged += (_, _) =>
        {
            if (_suspendSync) return;
            _weeklyAnchorError.Visible = !string.IsNullOrWhiteSpace(_weeklyAnchor.Text)
                && WeeklyAnchor.TryParse(_weeklyAnchor.Text) is null;
            // Hidden while the page was measured, so the row it needs was never counted. Same re-fit
            // as the update status: make room rather than clip the very message being shown.
            if (IsHandleCreated) FitTabsToLargestPage(growOnly: true);
        };
        _preview.Paint += (_, e) => UsageBar.Paint(e.Graphics, _preview.Width, _preview.Height,
            PreviewPercent, PreviewSeverity(), PreviewFraction());
    }

    /// <summary>Makes an invalid pair unreachable: each spinner's range is pinned one step clear of
    /// the other's current value, so the user cannot type or click their way to orange >= red.</summary>
    private void SyncRangesAndPreview()
    {
        if (_suspendSync) return;
        _orange.Maximum = _red.Value - 1;
        _red.Minimum = _orange.Value + 1;
        _preview.Invalidate();
        _previewCaption.Text = PreviewCaption();
    }

    /// <summary>The edited values as a settings object, without touching the live instance.</summary>
    public Settings Draft()
    {
        var draft = Clone(_draft);
        draft.DisplayMode = _modeFive.Checked ? DisplayMode.FiveHour
            : _modeSeven.Checked ? DisplayMode.SevenDay
            : DisplayMode.Both;
        draft.CodexDisplayMode = _codexModeFive.Checked ? DisplayMode.FiveHour
            : _codexModeSeven.Checked ? DisplayMode.SevenDay : DisplayMode.Both;
        draft.CodexNotifications = new UsageNotificationSettings
        {
            Enabled = _codexNotify.Checked,
            Level = LevelAt(_codexNotifyLevel.SelectedIndex),
        };
        draft.Thresholds = new Thresholds { Orange = (int)_orange.Value, Red = (int)_red.Value };
        draft.PaceColors = _paceColors.Checked;
        draft.StalenessMinutes = (int)_staleness.Value;
        draft.DesktopStalenessHours = (int)_desktopStaleness.Value;
        draft.RunAtStartup = _startup.Checked;
        draft.UseBetaReleases = _betaReleases.Checked;
        draft.UsageNotifications = new UsageNotificationSettings
        {
            Enabled = _notifyUsage.Checked,
            Level = LevelAt(_notifyLevel.SelectedIndex),
        };
        // The typed filter and the notify choice are kept even when unchecked, so turning the source
        // back on does not lose either.
        draft.StatusSources["openai"] = new StatusSourceSettings
        {
            Enabled = _openAiWatchEdited ? _watchOpenAi.Checked : _loadedOpenAiEnabled,
            Notify = _notifyOpenAi.Checked,
            Components = [.. ComponentFilter.Parse(_openAiComponents.Text)],
        };
        // All three fields are edited here now; the filter and the notify choice are kept even when
        // unchecked, so turning the source back on does not lose either.
        draft.StatusSources["claude"] = new StatusSourceSettings
        {
            Enabled = _claudeWatchEdited ? _watchClaude.Checked : _loadedClaudeEnabled,
            Notify = _notifyClaude.Checked,
            Components = [.. ComponentFilter.Parse(_claudeComponents.Text)],
        };
        // Hidden group: keep whatever the clone carries, so opening the dialog on Claude Code data
        // cannot wipe an anchor set while the desktop history was the source. Blank clears it;
        // unparseable keeps the stored value, since silently nulling what they typed would look like
        // the field does not work.
        if (_desktopSource)
        {
            draft.WeeklyResetAnchor = string.IsNullOrWhiteSpace(_weeklyAnchor.Text)
                ? null
                : WeeklyAnchor.TryParse(_weeklyAnchor.Text)?.Format() ?? draft.WeeklyResetAnchor;
        }
        return draft;
    }

    private static int IndexOf(NotifyLevel level) => level == NotifyLevel.Orange ? 1 : 0;
    private static NotifyLevel LevelAt(int index) => index == 1 ? NotifyLevel.Orange : NotifyLevel.Red;

    /// <summary>Persists the draft, reporting whether it stuck. The update path saves without closing,
    /// since it is about to restart the app instead.</summary>
    private bool Commit(bool closeOnSuccess = true)
    {
        if (_save(Draft()))
        {
            _error.Visible = false;
            if (closeOnSuccess) Close();
            return true;
        }
        // Same wording as the tray menu's own failure line, so the two never disagree.
        _error.Text = "Settings could not be saved.";
        _error.Visible = true;
        // The line needs room of its own, which a capped window has to take from the tabs.
        if (IsHandleCreated) FitTabsToLargestPage(growOnly: true);
        return false;
    }

    // ---- preview ----

    private double? PreviewFraction() => _paceColors.Checked ? PreviewElapsedFraction : null;

    private Severity PreviewSeverity()
        => SeverityRules.ForSettings(Draft(), PreviewPercent, PreviewFraction());

    /// <summary>Says what the sample bar is and, when pace decided its colour, what the colour means
    /// — under pace colouring it no longer means "percent used".</summary>
    private string PreviewCaption()
    {
        var caption = $"Preview: {PreviewPercent}% used";
        if (!_paceColors.Checked) return $"{caption} · colour from the thresholds above";
        caption += $", {PreviewElapsedFraction * 100:0}% of the period elapsed";
        var pace = PaceFormat.Describe(
            SeverityRules.PaceRatio(PreviewPercent, PreviewFraction(), (int)_red.Value));
        return pace.Length == 0 ? caption : $"{caption} · {pace}";
    }

    private static Settings Clone(Settings source) => new()
    {
        DisplayMode = source.DisplayMode,
        CodexDisplayMode = source.CodexDisplayMode,
        CodexNotifications = new UsageNotificationSettings
        {
            Enabled = source.CodexNotifications.Enabled,
            Level = source.CodexNotifications.Level,
        },
        Thresholds = new Thresholds { Orange = source.Thresholds.Orange, Red = source.Thresholds.Red },
        StalenessMinutes = source.StalenessMinutes,
        DesktopStalenessHours = source.DesktopStalenessHours,
        WeeklyResetAnchor = source.WeeklyResetAnchor,
        RunAtStartup = source.RunAtStartup,
        PaceColors = source.PaceColors,
        UseBetaReleases = source.UseBetaReleases,
        ConfigPathOverride = source.ConfigPathOverride,
        DesktopHistoryPathOverride = source.DesktopHistoryPathOverride,
        UsageNotifications = new UsageNotificationSettings
        {
            Enabled = source.UsageNotifications.Enabled,
            Level = source.UsageNotifications.Level,
        },
        StatusSources = source.StatusSources.ToDictionary(
            e => e.Key,
            e => e.Value is null ? null : new StatusSourceSettings
            {
                Enabled = e.Value.Enabled,
                Notify = e.Value.Notify,
                Components = e.Value.Components is null ? null : [.. e.Value.Components],
            },
            StringComparer.OrdinalIgnoreCase),
    };
}
