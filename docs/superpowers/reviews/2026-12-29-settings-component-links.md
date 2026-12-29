# Review: Settings crash with 32 or more status components

- **Scope:** commit `2455ed5` on `fix/status-component-links`, on top of `1.0.1-beta.1`
- **Reviewer:** Codex CLI, `gpt-6.2-astra`, reasoning effort high, read-only sandbox; findings checked against the code and the WinForms source by the reviewing agent
- **Command:** `codex exec --sandbox read-only --cd <worktree> --model gpt-6.2-astra -c model_reasoning_effort=high`
- **Codex verdict:** changes requested (finding 1). **Verdict after checking:** approved, no Critical or Important finding
- **Limits:** the review ran no build or test. Codex worked from the diff and files fetched from GitHub, not from the worktree. Screen estimates are scaled from the implementer's measured 650 px for 36 made-up names.

## Findings

| # | Severity | Where | Finding | Verdict | Status |
|---|---|---|---|---|---|
| 1 | Medium (Codex: high) | `src/ClaudeUsageTray/Tray/SettingsDialog.cs:239-253` | The tallest page sets the dialog height, with no screen cap and no scrolling. With 36 names, Save is probably off-screen at 1366x768 and 125 %; 1080p at 150 % fits narrowly. The sizing code is older than this commit, but long lists crashed before they could reach it. | Confirmed | Fixed: the window is capped to the working area and a page that does not fit scrolls |
| 2 | Low (Codex: medium) | `src/ClaudeUsageTray/Core/ComponentHint.cs:37` | `LinkLabel` counts text elements, the code counts UTF-16 units. A name with an emoji or combining character shifts the click targets after it. Older than this commit. | Confirmed | Open |
| 3 | Low | `tests/ClaudeUsageTray.Tests/SettingsDialogTests.cs`, `LongComponentNamesStayInsideThePage` | The test cannot detect a dialog taller than the screen. | Confirmed | Fixed: the test now opens on a small working area and checks the dialog height |

## Confirmed without findings

- No input exceeds the limit: at most 30 links, so at most 31 ranges per label.
- Every name is kept, in order, for 0, 1, 30, 31, 36 and 100 names.
- No regression for lists of up to 30 names: text, wrapping width, margins, tab order, disabling and disposal.
- `UseMnemonic = false` is correct, because the names come from the payload.
- The changelog entry is accurate and in the right place.
