# Rust rewrite (2.0) — design

Status: approved by the project owner on 2026-12-28, then revised the same day after an independent
review (`docs/superpowers/reviews/2026-12-28-rust-rewrite-design.md`). The revision is awaiting the
project owner's approval; the two points marked **Open — project owner** are theirs to decide.

## Intent

Rebuild the whole application in Rust as a proof of concept and ship it as version 2.0 to existing
installs through the normal update process. Every feature of the stable release (1.0.0) is carried
over; nothing is added. 2.0 stays on the beta ring until its users are happy with it, and only then
is it promoted to stable.

**What it is meant to prove** (the author's reading, approved by the project owner with this
document): that a complete, shipped Windows desktop tool of this kind can be built, tested, released
and maintained in Rust without losing anything the .NET version does. Footprint and startup numbers
are supporting evidence, not the point. Where the builder has to trade, the order is: parity and a
safe update path first, maintainability of the code second, footprint third, visual polish last.

"The whole application" means both executables: the tray app (`ClaudeUsageTray.exe`) and the setup
launcher (`ClaudeUsageTraySetup.exe`).

## Goals

1. **Feature parity with 1.0.0.** 2.0 does what 1.0.0 does: all usage sources and their precedence
   (Claude live API, Claude Code cache, Claude Desktop history with reset inference and the weekly
   anchor, Codex live API), schedulers and budgets, severity and pace rules, popup row selection,
   tooltips, platform status and the component watch filter, notifications, settings and their
   validation, update rings, run-at-startup, single instance, the setup launcher and its exit codes.
2. **In-place update.** An installed 1.0.0 updates to 2.0 through Velopack with no reinstall and no
   user action beyond the existing *Restart to update*.
3. **A way back while 2.0 is beta.** A beta user who unticks *Use beta releases* returns to the
   newest stable 1.x build through the existing return-to-stable downgrade, with settings intact.
4. **A verdict.** The proof of concept ends with measured numbers against 1.0.0 (see
   *Measuring the result*), so the decision to promote 2.0 rests on more than impressions.

## Non-goals

- New features, new settings keys, or changed defaults.
- Reproducing the WinForms look. The interface may look different; it must offer the same
  information and the same controls.
- Platforms other than Windows x64.
- Changes to the release rings, the feed layout, the package ID, or the `setup-stub` release.
- Code signing, or anything else closed in the 2026-11-05 backlog closure.

## Anti-goals

These make the project a failure even if the app works:

- An update that strands a user: 1.x cannot reach 2.0, or a 2.0 beta user cannot get back to 1.x
  stable.
- Any weakening of the invariants in `AGENTS.md` ("Non-negotiable invariants"): tokens read-only and
  never logged, read paths never throw, Codex payload privacy, no rows for limits the account does
  not have, labels from the payload, no payload-labelled limits in the log.
- A settings file that 2.0 reads or writes differently from 1.0.0 (see *Settings*).
- Decisions living in UI code. The rule "logic is a pure, tested function; the UI only draws" is the
  reason the port is tractable at all and stays in force.
- Hammering the live endpoints during development. `AGENTS.md` ("Working with the live usage
  endpoint") applies unchanged; all client tests use canned responses.

## Constraints and fixed contracts

These are identical in 1.x and 2.0. The builder reads the exact values from the 1.0.0 source rather
than from this document.

| Contract | Value / location |
|---|---|
| Velopack package ID | `WusTechnik.ClaudeUsageTray` |
| Main executable name | `ClaudeUsageTray.exe` |
| Channels | `win`, `win-beta`; stable releases mirrored to `win-beta` |
| Update feed | GitHub Releases of this repository, no access token |
| Settings | `%APPDATA%\ClaudeUsageTray\settings.json`; see *Settings* for the two contracts |
| Logs | `%APPDATA%\ClaudeUsageTray\fetch.log` (rotates to `fetch.log.1` at the size `Core/FetchLog.cs` sets) and `setup.log` (no rotation), same line formats |
| Single instance | mutex `Local\WusTechnik.ClaudeUsageTray` |
| Run at startup | HKCU `Run` value `ClaudeUsageTray`, as written by `Tray/StartupRegistration.cs` |
| Toast identity | `velopack.WusTechnik.ClaudeUsageTray` (`Core/AppInfo.cs`), so the app keeps its one entry under Windows' notification settings |
| Setup launcher | same command line, same exit codes (`0`, `3001`–`3006`, pass-through, including the mapping of an unreadable or negative child exit to `3005`), same asset name |
| Release assets | every asset name a 1.0.0 release carries, per ring, including the portable zip and the classic `Setup.exe`; `build/download-stats.ps1` classifies assets by exact file name |

"No placeholder rows" needs its 1.0.0 nuance: a limit the account does not have produces no row,
but a missing *standard* window inside an otherwise usable snapshot does show a "no data" line and a
neutral badge. Both behaviours are ported.

Local development constraint: the development machine has the Rust `stable-x86_64-pc-windows-gnu`
toolchain and no MSVC build tools. The workspace must build and test with the GNU toolchain locally.
Release builds in CI use `x86_64-pc-windows-msvc`. CI also runs the test suite on the MSVC target so
the shipped configuration is the tested one.

None of the named crates is verified on the GNU toolchain. The first spike checks this, building a
minimal workspace on both targets. If Slint, `velopack`, the `windows` crate or the resource
embedding does not build or work on GNU, the toolchain yields, not the crates: the builder stops and
asks the project owner to install the MSVC build tools on the development machine.

Local GNU builds are for development and quick installs. **The parity walk and the measurements run
on CI-built MSVC artifacts**, because that is the binary users receive.

## Approaches

Three ways to build the interface were considered. Everything else is common to all three.

- **Slint (chosen).** Declarative markup plus Rust logic, close-to-native look, no rendering cost
  while no window is open, a headless test backend. Fits an app whose windows are closed most of the
  time, and its markup keeps decisions out of the UI. Its royalty-free licence requires an
  attribution, which goes in the About section and `THIRD-PARTY-NOTICES.md`.
- **egui.** Fastest to start, but an immediate-mode GPU toolkit is a poor fit for an app that should
  cost nothing while idle, and the result looks least like a Windows utility.
- **Tauri.** Easiest route to a polished settings screen, but the UI would be HTML and JavaScript in
  a WebView2 process, which weakens what the proof of concept is meant to prove, and it brings a
  second update concept next to Velopack.

Hand-written native Win32 controls were dropped once the look was allowed to change: more labour for
no benefit.

The project owner picked Slint.

## Decisions made with the project owner

- 2.0 is delivered through the existing update process to existing installs.
- All features of the current stable version are migrated; it is a complete rewrite.
- The interface may look different.
- 2.0 stays on the beta ring until users are happy with it.
- Slint for the interface.

Everything below this line is the author's call unless marked otherwise, and open to correction.

## Design

### Workspace

One Cargo workspace at the repository root, three crates:

- **`crates/core`** — the port of `src/ClaudeUsageTray/Core/`. A library with no UI and no Windows
  UI dependencies. No clocks and no threads: every time-dependent function takes a caller-supplied
  `now`, exactly as today. Network clients take their transport through a small trait so tests feed
  canned responses. This crate is where the ported tests live.
- **`crates/tray`** — the binary `ClaudeUsageTray.exe`: Slint windows (usage popup, settings dialog,
  release-notes dialog), tray icons, icon rendering, toasts, timers, file watching, update
  orchestration. It owns all state and timers on the UI thread, as `TrayApp` does now.
- **`crates/setup`** — the binary `ClaudeUsageTraySetup.exe`. It depends on `core` only for the
  ring and channel names and has no Slint dependency.

The module structure of `core` mirrors today's file-per-concern layout (`FetchScheduler`,
`StatusScheduler`, `SeverityRules`, `PopupRows`, `TimeMarker`, `SnapshotPrecedence`,
`SourceSelection`, `DesktopUsageReader`, `DesktopResetInference`, `WeeklyAnchor`, `UsageValues`,
`UsageNotificationRules`, `StatusNotificationRules`, `StatusDetail`, `UpdateRing`, the `Codex`
group, and so on) so each C# file and its test class has an obvious counterpart.

### What "complete" means

The 1.0.0 test suite is the main specification, not the only one.

- The app's suite has 735 test methods, about 980 cases once the data rows of parameterised tests
  are counted; the launcher's suite has 114 methods. Every test of pure logic is ported one-to-one,
  data rows included, keeping its name recognisable.
- Tests that exercise WinForms itself are replaced by a test of the same *behaviour* at the new
  seam. Geometry and colour decisions move into `core` and are tested there; icon pixels are tested
  on the rendered bitmap. UI behaviours that are not geometry — focus, Escape and default buttons,
  conditional visibility, scrollability, the popup height cap, failed-save handling — each get
  either a named Slint component test or a line in the installed-app checklist. "No test" is not an
  option for a behaviour 1.0.0 tests.
- The plan carries a mapping table, C# test class → Rust module, with counts. A test may only be
  dropped with a written reason in that table.
- Behaviour in `Program.cs`, `TrayApp.cs` and `UpdateCheck.cs` has no tests to port. The plan lists
  it explicitly (see the trigger table below, the Velopack startup hooks, update staging) and either
  moves the decision into `core` with new tests or adds it to the installed-app checklist.
- A parity checklist derived from `README.md` (one line per described behaviour) is walked by hand
  against a real install before the first beta.

Where 1.0.0's code and its design docs disagree, the code and its tests win. The existing design
docs under `docs/superpowers/specs/` remain the explanation of *why* a rule looks the way it does
and must be read before porting the area they cover.

**Known 1.0.0 defect — Open — project owner.** `README.md` says the weekly reset is entered under
Settings, and the dialog validates it, but `TrayApp.ApplySettings` never copies
`WeeklyResetAnchor` onto the live settings, so the value typed in the dialog is not saved; only a
hand-edited `settings.json` takes effect. Proposal: 2.0 implements what the README describes
(the dialog value is saved), recorded as the one deliberate behaviour difference; whether 1.x also
gets the fix is a separate decision. The plan lists any further README-versus-code difference it
finds for the same decision instead of silently picking a side.

### Sources, triggers and timeouts

Not all timing lives in the schedulers. `TrayApp` owns the following in 1.0.0, and the plan carries
this as a table with the exact values read from `Tray/TrayApp.cs`:

- the usage poll, the status poll, the recovery tick, the file-change debounce and the separate
  retry timer;
- the HTTP timeout of the tray's clients;
- the file watcher on the *parent directory* of `.claude.json` with a name filter;
- the Codex scheduler's parameters;
- the source paths: `.claude.json` (`ConfigPath`, `configPathOverride`), the two Claude Desktop
  history locations (`DesktopHistoryPath`, `desktopHistoryPathOverride`), the credentials file, and
  Codex's `auth.json` under `CODEX_HOME` or `~/.codex`.

Orchestration decisions that sit untested in `TrayApp` today (which trigger starts which read,
what happens when two arrive together) move into `core` as a state machine with event-sequence
tests, rather than being re-typed into the new shell.

### Tray icons and drawing

- Tray icons, tooltips and the context menu use the `tray-icon` crate (with its menu companion),
  driven from Slint's event loop, which must keep running while no window is open. If the Slint
  version chosen at implementation time ships its own tray support that can show several
  independent icons, the builder may use it instead.
- Badge icons are drawn in plain Rust to an RGBA bitmap (`tiny-skia` for shapes, a glyph rasteriser
  for the centre glyph, using the system's Segoe UI Bold as today). The renderer is a pure function
  from badge state and pixel size to a bitmap, so the pixel-sampling tests from `IconRendererTests`
  carry over and no longer need a window or GDI+. Icon sizes follow what `IconRenderer.cs` asks
  Windows for today.
- The usage bar's fill fraction, marker position and colour are computed in `core`; the Slint
  component only draws the rectangle it is told to draw.
- The popup behaves as in 1.0.0: it opens above the cursor on left-click, is clamped to the work
  area of that monitor, is capped at the share of the screen height `UsagePopup.cs` sets and scrolls
  beyond it, closes when it loses focus, and is per-monitor DPI aware.

### Settings

There are two contracts, and they differ:

- **The tray app reads and writes a typed model.** 2.0 reads and writes exactly what 1.0.0 does,
  *including what 1.0.0 discards*: unknown top-level keys and unknown status-source IDs are dropped
  on save; a value out of range falls back to its default (the `orange`/`red` pair together); a
  value of the wrong JSON type on a plain property makes the whole file fall back to defaults, as
  `Settings.Load` does today. Nothing throws. `useBetaReleases` keeps absent, `null`, `true` and
  `false` distinct.
- **The setup launcher edits one key** (`useBetaReleases`) and preserves everything else in the file
  byte-for-meaning, as `SettingsEdit.cs` does.

Both are pinned by a shared set of JSON fixture files with the expected result of load and of
load-then-save, generated from 1.0.0's behaviour and run against the Rust code.

The dialog has the same tabs and controls as 1.0.0, including the conditional Codex tab and Claude
Desktop group, the threshold preview bar with mutually constraining spinners, the per-source
component captions, the About section with check, *Update now*, the beta checkbox and the
release-notes dialog. Validation and the "save first, cancel restart if the save fails" rule are
functions in `core`; the dialog binds to them.

### Network

- HTTP runs on worker threads with a blocking client; results are posted back to the UI thread.
  There is no async runtime. Single-flight stays a flag on the UI thread.
- There are three transports with their own timeouts: the tray's clients, the launcher's download
  client, and Velopack's own. Each keeps its 1.0.0 timeout.
- Each transport must work behind what the .NET client handled on managed company machines.
  Acceptance conditions, checked on an installed build: a private root CA from the Windows
  certificate store; an explicitly configured system proxy; the proxy bypass list.
- **Proxy auto-config (PAC) scripts — Open — project owner.** .NET resolves PAC scripts; common Rust
  HTTP crates read the static system proxy but not PAC. Proposal: PAC support is required only if
  machines that run this app use it; otherwise the gap is documented in the release notes of the
  first beta. If it is required, the builder uses Windows' own HTTP stack (WinHTTP) for the tray and
  launcher transports instead of a Rust HTTP crate.

### Notifications

Windows toasts through the WinRT notification API (the `windows` crate), under the application
identity in the contracts table. The presenter decides nothing and never fails loudly, as today.
Ported from `Tray/ToastPresenter.cs` and the notifications design doc:

- activation is in-process only: a click opens the popup while the app is running, and there is no
  cold-start activator;
- the callback is marshalled to the UI thread;
- shown toasts are kept alive so a click in Action Center still works after the banner has timed
  out;
- history is cleared on startup, and group, tag, expiry and removal are used as today.

The installed-app checklist includes clicking an Action Center entry after its banner has timed out.
Toasts keep depending on the Start Menu shortcut the installer creates.

### Updates

The `velopack` Rust crate, pinned to the release line matching the `vpk` version used for packing.
Its API is synchronous, so checks and downloads run on a worker thread. `core::update_ring` keeps
deciding channel, pre-release inclusion and downgrade permission; the tray crate only passes those
on, exactly as `UpdateCheck.cs` does.

Checked against the crate's documentation on 2026-12-28: `GithubSource` with a pre-release switch,
`UpdateOptions` with `ExplicitChannel` and `AllowVersionDowngrade`, the startup hook, the locator
call that returns the installed channel.

Not yet checked, and part of the first spike: the equivalents of everything else `UpdateCheck.cs`
and `Program.cs` rely on — whether the app is installed, the current version, a package staged in an
earlier session (`UpdatePendingRestart`), the target version and its release notes, applying a
previously staged package, the startup hooks `Program.cs` registers, and that the crate's
`GithubSource` looks at the same window of releases as the .NET one.

A staged package belongs to the ring in force when it was staged. Changing the ring discards it, and
a check that was already running when the ring changed must not put the old ring's package back;
1.0.0 clears the state but does not guard against that late write. 2.0 guards it, which is a
correction of a race, not a behaviour change a user could rely on.

**Not verified anywhere:** that Velopack will update an installed .NET build to a package whose main
executable is a Rust binary under the same package ID, and step back again. That is the first thing
built; see *Order of work*.

### Setup launcher

A straight port of `src/ClaudeUsageTraySetupStub/`: argument parsing, ring decision, GitHub release
resolution with retry and optional token, download with digest check, SYSTEM/session-0 refusal,
stop/restart of the installed app, the `useBetaReleases` settings edit, the interactive wizard, and
`setup.log`. The wizard uses plain Win32 dialogs, as now, to keep the binary small, and keeps its
application manifest (current common controls). It stays a windowed program.

The launcher is not merged into the tray app: its job is to exist before anything is installed, at a
URL that never changes.

### Build, CI and release

- `ci.yml` runs formatting and lint checks and `cargo test` for the workspace on both targets.
- `release.yml` keeps its shape: tag must match the workspace version, tests, pack with `vpk`
  (`--packId`, `--mainExe ClaudeUsageTray.exe`, the XML-escaped `--packAuthors`), ring from
  `build/release-ring.ps1`, stable packed twice with the `win-beta` mirror, the "latest is a `v*`
  tag" assertion, the same set of release assets.
- `build/release-ring.ps1` and `build/changelog-section.ps1` take the version as a parameter and
  stay as they are. Only their callers change: `release.yml` and `build/build-release.ps1` read the
  version from the workspace manifest instead of the csproj.
- `v2.0.0-beta.N` releases are always uploaded as GitHub pre-releases. After publishing, the
  workflow checks the release it just made: the tag, the pre-release flag and the expected assets.
- The pack step's icon (`src/ClaudeUsageTray/app.ico` today) moves to a path that survives the
  removal of the .NET tree.
- The executables embed the icon, version information and an application manifest (per-monitor DPI
  awareness, current common controls) through a build script.
- The launcher smoke test from `setup-stub.yml` (`--version`, a bad `--ring` returning `3001`, the
  size guard) runs in `release.yml` on `main` against the Rust launcher it attaches.
- `download-stats.yml` and `build/download-stats.ps1` are kept unchanged and must survive the merge.
- `THIRD-PARTY-NOTICES.md` keeps its hand-written entries (icon and artwork provenance) and gains a
  section generated from the crate graph.
- Actions are pinned to majors running on Node 24, per the repository rule.

### Branches and the two release lines

While 2.0 is beta there are two lines:

- **`1.x`** — branched from the 1.0.0 commit, keeps the .NET code, its CI and its release workflow.
  Stable fixes are released from here as `v1.*` tags. Its stable releases keep being mirrored to
  `win-beta`; a 1.x mirror sorts below any `2.0.0-beta.N`, so beta users are not pulled back.
  `ci.yml` on this branch gains `1.x` as a push branch, so the line is tested without a pull request.
- **`main`** — becomes the Rust workspace. Work happens on the `2.0-rust` branch and merges to
  `main` when the first beta is ready; from then on `v2.*` tags are cut from `main`.

The .NET sources are removed from `main` in that merge, not kept side by side: two build systems in
one tree would mean two answers to "what does CI test". The `1.x` branch is the archive and the
fallback.

2.0 betas are `2.0.0-beta.N` on `win-beta`. Local test packages follow the existing rule:
`2.0.0-alpha.N`.

Each line keeps its own `CHANGELOG.md` sections. Every fix released on `1.x` during the beta is
recorded in a list on `main` so it is ported to Rust, and the two changelogs are reconciled before
`v2.0.0`.

**Both rings must stay reachable inside the feed's window.** The update client looks only at the
newest ten GitHub releases and filters afterwards. With two lines publishing, ten consecutive 2.0
betas would hide the newest 1.x stable from a user returning to stable, and enough 1.x releases
would hide the newest beta. Both release workflows therefore run a guard before publishing: it
simulates the newest-ten window as it will be after the release and fails unless that window still
contains a stable release with a full `win` package and the newest `win-beta` package. When the
guard fails, the remedy is to re-publish the newest release of the other line (as the next patch
version) first. Whether the Rust crate uses the same window is checked in the first spike; the guard
assumes the smaller of the two.

**The permanent `setup-stub` release belongs to the `1.x` line during the beta.** It is the
installer behind the public download link for every new install, so an unproven launcher must not
land there. Concretely:

- On `1.x`, `setup-stub.yml` triggers on pushes to `1.x`, and its create-release step targets `1.x`.
- On `main`, the workflow's publish job is disabled for both push and manual dispatch until
  promotion: a merge to `main` or a manual run from `main` publishes nothing to the permanent
  release.
- 2.x releases do not copy the launcher from the `setup-stub` release. `release.yml` on `main`
  builds the Rust launcher itself and attaches it to each 2.0 beta release under the same file
  name; that is where beta testers get it.
- At promotion the 1.x publisher is retired first, then the one on `main` is enabled and the Rust
  launcher replaces the .NET one. This is part of the promotion decision, not of the beta.

**Delta baselines never cross the lines.** One rule for both workflows: the baseline is the highest
strictly lower published version *of the same major version* on the exact channel; when there is
none, the release is full-only. Packing starts from a clean release directory containing only that
baseline, and the workflow checks that the generated release index lists no version of the other
major. The first 2.0 package on each channel is therefore full-only.

Promotion to stable (`v2.0.0`) is an explicit decision by the project owner. Nothing in the plan
triggers it. After promotion the `1.x` branch is frozen.

`AGENTS.md` and the development section of `README.md` are rewritten for the Rust workspace in the
same merge; the user-facing part of `README.md` changes only where the app visibly differs
(screenshot, the .NET badge, the Slint attribution).

## Order of work

The order is risk-first. Each step ends in something that can be checked.

1. **Update-path rehearsal.** Throwaway code, against a private feed (a scratch repository or a
   local feed), never this repository's releases. `Update.exe apply` of a named package is only a
   packaging smoke check: it bypasses the feed, ring selection, download and staging, and cannot
   step down a version. The gate is the real path, in both directions:
   1. An installed official 1.0.0, pointed at the rehearsal feed, opts into beta, finds and stages a
      Rust `2.0.0-alpha.1` on `win-beta`, and applies it through *Restart to update*.
   2. A minimal but update-capable Rust tray (Velopack startup hook, one icon, a ring switch, check,
      stage, restart) opts out of beta, stages the official 1.0.0 `win` package with the downgrade
      allowed, and applies it.
   3. After each direction: the manifest channel, `settings.json`, the Start Menu shortcut, the
      `Run` value, the single-instance mutex and the uninstall entry are as expected.

   The same spike builds the minimal workspace on GNU and MSVC and checks the unverified crate calls
   listed under *Updates*. How an official 1.0.0 is pointed at a rehearsal feed without publishing
   anything here is for the builder to work out; if it cannot be done without a modified 1.x build,
   that build is local only and the limitation is reported.

   **If either direction fails, the project stops and the finding goes back to the project owner** —
   the fallback (a 1.x release that hands over to a fresh 2.0 install) is a different design.
2. **Shell spike.** Throwaway code: an installed shell with no window open, four independent tray
   icons, a wake-up from a worker thread and from a timer, a popup that opens at the cursor and
   closes on losing focus repeatedly, placement on a second monitor with a different scaling
   factor, the glyphs `5`, `7` and `—` rendered at real tray sizes, and one toast clicked from
   Action Center. If Slint with the tray crate cannot do one of these, that goes back to the project
   owner before the port starts.
3. **`core`**, with its ported tests, area by area. No UI needed; this is most of the test suite.
4. **Tray shell**: event loop, single instance, icons and renderer, tooltip, context menu, timers,
   file watching, the fetch paths wired to `core`, `fetch.log`.
5. **Usage popup.**
6. **Settings dialog** and run-at-startup.
7. **Toasts.**
8. **Updates**: ring selection, background check, About section, release-notes dialog, restart to
   apply.
9. **Setup launcher.**
10. **CI and release workflows** on both branches, documentation, third-party notices.
11. **Parity walk and measurements** on a CI-built package installed on a real machine, then the
    merge to `main` and `v2.0.0-beta.1`.

Steps 3 and 9 are independent of the others and can run in parallel with them.

## Measuring the result

Recorded once for 1.0.0 and once for the 2.0 beta (the CI-built package), on the same machine, and
written into the repository next to this document:

- installed size and full-package download size
- working-set memory idle (no window open) and with the popup open
- time from process start to the first icon
- CPU time accumulated over one idle hour

These are observations for the verdict, not pass/fail thresholds. Whether users are "happy" is the
project owner's judgement.

## Left to the builder

- Crate choices not named above (HTTP client and TLS backend within the stated acceptance
  conditions, JSON, date and time, glyph rasteriser, Win32 bindings), and exact versions of all
  crates.
- Module and type naming inside the crates, as long as the C# ↔ Rust mapping stays obvious.
- For each UI behaviour, whether it is covered by a Slint component test or by the installed-app
  checklist.
- The visual design of the popup and settings dialog within "same information, same controls".
- How the plan slices `core` into tasks.
