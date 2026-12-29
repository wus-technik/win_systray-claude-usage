# Rust rewrite 1: spikes and go/no-go gate — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Prove, with throwaway code, that an installed .NET build updates in place to a Rust build
and back through the app's own check → stage → restart path, and that Slint plus a tray crate can
carry this app's shell — then record the findings that plans 2–5 are written from.

**Architecture:** One throwaway Rust binary (`spikes/poc`) named `ClaudeUsageTray.exe` that grows
across the tasks: toolchain proof, then an update-capable tray, then the shell checks. One throwaway
.NET build of the 1.0.2-beta.1 app whose only change is that it reads updates from a fixed local feed
directory instead of GitHub. Both are packed with `vpk` and exercised on the project owner's real
install (their decision, 2026-12-28), which is put back afterwards by a written procedure.

**Tech Stack:** Rust stable (`x86_64-pc-windows-gnu` locally, `x86_64-pc-windows-msvc` in CI), Slint,
`tray-icon`, `velopack` crate (1.2 line), `windows` crate, `vpk` 1.2.0 via `dnx`, the existing .NET 10
app.

**Spec:** `docs/superpowers/specs/2026-12-28-rust-rewrite-design.md` — sections *Constraints and
fixed contracts*, *Updates*, *Tray icons and drawing*, *Notifications*, *Order of work* steps 1–2.
Roadmap: `docs/superpowers/plans/2026-12-28-rust-rewrite-roadmap.md`. This plan was revised after
the review in `docs/superpowers/reviews/2026-12-28-rust-rewrite-1-spikes-plan.md`.

## Global Constraints

- Everything under `spikes/` is throwaway. No tests beyond those named here, no polish, never merged
  to `main`. Findings are the deliverable.
- Package ID `WusTechnik.ClaudeUsageTray`, main executable `ClaudeUsageTray.exe`, channels `win` and
  `win-beta`. Never change these, in either build.
- **Nothing is published to this repository's GitHub Releases, and no tag is pushed.**
- **The rehearsal feed is the fixed directory `%LOCALAPPDATA%\ClaudeUsageTrayRehearsal\feed`.** Both
  throwaway builds read updates from there and from nowhere else: if the directory is missing, their
  update check fails. They never fall back to GitHub. There is no environment variable.
- Local package versions: the .NET rehearsal build is `<next patch after the installed
  version>-alpha.1` (`1.0.3-alpha.1` while the installed version is `1.0.2-beta.1` or
  `1.0.2`); the Rust builds are `2.0.0-alpha.N`. Never a `-local.N` suffix.
- The Rust spike contains no usage or status code and makes no network request. The .NET rehearsal
  build is the 1.0.2-beta.1 app (the same program code as 1.0.2) apart from its feed, so it polls the usage and status endpoints on the
  app's own schedulers exactly as the installed tray does; nothing in this plan adds calls to them.
- Never read, print or copy `~/.claude/.credentials.json` or Codex's `auth.json`.
- A process started by `Update.exe apply` *from a tool shell* is killed when that shell ends. After
  every such apply, relaunch detached:
  `& explorer.exe "$env:LOCALAPPDATA\WusTechnik.ClaudeUsageTray\current\ClaudeUsageTray.exe"`.
  After a restart the *app itself* triggered, do not relaunch by hand: wait for it to come back on
  its own (up to 60 s) and record whether it did. Check the parent with
  `Get-CimInstance Win32_Process -Filter "Name='ClaudeUsageTray.exe'"` before calling anything a
  crash.
- Velopack applies an already downloaded update on the next launch by default. Never start the app
  by hand while a newer package sits in `%LOCALAPPDATA%\WusTechnik.ClaudeUsageTray\packages` unless
  the step says so.
- `dotnet test` output on this machine is German; judge by the exit code (0) and by both test
  assemblies reporting `Fehler:     0`.
- Stage files by name; never `git commit -a`. Commit messages carry no AI co-author trailer.
- If a named crate does not build or work on the GNU toolchain, stop and report to the project
  owner; do not swap the crate.
- Findings go to `docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`. No personal
  names, machine names, user-profile paths or account data in it; the repository is public.

## Review Focus

1. **The real install is left on the wrong version or ring.** Expected: Task 6 records the starting
   state immediately before the first change, downloads the recovery packages before the first
   change, and ends in the end state the project owner approved for that starting state.
2. **An abort in the middle leaves no way back.** Expected: the recovery table in Task 6 names the
   action for every state the install can be in; it can be entered from any step.
3. **The gate passes or fails for the wrong reason.** Expected: each direction is one observed
   check, one observed staged version and one explicit restart in the running app, with nothing
   staged beforehand; the packaged Rust exe is the one built from the committed code (hash
   recorded); a bootstrap failure is recorded separately from the two directions.
4. **The live update feed interferes.** Expected: neither throwaway build can reach GitHub for
   updates, and the official 1.0.2 that returns in direction 2 starts with a setting that offers it
   nothing.
5. **The spike runs beside or instead of the real tray by accident.** Expected: the packaged spike
   uses the real mutex name; only the explicit development switch uses another, and Task 3 tests
   both.

---

### Task 1: Toolchain proof on GNU and MSVC

**Files:**
- Create: `spikes/poc/Cargo.toml`, `spikes/poc/Cargo.lock`, `spikes/poc/build.rs`,
  `spikes/poc/src/main.rs`, `spikes/poc/ui/empty.slint`
- Create: `.github/workflows/spike-build.yml`
- Create: `docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`
- Modify: `.gitignore` (add `spikes/**/target/`; `artifacts/` is already ignored)

**Interfaces:**
- Produces: a binary target named `ClaudeUsageTray` in package `cut-poc`; the findings file with the
  section headings listed in Step 6, which later tasks fill in.

- [ ] **Step 1: Create the package with all four named dependencies.** `Cargo.toml` declares
  `[[bin]] name = "ClaudeUsageTray"`, edition 2021, and depends on `slint`, `tray-icon`, `velopack`
  (newest `1.2.x`; if a `1.2.0` matching `vpk` exists and builds, prefer it and record why),
  `windows` (features added as later tasks need them). `build.rs` compiles `ui/empty.slint` and
  embeds `../../src/ClaudeUsageTray/app.ico`, a version resource and an application manifest
  declaring per-monitor-v2 DPI awareness and common controls 6. `main.rs` calls
  `VelopackApp::build().run()` first, then prints the package version and exits.

- [ ] **Step 2: Build and run on GNU.**

  Run: `cargo build --release --manifest-path spikes/poc/Cargo.toml` then
  `spikes/poc/target/release/ClaudeUsageTray.exe`
  Expected: exit 0 and the version printed. If resource embedding fails for lack of `windres`,
  record it and try the embedding crate's documented GNU route once; if that also fails, this is the
  "toolchain yields" case: stop and report.

- [ ] **Step 3: Confirm version, manifest and icon are in the binary.**

  ```powershell
  $exe = 'spikes/poc/target/release/ClaudeUsageTray.exe'
  (Get-Item $exe).VersionInfo.ProductVersion
  $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($exe))
  'PerMonitorV2', 'Microsoft.Windows.Common-Controls' | ForEach-Object { "$_ : $($text.Contains($_))" }
  Add-Type -AssemblyName System.Drawing
  $ico = [Drawing.Icon]::ExtractAssociatedIcon((Resolve-Path $exe)); "icon: $($ico.Width)x$($ico.Height)"
  ```
  Expected: the version from `Cargo.toml`; both strings `True`; an icon size printed. Open the
  folder in Explorer once and confirm the exe shows the app icon, not the generic one. Record the
  release binary size.

- [ ] **Step 4: Add the MSVC build workflow.** `spike-build.yml`: `on: push` for branch `2.0-rust`
  with `paths: ['spikes/**', '.github/workflows/spike-build.yml']`; one job on `windows-latest`;
  `actions/checkout` pinned to the major `release.yml` uses; `cargo build --release --locked
  --target x86_64-pc-windows-msvc --manifest-path spikes/poc/Cargo.toml`; `cargo test --locked
  --target x86_64-pc-windows-msvc --manifest-path spikes/poc/Cargo.toml`; upload the exe as an
  artifact with `actions/upload-artifact` at a major whose `action.yml` declares `using: node24`
  (verify with
  `gh api repos/actions/upload-artifact/contents/action.yml?ref=<major> --jq .content | base64 -d | grep using:`).

- [ ] **Step 5: Commit.** `git add spikes/poc .github/workflows/spike-build.yml .gitignore docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`
  then `git commit -m "spike: prove the Rust toolchain on GNU and MSVC"`.

- [ ] **Step 6: Start the findings file** with these headings, filling *Toolchain* now:
  `## Toolchain` (crate versions pinned, GNU result, MSVC result, binary size per target, anything
  that needed a workaround), `## Velopack crate API`, `## Update rehearsal`, `## Shell`,
  `## Not proven by this gate`, `## Verdict`. Write the MSVC result as **pending** until Step 7 has
  run.

- [ ] **Step 7: MSVC result.** Pushing `2.0-rust` is needed for the workflow to run and the branch
  does not exist on GitHub yet: **ask the project owner before the first push.** After the push:
  `gh run list --workflow spike-build.yml --commit (git rev-parse HEAD) --json databaseId,conclusion`
  Expected: one run with `"conclusion":"success"` for exactly that commit. Download its artifact
  with `gh run download <id>` into a fresh directory under `artifacts/`, record its size and
  SHA-256, replace "pending" in the findings, and commit the findings file by name.

### Task 2: Velopack crate API check, from its source

Read-only. No network beyond what `cargo` already fetched.

**Files:**
- Modify: `docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md` (section *Velopack
  crate API*)

**Interfaces:**
- Consumes: the pinned `velopack` version from Task 1.
- Produces: a table that Task 3 and plan 3 code against.

- [ ] **Step 1: Locate the crate source** under `~/.cargo/registry/src/*/velopack-<version>/`.

- [ ] **Step 2: Fill a table with one row per call `UpdateCheck.cs` and `Program.cs` make**, giving
  the Rust item (path and signature, copied from the source) or "missing":

  | 1.x (.NET) | Used for |
  |---|---|
  | `VelopackApp.Build()…Run()` | startup hook; **record its auto-apply-on-startup default and how to turn it off** |
  | `.OnFirstRun(...)` | enable run-at-startup on first run |
  | `.OnBeforeUninstallFastCallback(...)` | remove the `Run` value on uninstall |
  | `new UpdateManager(source, options)` | construction, including what it does outside an install |
  | `UpdateManager.IsInstalled` | disable update UI outside an install |
  | `UpdateManager.CurrentVersion` | version shown in About |
  | `VelopackLocator.IsCurrentSet` / `.Current.Channel` | installed channel for the ring rule, guarded |
  | `new GithubSource(url, null, prerelease)` | feed |
  | `UpdateOptions.ExplicitChannel` / `AllowVersionDowngrade` | ring |
  | `CheckForUpdatesAsync()` → `UpdateInfo` | check |
  | `UpdateInfo.TargetFullRelease.Version` / `.NotesMarkdown` | version and changelog in the dialog |
  | `DownloadUpdatesAsync(info)` | stage |
  | `UpdateManager.UpdatePendingRestart` | a package staged in an earlier session |
  | `ApplyUpdatesAndRestart(asset)` | restart to apply; **record what a missing asset means** (in .NET, null applies the newest downloaded package, which is the wrong one for a downgrade) |

- [ ] **Step 3: Record the GitHub source's release window** — the page size it requests and whether
  it filters pre-releases before or after taking the page — quoting the lines from `sources/` in
  the crate.

- [ ] **Step 4: Record the local-directory source** (its type name and constructor), that it selects
  `releases.{channel}.json` from `ExplicitChannel`, that it has no pre-release switch, and how the
  client behaves when the index lists a delta package that is not in the directory.

- [ ] **Step 5: Any "missing" row is a finding for the project owner.** State for each whether the
  behaviour can be rebuilt on what the crate does expose. Then
  `git add docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md` and
  `git commit -m "spike: record the velopack crate API against 1.x usage"`.

### Task 3: Update-capable Rust tray

**Files:**
- Create: `spikes/poc/src/ring.rs`, `spikes/poc/src/update.rs`, `spikes/poc/src/instance.rs`
- Modify: `spikes/poc/src/main.rs`, `spikes/poc/Cargo.toml`, `spikes/poc/Cargo.lock`

**Interfaces:**
- Consumes: the API table from Task 2.
- Produces:
  - `ring::Ring { channel: &'static str, include_prereleases: bool, allow_version_downgrade: bool }`
  - `ring::ring_for(use_beta: Option<bool>, installed_channel: Option<&str>) -> Ring`
  - `update::feed_dir() -> PathBuf` returning `%LOCALAPPDATA%\ClaudeUsageTrayRehearsal\feed`
  - `instance::mutex_name(dev: bool) -> &'static str` returning `Local\WusTechnik.ClaudeUsageTray`,
    or `Local\WusTechnik.ClaudeUsageTray.Spike` when `dev` is true
  - `instance::try_acquire(name: &str) -> Option<Guard>`
  - the development switch: environment variable `CUT_SPIKE_DEV=1`, read once in `main`
  - a tray menu with exactly: `Ring: stable`, `Ring: beta`, `Check and stage`, `Restart to update`,
    `Quit`; the icon tooltip shows `<version> · <installed channel> · ring <channel>` and, after a
    check, `· staged <version>` or `· up to date` or `· check failed`.

- [ ] **Step 1: Write the failing tests** — in `ring.rs`, the cases of `UpdateRing.For`:

  ```rust
  #[test] fn unset_on_stable_install_is_stable() {
      assert_eq!(ring_for(None, Some("win")), Ring { channel: "win", include_prereleases: false, allow_version_downgrade: false });
  }
  #[test] fn unset_on_beta_install_follows_the_installed_channel() {
      assert_eq!(ring_for(None, Some("win-beta")), Ring { channel: "win-beta", include_prereleases: true, allow_version_downgrade: false });
  }
  #[test] fn opting_out_on_a_beta_install_allows_the_downgrade() {
      assert_eq!(ring_for(Some(false), Some("win-beta")), Ring { channel: "win", include_prereleases: false, allow_version_downgrade: true });
  }
  #[test] fn opting_in_never_allows_a_downgrade() {
      assert_eq!(ring_for(Some(true), Some("win")), Ring { channel: "win-beta", include_prereleases: true, allow_version_downgrade: false });
  }
  #[test] fn channel_match_ignores_case_and_whitespace_and_none_is_stable() {
      assert!(ring_for(None, Some(" WIN-BETA ")).include_prereleases);
      assert_eq!(ring_for(None, None).channel, "win");
  }
  ```

  and in `instance.rs`:

  ```rust
  #[test] fn packaged_runs_use_the_real_mutex_and_dev_runs_do_not() {
      assert_eq!(mutex_name(false), r"Local\WusTechnik.ClaudeUsageTray");
      assert_eq!(mutex_name(true), r"Local\WusTechnik.ClaudeUsageTray.Spike");
  }
  #[test] fn a_second_acquire_of_the_same_name_fails_while_the_first_is_held() {
      let name = r"Local\WusTechnik.ClaudeUsageTray.SpikeTest";
      let first = try_acquire(name); assert!(first.is_some());
      assert!(try_acquire(name).is_none());
      drop(first); assert!(try_acquire(name).is_some());
  }
  ```

- [ ] **Step 2: Run them.** `cargo test --manifest-path spikes/poc/Cargo.toml` — expected: compile
  failure, `ring_for` and `mutex_name` not found.

- [ ] **Step 3: Implement `ring_for`** as the rule in
  `src/ClaudeUsageTray/Core/UpdateRing.cs:51-59`, and `mutex_name` / `try_acquire` on a named Win32
  mutex.

- [ ] **Step 4: Run them.** Expected: 7 passed.

- [ ] **Step 5: Implement the tray.** `main.rs`: `VelopackApp::build().run()` first; then
  `try_acquire(mutex_name(dev))`, exiting with code 0 when the mutex is held; then one tray icon and
  the menu above on an event loop that runs with no window. The ring choice is held in memory only,
  starting as `None`; **the spike never reads or writes `settings.json`, and registers no startup or
  uninstall hook.** `Check and stage` runs on a worker thread: build the manager on the local
  directory source for `feed_dir()` with `ExplicitChannel` and `AllowVersionDowngrade` from
  `ring_for(choice, installed_channel)`, check, download, and post the result back to the UI thread.
  The spike keeps the asset it downloaded and passes exactly that asset to apply; it never applies
  "the newest downloaded". Choosing a ring clears the staged asset, and a result arriving from a
  check that was started under another ring is discarded. `Restart to update` applies the staged
  asset and restarts. With the feed directory missing, `Check and stage` reports `check failed`.

- [ ] **Step 6: Build the release binary.**
  `cargo build --release --manifest-path spikes/poc/Cargo.toml` — expected: exit 0.

- [ ] **Step 7: Single instance against the real tray.** With the real tray running and
  `CUT_SPIKE_DEV` unset, start `spikes/poc/target/release/ClaudeUsageTray.exe`.
  Expected: it exits within a second with code 0; `Get-Process ClaudeUsageTray` shows only the
  installed process.

- [ ] **Step 8: Development run beside the real tray.**
  `$env:CUT_SPIKE_DEV='1'; Start-Process spikes/poc/target/release/ClaudeUsageTray.exe`
  Expected: a second icon appears next to the real tray's icons; its tooltip shows the crate version
  and no installed channel; `Check and stage` shows `check failed` (no feed yet); `Quit` removes it.
  A second development instance started while the first runs exits with code 0.

- [ ] **Step 9: Commit.** `git add spikes/poc` then
  `git commit -m "spike: update-capable Rust tray for the rehearsal"`.

### Task 4: Shell checks in the spike binary

**Files:**
- Create: `spikes/poc/src/icon.rs`, `spikes/poc/src/toast.rs`, `spikes/poc/ui/popup.slint`
- Modify: `spikes/poc/src/main.rs`, `spikes/poc/Cargo.toml`, `spikes/poc/Cargo.lock`,
  `spikes/poc/build.rs`
- Modify: the findings file (section *Shell*)

**Interfaces:**
- Consumes: the tray and the development switch from Task 3.
- Produces:
  - `icon::render(glyph: char, fill: f32, shape: Shape, size_px: u32) -> Vec<u8>` (RGBA, `size_px *
    size_px * 4` bytes), `enum Shape { Circle, RoundedSquare }`; the rounded square's corner radius
    is at most a quarter of the size
  - `toast::show(title: &str, body: &str, on_click: impl Fn() + Send + 'static)` using the identity
    `velopack.WusTechnik.ClaudeUsageTray`
  - three further menu entries: `Test: worker wake-up`, `Test: toast`, `Test: cycle glyphs`

- [ ] **Step 1: Write the failing icon tests** in `icon.rs`:

  ```rust
  fn alpha(bitmap: &[u8], size: u32, x: u32, y: u32) -> u8 { bitmap[((y * size + x) * 4 + 3) as usize] }

  #[test] fn bitmap_has_the_requested_size() {
      for size in [16, 20, 24, 32] { assert_eq!(render('5', 0.5, Shape::Circle, size).len(), (size * size * 4) as usize); }
  }
  #[test] fn the_two_shapes_differ_near_the_corner() {
      // (4,4) at 32 px lies outside a circle and inside a square with a small corner radius.
      assert_eq!(alpha(&render('7', 1.0, Shape::Circle, 32), 32, 4, 4), 0);
      assert!(alpha(&render('7', 1.0, Shape::RoundedSquare, 32), 32, 4, 4) > 0);
  }
  #[test] fn the_three_glyphs_draw_different_pixels() {
      let a = render('5', 0.0, Shape::Circle, 32); let b = render('7', 0.0, Shape::Circle, 32); let c = render('—', 0.0, Shape::Circle, 32);
      assert!(a != b && b != c && a != c);
  }
  ```

- [ ] **Step 2: Run them.** `cargo test --manifest-path spikes/poc/Cargo.toml icon` — expected:
  compile failure.

- [ ] **Step 3: Implement `render`** with a 2D rasteriser crate for the shape and fill, and a glyph
  rasteriser loading Segoe UI Bold from `C:\Windows\Fonts\segoeuib.ttf` at 0.60 of the icon size
  (the ratio in `Tray/IconRenderer.cs:81`). Colours are arbitrary in the spike.

- [ ] **Step 4: Run them.** Expected: 3 passed.

- [ ] **Step 5: Four tray icons.** Replace the single icon with four independent ones (two circles,
  two rounded squares), each with its own tooltip. The menu stays on the first. `Test: cycle glyphs`
  re-renders all four with the next of `5`, `7`, `—`.

- [ ] **Step 6: Popup.** Left-click on any icon opens one frameless Slint window containing 60 text
  rows in a scroll area: positioned with its bottom edge above the cursor, clamped to the work area
  of the monitor the cursor is on, height capped at 90 % of that work area; it closes when it loses
  focus; a second click reopens it.

- [ ] **Step 7: Worker and timer wake-ups.** `Test: worker wake-up` starts a thread that sleeps 2 s
  and then changes one icon's tooltip from the UI thread. A 30 s repeating timer on the event loop
  increments a counter in another tooltip. Both must work while no window is open.

- [ ] **Step 8: Toast.** `Test: toast` shows a toast whose click opens the popup. Keep the toast
  object alive after showing it. In a development run (`CUT_SPIKE_DEV=1`) the entry is shown
  disabled: the identity belongs to the installed app.

- [ ] **Step 9: Build the release binary.**
  `cargo build --release --manifest-path spikes/poc/Cargo.toml` — expected: exit 0.

- [ ] **Step 10: Development run beside the real tray** (`CUT_SPIKE_DEV=1`, as in Task 3 Step 8).
  Record pass or fail in *Shell* under "development run" for: four icons with distinct tooltips;
  glyph cycling; popup opens above the cursor, is capped and scrolls, closes on click elsewhere,
  reopens 10 times; the worker changes a tooltip after 2 s; the counter advances over 2 minutes with
  no window open. Fix what fails before going on — this is the last point at which a broken shell
  costs nothing.

- [ ] **Step 11: Commit.** `git add spikes/poc docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`
  then `git commit -m "spike: shell checks — icons, popup, wake-ups, toast"`. Record the SHA-256 of
  `spikes/poc/target/release/ClaudeUsageTray.exe` built from this commit:
  `(Get-FileHash spikes/poc/target/release/ClaudeUsageTray.exe).Hash`.

### Task 5: .NET rehearsal build, packages and recovery kit

Nothing in this task touches the installed app.

**Files:**
- Create (separate worktree, branch `spike/update-rehearsal-1x-2` from tag `v1.0.2-beta.1`, never
  pushed): one change in `src/ClaudeUsageTray/UpdateCheck.cs`
- Create (untracked, each directory created fresh — delete it first if it exists):
  `artifacts/rehearsal/dotnet-pkg-2/`, `artifacts/rehearsal/rust-publish/`,
  `artifacts/rehearsal/rust-pkg/`, `artifacts/rehearsal/official-1.0.2/`,
  `artifacts/rehearsal/feed-staging-3/`

**Interfaces:**
- Consumes: the Rust release binary and its hash from Task 4 Step 11.
- Produces:
  - `artifacts/rehearsal/dotnet-pkg-2/WusTechnik.ClaudeUsageTray-<rehearsal version>-full.nupkg`,
    channel `win`
  - `artifacts/rehearsal/feed-staging-3/` containing exactly four files: the official `1.0.2` `win`
    full package with a `releases.win.json` that lists only it, and the `2.0.0-alpha.1` `win-beta`
    full package with a `releases.win-beta.json` that lists only it
  - `artifacts/rehearsal/official-1.0.2/`: the recovery kit (Step 6)

**Stable baseline: official `1.0.2`,** the version the second direction returns to and every end
state uses. Not `1.0.0`: its Settings fails to open when a status page lists 32 or more components.
`UpdateCheck.cs`, `Core/UpdateRing.cs` and `Program.cs` are the same in both.

- [ ] **Step 1: Read the installed version** (read-only):
  `Select-String '<version>|<channel>' "$env:LOCALAPPDATA\WusTechnik.ClaudeUsageTray\current\sq.version"`.
  The rehearsal version is the next patch after it with `-alpha.1`. If the tray menu currently
  offers *Restart to update*, tell the project owner: they apply that update first, and this step
  is repeated.

- [ ] **Step 2: Create the worktree from `v1.0.2-beta.1` and make the one change.** The base carries
  the fix for Settings failing when a status page lists more than 31 components, which `v1.0.0`
  lacks and Task 6 Steps 4 and 5 need. In
  `UpdateCheck.CreateManager`, replace the `GithubSource` with
  `new SimpleFileSource(new DirectoryInfo(feed))` where `feed` is
  `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeUsageTrayRehearsal", "feed")`;
  when that directory does not exist, throw. Options unchanged. Every manager in the app is built
  through `CreateManager`, so this one place covers all paths. Nothing else changes.

- [ ] **Step 3: Verify the change does not disturb the suite.**

  Run (in the worktree): `dotnet test --configuration Release`
  Expected: exit code 0, both assemblies `Fehler:     0`.

- [ ] **Step 4: Publish and pack the .NET rehearsal build** (in the worktree, output to the main
  checkout's `artifacts/rehearsal/dotnet-pkg-2`):

  ```powershell
  dotnet publish src/ClaudeUsageTray -c Release -r win-x64 --self-contained -o artifacts\publish-2
  dnx --yes vpk --version 1.2.0 pack --packId WusTechnik.ClaudeUsageTray --packTitle "Claude Usage Tray" `
    --packAuthors "W&amp;S Technik GmbH" --packVersion <rehearsal version> --packDir artifacts\publish-2 `
    --mainExe ClaudeUsageTray.exe --icon src\ClaudeUsageTray\app.ico --channel win --outputDir <main checkout>\artifacts\rehearsal\dotnet-pkg-2
  ```
  Expected: the full nupkg exists. Channel `win` on purpose: the first direction must start from a
  stable-ring install so the opt-in is observable. This deviates from "preserve the installed
  channel" in `AGENTS.md` deliberately; whether `Update.exe apply` accepts it is checked in Task 6
  Step 3 and recorded as a bootstrap result, not as a gate result. Commit the change locally in the
  worktree (`git add src/ClaudeUsageTray/UpdateCheck.cs`,
  `git commit -m "spike: read updates from the local rehearsal feed"`). Do not push this branch.

- [ ] **Step 5: Pack the Rust build with release notes** (main checkout):

  ```powershell
  Copy-Item spikes\poc\target\release\ClaudeUsageTray.exe artifacts\rehearsal\rust-publish\
  Set-Content artifacts\rehearsal\rust-notes.md "### Rehearsal`n`n- Rust spike build."
  dnx --yes vpk --version 1.2.0 pack --packId WusTechnik.ClaudeUsageTray --packTitle "Claude Usage Tray" `
    --packAuthors "W&amp;S Technik GmbH" --packVersion 2.0.0-alpha.1 --packDir artifacts\rehearsal\rust-publish `
    --mainExe ClaudeUsageTray.exe --releaseNotes artifacts\rehearsal\rust-notes.md `
    --icon src\ClaudeUsageTray\app.ico --channel win-beta --outputDir artifacts\rehearsal\rust-pkg
  ```
  Expected: the `2.0.0-alpha.1` `win-beta` full nupkg and `releases.win-beta.json`. Extract
  `lib/app/ClaudeUsageTray.exe` from the nupkg (it is a zip) into a temporary directory and compare
  its SHA-256 with the hash from Task 4 Step 11. Expected: identical. A mismatch means a stale
  binary was packed: rebuild and repack.

- [ ] **Step 6: Download the recovery kit** into `artifacts/rehearsal/official-1.0.2/`, all from
  release `v1.0.2`: `WusTechnik.ClaudeUsageTray-1.0.2-full.nupkg`,
  `WusTechnik.ClaudeUsageTray-1.0.2-win-beta-full.nupkg`,
  `WusTechnik.ClaudeUsageTray-win-Setup.exe`, `WusTechnik.ClaudeUsageTray-win-beta-Setup.exe`,
  `releases.win.json` and `releases.win-beta.json`.

  Use `gh release download <tag> --dir … -p <pattern>`. Compare each file's SHA-256 with GitHub's
  digest and list the directory with sizes.

- [ ] **Step 7: Assemble and validate the feed.** Copy into `feed-staging-3` only: the official
  `1.0.2` `win` full nupkg; the Rust `2.0.0-alpha.1` `win-beta` full nupkg; `releases.win-beta.json` from
  `rust-pkg`; and a `releases.win.json` derived from the official one by keeping only the asset
  entry whose file name is the `1.0.2` full nupkg, fields unchanged. Then, for both index files,
  check every listed asset: the file exists in `feed-staging-3`, and its size and hash equal the
  index's values.
  Expected: each index lists exactly one asset and both checks pass. Record in the findings that
  the official index was reduced to one entry, and what it listed originally.

### Task 6: The rehearsal on the real install

This task replaces the project owner's running tray app for its duration (about an hour).

**Files:**
- Create (untracked): `artifacts/rehearsal/state-before.txt`, `artifacts/rehearsal/backup/`
- Modify: the findings file (sections *Update rehearsal* and *Shell*)

**Interfaces:**
- Consumes: everything Task 5 produced.
- Produces: the recorded outcome of the bootstrap, each direction, each shell check, and the
  restore.

**Recovery table.** It applies from Step 3 on; before that, an abort leaves the install, the settings
and `packages\` untouched. Enter it from any step that fails or is aborted. **First, before anything
else and before asking the project owner anything: wait until no `Update.exe` process is running, then
stop the app and clear newer packages (below)**, so that a
logon or a manual start in the meantime cannot change the version. Then work down from the row that
describes the install now. Every row ends with "remove the feed directory, restore the settings
backup (or delete `settings.json` if none existed before), clear newer packages again, relaunch
detached, tell the project owner the end state".

**Clear newer packages before every manual relaunch in a recovery or restore.** A normal launch
applies the newest package in `packages\` that is newer than the running version, whatever its ring
and before the app reads its settings; removing the feed does not prevent it. So with the app
stopped: move every `*-full.nupkg` in `packages\` that is newer than the *intended* version to
`artifacts\rehearsal\removed-packages\`, list `packages\` again, and relaunch only when nothing newer
is left. During an abort, before a row is chosen, the intended version is the one installed now.

**Every manual apply** (Step 3, Step 9 and this table) runs as follows. The package is a copy whose
SHA-256 was compared with the original, because `Update.exe` deletes the file it is given when it
cannot read it. The path is absolute, because `Update.exe` changes its working directory. PowerShell's
`&` does not wait for `Update.exe`, so it is started with `-Wait`:

```powershell
$p = Start-Process -FilePath "$env:LOCALAPPDATA\WusTechnik.ClaudeUsageTray\Update.exe" -Wait -PassThru `
  -ArgumentList 'apply', '--norestart', '--package', "`"<absolute path of the checked copy>`""
$p.ExitCode
Select-String '<version>|<channel>' "$env:LOCALAPPDATA\WusTechnik.ClaudeUsageTray\current\sq.version"
```

Go on only when the exit code is 0 and version and channel are the expected ones; anything else is a
refused apply. If the tool call times out, wait until `Update.exe` has exited before doing anything
else. Then clear newer packages, restore the settings where the step says so, and relaunch
detached, except in Step 9, where the relaunch under **Last** is the only one. An apply of a lower version works: the updater checks neither version nor channel.

**Uninstall and reinstall** is the last resort and always needs the project owner's yes. The uninstaller
deletes the install directory a few seconds after it returns: wait until the directory is gone before
running `Setup.exe`. Set `"useBetaReleases": false` as in Step 7, then run `Setup.exe --silent` (it does
not start the app) with `Start-Process -Wait -PassThru`, and go on only with exit code 0 and `1.0.2` in
`current\sq.version`. If the uninstaller fails because the install is damaged, stop
and put the options to the project owner. Use the `Setup.exe` of the agreed end state's channel: the
install is then at `1.0.2` on that channel and nothing more has to be applied.

`Update.exe` logs to `%LOCALAPPDATA%\velopack\velopack_WusTechnik.ClaudeUsageTray.log`, not to the
install directory. The log contains profile paths: quote only masked lines in the findings.

| The install is now | Action |
|---|---|
| untouched (the apply in Step 3 was refused) | nothing to apply. The install stays at the version recorded in `state-before.txt`; from `1.0.2-beta.1` the app's own updater then offers `1.0.2`, which leads to the agreed end state |
| the .NET rehearsal build | a manual apply of the official `1.0.2` package for the agreed end state's channel; if that is refused, uninstall and reinstall from that channel's official `Setup.exe` in the recovery kit, **after asking the project owner** |
| the Rust spike | set `"useBetaReleases": false` as in Step 7, relaunch detached, and in the spike choose `Ring: stable`, `Check and stage`, `Restart to update` to return to official `1.0.2`, then continue with the next row; if that does not work, a manual apply of the official package for the agreed end state; if that is refused, uninstall and reinstall as in the row above, **after asking the project owner** |
| official `1.0.2` on `win` | the restore in Step 9, including its fallback when the apply is refused; the steps under **Last** there are this table's ending, done once |
| official `1.0.2` on `win-beta` | nothing to apply if that is the agreed end state; otherwise a manual apply of the official `1.0.2` `win` package |
| not starting at all | the relevant masked lines of `Update.exe`'s log go into the findings; uninstall and reinstall as above, **after asking the project owner** |

**Post-check**, run where a step says so, one findings row per item: `<version>` and `<channel>` in
`current\sq.version`; the contents of `packages\` (names only); `settings.json` compared with the
checkpoint the step names (`Get-FileHash`); the Start Menu shortcut exists and its target is
`current\ClaudeUsageTray.exe`; the `Run` value is present and points at
`current\ClaudeUsageTray.exe` if `runAtStartup` in the recorded settings is true or absent, and
absent if it is false; the uninstall entry exists and shows the installed version. Do **not** start
a second instance or click the shortcut as part of the post-check unless `packages\` holds nothing
newer than the installed version.

- [ ] **Step 1: Agree the end state, then get the go-ahead.** Read the current state (version,
  channel, `useBetaReleases` as absent / `null` / `true` / `false`) and tell the project owner
  which row applies. `gh release list` must still show `v1.0.2` as the highest version; if a newer one
  exists, stop, because the returning build would download it and Steps 7 and 9 would not hold.

  | Starting state | End state after the restore |
  |---|---|
  | channel `win-beta` (setting absent, `null` or `true`), version `1.0.2-beta.1` or `1.0.2` | official `1.0.2` on `win-beta`, settings file restored byte for byte |
  | `useBetaReleases` is `false`, or channel `win`; version `1.0.2-beta.1` or `1.0.2` | official `1.0.2` on `win`, settings file restored byte for byte |
  | any other version | not covered: do not continue, agree a new end state first |

  **Ask: "The rehearsal will replace your running tray for about an hour and end in <row>. Go
  ahead?"** Do not continue without a yes.

- [ ] **Step 2: Snapshot and prepare — still nothing applied.** Write `state-before.txt`: version,
  channel, the names in `packages\`, the `Run` value (or "absent"), the Start Menu shortcut path and
  target, the uninstall key name and its version, whether `settings.json` exists and its
  `useBetaReleases` state. Copy `settings.json` to `backup\` if it exists. If `packages\` holds a
  package newer than the installed version, stop: the project owner applies or discards it first.
  Create `%LOCALAPPDATA%\ClaudeUsageTrayRehearsal\feed` fresh from `feed-staging-3` and list it.

- [ ] **Step 3: Bootstrap — install the starting point.** `Stop-Process -Name ClaudeUsageTray
  -Force`. List `packages\` and read the installed version again: the running app may have staged
  something since Step 2. A staged `1.0.2` is harmless; anything else that differs stops here. Set `"useBetaReleases": false` in `settings.json` (create the file with only that key if
  none exists) — with a `win` manifest this means the stable ring with no downgrade, so the launch
  check finds nothing. Then
  do a manual apply (as described under the recovery table) of the .NET rehearsal nupkg (from
  `dotnet-pkg-2`; `dotnet-pkg` holds the superseded `1.0.2-alpha.1`), clear newer
  packages, and relaunch detached.
  Expected: `sq.version` reads the rehearsal version on channel `win`. Record this as the
  **bootstrap result**. If the apply is refused (for example because of the channel change), record
  the message, go to the recovery table, and report: the gate was not reached, which is not the same
  as a failed gate.

- [ ] **Step 4: Confirm a quiet start.** In the tray: Settings → About → the refresh button.
  Expected: `up to date`, *Update now* disabled, and `packages\` holds nothing newer than the
  rehearsal version. Close the dialog with Cancel. Copy `settings.json` to
  `backup\checkpoint-a.json`.

- [ ] **Step 5: Direction 1 — .NET to Rust through the app.** Settings → About → tick *Use beta
  releases* → Save. Copy `settings.json` to `backup\checkpoint-b.json` (the app re-writes the whole
  file on save, so this is the comparison point from here on). Reopen Settings → About → refresh.
  Expected: `2.0.0-alpha.1 ready to install`; `packages\` now holds the `2.0.0-alpha.1` `win-beta`
  full package. Then *Update now* → the dialog shows the rehearsal notes → *Update and restart*.
  Expected: within 60 s the Rust tray appears on its own (four icons), without a manual relaunch.
  Run the post-check against `checkpoint-b.json`; expected version `2.0.0-alpha.1`, channel
  `win-beta`, settings identical to checkpoint B.
  **Any deviation — nothing offered, download failed, the Rust build did not come up by itself —
  is recorded exactly, with `Update.exe`'s log; direction 1 has failed; go to the recovery table.**

- [ ] **Step 6: Installed shell checks.** On the installed Rust build, record pass, fail or *not
  performed* for each:
  1. all four icons visible, each with its own tooltip, with no window open;
  2. `Test: worker wake-up` changes a tooltip after 2 s; the 30 s counter advances over 2 minutes
     with no window open;
  3. popup opens above the cursor, reaches its height cap and scrolls, closes on click elsewhere,
     reopens — 10 times in a row;
  4. scaling: at 100 % and 150 % on the attached monitor, popup placed correctly, text sharp, not
     clipped. Placement across two monitors with *different* scaling factors: perform it if a
     second monitor is attached; otherwise record **not performed** — it is not a pass, and the
     project owner decides in Task 7 whether it must be done before plan 3;
  5. `Test: cycle glyphs`: `5`, `7` and `—` legible at the real tray size at 100 % and 150 %
     scaling — save a screenshot of the tray area to `docs/superpowers/specs/assets/` for the
     findings (tray area only, nothing else on screen in the crop);
  6. `Test: toast`: the toast appears under the name *Claude Usage Tray*; after its banner has timed
     out, clicking it in Action Center opens the popup;
  7. a second start of `current\ClaudeUsageTray.exe` exits at once and no second set of icons
     appears (allowed here: `packages\` holds nothing newer);
  8. working-set memory with no window open (`Get-Process ClaudeUsageTray | Select WS`) and CPU time
     after 10 idle minutes — recorded, not judged.

- [ ] **Step 7: Direction 2 — Rust back to .NET through the app.** First, so the returning official
  build finds nothing on the live feed: set `"useBetaReleases": false` in `settings.json` by hand
  (the spike does not read the file) and copy the file to `backup\checkpoint-c.json`. Then in the
  Rust tray menu: `Ring: stable`, `Check and stage`.
  Expected tooltip: `· ring win · staged 1.0.2`; `packages\` holds the official `1.0.2` full
  package. Then `Restart to update`.
  Expected: within 60 s the official 1.0.2 .NET tray appears on its own. Run the post-check against
  `checkpoint-c.json`; expected version `1.0.2`, channel `win`, settings identical to checkpoint C,
  and after 2 minutes `packages\` still holds nothing newer than `1.0.2`. Then start
  `current\ClaudeUsageTray.exe` a second time: it must exit at once, with one tray process left.
  **Any deviation is recorded exactly; direction 2 has failed; go to the recovery table.**

- [ ] **Step 8: Remove the rehearsal feed.**
  `Remove-Item "$env:LOCALAPPDATA\ClaudeUsageTrayRehearsal" -Recurse -Force`.

- [ ] **Step 9: Restore to the agreed end state.** `Stop-Process -Name ClaudeUsageTray -Force`.
  Then, by the row agreed in Step 1:
  - end state `1.0.2` on `win`: nothing to apply;
  - end state `1.0.2` on `win-beta`: a manual apply (as described under the recovery table) of the
    official `1.0.2` `win-beta` package from the recovery kit. It is the version already installed,
    on the other channel; that `Update.exe` accepts this has not been tried. If the apply is
    refused, record it and read version and channel again. If they still say `1.0.2` on `win`, the
    app itself cannot make the move now, because `win-beta` offers no higher version. **Ask the project
    owner** to choose:
    1. uninstall and reinstall (see the recovery table) with the official `win-beta` `Setup.exe`,
       which ends in the agreed state; check version and channel afterwards;
    2. stay on `1.0.2` on `win` and record the restore as incomplete. With the recorded setting `true`
       the app moves to `win-beta` with the next higher release; with it absent or `null` it follows
       the installed channel. After the final relaunch the owner may tick *Use beta releases*, which
       changes the restored settings.

    If they say `1.0.2` on `win-beta` despite the exit code, record the code and go on to **Last**. If
    the install no longer reads `1.0.2`, go to the recovery table.
    Until they have answered, the app stays stopped; the steps under **Last** follow either choice.

  **Last**, after anything that can write the file: copy `backup\settings.json` over
  `%APPDATA%\ClaudeUsageTray\settings.json` (or delete the file if none existed before) and confirm
  with `Get-FileHash` that it equals the backup (or that the file is absent). Clear newer packages (see the recovery table), then
  relaunch detached. Compare with `state-before.txt`
  and tell the project owner the exact end state: version, channel, settings identical or not.

- [ ] **Step 10: Commit the findings.** `git add` the findings file and any screenshot by name, then
  `git commit -m "spike: record the update rehearsal and shell findings"`.

### Task 7: Verdict

**Files:**
- Modify: the findings file (sections *Not proven by this gate* and *Verdict*)

- [ ] **Step 1: Write *Not proven by this gate*,** each with the plan that must cover it: a Rust
  opt-out that is persisted in settings (plan 3); the same-version move between channels (plan 3);
  stable `win` to a Rust build on `win` (plan 5, first stable promotion rehearsal); discovery and
  pre-release filtering on the real GitHub source (plan 5, first beta); delta packages (plan 5); a
  fresh install of the Rust build from `Setup.exe` (plan 5); Rust's own startup registration and
  uninstall hook — the `Run` value and uninstall entry seen in Task 6 were inherited from the .NET
  install (plan 3); an unmodified official build as the starting point — the rehearsal used a
  1.0.2-beta.1 build with a changed feed, packaged as 1.0.3-alpha.1 on `win`; 1.0.0 was neither the starting nor the returning version,
  though its update code is the same as 1.0.2's (plan 5, first beta).

- [ ] **Step 2: Write the verdict** as four lines, each *passed*, *failed* or *not reached*:
  bootstrap; update path .NET → Rust; update path Rust → .NET; shell on Slint. A shell item marked
  *not performed* is listed under the shell line and does not make it *passed* by itself. Then
  list: the crate versions to pin; every API name plans 2–5 must use; every limitation found; every
  README-versus-code difference noticed along the way. The only limitation that is acceptable
  without the project owner's decision is the changed feed of the .NET rehearsal build; everything
  else is put to them.

- [ ] **Step 3: Remove the worktree of `spike/update-rehearsal-1x-2`** and delete that local branch
  and `spike/update-rehearsal-1x`.
  Leave `spikes/poc` and `spike-build.yml` in place on `2.0-rust`; the first task of plan 2 removes
  them when the real workspace is created.

- [ ] **Step 4: Commit and report.** `git add` the findings file by name, then
  `git commit -m "spike: verdict"`. Report the verdict to the project owner. **A line that is not
  *passed* stops the project until they decide; do not start plan 2.**
