# Review: settings window height and page scrolling

- **Scope:** `c959328` (cap the window to the screen, scroll long pages), then `da4ee9a` (fix round), on `fix/status-component-links`
- **Reviewer:** Codex CLI, `gpt-6.2-astra`, reasoning effort high, read-only sandbox; findings checked against the code by the reviewing agent
- **Command:** `codex exec --sandbox read-only --cd <worktree> --model gpt-6.2-astra -c model_reasoning_effort=high`
- **Verdict:** round 1 needs fixes; round 2 approved. Codex itself asked for changes in both rounds, over findings rated lower after checking.
- **Limits:** static review, no build or test. A real wheel or touchpad, Win+Shift+Arrow and dragging between screens of different scaling have not been tried.

## Round 1 (`c959328`)

| # | Severity | Finding | Status |
|---|---|---|---|
| 1 | Important | On a scrolling page, the wheel over a selection box or number field changes the setting | Fixed in `da4ee9a` |
| 2 | Low | After a failed save, the error line can push a nearly full-height window over the bottom edge | Fixed in `da4ee9a` |
| 3 | Low (Codex: high) | A move without a drag to a shorter screen of the same scaling is not refitted | Fixed in `da4ee9a` |
| 4 | Low | The refit after a scaling change can move the window during a drag | Open, not verified at runtime |
| 5 | Low | The first click on a partly visible control can be lost when the page scrolls it into view | Accepted: standard WinForms behaviour, not verified |
| 6 | Low | Part of the sizing (grow-only, scrollbar allowance, header width) stays in `Tray/` | Accepted: works on WinForms measurements only |
| 7 | Low | Only the height is capped, not the width | Accepted: the dialog is narrow |

## Round 2 (`da4ee9a`)

| # | Severity | Finding | Status |
|---|---|---|---|
| 8 | Low | `OnAScrollingPageTheWheelScrollsAndChangesNothing` checks that the page is scrolled, not that the wheel moved it | Fixed: the test starts from the top |
