# Rust rewrite (2.0) — design

Status: approved by the project owner · 2026-12-28

## Intent

Rebuild the whole application in Rust as a proof of concept and ship it as version 2.0 to existing
installs through the normal update process. Every feature of the stable release (1.0.0) is carried
over; nothing is added. 2.0 stays on the beta ring until its users are happy with it, and only then
is it promoted to stable.

**What it is meant to prove** (the author's reading, approved by the project owner with this document): that a
complete, shipped Windows desktop tool of this kind can be built, tested, released and maintained in
Rust without losing anything the .NET version does. Footprint and startup numbers are supporting
evidence, not the point. Where the builder has to trade, the order is: parity and a safe update path
first, maintainability of the code second, footprint third, visual polish last.

"The whole application" means both executables: the tray app (`ClaudeUsageTray.exe`) and the setup
launcher (`ClaudeUsageTraySetup.exe`).

## Goals

1. **Feature parity with 1.0.0.** Everything `README.md` describes for 1.0.0 behaves the same in
   2.0: data sources and their precedence, schedulers and budgets, severity and pace rules, popup
   row selection, tooltips, platform status and the component watch filter, notifications, settings
   and their validation, update rings, run-at-startup, single instance, the setup launcher and its
   exit codes.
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
  never logged, read paths never throw, Codex payload privacy, no placeholder rows, labels from the
  payload, no payload-labelled limits in the log.
- A settings file written by 2.0 that 1.x reads differently, or the other way round.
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
| Settings | `%APPDATA%\ClaudeUsageTray\settings.json`, same keys, same value spellings, same fallback-on-invalid rules |
| Logs | `%APPDATA%\ClaudeUsageTray\fetch.log` and `setup.log`, same line formats |
| Single instance | mutex `Local\WusTechnik.ClaudeUsageTray` |
| Run at startup | the HKCU `Run` value written by `Tray/StartupRegistration.cs` |
| Toast identity | the application identity `Tray/ToastPresenter.cs` uses, so the app keeps its one entry under Windows' notification settings |
| Setup launcher | same command line, same exit codes (`0`, `3001`–`3006`, pass-through), same asset name on the `setup-stub` release |

Local development constraint: the development machine has the Rust `stable-x86_64-pc-windows-gnu`
toolchain and no MSVC build tools. The workspace must build and test with the GNU toolchain locally.
Release builds in CI use `x86_64-pc-windows-msvc`. CI also runs the test suite on the MSVC target so
the shipped configuration is the tested one.

None of the named crates is verified on the GNU toolchain. The update-path spike checks this first.
If Slint, `velopack`, the `windows` crate or the resource embedding does not build or work on GNU,
the toolchain yields, not the crates: the builder stops and asks the project owner to install the
MSVC build tools on the development machine. Local packaging is required either way, because local
`2.0.0-alpha.N` installs, the parity walk and the measurements depend on it.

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
`StatusScheduler`, `SeverityRules`, `PopupRows`, `TimeMarker`, `SnapshotPrecedence`, `UsageValues`,
`UsageNotificationRules`, `StatusNotificationRules`, `StatusDetail`, `UpdateRing`, the `Codex`
group, and so on) so each C# file and its test class has an obvious counterpart.

### What "complete" means

The 1.0.0 test suite is the specification. For the app that is 735 test cases in
`tests/ClaudeUsageTray.Tests`, plus the setup launcher's suite.

- Every test of pure logic is ported one-to-one, keeping its name recognisable.
- Tests that exercise WinForms itself (control layout, `DrawToBitmap` sampling of `UsageBar`) are
  replaced by a test of the same *behaviour* at the new seam: geometry and colour decisions move
  into `core` and are tested there; icon pixels are tested on the rendered bitmap (below).
- The plan carries a mapping table, C# test class → Rust module, and a test may only be dropped with
  a written reason in that table.
- A parity checklist derived from `README.md` (one line per described behaviour) is walked by hand
  against a real install before the first beta.

Where 1.0.0's code and its design docs disagree, the code and its tests win. The existing design
docs under `docs/superpowers/specs/` remain the explanation of *why* a rule looks the way it does
and must be read before porting the area they cover.

### Tray icons and drawing

- Tray icons, tooltips and the context menu use the `tray-icon` crate (with its menu companion),
  driven from Slint's event loop, which must keep running while no window is open. If the Slint
  version chosen at implementation time ships its own tray support that can show several
  independent icons, the builder may use it instead.
- Badge icons are drawn in plain Rust to an RGBA bitmap (`tiny-skia` for shapes, a glyph rasteriser
  for the centre digit, using the system's Segoe UI Bold as today). The renderer is a pure function
  from badge state and pixel size to a bitmap, so the pixel-sampling tests from `IconRendererTests`
  carry over and no longer need a window or GDI+.
- The usage bar's fill fraction, marker position and colour are computed in `core`; the Slint
  component only draws the rectangle it is told to draw.
- The popup opens next to the tray on left-click, closes when it loses focus, scrolls when taller
  than the screen, and is per-monitor DPI aware, as now.

### Settings dialog

Same tabs and controls as 1.0.0, including the conditional Codex tab and Claude Desktop group, the
threshold preview bar with mutually constraining spinners, the per-source component captions, the
About section with check, *Update now*, the beta checkbox and the release-notes dialog. Validation
and the "save first, cancel restart if the save fails" rule are functions in `core`; the dialog
binds to them.

Settings loading keeps 1.x's tolerance: a malformed file yields defaults, an invalid single value
falls back to its default (the `orange`/`red` pair together), and nothing throws. The builder checks
how 1.x treats keys it does not know and makes 2.0 do the same, so a round trip through either
version loses nothing.

### Network, files, timers

- HTTP runs on worker threads with a blocking client; results are posted back to the UI thread.
  There is no async runtime. Single-flight stays a flag on the UI thread.
- The client must honour the Windows certificate store and the system proxy settings, as the .NET
  client did, because the app runs on managed company machines. The builder picks the crate and TLS
  backend that satisfy this and states the remaining gap, if any (for example proxy auto-config
  scripts), in the plan.
- `.claude.json` is watched with the `notify` crate plus the existing 500 ms debounce and 30 s
  recovery tick.
- All periods, floors, backoff and budgets come from the ported schedulers unchanged.

### Notifications

Windows toasts through the WinRT notification API (the `windows` crate), under the same application
identity as 1.x. Clicking a toast opens the popup. The presenter decides nothing and never fails
loudly, as today. Toasts keep depending on the Start Menu shortcut the installer creates.

### Updates

The `velopack` Rust crate, pinned to the release line matching the `vpk` version used for packing.
Verified against its documentation on 2026-12-28: it has `GithubSource` with a pre-release switch,
`UpdateOptions` with `ExplicitChannel` and `AllowVersionDowngrade`, the startup hook, and the
locator call that returns the installed channel. Its API is synchronous, so checks and downloads run
on a worker thread. `core::update_ring` keeps deciding channel, pre-release inclusion and downgrade
permission; the tray crate only passes those on, exactly as `UpdateCheck.cs` does.

**Not verified anywhere, and therefore the first thing built:** that Velopack will update an
installed .NET build to a package whose main executable is a Rust binary under the same package ID,
and step back again. See *Order of work*.

Delta packages across the 1.x → 2.0 boundary are expected to be useless (every file changes) and
Velopack falls back to the full package; the release workflow may skip the delta baseline for the
first 2.0 package.

### Setup launcher

A straight port of `src/ClaudeUsageTraySetupStub/`: argument parsing, ring decision, GitHub release
resolution with retry and optional token, download with digest check, SYSTEM/session-0 refusal,
stop/restart of the installed app, the `useBetaReleases` settings edit, the interactive wizard, and
`setup.log`. The wizard uses plain Win32 dialogs, as now, to keep the binary small. It stays a
windowed program.

The launcher is not merged into the tray app: its job is to exist before anything is installed, at a
URL that never changes.

### Build, CI and release

- `ci.yml` runs formatting and lint checks and `cargo test` for the workspace.
- `release.yml` keeps its shape: tag must match the workspace version, tests, pack with `vpk`
  (`--packId`, `--mainExe ClaudeUsageTray.exe`, the XML-escaped `--packAuthors`), ring from
  `build/release-ring.ps1`, stable packed twice with the `win-beta` mirror, the "latest is a `v*`
  tag" assertion. The setup launcher is handled as described under *Branches and the two release
  lines*.
- `build/release-ring.ps1`, `build-release.ps1` and `changelog-section.ps1` read the version from
  the workspace manifest instead of the csproj. `release-ring.ps1` stays the only place that decides
  the ring.
- The executables embed the icon, version information and an application manifest (per-monitor DPI
  awareness, current common controls) through a build script.
- Actions are pinned to majors running on Node 24, per the repository rule.
- `THIRD-PARTY-NOTICES.md` is regenerated from the crate graph.

### Branches and the two release lines

While 2.0 is beta there are two lines:

- **`1.x`** — branched from the 1.0.0 commit, keeps the .NET code, its CI and its release workflow.
  Stable fixes are released from here as `v1.*` tags. Its stable releases keep being mirrored to
  `win-beta`; a 1.x mirror sorts below any `2.0.0-beta.N`, so beta users are not pulled back.
- **`main`** — becomes the Rust workspace. Work happens on a feature branch and merges to `main`
  when the first beta is ready; from then on `v2.*` tags are cut from `main`.

The .NET sources are removed from `main` in that merge, not kept side by side: two build systems in
one tree would mean two answers to "what does CI test". The `1.x` branch is the archive and the
fallback.

2.0 betas are `2.0.0-beta.N` on `win-beta`. Local test packages follow the existing rule:
`2.0.0-alpha.N`.

**The permanent `setup-stub` release belongs to the `1.x` line during the beta.** It is the
installer behind the public download link for every new install, so an unproven launcher must not
land there. Concretely:

- The `setup-stub.yml` trigger moves from `main` to the `1.x` branch, so launcher fixes for 1.x can
  still be published and a merge to `main` publishes nothing there.
- 2.x releases do not copy the launcher from the `setup-stub` release. `release.yml` on `main`
  builds the Rust launcher itself and attaches it to each 2.0 beta release under the same file
  name; that is where beta testers get it.
- At promotion the trigger moves back to `main` and the Rust launcher replaces the .NET one on the
  permanent release. This is part of the promotion decision, not of the beta.

**Delta baselines must not cross the lines.** Today's workflow takes the previous release as the
delta baseline. With both lines publishing to `win-beta`, a 1.x stable mirror would pick up a
`2.0.0-beta.N` package as its baseline, and a 2.0 beta could pick up a 1.x mirror. Both workflows
restrict the baseline to their own major version, or skip the delta when there is none.

Promotion to stable (`v2.0.0`) is an explicit decision by the project owner. Nothing in the plan
triggers it. After promotion the `1.x` branch is frozen.

`AGENTS.md` and the development section of `README.md` are rewritten for the Rust workspace in the
same merge; the user-facing part of `README.md` changes only where the app visibly differs
(screenshot, the .NET badge, the Slint attribution).

## Order of work

The order is risk-first. Each step ends in something that can be checked.

1. **Update-path spike.** A minimal Rust `ClaudeUsageTray.exe` (Velopack startup hook, one tray
   icon, Quit) packed as `2.0.0-alpha.1` with the unchanged package ID, applied over a real 1.0.0
   install with `Update.exe apply`, then stepped back to the official 1.0.0 package. Check: both
   directions complete, the Start Menu shortcut and the uninstall entry still work, settings
   survive. **If this fails, the project stops here and the finding goes back to the project owner**
   — the fallback (a 1.x release that hands over to a fresh 2.0 install) is a different design.
   This spike is throwaway code.
2. **`core`**, with its ported tests, area by area. No UI needed; this is most of the test suite.
3. **Tray shell**: event loop, single instance, icons and renderer, tooltip, context menu, timers,
   file watching, the fetch paths wired to `core`, `fetch.log`.
4. **Usage popup.**
5. **Settings dialog** and run-at-startup.
6. **Toasts.**
7. **Updates**: ring selection, background check, About section, release-notes dialog, restart to
   apply.
8. **Setup launcher.**
9. **CI and release workflows**, documentation, third-party notices.
10. **Parity walk and measurements** on a real install via a local `2.0.0-alpha.N` package, then
    the merge to `main` and `v2.0.0-beta.1`.

Steps 2 and 8 are independent of the others and can run in parallel with them.

## Measuring the result

Recorded once for 1.0.0 and once for the 2.0 beta, on the same machine, and written into the
repository next to this document:

- installed size and full-package download size
- working-set memory idle (no window open) and with the popup open
- time from process start to the first icon
- CPU time accumulated over one idle hour

These are observations for the verdict, not pass/fail thresholds. Whether users are "happy" is the
project owner's judgement.

## Left to the builder

- Crate choices not named above (HTTP client and TLS backend within the stated requirement, JSON,
  date and time, glyph rasteriser, Win32 bindings), and exact versions of all crates.
- Module and type naming inside the crates, as long as the C# ↔ Rust mapping stays obvious.
- How Slint windows are tested beyond the logic in `core` (headless backend, or none where the
  window only binds values).
- The visual design of the popup and settings dialog within "same information, same controls".
- Whether the first 2.0 release ships a delta.
- How the plan slices `core` into tasks.
