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
| 1.5 | minor | `.github/workflows/spike-build.yml:22` | The MSVC build links the C runtime dynamically by default, so the exe may need `VCRUNTIME140.dll` on a clean machine. | Not tested | Open: to be checked on the CI artifact |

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
