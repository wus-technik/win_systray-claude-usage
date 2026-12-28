# Review: Rust rewrite (2.0) design

- **Date:** 2026-12-28
- **Scope:** `docs/superpowers/specs/2026-12-28-rust-rewrite-design.md` at commit `a20c7a1` on branch
  `2.0-rust`, checked against the repository (`AGENTS.md`, `README.md`, `src/`, `tests/`, `build/`,
  `.github/workflows/`, the existing design docs). A spec review; no implementation exists yet.
- **Out of scope by decision:** Rust, Slint, feature parity with 1.0.0, a UI that may look
  different, 2.0 staying on the beta ring until promoted.
- **Reviewer:** Codex CLI 0.180.0, model `gpt-6.2-astra`, reasoning effort `xhigh`, read-only
  sandbox, no network:

  ```
  codex exec --sandbox read-only --cd <repository root> --model gpt-6.2-astra \
    -c model_reasoning_effort=xhigh -c features.shell_snapshot=false \
    -c shell_environment_policy.experimental_use_profile=false - < prompt.txt
  ```

- **Verdict:** Codex: *not ready*. After checking each finding against the repository: *ready after
  fixes*. No finding touches the decided points. All fixes were made in the design document in the
  commit that adds this file; two points were turned into open decisions for the project owner.

Severity is Codex's. "Checked" says what was verified in the repository independently of Codex.
Claims about Slint, `tray-icon`, the `velopack` Rust crate, WinRT from Rust and HTTP crates are
external knowledge that neither Codex nor the verification confirmed; the design now routes them
through the two spikes.

## Findings

| # | Severity | Finding | Evidence | Checked | What was done |
|---|---|---|---|---|---|
| 1 | critical | The update client takes the newest ten GitHub releases and filters afterwards. Ten consecutive 2.0 betas hide the newest 1.x stable from a user returning to stable; enough 1.x releases hide the newest beta. | `docs/superpowers/specs/2026-09-04-beta-release-ring-design.md:30-43`, `:99-103`; `src/ClaudeUsageTray/Core/UpdateRing.cs:51-58`; `src/ClaudeUsageTray/UpdateCheck.cs:172-178` | Valid; follows from the behaviour the ring design doc records. The Rust crate's window is unverified. | Added a pre-publish window guard to both release workflows and a remedy rule; the crate's window is checked in the first spike. |
| 2 | critical | The update-path spike used `Update.exe apply`, which bypasses feed, ring selection, download and staging, and cannot step down a version; a tray with only an icon and Quit cannot request the downgrade either. The gate could pass or fail for the wrong reason. | `AGENTS.md:149-150`; `src/ClaudeUsageTray/UpdateCheck.cs:125-178`; `src/ClaudeUsageTray/Program.cs:12-53` | Valid. | Step 1 rewritten as a feed rehearsal in both directions against a private feed, with a post-check list; manual apply kept only as a packaging smoke check. |
| 3 | major | Publishing is not atomic and the "latest" assertion runs before the upload; a failure in between leaves a stable release without its mirror. | `.github/workflows/release.yml:69-80`, `:142-181`; `src/ClaudeUsageTraySetupStub/ResolvedBuild.cs:9-15` | Valid, but existing behaviour, not introduced by the two lines; rated minor here. | Design now requires betas to be uploaded as pre-releases and a post-publish check of tag, flag and assets. Atomic publishing was not added. |
| 4 | major | Moving the `setup-stub.yml` push trigger does not give `1.x` exclusive ownership: manual dispatch is unrestricted, the upload clobbers, the release target is hardcoded to `main`, and `ci.yml` has push CI for `main` only. | `.github/workflows/setup-stub.yml:6-14`, `:71`, `:82`; `.github/workflows/ci.yml:3-7` | Valid. | Per-branch edits specified: trigger and target on `1.x`, publish job disabled on `main` for push and dispatch, `1.x` added to CI push branches, promotion order stated. |
| 5 | major | The delta policy contradicted itself (optional in one place, forbidden across majors in another) and the baseline download has no version filter; a mirror's release index could carry entries of the other major. | `.github/workflows/release.yml:98-122`, `:134-139` | Valid. | One rule: highest strictly lower version of the same major on the exact channel, otherwise full-only, clean pack directory, index checked. The "may skip" and "left to the builder" wording removed. |
| 6 | major | The updater contract omitted calls `UpdateCheck` relies on (installed state, current version, a package staged in an earlier session, target version, release notes, applying a staged package). A ring change can be overwritten by a check already in flight. | `src/ClaudeUsageTray/UpdateCheck.cs:26-37`, `:87-98`, `:125-161` | API gap valid. The race is a plausible reading of existing 1.x code; not reproduced. | Calls added to the "not yet checked" list for the first spike. 2.0 ties a staged package to the ring in force and guards the late write. |
| 7 | major | The settings claims were wrong about 1.x: a wrong JSON type resets the whole file, saving drops unknown keys and unknown status-source IDs, and the launcher's single-key edit is a different contract. "A round trip loses nothing" is not true of 1.0.0. | `src/ClaudeUsageTray/Core/Settings.cs:209-242`, `:246-295`; `tests/ClaudeUsageTray.Tests/SettingsTests.cs:239-243`; `src/ClaudeUsageTraySetupStub/SettingsEdit.cs:20-55` | Dropped keys and IDs valid; whole-file reset read from the code, no test run. | Settings section rewritten as two contracts pinned by shared JSON fixtures generated from 1.0.0. |
| 8 | major | The weekly-reset value typed in the settings dialog is never copied onto the live settings in 1.0.0, so README parity and code parity disagree. | `src/ClaudeUsageTray/Tray/TrayApp.cs:739-749`; `src/ClaudeUsageTray/Tray/SettingsDialog.cs:815-817`; `README.md:226-231` | Valid; no assignment to the live `WeeklyResetAnchor` exists anywhere in `src`. A real 1.0.0 defect independent of the rewrite. | Recorded in the design as an open decision for the project owner, with a proposal. |
| 9 | major | Timers, the HTTP timeout, the watcher target and the Codex scheduler parameters live in `TrayApp`, not in the schedulers; the design also never named the Claude Desktop history source, source selection or `CODEX_HOME`. | `src/ClaudeUsageTray/Tray/TrayApp.cs:12-48`, `:98-129`; `Core/DesktopHistoryPath.cs`; `Core/SourceSelection.cs`; `Core/Codex/CodexPath.cs` | Valid. | New section "Sources, triggers and timeouts"; goals name all sources; untested orchestration moves into `core` with event-sequence tests. |
| 10 | major | Slint and tray integration risk was deferred until after the bulk port; the popup position was misdescribed. | `src/ClaudeUsageTray/Tray/TrayApp.cs:580-616`, `:641-656`; `src/ClaudeUsageTray/Tray/UsagePopup.cs:129-148`, `:313-330`; `src/ClaudeUsageTray/Tray/IconRenderer.cs:12-16`, `:78-94` | Ordering critique sound; toolkit behaviour unverified. | Second early spike added (step 2); popup wording corrected. |
| 11 | major | The toast contract lacked its lifetime and housekeeping rules. | `src/ClaudeUsageTray/Core/AppInfo.cs:26`; `src/ClaudeUsageTray/Tray/ToastPresenter.cs:27-69`, `:86-130`; `docs/superpowers/specs/2026-09-05-desktop-notifications-design.md:352-369` | Identity valid; the rest read in part. | Notifications section expanded; identity value added to the contracts table; Action Center click added to the checklist. |
| 12 | major | Proxy and certificate parity had no acceptance condition; three transports with different timeouts. | `src/ClaudeUsageTray/Tray/TrayApp.cs:22`; `src/ClaudeUsageTraySetupStub/Program.cs:32-42` | Tray timeout valid; crate behaviour unverified. | Acceptance conditions added per transport. PAC support recorded as an open decision for the project owner. |
| 13 | major | Local GNU builds plus MSVC unit tests do not prove the shipped binaries; the launcher attached to beta releases bypassed its smoke test and size guard. | `.github/workflows/setup-stub.yml:46-58`; `src/ClaudeUsageTraySetupStub/app.manifest` | Valid. | Smoke test and size guard carried into `release.yml`; parity walk and measurements moved to CI-built MSVC artifacts; both targets built in the first spike. |
| 14 | major | "735 test cases" counted methods, not cases (about 980 with data rows; launcher 114 methods), and a ported suite is not a sufficient completion criterion: some UI tests assert focus, default buttons, visibility and failed-save handling, and `Program`, `TrayApp` and `UpdateCheck` have no tests. | `tests/ClaudeUsageTray.Tests`, `tests/ClaudeUsageTraySetupStub.Tests` | Valid; counts reproduced. | Counts corrected; every tested UI behaviour needs a component test or a checklist line; untested orchestration listed explicitly. |
| 15 | minor | "No placeholder rows" and the log contracts were too coarse: a missing standard window shows a "no data" line; `fetch.log` rotates, `setup.log` does not. | `src/ClaudeUsageTray/Core/FetchLog.cs:17-48`; `src/ClaudeUsageTraySetupStub/SetupLog.cs:7-18`; `src/ClaudeUsageTray/Tray/UsagePopup.cs:85-91` | Paths and formats valid; rotation and "no data" read from the code. | Added to the contracts. |
| 16 | minor | `release-ring.ps1` and `changelog-section.ps1` take the version as a parameter and never read the csproj; two tagged branches need a changelog rule. | `build/release-ring.ps1:14-30`; `build/changelog-section.ps1:12-44`; `.github/workflows/release.yml:24-47` | Valid. | Build section corrected (only the callers change); changelog and fix-porting rule added. |
| 17 | minor | Removing the .NET tree breaks the pack step's icon path; hand-written notices, the portable zip, the stats workflow and the launcher's exit mapping were unspecified. | `.github/workflows/release.yml:138`; `build/download-stats.ps1:21-41`; `src/ClaudeUsageTraySetupStub/SetupRun.cs:144-149` | Icon path, stats script and exit mapping valid; notices and zip plausible. | Release-asset row and exit mapping added to the contracts; icon relocation, notices and stats workflow added to the build section. |

No finding was rejected. Spot checks found no invented paths or line references.

## Open after this review

- The weekly-reset defect (finding 8): how 2.0 behaves, and whether 1.x gets the fix.
- PAC proxy support (finding 12): whether it is required.
- Atomic publishing (finding 3) was not added; it is existing behaviour.
