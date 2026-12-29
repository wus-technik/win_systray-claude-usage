# Rust rewrite: spike findings

Findings of the throwaway spikes under `spikes/`. Design:
[`2026-12-28-rust-rewrite-design.md`](2026-12-28-rust-rewrite-design.md).

## Toolchain

### Crate versions (locked in `spikes/poc/Cargo.lock`)

| Crate | Version | Role |
|---|---|---|
| `slint` / `slint-build` | 1.19.1 | UI and its compiler |
| `tray-icon` | 0.29.0 | tray |
| `velopack` | 1.2.0, pinned `=1.2.0` | install and update |
| `windows` | 0.101.0 | Win32 and WinRT API; features `Data_Xml_Dom`, `Foundation`, `UI_Notifications`, `Win32_Foundation`, `Win32_Graphics_Gdi`, `Win32_Security`, `Win32_System_SystemInformation`, `Win32_System_Threading`, `Win32_UI_HiDpi`, `Win32_UI_WindowsAndMessaging` |
| `tiny-skia` | 0.12.0 | shape and fill of the tray icons |
| `ab_glyph` | 0.2.33 | the glyph on the tray icons (Segoe UI Bold) |
| `log` | 0.4 | logging facade |
| `winresource` | 0.1.34 | icon, version resource, manifest |

`velopack` 1.2.0 is preferred over the newer 1.2.x releases (1.2.161 at the time) because it matches
the `vpk` 1.2.0 the release workflow packs with, and it builds.

### GNU result: builds and runs

`stable-x86_64-pc-windows-gnu`, rustc 1.99.1, with a WinLibs MinGW-w64 (GCC 16.2.0) providing `gcc`
and `windres`. `cargo build --release` succeeds without warnings and `cargo test --locked` passes
(11 tests).

Checked in the first spike's release exe (not re-checked in later builds): ProductVersion `2.0.0-alpha.1`, exactly one `RT_MANIFEST` #1 resource
with `PerMonitorV2` and Common-Controls 6, which `CreateActCtx` accepts, and an extractable 32x32
icon. Not yet checked by eye: the icon in Explorer.

`tray-icon`, the Win32 part of `windows` and the Slint popup link and have run on GNU in the
development runs under *Shell*. The WinRT toast ran in the installed build.

### MSVC result: builds, tests pass

`spike-build.yml` ran on `windows-latest` for commit `ea45ff2` (run 52371601967): release build and
`cargo test --locked` succeeded, 11 tests passed. The artifact was only started
uninstalled, for the memory measurement under *Installed build*. Its SHA-256 is
`5AD5A7DB805FD8B48A585C0412B727A5F200121702BFA37D0A44267EF4F94D26`; both manifest strings are in it.

**It imports `VCRUNTIME140.dll`,** which is not part of Windows, so it would not start on a machine
without the Visual C++ runtime. The GNU build has no such import. The 2.0 release build has to link
the C runtime statically (`-C target-feature=+crt-static`) or ship the runtime; neither was tried.

### Binary size

| Target | Release exe |
|---|---|
| `x86_64-pc-windows-gnu` | 46,074,619 bytes (default release profile; 32,605,184 bytes after `strip`) |
| `x86_64-pc-windows-msvc` | 17,811,968 bytes (default release profile) |

### Workarounds

- **MinGW's own manifest (GNU only).** WinLibs ships a `default-manifest.o` that `gcc` links into
  every exe. Together with the app manifest, `ld` reports `.rsrc merge failure: multiple non-default
  manifests`; the build still succeeds, but the resource section is left unmerged with two manifests.
  A check for the manifest strings in the exe passes regardless. `build.rs` compiles an empty
  `default-manifest.o` and puts it first on `gcc`'s search path with `-B`. The 2.0 build needs the
  same, or a toolchain without that file.
  Replacing the file also drops what it declared: `longPathAware` and `requestedExecutionLevel`
  `asInvoker`. The built exe has neither, so the 2.0 manifest must declare them itself if wanted.
- **No `supportedOS` block.** The spike's manifest has none, so Windows may apply older-version
  compatibility behaviour. The 2.0 manifest should add it.
- **No XML declaration in the manifest.** `winresource` indents each manifest line it writes into the
  `.rc` file, which would leave whitespace in front of `<?xml`.
- `windres` must be on `PATH` for the GNU build.

## Velopack crate API

Read from the source of `velopack` 1.2.0 (`velopack-1.2.0/src/...`). Nothing was run, neither inside
nor outside an install. "Inferred" marks statements about runtime behaviour that the source does not
settle on its own. What the rehearsal later showed is under *Update rehearsal*.

### Cargo features

`default = []`. Everything in the table is available without a feature: `velopack::{VelopackApp,
UpdateManager, UpdateOptions, UpdateCheck, UpdateInfo, VelopackAsset, Error}`, `velopack::sources`
and `velopack::locator`. `public-utils` only makes internal modules public and `file-logging` adds
the crate's own logger setup; neither is needed for the calls below (an own `UpdateSource` seems to need
`public-utils`, see *Verdict*). The crate reports through the `log` facade, so
without a logger in the app its messages, including a failed auto-apply, go nowhere.

### 1.x calls and their Rust items

| 1.x (.NET) | Rust item | Notes |
|---|---|---|
| `VelopackApp.Build()…Run()` | `app.rs`: `pub fn build() -> Self`, `pub fn run(&mut self)` | Auto-apply on startup is **on by default** (`auto_apply: true`). Off: `pub fn set_auto_apply_on_startup(mut self, apply: bool) -> Self` with `false`. `run` returns nothing and only logs errors. **`run` can end the process:** a successful auto-apply calls `exit(0)`, and a fast hook argument exits after the hook (unless `VELOPACK_DEBUG` is set). |
| `.OnFirstRun(...)` | `app.rs`: `pub fn on_first_run<F: FnOnce(Version) + 'a>(mut self, hook: F) -> Self` | Fires when `VELOPACK_FIRSTRUN` is set, after the auto-apply step. Not called outside an install. |
| `.OnBeforeUninstallFastCallback(...)` | `app.rs`: `pub fn on_before_uninstall_fast_callback<F: FnOnce(Version) + 'a>(mut self, hook: F) -> Self` | Windows only. The process exits after the hook unless `VELOPACK_DEBUG` is set; the documented limit is 30 s. |
| `new UpdateManager(source, options)` | `manager.rs`: `pub fn new<T: UpdateSource + 'static>(source: T, options: Option<UpdateOptions>, locator: Option<VelopackLocatorConfig>) -> Result<UpdateManager, Error>` | Pass `None` as locator. **Outside an install it returns `Err(Error::NotInstalled(_))`**; no panic, no `None`. An unreadable manifest gives the same; one that reads but does not validate gives another variant. |
| `UpdateManager.IsInstalled` | **missing** | Rebuild: a manager exists only for an install, so `UpdateManager::new(..).is_ok()`. |
| `UpdateManager.CurrentVersion` | `manager.rs`: `pub fn get_current_version(&self) -> Version`, `pub fn get_current_version_as_string(&self) -> String` | Outside an install there is no manager; fall back to `env!("CARGO_PKG_VERSION")`. |
| `VelopackLocator.IsCurrentSet` / `.Current.Channel` | `IsCurrentSet` / `Current`: **missing** (no process-wide locator). Channel: `locator.rs`: `pub fn auto_locate_app_manifest(context: LocationContext) -> Result<VelopackLocator, Error>`, then `pub fn get_manifest_channel(&self) -> String` | Rebuild: `auto_locate_app_manifest(LocationContext::FromCurrentExe).ok().map(\|l\| l.get_manifest_channel())`. **Outside an install: `Err(Error::NotInstalled(_))`**, no panic. The string is empty if the manifest names no channel. `UpdateManager` has no public channel getter. |
| `new GithubSource(url, null, prerelease)` | `sources/github.rs`: `pub fn new(repo_url: &str, access_token: Option<String>, prerelease: bool) -> GithubSource` | Panics on a URL that does not parse (`expect`). |
| `UpdateOptions.ExplicitChannel` / `AllowVersionDowngrade` | `manager.rs`: `pub struct UpdateOptions { pub AllowVersionDowngrade: bool, pub ExplicitChannel: Option<String>, pub MaximumDeltasBeforeFallback: i32 }` | Implements `Default`. `MaximumDeltasBeforeFallback` is defaulted to 10 but read nowhere else in the crate. |
| `CheckForUpdatesAsync()` → `UpdateInfo` | `manager.rs`: `pub fn check_for_updates(&self) -> Result<UpdateCheck, Error>`; `UpdateCheck::{RemoteIsEmpty, NoUpdateAvailable, UpdateAvailable(Box<UpdateInfo>)}` | Blocking; there is no async variant. Run it off the UI thread. |
| `UpdateInfo.TargetFullRelease.Version` / `.NotesMarkdown` | `manager.rs`: `pub TargetFullRelease: VelopackAsset` with `pub Version: String`, `pub NotesMarkdown: String` | Both plain strings; missing notes are an empty string. |
| `DownloadUpdatesAsync(info)` | `manager.rs`: `pub fn download_updates(&self, update: &UpdateInfo, progress: Option<Sender<i16>>) -> Result<(), Error>` | Blocking; takes an exclusive lock on the packages directory. |
| `UpdateManager.UpdatePendingRestart` | `manager.rs`: `pub fn get_update_pending_restart(&self) -> Option<VelopackAsset>` | Reports only a full package **newer** than the running version, whatever its channel. |
| `ApplyUpdatesAndRestart(asset)` | `manager.rs`: `pub fn apply_updates_and_restart<A>(&self, to_apply: A) -> Result<(), Error> where A: AsRef<VelopackAsset>` | The asset is mandatory: pass `&info.TargetFullRelease`, `info.as_ref()`, `&*info` or the pending asset. `&info` does not compile, because `UpdateAvailable` holds a `Box<UpdateInfo>`. There is no "apply the newest" form. A file not in the packages directory gives `Err(Error::FileNotFound(_))`. |

### Behaviour the next task has to respect

- **Apply-and-restart ends the process itself.** It starts `Update.exe apply --package <file>
  --waitPid <own pid> …` and then calls `std::process::exit(0)`; it returns only with an error. No
  destructors run, so remove the tray icon and save state first. `pub fn
  wait_exit_then_apply_updates<A, C, S>(&self, to_apply: A, silent: bool, restart: bool,
  restart_args: C) -> Result<(), Error> where A: AsRef<VelopackAsset>, S: AsRef<OsStr>,
  C: IntoIterator<Item = S>` starts the updater and leaves the exit to the app.
- **Do not count on a staged downgrade surviving an app start.** It is not reported as pending.
  `VelopackApp::run` tries to delete every local full package that is neither the running version nor
  the highest newer one; deletion errors are ignored. This cleanup is not reached when a newer
  package is present and auto-apply succeeds, because `run` exits first. Check, download and apply a
  downgrade in one session, keeping the `UpdateInfo`.
- **Auto-apply** takes the highest newer local full package, with no regard to channel or ring, and
  is skipped right after a Velopack restart (`VELOPACK_RESTART`). 1.x does not turn it off either.
- `download_updates` returns early when the target file is already there: no checksum check, and
  other packages, including newer ones, stay. After a real download it tries to delete the other
  packages; errors in finding or removing them do not fail the call.
- `check_for_updates` with `AllowVersionDowngrade` also offers the **same** version when the channel
  asked for differs from the installed one (`IsDowngrade = true`).

### GitHub source release window

`sources/github.rs`, `get_releases`: one page of 10, and pre-releases are filtered **after** the page
is taken.

```rust
let url = format!("{}repos{}/releases?per_page=10&page=1", base, path);
// ...
releases.sort_by(|a, b| b.published_at.cmp(&a.published_at));
if !self.prerelease {
    releases.retain(|r| !r.prerelease);
}
```

So a stable client sees fewer than 10 releases when pre-releases are among the newest, and none if
all 10 are pre-releases (`RemoteIsEmpty`). `sources/mod.rs` (`get_git_release_feed`) then merges
`releases.{channel}.json` of every remaining release and silently skips a release whose file is
missing or unreadable.

Its HTTP client is `ureq` 3.6.1 with default settings (read in `ureq`'s source): bundled WebPKI root
certificates rather than the Windows store, a proxy only from environment variables, and no connect
or receive timeout. Inferred: the check fails behind a TLS-inspecting or system-configured proxy and
can hang on a stalled connection. The .NET build uses the Windows certificate store and proxy
settings (inferred from .NET defaults), so this needs a decision before 2.0 ships. The rehearsal's
local directory is not affected.

### Local-directory source

`velopack::sources::FileSource`, `pub fn new<P: AsRef<Path>>(path: P) -> FileSource`. The path is
used as given (no `%VAR%` expansion).

- The feed is `releases.{channel}.json` in that directory. The channel is `ExplicitChannel`, else the
  installed one, else `win`.
- No pre-release switch: every entry counts, and the highest semver `Full` asset wins.
- A missing directory or index is `Err(Error::Io(_))`; there is no fallback.
- **Delta listed but not in the directory:** the copy fails and `download_updates` falls back to the
  full package ("Falling back to full update..."). Deltas are tried only if a local full package
  exists and the feed has a delta for the target version; a downgrade is always full.

### Missing items

| Missing | Can it be rebuilt? |
|---|---|
| `UpdateManager.IsInstalled` | Yes: success of `UpdateManager::new`. |
| `VelopackLocator.IsCurrentSet` / `.Current` | Yes: call `auto_locate_app_manifest` when needed; `.ok()` is the guard. |

Not settled by the crate: `Update.exe` is a separate binary. A fresh download (not the early return)
tries to replace it with the one in the target package; an extraction error is only logged and the
call still returns `Ok`. That it accepts these arguments across a 1.x/2.0 switch and sets
`VELOPACK_RESTART` on relaunch was inferred. The rehearsal showed the switch working in both directions;
the variable itself was not checked.

## Update rehearsal

### Preparation

| Rehearsal package (full) | Channel | SHA-256 | Built from |
|---|---|---|---|
| `WusTechnik.ClaudeUsageTray-1.0.3-alpha.1-full.nupkg` (.NET) | `win` | `014127A3B044221FE25B1E905BBCD33317EAB6FD07EADB37A28978E28053C507` | `3157b69` on the local, unpushed branch `spike/update-rehearsal-1x-2`: tag `v1.0.2-beta.1` plus the local-feed change |
| `WusTechnik.ClaudeUsageTray-2.0.0-alpha.1-win-beta-full.nupkg` (Rust) | `win-beta` | `9DB2182ECF84F1116AAA03F608E8018CEA73960F44DB6D0871116A73598DF1F6` | `6d7b719` (the exe under *Shell*, *Packaged binary*) |
| `WusTechnik.ClaudeUsageTray-1.0.2-full.nupkg` (stable baseline) | `win` | `41D8BA431F2EF677CF77DE81FB0A0B8460E738FC8AF2DB4CDF5CA07A49DE6AAF` | official release `v1.0.2` |

The rehearsal returns to and ends on official `1.0.2`, not `1.0.0`: `1.0.0` fails to open Settings
when a status page lists 32 or more components.

The .NET package replaces a `1.0.2-alpha.1` built on tag `v1.0.0`, which was not applied, because
the rehearsal needs Settings. `v1.0.2-beta.1` and `v1.0.2` differ only in the version number and the
changelog. `UpdateCheck.cs`, `Core/UpdateRing.cs` and `Program.cs` are the same in `v1.0.0` and
`v1.0.2`.

The official `releases.win.json` of `v1.0.2` listed two assets, the `1.0.2` `Full` and `Delta`
packages. The rehearsal feed's copy keeps only the `Full` entry, with its fields unchanged.

### Outcome

Run on 2026-12-29 on the project owner's install, which was `1.0.2-beta.1` on `win-beta`.

| Step | Result |
|---|---|
| Bootstrap: `Update.exe apply` of the .NET rehearsal build, `win-beta` to `win` | **pass**: exit code 0, `1.0.3-alpha.1` on `win` |
| Beta releases off | **pass**: nothing downloaded |
| **Direction 1**, .NET to Rust, through *Use beta releases*, *Update now*, *Update and restart* | **pass**: `2.0.0-alpha.1` on `win-beta`; the Rust tray came up by itself after a few seconds |
| **Direction 2**, Rust to .NET, through `Ring: stable`, `Check and stage`, `Restart to update` | **pass**: official `1.0.2` on `win`; the .NET tray came up by itself, about 4 s after the click |
| Restore: `Update.exe apply` of official `1.0.2` for `win-beta` over `1.0.2` on `win` | **pass**: exit code 0. The updater accepts the same version on another channel |

After both directions: `settings.json` identical to the checkpoint, Start Menu shortcut, `Run` value
and uninstall entry correct, and a second start exits with code 0 and leaves one process. After direction 2, nothing
newer was staged within 2 minutes. The install ended on `1.0.2` on `win-beta` with the original settings
file, byte for byte.

- In both directions `Update.exe` logged that it could not wait for the old process ("access denied") and
  continued. Earlier 1.x updates show the same. 2.0 must have saved its state before it starts the
  updater.
- The Rust crate logs the downgrade as `Found older remote release available and downgrade is enabled`
  and deletes the other cached package once the new one is staged.

## Shell

GNU build, Windows 11, one monitor at scale 1.0 (work area 1920x1152), tray icon size 16 px.
Slint, `tray-icon` and `windows` did every required thing that could be run without a person; no
crate was swapped or upgraded.

### What the shell needed

- **Slint's `unstable-winit-030` feature.** Focus loss, the native window handle and the
  skip-taskbar attribute come from it here (the window handle is also available through Slint's
  `raw-window-handle-06` feature; other routes for the rest were not looked for). Slint documents that module as removable in a
  minor release, so 2.0 has to pin Slint's minor version or accept that risk.
- **Win32 next to Slint** for the cursor position, the monitor's work area and DPI, placing the
  window and taking the foreground.
- **The popup has to be placed twice.** winit sizes a new window before it moves it, and a move to a
  monitor with another scale rescales that size, so the app applies the rectangle again with
  `SetWindowPos` once the window exists. Read from winit's source; no second monitor or other scale
  was run.
- **Taking the focus needs a fallback.** A popup that never has the focus cannot close by losing it.
  If `SetForegroundWindow` is refused, the app calls winit's `focus_window()`, which attempts to
  take the foreground by sending a synthetic ALT key press and calling `SetForegroundWindow` again.
  The fallback has not been run.
- **The left-click toggle is app code.** `tray-icon` shows the menu on either button by default; the
  left button is switched off for it. A click on an icon is expected to take the popup's focus before
  the button comes up, so the app notes on button-down whether this click closes a popup, and does
  not reopen it on release. Only synthetic events were run.
- **Icons are app code.** `tray-icon` takes RGBA; `tiny-skia` and `ab_glyph` produce it. The three
  glyphs were inspected as enlarged PNGs at 16, 20, 24 and 32 px and are legible.
- **Toast** uses `ToastNotificationManager` directly. The code keeps the toast object alive and posts
  the click, which WinRT delivers on another thread, to the event loop. It ran only in the installed build.

### Development run

`CUT_SPIKE_DEV=1`. The installed tray was **not running** during these runs, so running beside it
is not covered here (Task 3's run did cover it). Observed through the spike log and the process list;
nobody looked at the screen, clicked or typed. Two runs were probe builds, with temporary,
uncommitted code that drove the app; the last one ran the committed build of that time, untouched.
All of them predate the second placement and the focus fallback. Rows awaiting a person were taken up
again on the installed build, below.

| Check | Result |
|---|---|
| Four icons with distinct tooltips | **awaiting the check by a person** (all four are created without an error) |
| Glyph cycling | **awaiting the check by a person** (the handler ran and logged no error) |
| Popup size and clamping | **pass**: 320x1036 (90 % of the work area is 1036), actual window rectangle equal to the requested one, clamped at the right and bottom edges (1600,116), the left and top edges (0,0) and the top edge only (621,0) |
| Popup above the cursor at the taskbar, and scrolling | **awaiting the check by a person** |
| Popup closes on a click elsewhere | **awaiting the check by a person**. The close path ran ten times out of ten when a focus-lost message was sent to the popup's own window |
| Popup reopens 10 times | **pass** for ten programmatic open/close cycles; by clicking: **awaiting the check by a person** |
| Left-click toggle, including right after a focus loss | **pass** with synthetic tray events; with a real mouse: **awaiting the check by a person** |
| Worker changes a tooltip after 2 s | **pass** for the wake-up arriving on the event loop with no window open; the tooltip text: **awaiting the check by a person** |
| Counter advances over 2 minutes | **pass** with the committed build and no popup ever opened: four 30 s ticks in 135 s; the tooltip text: **awaiting the check by a person** |
| Toast and its click | **not run**: disabled in a development run; to be checked in the installed build |
| `Quit` | **pass** in the probe builds only: the handler, called by the probe code, ended the process with exit code 0. The committed build was stopped by PID. The menu entry itself and icons disappearing: **awaiting the check by a person** |

Timings and limits:

- The first popup of a process took up to about 1.4 s from the open call to the window being there
  (140 ms in a second process); later ones about 0.1 to 0.15 s.
- Windows can refuse `SetForegroundWindow`: in one run, started from a shell, neither popup got the
  focus, which led to the fallback above. A popup still without focus is logged; it stays on top
  until an icon is clicked. A tray click should carry the right to take the foreground; the toast
  click is to be watched.
- Scale factors other than 1.0 and a second monitor were not exercised.
- A `WM_QUIT` posted to the main thread from outside did not end the idle app. The `Quit` handler
  calls `quit_event_loop`, which did end it in the probe builds. What logoff or shutdown do was not
  tried.

### Packaged binary

`spikes/poc/target/release/ClaudeUsageTray.exe`, built from commit `6d7b719` with a clean working
tree. SHA-256 `7E17DC2E755F8C620671025F6C2DE0191C037A39D2ACEC27A0926CDCC6EBE1EE`
(46,074,619 bytes). First run in the update rehearsal, see *Installed build*.

### Installed build

The packaged binary, installed through direction 1. One monitor. "Owner" means seen by the project
owner; "log" means read from the spike's log. The log has no warning or error of the spike.

| Check | Result |
|---|---|
| Four icons, each with its own tooltip | **pass** (owner) |
| Worker wake-up | **pass** in the log; the owner reported no problem with the tooltip |
| 30 s counter without an open window | **pass** (owner, log) |
| Popup above the cursor, scrolls, closes on a click elsewhere | **pass** (owner); nine popups, each closed by losing the focus; `SetForegroundWindow` was accepted in the entries read |
| Popup at 100 % and 150 % | **pass**: 320x1036 and 480x1015, both exactly as requested (log), correct to the eye (owner) |
| Glyphs `5`, `7`, `—` at the real tray size | **pass** at 100 % (owner, log). At 150 % they were not checked: the icons stay at the 16 px read at startup. No screenshot was taken |
| Toast banner and its click | **pass**: the popup opened (log) |
| Toast clicked in Action Center after the banner is gone | **not confirmed**: the log has no such click |
| Second start | **pass**: exit code 0, one process left |
| Two monitors with different scaling | **not performed** |

- **Only the first icon has a menu.** With two round icons the owner first right-clicked another one
  and took it for a fault. In 2.0 every icon needs the menu, as in the .NET app.
- **Memory depends on whether a window was ever opened.** Observed, not judged:

| Process | Private working set | Commit | Working set |
|---|---|---|---|
| Rust spike (MSVC build), no window opened yet | 4.6 MB | 5.5 MB | 17 to 31 MB |
| Rust spike (GNU build), after nine popups and three toasts, all closed | 23.8 MB | 36.9 MB | 86.9 MB |
| .NET `1.0.2-beta.1`, full app, history of opened windows unknown | 29.3 MB | 41.4 MB | 121 MB |

  The spike used no measurable CPU time over 40 idle seconds; the 10-minute measurement was not
  taken. Part of the difference between the two Rust rows may come from the toolchain.

## Not proven by this gate

| Open | Covered by |
|---|---|
| Popup placement across two monitors with different scaling; no second monitor was available | plan 3: a check to pass before the popup counts as done |
| A toast clicked in Action Center after its banner is gone | plan 3 |
| Behaviour on logoff and shutdown (a posted `WM_QUIT` did not end the idle app) | plan 3 |
| A beta opt-out persisted in settings by the Rust app | plan 3 |
| The same-version move between channels, started by the app. `Update.exe` accepts it, shown by hand | plan 3 |
| Rust's own startup registration and uninstall hook; the `Run` value was inherited from the .NET install, the uninstall entry is written by `Update.exe` | plan 3 |
| Stable `win` to a Rust build on `win` | plan 5, first stable promotion rehearsal |
| Discovery and pre-release filtering on the real GitHub source | plan 5, first beta |
| Delta packages | plan 5 |
| A fresh install of the Rust build from `Setup.exe` | plan 5 |
| An official build as the starting point: the rehearsal started from `v1.0.2-beta.1` source with a changed feed, packaged as `1.0.3-alpha.1` on `win`. 1.0.0 was neither start nor return version, though its update code is the same | plan 5, first beta |
| A packaged and installed MSVC build; only the GNU build was installed | plan 5 |
| The exe's icon in Explorer, by eye | plan 3 |

## Verdict

| Line | Verdict |
|---|---|
| Bootstrap | **passed** |
| Update path .NET to Rust | **passed** |
| Update path Rust to .NET | **passed** |
| Shell on Slint | **not fully passed**: nothing failed, but checks are outstanding (below) |

Outstanding shell checks, for the project owner to defer to plan 3 or to ask for before plan 2:

- the popup across two monitors with different scaling;
- a toast clicked in Action Center after its banner is gone (attempted, not confirmed);
- the name shown on the toast (the log has only the application ID);
- tray icons drawn at the 150 % size: the spike reads the icon size once at startup, so they stayed 16 px;
- ten popups in a row (nine were opened, seven of them by icon clicks at 100 %);
- 10 idle minutes of CPU time, and the screenshot of the tray area.

Technically nothing found here rules the rewrite out. Whether it is worth doing is the project owner's
decision. Size, GNU spike against the full .NET app: full package 19.2 against 60.6 MB, unpacked 51.5
against 155.4 MB. The memory advantage seen in use was small, but that is not a like-for-like comparison:
toolchain, features and usage before the measurement differ.

### Crate versions to pin

The table under *Toolchain*, with `velopack` at `=1.2.0`, matching the `vpk` that packs the releases,
and Slint held to its minor version because of `unstable-winit-030`.

### API names for plans 2 to 5

The table under *1.x calls and their Rust items* and the rules under *Behaviour the next task has to
respect*. The rehearsal confirmed the parts it used: `ExplicitChannel`, `AllowVersionDowngrade`, and check, download
and apply in one session with `wait_exit_then_apply_updates`, after which the app ends itself.
`apply_updates_and_restart`, which ends the process inside the crate, was only read, never run.

### Limitations for the project owner to decide

Each needs a decision or a fix before 2.0 ships. The first conflicts with the design.

1. **Updates behind a company proxy or TLS inspection.** The crate's GitHub source ignores the
   Windows certificate store and the system proxy and has no timeouts. The design requires all three.
   Proposed: an own `UpdateSource`. The trait is public, and the manager still verifies the checksum.
   The source then has to cover the proxy bypass list, Velopack's own timeouts, release discovery,
   pre-release filtering and the ten-release window. Its `get_release_feed` takes a `bundle::Manifest`,
   which seems to need the crate's `public-utils` feature (read from source, not compiled). To be
   shown by a compile check first, then by the design's three network conditions on an installed build.
2. **Slint's focus and window handle access is marked unstable.** Proposed: accept it, with the version
   pinned as `~1.19.1` or `=1.19.1`; a plain `1.19.1` allows 1.20.
3. **The MSVC exe needs `VCRUNTIME140.dll`.** Proposed: link the C runtime statically and check the
   imports in CI, then start the exe on a clean Windows.

To be handled in the plans, without a decision: a menu on every tray icon; `supportedOS`, `longPathAware`
and `asInvoker` in the manifest; ending cleanly on logoff; icon size after a scaling change; a click on the
icon right after the popup lost the focus for another reason, and a double-click, which opens and closes the popup;
the popup covering the cursor when it opens away from the taskbar.

### README versus code

No difference was recorded during the spike; no systematic comparison was made.
