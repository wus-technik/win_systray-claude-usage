# Review: Rust rewrite plan 1, execution (task reviews)

- **Date:** 2026-12-28
- **Scope:** the commits that execute `docs/superpowers/plans/2026-12-28-rust-rewrite-1-spikes.md` on
  branch `2.0-rust`, one review per task, against the plan's task text and its global constraints.
- **Reviewer:** Codex CLI 0.180.0, model `gpt-6.2-astra`, reasoning effort `high`, read-only
  sandbox; every finding was checked against the files before it was recorded here:

  ```
  codex exec --sandbox read-only --cd <repository root> --model gpt-6.2-astra \
    -c model_reasoning_effort=high -c features.shell_snapshot=false \
    -c shell_environment_policy.experimental_use_profile=false - < prompt.txt
  ```

## Task 1: toolchain proof (`12120c7..ebfb6ac`)

**Verdict: approved.** No critical or important findings. Open by design, not defects: the MSVC
result (needs the first push of the branch) and the check of the exe icon in Explorer.

| # | Severity | Where | Finding | Verified | What was done |
|---|---|---|---|---|---|
| 1.1 | minor | `spikes/poc/build.rs:45` | The empty `default-manifest.o` is built with whichever `gcc` is first on `PATH`; that it matches the target is assumed, not stated. | Valid | Open, for the final fix wave |
| 1.2 | minor | findings, *Workarounds* | Replacing the toolchain's manifest also drops what it declared: `longPathAware` and `requestedExecutionLevel asInvoker`. The built exe has neither. | Valid | Open, for the final fix wave |
| 1.3 | minor | findings, crate table | "No features enabled yet" for `windows` is loose: its default features are on. | Valid | Open, for the final fix wave |
| 1.4 | minor | `spikes/poc/build.rs:4-19` | The manifest has no `supportedOS` block, so Windows may apply older-version compatibility behaviour. Not asked for by the plan. | Valid | Open: to be noted for the 2.0 build |
| 1.5 | minor | `.github/workflows/spike-build.yml:22` | The MSVC build links the C runtime dynamically by default, so the exe may need `VCRUNTIME140.dll` on a clean machine. | Valid: the CI artifact imports it | Recorded in the findings for the 2.0 build |

Rejected: "the rustc and GCC versions in the findings have no evidence" — both match the build machine.

Findings 1.2, 1.3 and 1.4 were fixed in the findings file with `121ac33` (Task 2, fix round 1).

## Task 2: Velopack crate API table (`ebfb6ac..426b34a`, fix `121ac33`)

**Verdict: needs fixes, then approved** after one fix round. The scoped re-review ran with effort
`medium` and found all points addressed and nothing new.

| # | Severity | Where (findings file) | Finding | Verified | What was done |
|---|---|---|---|---|---|
| 2.1 | important | row `ApplyUpdatesAndRestart` | `&info` does not compile as the asset: the check returns a `Box<UpdateInfo>`. | Valid | Fixed; the correct forms were compiled against the real crate, `&info` fails with E0277 |
| 2.2 | minor (Codex: important) | *Behaviour*, downgrade | Deletion of a staged downgrade at startup is conditional, and its errors are ignored. | Valid | Fixed |
| 2.3 | minor (Codex: important) | *Behaviour*, `download_updates` | Deleting the other packages after a download is best effort. | Valid | Fixed |
| 2.4 | minor (Codex: important) | *Missing items*, last paragraph | `Update.exe` is replaced only on a fresh download, and a failure is only logged. | Valid | Fixed |
| 2.5 | minor | uninstall hook row | No exit after the hook when `VELOPACK_DEBUG` is set. | Valid | Fixed |
| 2.6 | minor | `wait_exit_then_apply_updates` | Generic bounds missing from the signature. | Valid | Fixed |
| 2.7 | minor | error variants | The variants carry data. | Valid | Fixed |
| 2.8 | minor | `UpdateManager::new` row | An unreadable manifest also gives `NotInstalled`. | Valid | Fixed |
| 2.9 | minor | `run` row | It did not say that `run` can end the process. | Valid (found while verifying) | Fixed |

Rejected: the `MaximumDeltasBeforeFallback` default (the table is accurate) and two narrower wordings
for statements already marked as inferred.

## Task 3: update-capable Rust tray (`207d1bb..c7a1fd5`)

**Verdict: approved** (Codex asked for changes; its two "important" items did not hold up, see
below). Read against the crate sources: launching the updater and then exiting does the same as the
crate's own apply-and-restart; the event loop runs and is woken without a window; no path through the
in-memory state applies the wrong asset; no double borrow found. Check, download and apply have not
been run yet; the first run is the rehearsal. Icon, tooltip, menu and `Quit` need a person.

| # | Severity | Where | Finding | Verified | What was done |
|---|---|---|---|---|---|
| 3.1 | minor (Codex: important) | `spikes/poc/src/instance.rs:28-29` | The temporary `HSTRING` is freed before `GetLastError()` is read, which could in theory change the error code. | Valid; not seen in practice | Fixed in `3fcb52a` |
| 3.2 | minor | `spikes/poc/src/main.rs:151-154` | No log line says that the updater was launched. | Valid | Fixed in `3fcb52a` |
| 3.3 | minor | `spikes/poc/src/main.rs:96-105` | Switching the ring away and back during a check accepts the earlier result. | Behaviour confirmed; not a defect, the asset belongs to the current ring | None |
| 3.4 | minor | `spikes/poc/src/update.rs:14`, `main.rs:84` | Panics when `LOCALAPPDATA` is unset or no thread can be started. | Valid, not realistic | None, throwaway code |

Rejected: "the plan returns to official 1.0.0 instead of the rehearsal version" — caused by a wrong
statement in the review prompt; the plan does this on purpose.

## Task 4: shell checks (`0f2a758..1ff0fb0`, fix `6d7b719` and `b282ee8`)

**Verdict: needs fixes, then approved** after one fix round. The update path is unchanged apart from
one log line. The re-review (effort `medium`) checked the fix from source only: the second placement
and the focus fallback have not run, and everything visible still needs a person.

| # | Severity | Where | Finding | Verified | What was done |
|---|---|---|---|---|---|
| 4.1 | important | `spikes/poc/src/popup.rs`, `activate` | On a monitor with another scale, winit sizes the popup before moving it and Windows rescales it, so it ends up too large and misplaced. | Valid, from crate source | Fixed: the rectangle is applied again once the window exists |
| 4.2 | important | `spikes/poc/src/popup.rs`, `activate` | A popup that never gets the focus cannot close by losing it and stays on top. | Valid; seen twice in a probe run | Fixed: falls back to winit's `focus_window()` and logs the outcome |
| 4.3 | important | findings, *Shell* | Four statements claimed more than was observed or named the wrong edge. | Valid | Reworded |
| 4.4 | minor | `spikes/poc/src/main.rs:195-200` | The 300 ms guard also swallows a separate icon click made right after a click elsewhere. | Valid | Deferred |
| 4.5 | minor | `spikes/poc/src/popup.rs`, `place` | With the cursor in mid-screen the popup covers it. | Valid; not expected at the taskbar | Deferred |
| 4.6 | minor | `spikes/poc/src/main.rs` | A double-click on an icon opens and closes the popup. | From reading, not run | Deferred |
| 4.7 | minor | `spikes/poc/src/toast.rs` | Toasts stay in Action Center after `Quit`; clicking a stale one may start the installed app. | Valid | Handled in the rehearsal: dismissed before direction 2 |
| 4.8 | minor | findings, *Toolchain* | Two statements about the GNU build and its size were stale. | Valid | Fixed |
| 4.9 | minor | findings, *Shell* | "Gets the foreground by sending a synthetic ALT key press" overstates it: winit checks neither result. The clamping row's last words are unexplained. | Valid | Fixed in the findings |

Rejected: "keeping only five toasts loses clicks" as a high finding — it needs a sixth toast.

## Task 5: rehearsal packages, feed and recovery kit (`c7cbe42..1bd352d`, `3dad776` on the local rehearsal branch)

**Verdict: needs fixes** in the plan's recovery text; the artifacts themselves passed. Checked
directly: the feed's four files against both indexes, the recovery kit against the published digests,
both package manifests, and the exe inside the Rust package. From source, not run: the .NET rehearsal
build cannot reach GitHub for updates, is offered exactly `2.0.0-alpha.1` with beta releases on and
nothing with them off, and the Rust build is offered `1.0.0` as a downgrade.

| # | Severity | Where | Finding | Verified | What was done |
|---|---|---|---|---|---|
| 5.1 | important | plan, Task 6 recovery table and Step 9 | A normal launch applies the newest cached package, even with the feed removed. After an aborted direction 1 the next start would install the Rust build; a restore could be undone the same way. | Valid, from Velopack 1.2.0 source | Plan: newer packages are moved out of `packages\` before every manual relaunch; manual applies use `--norestart` |
| 5.2 | minor (Codex: important) | plan, recovery table | Both `Setup.exe` files are `1.0.0`, one version short of a newer agreed end state. | Valid | Plan: continue with Step 9 after a fallback |
| 5.3 | minor (Codex: important) | plan, Steps 3 and 9 | `Update.exe` deletes the package it is given when it cannot read it. | Valid | Plan: apply a hash-checked copy |
| 5.4 | minor (Codex: important) | plan, recovery table | Wrong location for the updater's log. | Valid | Corrected |
| 5.5 | minor | findings, *Preparation* | The .NET package was published before its commit was made. | Valid | Reworded |

**Re-review of the recovery text (`1bd352d..d45df41`):** 5.1 to 5.5 addressed. Walking the whole
procedure, with an abort at each step, gave five new points, all fixed in the plan:

| # | Severity | Finding | Verified |
|---|---|---|---|
| 5.6 | important | PowerShell's `&` does not wait for `Update.exe`, so cleanup and relaunch could run during the swap. Now started with `-Wait`, with exit code, version and channel checked, and an absolute path. | Valid |
| 5.7 | minor (Codex: important) | During an abort the Rust package stays staged while the owner is being asked. Now the app is stopped and newer packages are moved out first. | Valid |
| 5.8 | minor | The row for the .NET rehearsal build forced an uninstall, although the updater can apply a lower version. | Valid |
| 5.9 | minor | The uninstaller deletes the directory seconds after it returns, and needs a readable manifest. | Valid |
| 5.10 | minor (Codex: important) | Fallback launches could stage from the live feed. Now the setting is turned off first and `Setup.exe` runs silently. | Valid |

**Second re-review (`d45df41..b427110`): approved.** 5.6 to 5.10 addressed. Five more minor points
(Codex rated the first three important; none can lose data, and each sits on a fallback path) were
added to the plan as single sentences and not reviewed again: wait for the silent `Setup.exe`; the
recovery table applies only from Step 3; wait for a running `Update.exe` before an abort; what to do
when a tool call times out during an apply; name the package for an end state of `1.0.0`.

## Task 5b: the rehearsal re-based on 1.0.2 (`ee3562b..8cb57c3`, `3157b69` on a local rehearsal branch)

The first rehearsal build came from 1.0.0, whose settings dialog crashes when a status page lists 32 or
more components. It was rebuilt from `v1.0.2-beta.1`, and official `1.0.2` became the stable baseline.

- **Model and command:** `gpt-6.2-astra`, reasoning effort high, `codex exec --sandbox read-only`
- **Verdict: needs fixes** in Step 9. Version and channel comparisons, package hashes, paths and feed
  contents were checked and agree. Nothing was run.

| # | Severity | Where | Finding | Verified | What was done |
|---|---|---|---|---|---|
| 5b.1 | important | plan, Task 6 Step 9 | If the last apply (`1.0.2` again, on `win-beta`) is refused, no way to the agreed end state is written down. | Valid | Plan: the owner chooses between reinstalling from the `win-beta` `Setup.exe` and staying on `win` |
| 5b.2 | minor (Codex: important) | plan, recovery table | A refused bootstrap leaves the original version, not the agreed end state. | Valid | Stated in the row |
| 5b.3 | minor | plan, Steps 2 and 3 | The running app could stage `1.0.2` after `packages\` was checked. | Valid, harmless | Listed again after the stop |
| 5b.4 | minor | plan, Step 7 | Single instance was not checked after direction 2, although the spec asks for it. | Valid | Added |
| 5b.5 | minor | design spec, *Order of work* 1 | "Cannot step down a version" contradicts the recovery procedure. | Valid | Removed |
| 5b.6 | minor | plan, Step 1 | No check that `1.0.2` is still the newest release. | Valid | Added |

**Re-review (`8cb57c3..cd6cae0`): needs fixes.** 5b.1 to 5b.6 addressed. New points, all fixed in the plan
with the reviewer's wording and not reviewed again:

| # | Severity | Finding | Verified |
|---|---|---|---|
| 5b.7 | important | The shared apply instructions relaunch the app, in Step 9 before the settings are restored; with beta releases off on a `win-beta` install it would stage the stable package. Now Step 9 has one relaunch, after the restore. | Valid |
| 5b.8 | minor (Codex: important) | Ticking the beta setting was asked for while the app is stopped. | Valid |
| 5b.9 | minor | Step 9 did not cover a failing exit code with the right version and channel. | Valid |
| 5b.10 | minor | The recovery row for `1.0.2` on `win` described restore and relaunch twice. | Valid |
| 5b.11 | minor | No check for the case without an earlier settings file. | Valid |

## Final review (`12120c7..f248e16`)

- **Model and command:** `gpt-6.2-astra`, reasoning effort high, `codex exec --sandbox read-only`; each finding checked
  against logs and source by the reviewing agent
- **Verdict: needs fixes**, in the findings text only. The bootstrap and both update directions stand.

| # | Severity | Finding | What was done |
|---|---|---|---|
| F.1 | important | "Checked right after the setting was saved" is wrong: saving starts no check, refresh did. | Removed |
| F.2 | important | The crate ending the process on apply was not rehearsed; the spike ends itself. | Corrected |
| F.3 | important (Codex: high) | "Passed" overstates the shell line, and some shortfalls were not named. | Now "not fully passed", with the list; the project owner decides on deferring |
| F.4 | important (Codex: high) | The proposal for updates behind a proxy leaves out what an own `UpdateSource` has to cover. | Added |
| F.5 | minor | Outdated "never run" statements, missing size numbers, memory comparison without its caveat, window handle, uninstall entry, failed wait for the old process. | Corrected |
| F.6 | minor | `spike-build.yml` has no `permissions` block. | `contents: read` added |
| F.7 | minor | Deferred 4.4 to 4.6 were not in the findings. 1.1 concerns only the GNU manifest workaround. | Added for plan 3; 1.1 goes to plan 2 |

Rejected: "shell failed" (nothing showed Slint or `tray-icon` unable to do something).
