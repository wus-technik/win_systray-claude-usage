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
| `windows` | 0.101.0 | Win32 API, no features enabled yet |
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
- **No XML declaration in the manifest.** `winresource` indents each manifest line it writes into the
  `.rc` file, which would leave whitespace in front of `<?xml`.
- `windres` must be on `PATH` for the GNU build.

## Velopack crate API

## Update rehearsal

## Shell

## Not proven by this gate

## Verdict
