# Rust rewrite (2.0) — roadmap

**Spec:** `docs/superpowers/specs/2026-12-28-rust-rewrite-design.md`

The rewrite is too large for one implementation plan, and the later parts depend on what the two
spikes find (crate versions, API names, whether the update path works at all). It is therefore
split into five plans. Each produces something checkable on its own. Only plan 1 is written; the
others are written when their inputs exist.

| # | Plan | Spec steps | Depends on | Written |
|---|---|---|---|---|
| 1 | Spikes and the go/no-go gate | Order of work 1–2 | — | `2026-12-28-rust-rewrite-1-spikes.md` |
| 2 | `core` crate with the ported test suite | 3 | Gate passed. Needs no spike result beyond the toolchain, so a draft may be written while plan 1 runs; it is not final, and not executed, before the gate passes. | no |
| 3 | Tray app: shell, popup, settings dialog, toasts, updates | 4–8 | Plan 1 findings (pinned crates, API names), plan 2 interfaces | no |
| 4 | Setup launcher | 9 | Plan 2 (ring names only); otherwise independent of plan 3 | no |
| 5 | Two release lines, CI and release workflows, docs, parity walk, measurements, first beta | 10–11 | Plans 3 and 4 | no |

Rules that hold across all plans:

- Work happens on branch `2.0-rust`. Nothing merges to `main` before plan 5.
- Before a plan is executed with subagents, the context is cleared and the project owner says
  "start". A finished plan is not a go-ahead.
- If the gate in plan 1 fails, plans 2–5 are not finalised or executed; the finding goes to the
  project owner. The only limitation of the gate that is acceptable without their decision is the
  changed update feed of the .NET rehearsal build, which the spec allows.
- A README-versus-code difference found while porting is listed for the project owner's decision,
  never silently resolved.
