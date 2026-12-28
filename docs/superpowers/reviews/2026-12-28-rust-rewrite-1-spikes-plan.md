# Review: Rust rewrite plan 1 (spikes and go/no-go gate)

- **Date:** 2026-12-28
- **Scope:** `docs/superpowers/plans/2026-12-28-rust-rewrite-1-spikes.md` and
  `docs/superpowers/plans/2026-12-28-rust-rewrite-roadmap.md` at commit `af7eade` on branch
  `2.0-rust`, checked against the approved spec and the repository. A plan review before execution.
- **Out of scope by decision:** Rust, Slint, the spec, the split into five plans, a local feed
  instead of publishing.
- **Reviewer:** Codex CLI 0.180.0, model `gpt-6.2-astra`, reasoning effort `xhigh`, read-only
  sandbox, no network:

  ```
  codex exec --sandbox read-only --cd <repository root> --model gpt-6.2-astra \
    -c model_reasoning_effort=xhigh -c features.shell_snapshot=false \
    -c shell_environment_policy.experimental_use_profile=false - < prompt.txt
  ```

- **Verdict:** *not ready* (Codex, and confirmed after checking the findings against the
  repository). All findings are plan edits; none questions the spec or the split.

Severity is the rating after verification; where Codex rated higher, that is noted. Claims about
Velopack's runtime behaviour (cross-channel `apply`, environment propagation through Explorer and
`Update.exe`, exact auto-apply eligibility) come from its documentation or are unverified; nothing
was run.

## Findings

| # | Severity | Plan step | Finding | Evidence | Verified |
|---|---|---|---|---|---|
| C1 | critical | Task 6 Step 5 | The restore does not return the real install to its recorded version and ring. A successful return leaves official `1.0.0` on `win`; `ClaudeUsageTraySetup.exe --ring beta` then either does nothing (setting already `true`), changes a file that no longer matches the backup (setting absent), or reverses an explicit opt-out (setting `false`). It also does not relaunch a tray that was stopped first. | `src/ClaudeUsageTraySetupStub/InstallState.cs:98-104`; `Decision.cs:29-32`; `SetupRun.cs:64-85`; `docs/superpowers/specs/2026-09-04-beta-release-ring-design.md:69-77` | Valid |
| C2 | critical (Codex), major in effect | Task 3 Step 6, Task 4 Step 9, Task 5 Step 5 | The only release build is in Task 1. Later tasks run `cargo test` only, yet launch and package `target/release/ClaudeUsageTray.exe`. The stale Task 1 binary exits 0, which is exactly the expected result of the single-instance test, and packaged it would read as "the Rust build does not start". | plan text | Valid |
| M1 | major (Codex: critical) | Task 5 Step 1, Task 6 | No recovery procedure for an abort between mutations: the snapshot is taken a task early, the prior value of the environment variable is not recorded, a missing `settings.json` is not handled, recovery packages are fetched only after a failure. | `src/ClaudeUsageTray/Core/Settings.cs:219-242` | Valid |
| M2 | major (Codex: critical) | Task 6 | Velopack applies downloaded updates on startup by default, and a package already staged in the real install (for example `1.0.1-beta.1`) is not inventoried. The post-check's "second launch" and "shortcut starts the app" could themselves apply something. | Velopack 1.2.0 XML docs (`SetAutoApplyOnStartup`, "ON by default"); `src/ClaudeUsageTray/Program.cs:13-24` | Docs verified; eligibility on a second launch unverified |
| M3 | major (Codex: critical) | Task 6 Steps 4–5 | The official `1.0.0` that returns has no feed override and `useBetaReleases: true` is still in the file, so its launch check goes to the live GitHub feed and can stage `1.0.1-beta.1` before the post-check. | `src/ClaudeUsageTray/UpdateCheck.cs:125-131`, `:163-178`; `Program.cs:50-56` | Valid |
| M4 | major | Task 6 Step 2 | The first direction is not deterministic: with the setting already `true`, the launch check stages the Rust package before the tester opts in; saving the checkbox does not trigger a check; a check in flight can write back after the ring changed. The gate could pass with no observed opt-in. | `Program.cs:46-54`; `UpdateCheck.cs:26-36`, `:125-146`; `Tray/TrayApp.cs:747-753` | Valid |
| M5 | major | Task 6 Step 2 | Wrong label: *Update and restart* exists only in the release-notes dialog; a package packed without `--releaseNotes` shows a Yes/No box. | `Tray/TrayApp.cs:695-700`; `Tray/ReleaseNotesDialog.cs:67` | Valid |
| M6 | major | Task 5 Steps 2, 4; Task 6 Step 1 | The rehearsal build branches from `origin/main`, which is already `1.0.1-beta.1`, while the spec's gate names 1.0.0. Applying a `win` package over a `win-beta` install is unproven and contradicts the "preserve the installed channel" rule. | `origin/main:src/ClaudeUsageTray/ClaudeUsageTray.csproj:13`; `AGENTS.md` ("Local test installs") | Base valid; cross-channel apply uncertain |
| M7 | major | Task 5 Step 2, Task 6 Step 1 | The feed override fails open: an unset or invalid variable silently falls back to GitHub. Propagation of a user-scope variable to a process started by Explorer or `Update.exe` is unverified. | `UpdateCheck.cs:48`, `:77`, `:109`, `:127` (one patch point does cover all paths) | Fail-open valid; propagation uncertain |
| M8 | major | Task 2 Step 4, Task 5 Step 5 | The feed is not validated: the official index may list deltas absent from the directory, the local source has no pre-release switch, and `vpk pack` writes installer sidecars into the feed. | Velopack XML docs | Gap valid; index content unverified |
| M9 | major | Task 2 Step 2, Task 3 Step 5 | The API table misses the startup hook's auto-apply default, the `IsCurrentSet` guard, the manager constructor, and that apply takes an asset (null meaning "newest downloaded" — the wrong one for a downgrade). The spike does not say a ring change drops a staged target. | `UpdateCheck.cs:189`, `:151-161` | Valid |
| M10 | major | Task 6 post-check | "Only that key differs" is false after a .NET save, which re-serialises the whole model; the Run value is legitimately absent when `runAtStartup` is false; the Rust spike implements neither startup registration nor the uninstall hook, so their survival proves nothing about Rust. | `Core/Settings.cs:235-246`, `:273-295`; `Program.cs:33-43` | Valid |
| M11 | major | Task 3 Step 6, Task 4 Step 9 | The uninstalled shell run needs the real tray stopped (same mutex), before the go-ahead the plan promises. | `Tray/SingleInstance.cs:9-14` | Valid |
| M12 | major | Task 1 Steps 3–6 | The version resource proves neither the icon nor the manifest; `gh run list --limit 1` ties nothing to the commit; MSVC stays unproven until the branch is pushed. | plan text; `.github/workflows/release.yml:17` | Valid |
| M13 | major | Task 4, Task 6 Step 3 | The single-monitor fallback does not test mixed-DPI placement, and "a few text rows" never reaches the height cap or the scroll area. | spec, *Order of work* step 2 | Valid |
| M14 | minor (Codex: major) | roadmap | "Plan 2 may be written while plan 1 runs" contradicts "plans 2–5 are not written if the gate fails"; "passed with limitation" has no boundary. | roadmap text | Valid |
| m1 | minor | Task 4 Step 1 | The shape test cannot tell a circle from a rounded square: both cover the top-edge midpoint. | `tests/ClaudeUsageTray.Tests/IconRendererTests.cs:81-110` | Valid |
| m2 | minor | Tasks 1, 5, 7 | `artifacts/` is already ignored; the `dotnet test` expectation is brittle; `git commit -am` can miss new files and sweep in unrelated ones; `New-Item` fails on leftovers. | `.gitignore:29-31` | Valid |

Not proven by the gate as planned, to be stated in the verdict and assigned to later plans: a
persisted Rust opt-out, the same-version cross-channel move, stable-to-Rust on `win`, discovery and
pre-release filtering on the real GitHub source, delta packages, a fresh Rust install, and Rust's
uninstall hook and Run-value handling.

## Rejected

- **"The rehearsal .NET build contacts provider endpoints" as a blocker.** It is the unmodified app
  apart from the feed source and polls exactly as the installed tray already does.
- **Sandboxing the returning binary's outbound access and credential files** as a requirement of
  its own: disproportionate once the rehearsal no longer runs against the live feed.

## What was done

C1, M1–M4, M7 and M11 all stem from running the rehearsal on the developer's real install, so where
it runs was put to the project owner (a disposable Windows Sandbox, a separate Windows user, or the
real install with a stricter procedure). They chose the real install. The plan was then revised in
the commit that adds this file:

| # | What was done |
|---|---|
| C1 | End state agreed with the project owner per starting state before anything is applied; restore applies the official package for that row; `--ring beta` is no longer used; the settings backup is restored last and verified by hash. |
| C2 | Explicit release builds after the tray and after the shell checks; the packed exe's hash is compared with the built one; a positive single-instance test was added. |
| M1 | Snapshot moved to immediately before the first change; presence as well as value recorded; recovery kit downloaded in the previous task; a recovery table keyed by install state. |
| M2 | `packages` inventoried before, and in every post-check; a newer staged package stops the run; second-launch checks only when nothing is staged; the hook's auto-apply default is recorded in the API task. |
| M3 | `useBetaReleases` is set to `false` before the return, so the official build is offered nothing by the live feed; checked again after two minutes. |
| M4 | Known starting value, a "quiet start" check that nothing is staged, then tick, save, refresh as separate observed steps. |
| M5 | The Rust package is packed with release notes, so the release-notes dialog and its *Update and restart* button are the path exercised. |
| M6 | Rehearsal build branches from tag `v1.0.0`; the channel deviation is stated as deliberate; a refused bootstrap is recorded as "gate not reached". |
| M7 | The environment variable is gone: both builds read a fixed directory and fail when it is missing. Automatic restarts are observed, not helped along. |
| M8 | Packages are built in separate directories; the feed holds four files; the official index is reduced to one entry and both indexes are validated against the files. Pre-release filtering is listed as not proven. |
| M9 | Rows added to the API table; the spike keeps and applies the exact asset it staged and clears it on a ring change. |
| M10 | Comparison against checkpoints taken after each intentional save; Run-value expectation depends on `runAtStartup`; Rust hooks listed as not exercised. |
| M11 | A development switch gives the spike its own mutex so it can run beside the real tray; installed-only checks moved into the rehearsal. |
| M12 | Manifest strings and icon checked in the binary; the CI run is tied to the commit and its artifact hashed; `Cargo.lock` committed; MSVC marked pending until pushed. |
| M13 | Popup filled with 60 rows; mixed-scaling placement is "not performed" rather than passed when only one monitor is attached. |
| M14 | Roadmap wording: plan 2 may be drafted, not finalised or executed, before the gate; the one acceptable limitation is named. |
| m1 | Shape test compares a near-corner pixel. |
| m2 | Ignore rule, test expectation, staging by name and fresh directories corrected. |
