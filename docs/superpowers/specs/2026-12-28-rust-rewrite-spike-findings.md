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
| `windows` | 0.101.0 | Win32 API, no features requested beyond the crate's defaults |
| `winresource` | 0.1.34 | icon, version resource, manifest |

`velopack` 1.2.0 is preferred over the newer 1.2.x releases (1.2.161 at the time) because it matches
the `vpk` 1.2.0 the release workflow packs with, and it builds.

### GNU result: builds and runs

`stable-x86_64-pc-windows-gnu`, rustc 1.99.1, with a WinLibs MinGW-w64 (GCC 16.2.0) providing `gcc`
and `windres`. `cargo build --release` succeeds without warnings, the exe exits 0 and prints
`2.0.0-alpha.1`, and `cargo test --locked` passes (there are no tests).

Checked in the release exe: ProductVersion `2.0.0-alpha.1`, exactly one `RT_MANIFEST` #1 resource
with `PerMonitorV2` and Common-Controls 6, which `CreateActCtx` accepts, and an extractable 32x32
icon. Not yet checked by eye: the icon in Explorer.

What this does not show: nothing calls into `tray-icon` or `windows`, and the Slint component is
compiled but never instantiated, so linking and running those on GNU is only proven once later tasks
use them.

### MSVC result: **pending**

`.github/workflows/spike-build.yml` exists but has not run.

### Binary size

| Target | Release exe |
|---|---|
| `x86_64-pc-windows-gnu` | 38,466,781 bytes (default release profile; 27,612,160 bytes after `strip`) |
| `x86_64-pc-windows-msvc` | pending |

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
settle on its own.

### Cargo features

`default = []`. Everything in the table is available without a feature: `velopack::{VelopackApp,
UpdateManager, UpdateOptions, UpdateCheck, UpdateInfo, VelopackAsset, Error}`, `velopack::sources`
and `velopack::locator`. `public-utils` only makes internal modules public and `file-logging` adds
the crate's own logger setup; neither is needed. The crate reports through the `log` facade, so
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
`VELOPACK_RESTART` on relaunch is inferred; the rehearsal has to show it.

## Update rehearsal

## Shell

## Not proven by this gate

## Verdict
