# Rust rewrite 1: spikes and go/no-go gate — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Prove, with throwaway code, that an installed .NET build updates in place to a Rust build
and back through the real update path, and that Slint plus a tray crate can carry this app's shell —
then record the findings that plans 2–5 are written from.

**Architecture:** One throwaway Rust binary (`spikes/poc`) named `ClaudeUsageTray.exe` that grows
across the tasks: toolchain proof, then an update-capable tray, then the shell checks. One throwaway
.NET build of the current app whose only change is that its update feed can be pointed at a local
directory. Both are packed with `vpk` into a local feed directory and exercised against the real
install on the development machine, which is restored at the end.

**Tech Stack:** Rust stable (`x86_64-pc-windows-gnu` locally, `x86_64-pc-windows-msvc` in CI), Slint,
`tray-icon`, `velopack` crate (1.2 line), `windows` crate, `vpk` 1.2.0 via `dnx`, the existing .NET 10
app.

**Spec:** `docs/superpowers/specs/2026-12-28-rust-rewrite-design.md` — sections *Constraints and
fixed contracts*, *Updates*, *Tray icons and drawing*, *Notifications*, *Order of work* steps 1–2.
Roadmap: `docs/superpowers/plans/2026-12-28-rust-rewrite-roadmap.md`.

## Global Constraints

- Everything under `spikes/` is throwaway. No tests beyond those named here, no polish, never merged
  to `main`. Findings are the deliverable.
- Package ID `WusTechnik.ClaudeUsageTray`, main executable `ClaudeUsageTray.exe`, channels `win` and
  `win-beta`. Never change these, in either build.
- **Nothing is published to this repository's GitHub Releases, and no tag is pushed.** The feed is a
  local directory.
- Local package versions: the .NET rehearsal build is `1.0.2-alpha.1`, the Rust builds are
  `2.0.0-alpha.N`. Never a `-local.N` suffix.
- Never call `api.anthropic.com`, `chatgpt.com` or the status pages from spike code. The Rust spike
  has no usage or status code at all.
- Never read, print or copy `~/.claude/.credentials.json` or Codex's `auth.json`.
- `Update.exe apply` launches the app as a child of the calling shell, which kills it seconds later.
  After every apply, relaunch detached:
  `& explorer.exe "$env:LOCALAPPDATA\WusTechnik.ClaudeUsageTray\current\ClaudeUsageTray.exe"`.
  Check the parent with `Get-CimInstance Win32_Process -Filter "Name='ClaudeUsageTray.exe'"` before
  calling anything a crash.
- `dotnet test` output on this machine is German: success is `Bestanden!`, failure `Fehler:`.
- Commit messages carry no AI co-author trailer.
- If a named crate does not build or work on the GNU toolchain, stop and report to the project
  owner; do not swap the crate.
- Findings go to `docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`. No personal
  names, machine names or account data in it; the repository is public.

## Review Focus

1. **The project owner's real install is left on the wrong ring.** It is currently `1.0.0` or
   `1.0.1-beta.1` on channel `win-beta`; the rehearsal ends on the official `1.0.0` `win` package. A
   restored `settings.json` with no explicit `useBetaReleases` would then silently mean "stable".
   Expected: Task 6 restores version, channel and settings to what Task 5 recorded.
2. **The gate passes for the wrong reason.** `Update.exe apply` is used to *install the starting
   point* only. Expected: both directions under test go through check, stage and *Restart to
   update* in the running app; Task 6 says which command proves each.
3. **A stale package in the feed directory decides the result.** Expected: Task 5 builds the feed
   from an empty directory and lists its contents before the run.
4. **The relaunched app is killed by the tool shell and read as a failed update.** Expected: every
   apply is followed by the detached relaunch and the parent-process check from Global Constraints.
5. **The Rust spike takes the single-instance mutex or toast identity while the real tray runs, or
   the other way round.** Expected: the spike uses the same mutex name as 1.x and exits quietly when
   it is held, which Task 3 tests.

---

### Task 1: Toolchain proof on GNU and MSVC

**Files:**
- Create: `spikes/poc/Cargo.toml`, `spikes/poc/build.rs`, `spikes/poc/src/main.rs`,
  `spikes/poc/ui/empty.slint`
- Create: `.github/workflows/spike-build.yml`
- Create: `docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`
- Modify: `.gitignore` (add `spikes/**/target/` and `artifacts/rehearsal/`)

**Interfaces:**
- Produces: a binary target named `ClaudeUsageTray` in package `cut-poc`; the findings file with the
  section headings listed in Step 5, which later tasks fill in.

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

- [ ] **Step 3: Confirm the manifest and icon are in the binary.**

  Run: `(Get-Item spikes/poc/target/release/ClaudeUsageTray.exe).VersionInfo | Format-List ProductVersion,FileDescription`
  Expected: the version from `Cargo.toml`. Record the release binary size.

- [ ] **Step 4: Add the MSVC build workflow.** `spike-build.yml`: `on: push` for branch `2.0-rust`
  with `paths: ['spikes/**', '.github/workflows/spike-build.yml']`; one job on `windows-latest`;
  `actions/checkout` pinned to the major `release.yml` uses; `cargo build --release --target
  x86_64-pc-windows-msvc --manifest-path spikes/poc/Cargo.toml`; upload the exe as an artifact with
  `actions/upload-artifact` at a major whose `action.yml` declares `using: node24` (verify with
  `gh api repos/actions/upload-artifact/contents/action.yml?ref=<major> --jq .content | base64 -d | grep using:`).
  Pushing `2.0-rust` is needed for this to run: **ask the project owner before the first push of
  this branch.**

- [ ] **Step 5: Start the findings file** with these headings, filling *Toolchain* now:
  `## Toolchain` (crate versions pinned, GNU result, MSVC result, binary size per target, anything
  that needed a workaround), `## Velopack crate API`, `## Update rehearsal`, `## Shell`,
  `## Verdict`.

- [ ] **Step 6: Commit.** `git add spikes/poc .github/workflows/spike-build.yml .gitignore docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`
  then `git commit -m "spike: prove the Rust toolchain on GNU and MSVC"`. After the owner's go-ahead,
  push and confirm the workflow run is green: `gh run list --workflow spike-build.yml --limit 1`.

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
  | `VelopackApp.Build().OnFirstRun(...)` | enable run-at-startup on first run |
  | `.OnBeforeUninstallFastCallback(...)` | remove the `Run` value on uninstall |
  | `UpdateManager.IsInstalled` | disable update UI outside an install |
  | `UpdateManager.CurrentVersion` | version shown in About |
  | `VelopackLocator.Current.Channel` | installed channel for the ring rule |
  | `new GithubSource(url, null, prerelease)` | feed |
  | `UpdateOptions.ExplicitChannel` / `AllowVersionDowngrade` | ring |
  | `CheckForUpdatesAsync()` → `UpdateInfo` | check |
  | `UpdateInfo.TargetFullRelease.Version` / `.NotesMarkdown` | version and changelog in the dialog |
  | `DownloadUpdatesAsync(info)` | stage |
  | `UpdateManager.UpdatePendingRestart` | a package staged in an earlier session |
  | `ApplyUpdatesAndRestart(null or info)` | restart to apply |

- [ ] **Step 3: Record the GitHub source's release window** — the page size it requests and whether
  it filters pre-releases before or after taking the page — quoting the lines from `sources/` in
  the crate.

- [ ] **Step 4: Record the local-directory source** the rehearsal will use (its type name and
  constructor) and that it honours `ExplicitChannel` by reading `releases.{channel}.json`.

- [ ] **Step 5: Any "missing" row is a finding for the project owner.** State for each whether the
  behaviour can be rebuilt on what the crate does expose. Commit:
  `git commit -am "spike: record the velopack crate API against 1.x usage"`.

### Task 3: Update-capable Rust tray

**Files:**
- Create: `spikes/poc/src/ring.rs`, `spikes/poc/src/update.rs`, `spikes/poc/src/instance.rs`
- Modify: `spikes/poc/src/main.rs`, `spikes/poc/Cargo.toml`

**Interfaces:**
- Consumes: the API table from Task 2.
- Produces:
  - `ring::Ring { channel: &'static str, include_prereleases: bool, allow_version_downgrade: bool }`
  - `ring::ring_for(use_beta: Option<bool>, installed_channel: Option<&str>) -> Ring`
  - `update::feed_dir() -> Option<PathBuf>` reading environment variable `CUT_REHEARSAL_FEED`
  - `instance::try_acquire() -> Option<Guard>` on mutex `Local\WusTechnik.ClaudeUsageTray`
  - a tray menu with exactly: `Ring: stable`, `Ring: beta`, `Check and stage`, `Restart to update`,
    `Quit`; the icon tooltip shows `<version> · <installed channel> · ring <channel>` and, after a
    check, `· staged <version>` or `· up to date` or `· check failed`.

- [ ] **Step 1: Write the failing ring tests** in `ring.rs` (`#[cfg(test)]`), the cases of
  `UpdateRing.For`:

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

- [ ] **Step 2: Run them.** `cargo test --manifest-path spikes/poc/Cargo.toml ring` — expected:
  compile failure, `ring_for` not found.

- [ ] **Step 3: Implement `ring_for`** as the three-line rule in
  `src/ClaudeUsageTray/Core/UpdateRing.cs:51-59`.

- [ ] **Step 4: Run them.** Expected: 5 passed.

- [ ] **Step 5: Implement the tray.** `main.rs`: `VelopackApp::build().run()` first; then
  `instance::try_acquire()`, exiting with code 0 when the mutex is held; then one tray icon and the
  menu above on an event loop that runs with no window. The ring choice is held in memory only,
  starting as `None`; **the spike never reads or writes `settings.json`.** `Check and stage` runs on
  a worker thread: build the manager from `feed_dir()` with `ExplicitChannel` and
  `AllowVersionDowngrade` from `ring_for(choice, installed_channel)`, check, download, post the
  result back to the UI thread for the tooltip. `Restart to update` applies the staged package and
  restarts. With `CUT_REHEARSAL_FEED` unset, `Check and stage` reports `check failed` and touches no
  network.

- [ ] **Step 6: Test the single instance by hand.** With the real tray running, start
  `spikes/poc/target/release/ClaudeUsageTray.exe`.
  Expected: it exits at once with code 0 and no second icon appears
  (`$LASTEXITCODE` is 0; `Get-Process ClaudeUsageTray` shows only the installed one).

- [ ] **Step 7: Commit.** `git add spikes/poc` then
  `git commit -m "spike: update-capable Rust tray for the rehearsal"`.

### Task 4: Shell checks in the spike binary

**Files:**
- Create: `spikes/poc/src/icon.rs`, `spikes/poc/src/toast.rs`, `spikes/poc/ui/popup.slint`
- Modify: `spikes/poc/src/main.rs`, `spikes/poc/Cargo.toml`, `spikes/poc/build.rs`
- Modify: the findings file (section *Shell*)

**Interfaces:**
- Consumes: the tray from Task 3.
- Produces:
  - `icon::render(glyph: char, fill: f32, shape: Shape, size_px: u32) -> Vec<u8>` (RGBA, `size_px *
    size_px * 4` bytes), `enum Shape { Circle, RoundedSquare }`
  - `toast::show(title: &str, body: &str, on_click: impl Fn() + Send + 'static)` using the identity
    `velopack.WusTechnik.ClaudeUsageTray`
  - three further menu entries: `Test: worker wake-up`, `Test: toast`, `Test: cycle glyphs`

- [ ] **Step 1: Write the failing icon tests** in `icon.rs`:

  ```rust
  #[test] fn bitmap_has_the_requested_size() {
      for size in [16, 20, 24, 32] { assert_eq!(render('5', 0.5, Shape::Circle, size).len(), (size * size * 4) as usize); }
  }
  #[test] fn circle_leaves_the_corners_transparent_and_square_does_not_leave_the_edge_midpoints() {
      let c = render('7', 1.0, Shape::Circle, 32); assert_eq!(c[3], 0);            // top-left alpha
      let s = render('7', 1.0, Shape::RoundedSquare, 32); assert!(s[(16 * 4) + 3] > 0); // top edge, centre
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

- [ ] **Step 6: Popup.** Left-click on any icon opens one frameless Slint window with a few text
  rows and a scroll area: positioned with its bottom edge above the cursor, clamped to the work area
  of the monitor the cursor is on, height capped at 90 % of that work area; it closes when it loses
  focus; a second click reopens it.

- [ ] **Step 7: Worker and timer wake-ups.** `Test: worker wake-up` starts a thread that sleeps 2 s
  and then changes one icon's tooltip from the UI thread. A 30 s repeating timer on the event loop
  increments a counter in another tooltip. Both must work while no window is open.

- [ ] **Step 8: Toast.** `Test: toast` shows a toast whose click opens the popup. Keep the toast
  object alive after showing it.

- [ ] **Step 9: Run it uninstalled** and record in *Shell* what already works without an install
  (everything except toasts is expected to). The installed checks happen in Task 6.

- [ ] **Step 10: Commit.** `git add spikes/poc docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md`
  then `git commit -m "spike: shell checks — icons, popup, wake-ups, toast"`.

### Task 5: .NET rehearsal build and the local feed

**Files:**
- Create (separate worktree, branch `spike/update-rehearsal-1x` from `origin/main`, never pushed):
  one change in `src/ClaudeUsageTray/UpdateCheck.cs`
- Create (untracked): `artifacts/rehearsal/feed/`, `artifacts/rehearsal/backup/`,
  `artifacts/rehearsal/state-before.txt`

**Interfaces:**
- Consumes: the Rust binary from Task 4.
- Produces: a feed directory containing exactly `releases.win.json` with the official `1.0.0` full
  package, and `releases.win-beta.json` with `2.0.0-alpha.1`; a `.NET` package
  `WusTechnik.ClaudeUsageTray-1.0.2-alpha.1-full.nupkg` on channel `win`, kept *outside* the feed.

- [ ] **Step 1: Record the starting state** to `artifacts/rehearsal/state-before.txt`: the
  `<version>` and `<channel>` lines of `%LOCALAPPDATA%\WusTechnik.ClaudeUsageTray\current\sq.version`,
  the `Run` value `ClaudeUsageTray` under `HKCU:\Software\Microsoft\Windows\CurrentVersion\Run`, the
  Start Menu shortcut path and target, the uninstall key name under
  `HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall`, and whether `useBetaReleases` in
  `%APPDATA%\ClaudeUsageTray\settings.json` is absent, `null`, `true` or `false`. Copy
  `settings.json` to `artifacts/rehearsal/backup/settings.json`.

- [ ] **Step 2: Create the worktree and make the one change.** In `UpdateCheck.CreateManager`, when
  environment variable `CUT_REHEARSAL_FEED` names an existing directory, use
  `new SimpleFileSource(new DirectoryInfo(path))` instead of the `GithubSource`; options unchanged.
  Nothing else changes.

- [ ] **Step 3: Verify the change does not disturb the suite.**

  Run (in the worktree): `dotnet test --configuration Release`
  Expected: two `Bestanden!` lines, `Fehler:     0`.

- [ ] **Step 4: Publish and pack the .NET rehearsal build** (in the worktree):

  ```powershell
  dotnet publish src/ClaudeUsageTray -c Release -r win-x64 --self-contained -o artifacts\publish
  dnx --yes vpk --version 1.2.0 pack --packId WusTechnik.ClaudeUsageTray --packTitle "Claude Usage Tray" `
    --packAuthors "W&amp;S Technik GmbH" --packVersion 1.0.2-alpha.1 --packDir artifacts\publish `
    --mainExe ClaudeUsageTray.exe --icon src\ClaudeUsageTray\app.ico --channel win --outputDir artifacts\dotnet-pkg
  ```
  Expected: `artifacts\dotnet-pkg\WusTechnik.ClaudeUsageTray-1.0.2-alpha.1-full.nupkg` exists.

- [ ] **Step 5: Build the feed from an empty directory** (main checkout):

  ```powershell
  Remove-Item artifacts\rehearsal\feed -Recurse -Force -ErrorAction SilentlyContinue
  New-Item -ItemType Directory artifacts\rehearsal\feed, artifacts\rehearsal\rust-publish | Out-Null
  gh release download v1.0.0 --dir artifacts\rehearsal\feed -p "WusTechnik.ClaudeUsageTray-1.0.0-full.nupkg" -p "releases.win.json"
  Copy-Item spikes\poc\target\release\ClaudeUsageTray.exe artifacts\rehearsal\rust-publish\
  dnx --yes vpk --version 1.2.0 pack --packId WusTechnik.ClaudeUsageTray --packTitle "Claude Usage Tray" `
    --packAuthors "W&amp;S Technik GmbH" --packVersion 2.0.0-alpha.1 --packDir artifacts\rehearsal\rust-publish `
    --mainExe ClaudeUsageTray.exe --icon src\ClaudeUsageTray\app.ico --channel win-beta --outputDir artifacts\rehearsal\feed
  Get-ChildItem artifacts\rehearsal\feed | Select-Object Name, Length
  ```
  Expected listing: the `1.0.0` full package, `releases.win.json`, the `2.0.0-alpha.1` `win-beta`
  full package, `releases.win-beta.json`, and the Setup/Portable files `vpk` adds — no other
  version. If `releases.win.json` from the release lists packages that are not in the directory,
  record it; a missing delta must only cause a fallback to the full package.

- [ ] **Step 6: Nothing to commit from the main checkout** (`artifacts/` is ignored). In the
  worktree, commit locally: `git commit -am "spike: allow a local update feed for the rehearsal"`.
  Do not push this branch.

### Task 6: The rehearsal, the installed shell checks, and the restore

This task stops and replaces the project owner's running tray app for its duration.
**Ask the project owner for a go-ahead immediately before Step 1, naming that consequence.**

**Files:**
- Modify: the findings file (sections *Update rehearsal* and *Shell*)

**Interfaces:**
- Consumes: the packages and feed from Task 5, `state-before.txt`.
- Produces: the recorded outcome of each direction and each shell check.

The post-check, run after each direction and written into the findings as one row per item: the
`<version>` and `<channel>` in `current\sq.version`; `settings.json` byte-identical to the backup
(`Get-FileHash`) unless the step itself changed a setting through the app, in which case only that
key differs; the Start Menu shortcut exists and starts the app; the `Run` value points at
`current\ClaudeUsageTray.exe`; a second launch exits immediately; the uninstall entry is present
with the new version.

- [ ] **Step 1: Install the starting point.** Set the feed for the user session so both builds see
  it: `[Environment]::SetEnvironmentVariable('CUT_REHEARSAL_FEED', (Resolve-Path artifacts\rehearsal\feed).Path, 'User')`.
  Then `Stop-Process -Name ClaudeUsageTray -Force`;
  `& "$env:LOCALAPPDATA\WusTechnik.ClaudeUsageTray\Update.exe" apply --package <path to the 1.0.2-alpha.1 nupkg>`;
  relaunch detached (Global Constraints). Explorer passes user environment variables to new
  processes only after it has seen the change; if the app does not see the feed, sign out and in
  once and record that.
  Expected: `sq.version` reads `1.0.2-alpha.1` and channel `win`. This apply is installation of the
  starting point, not part of the test.

- [ ] **Step 2: Direction 1 — .NET to Rust through the app.** In the running .NET tray: Settings →
  About → tick *Use beta releases*, Save; reopen Settings → About → the refresh button.
  Expected: it reports `2.0.0-alpha.1 ready to install`. Then *Update now* → *Update and restart*.
  Expected: the Rust tray starts on its own (four icons). Run the post-check; expected version
  `2.0.0-alpha.1`, channel `win-beta`, and `useBetaReleases: true` the only settings difference.
  **If the check finds nothing, the download fails, or the Rust build does not start: record the
  exact behaviour and `Update.exe`'s log under `%LOCALAPPDATA%\WusTechnik.ClaudeUsageTray\`, go to
  Step 5 (restore), and the gate has failed.**

- [ ] **Step 3: Installed shell checks.** On the installed Rust build, record pass or fail for each:
  1. all four icons visible, each with its own tooltip, with no window open;
  2. `Test: worker wake-up` changes a tooltip after 2 s; the 30 s counter advances over 2 minutes
     with no window open;
  3. popup opens above the cursor, closes on click elsewhere, reopens — 10 times in a row;
  4. on a second monitor with a different scaling factor (if one is connected; otherwise change the
     primary's scaling and re-test, and record that only one monitor was available): popup placed
     on the cursor's monitor, text sharp, not clipped;
  5. `Test: cycle glyphs`: `5`, `7` and `—` legible at the real tray size at 100 % and 150 %
     scaling — take a screenshot of the tray for the findings;
  6. `Test: toast`: the toast appears under the name *Claude Usage Tray*; after its banner has timed
     out, clicking it in Action Center opens the popup;
  7. working-set memory with no window open (`Get-Process ClaudeUsageTray | Select WS`) and CPU time
     after 10 idle minutes — recorded, not judged.

- [ ] **Step 4: Direction 2 — Rust back to .NET through the app.** In the Rust tray menu:
  `Ring: stable`, then `Check and stage`.
  Expected tooltip: `staged 1.0.0`. Then `Restart to update`.
  Expected: the official 1.0.0 .NET tray starts. Run the post-check; expected version `1.0.0`,
  channel `win`. Because the Rust spike never writes settings, `settings.json` still says
  `useBetaReleases: true` from Step 2 — that is expected here and corrected in Step 5.
  **If this direction fails, record it; the gate has failed. Restore with Step 5.**

- [ ] **Step 5: Restore the real install.** Remove the feed variable:
  `[Environment]::SetEnvironmentVariable('CUT_REHEARSAL_FEED', $null, 'User')`. Stop the tray, copy
  `artifacts\rehearsal\backup\settings.json` back over `%APPDATA%\ClaudeUsageTray\settings.json`.
  If the install is not on an official build (a failed direction), reinstall the official package
  named in `state-before.txt` from its GitHub release with `Update.exe apply` if it is a higher
  version than what is installed, otherwise with that release's `Setup.exe` after uninstalling —
  and **ask the project owner before uninstalling.** Then return to the recorded ring: if
  `state-before.txt` says channel `win-beta`, run the official
  `ClaudeUsageTraySetup.exe --ring beta` (it writes `useBetaReleases` and restarts the tray; the
  move completes on the next *Restart to update*). Relaunch detached.
  Expected: the tray runs an official build; after its next update check the version and channel
  match `state-before.txt` or are newer on the same ring. Tell the project owner the exact end state.

- [ ] **Step 6: Commit the findings.**
  `git add docs/superpowers/specs/2026-12-28-rust-rewrite-spike-findings.md` then
  `git commit -m "spike: record the update rehearsal and shell findings"`.

### Task 7: Verdict

**Files:**
- Modify: the findings file (section *Verdict*)

- [ ] **Step 1: Write the verdict** as three lines, each *passed*, *failed* or *passed with
  limitation (stated)*: update path .NET → Rust; update path Rust → .NET; shell on Slint. Then list:
  the crate versions to pin; every API name plans 2–5 must use; every limitation found; every
  README-versus-code difference noticed along the way.

- [ ] **Step 2: Remove the worktree of `spike/update-rehearsal-1x`** and delete that local branch.
  Leave `spikes/poc` and `spike-build.yml` in place on `2.0-rust`; the first task of plan 2 removes
  them when the real workspace is created.

- [ ] **Step 3: Commit and report.** `git commit -am "spike: verdict"`. Report the verdict to the
  project owner. **A failed line stops the project until they decide; do not start plan 2.**
