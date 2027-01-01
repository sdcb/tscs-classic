<img src="https://raw.githubusercontent.com/sdcb/tscs-classic/main/assets/icon-512.png" width="64" align="right" alt="tsc# icon">

# tsc# [![CI](https://github.com/sdcb/tscs-classic/actions/workflows/ci.yml/badge.svg)](https://github.com/sdcb/tscs-classic/actions/workflows/ci.yml) [![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE) [![.NET 11](https://img.shields.io/badge/.NET-11-512BD4.svg)](global.json) [![Status: v0.7.0 preview](https://img.shields.io/badge/status-v0.7.0%20preview-orange.svg)](https://github.com/sdcb/tscs-classic/releases)

An independent TypeScript compiler written in C# on .NET, published as Native AOT executables.

## Overview

tsc# (`tscs`) is a from-scratch C# implementation of the TypeScript compiler targeting
.NET 11. It aims to behave like the pinned `microsoft/typescript-go` compiler while exploring how
close a .NET Native AOT implementation can get to the practical compiler performance frontier.

The project is **early-stage (v0.7.0 preview)**. It is useful today for experimenting with a
native .NET TypeScript compiler, running its parser/checker/emitter, and reproducing its
differential verification workflow. It is not yet a drop-in replacement for `tsc`.

This repository is the **Classic** line (`sdcb/tscs-classic`). Classic is the original
implementation; the new `sdcb/tscs` is an independent project restarted from `typescript-go`.

## What works

- **Parsing** — TypeScript and TSX syntax, templates, regex rescanning, decorators, classes,
  enums, namespaces, ambient modules, binding patterns, import/export forms, and modern syntax;
  parser recursion guards for deeply nested input.
- **Modules and projects** — multi-file module graph and binder, relative `.js`-to-`.ts` mapping,
  `node_modules` resolution (`types`, `typings`, `exports`, `imports` conditions), `tsconfig`
  `baseUrl`/`paths`, recursive `extends`, `${configDir}`, `include`/`exclude`, `outDir`,
  `declarationDir`, `rootDir`, and JSONC parsing.
- **Type checking** — structural typing for interfaces, classes, aliases and generic constraints;
  unions/intersections, control-flow narrowing, overloads, mapped/conditional/template-literal
  types, utility types, and `tsgo 7.1`-style exit-code conventions.
- **Emit** — JavaScript (including CommonJS/ESM interop and downlevel transforms), declaration
  files, declaration maps, and V3 source maps.
- **Watch** — `tscs -w/--watch [-p <project-or-tsconfig>]` watches one tsconfig project in-process,
  writes only changed emit bytes (retaining stale outputs), and offers diagnostics-only
  `--watch --noEmit --incremental-local` as an explicit fail-closed experiment; there is no
  `.tsbuildinfo` or tsc `--incremental`.
- **Compiler inputs** — 108 embedded standard-library declaration files and a generated catalog
  of 2,130 diagnostic templates from the pinned upstream.
- **Distribution** — one `tscs` command-line compiler; Native AOT executables for Windows,
  Linux and macOS; `Sdcb.TypeScriptCS.Core` /
  `Sdcb.TypeScriptCS.Cli` packages attached to GitHub Releases. Independent tooling, including
  `tscs-lsp`, is source-built only.

## Verification snapshot

Correctness is measured against a **pinned oracle**, not against evolving upstream releases:

- `microsoft/typescript-go` commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
- TypeScript submodule commit `5848bc5157b22ff7f4e3369f4645a514a433b15f`
- Frozen manifests, baselines and expected outputs are never relaxed to make a change pass.

### v0.7.0 validation summary

The table compares the historical `v0.6.0` baseline with local source validation through
`j03-a6` (gate HEAD `001639d`, [Experiment 0329](docs/history/experiments/0329-day0101-j03-anchor-a6-mem-robust-gate.md));
see the [v0.7.0 release notes](docs/releases/v0.7.0.md) for scope and installation. These are
pre-bump local source-validation results, not checks of a downloaded archive or of the bumped
`0.7.0` binaries.

| Check | v0.6.0 (historical) | v0.7.0 local validation (j03-a6) |
| --- | ---: | ---: |
| Unit tests | 4,725 | 4,945 |
| TypeNeg diagnostic keys (60 cases) | 59/60 | 60/60 Go diagnostic-key exact (not full text) |
| Blind105 pass/fail/skip; raw stdout | 76/13/16; 83/89 | 77/12/16; 86/89 |
| Official949 pass/fail/skip; raw stdout | 754/65/130; 819/819 | 754/65/130; 819/819 |
| Vue / Hono residual diagnostics | 23 / 31 | 17 / 28 |
| Byte-identical emitted artifacts | 922/922 | 922/922 |

Strict counts are pass/fail/skip; raw stdout excludes skipped cases. Through `j03-a6`, TypeNeg
matches fixed Go's diagnostic keys on all 60 cases (not full diagnostic error text) while the
frozen reference remains 59/60 (`056`); Official949 is unchanged with 65 discrepancies despite
819/819 raw matches; Blind105 retains 12 failures, 16 skips and 3 executed raw-stdout mismatches.
Vue and Hono are frozen real-project checks;
routing-controllers and ts-essentials remain at zero residual diagnostics. Through `j03-a6` the
compiler adds scanner/parser crash and recovery fixes, Watch/LSP hardening and document symbols,
type-relation and control-flow improvements, derived method return inference, library query-key
and local-reuse fixes, and replay gains (`ky` 6→0, `react-hook-form` 27→26; 922/922 direct-Go
plus 182 replay files = **1,104** byte-identical artifacts). Bounded Native AOT Zod validation
remains **9/9** correctness-only cases under **1536 MiB process and Job limits / 40 s**; it is
not full Zod coverage. The fixed independent blind100 audit is **68 pass / 28 fail / 4 skip**
with 0 crashes/invalid outputs and 0 improvements versus the expected at-least-3 target at
`j03-a6`. `tscs-lsp` remains source-built only, and `tscs --watch` remains a one-project
changed-byte emitter without `tsc --incremental`, `--build` or `.tsbuildinfo`.

#### Historical `v0.6.0` validation summary

The previously published `v0.6.0` baseline compared the historical `v0.5.0` release with local
validation of `v0.6.0`; see the historical [v0.6.0 release notes](docs/releases/v0.6.0.md).
These are preserved local source-validation results, not checks of a downloaded archive.

| Check | v0.5.0 (historical) | v0.6.0 local validation (historical) |
| --- | ---: | ---: |
| Unit tests | 4,487 | 4,725 |
| TypeNeg (60 cases) | not reported | 59/60 |
| Blind105 pass/fail/skip; raw stdout | 66/23/16; 73/89 | 76/13/16; 83/89 |
| Official949 pass/fail/skip; raw stdout | 754/65/130; 819/819 | 754/65/130; 819/819 |
| Vue / Hono residual diagnostics | 42 / 45 | 23 / 31 |
| Byte-identical emitted artifacts | 922/922 | 922/922 |

The historical `v0.6.0` snapshot had 13 Blind105 failures and 6 raw mismatches, 65 Official949
discrepancies despite 819/819 raw matches, and bounded Native AOT Zod **9/9** under
**1536 MiB / 40 s** (worst peaks **845.0 MiB process / 846.3 MiB Job**). Its release added
diagnostics-only Vue local reuse and broader type-relation/control-flow checks across generic
`this`, augmentation provenance, mapped/template-literal/lazy interface types, narrowing,
`for...in`, string-like `+`, assertions and loaded-library interfaces.

Detailed validation, retained failures and historical snapshots are indexed in
[`docs/history/index.md`](docs/history/index.md) and [STATE.md](STATE.md). The curated, held-out,
VSCode and robustness results in the `v0.4.0` release notes remain historical v0.4.0 evidence and
were not rerun or relabeled here.

## Historical `v0.4.0` performance snapshot

The `v0.3.1` absolute Go comparison is retained as historical data in
[Experiment 0018](docs/history/experiments/0018-tscs-structural-performance-sprint.md). On the
pinned benchmark host, the `v0.4.0` release was checked with a detached bidirectional
A/B against `74cf97b` (7 warmups / 15 samples per direction; 38.78 s; all four output
fingerprints matched):

| Workload | Forward ratio | Reverse-folded ratio | Bidirectional geometric mean |
| --- | ---: | ---: | ---: |
| `version` | 1.025× | 0.999× | 1.012× (+1.20%; mixed) |
| `medium` | 1.014× | 1.027× | 1.021× (+2.05%) |
| `declarations` | 1.037× | 1.032× | 1.034× (+3.45%) |
| `huge-file` | 1.043× | 1.096× | 1.070× (+6.95%) |

`medium`, `declarations` and `huge-file` are consistently slower relative to that baseline, so
the performance hold stays in place. Neither `v0.5.0`, `v0.6.0` nor `v0.7.0`
claims a performance result. This preview neither replaces the historical baseline above nor
claims a performance pass or speedup.

## Branding and legacy names

The project brand is **tsc#**. Starting with `v0.3.0`, release archives, executables and the
`.NET tool` command use `tscs` (`tscs.exe` on Windows, `tscs` elsewhere; archive prefix `tscs-`).
The repository is now **`sdcb/tscs-classic`** (the **Classic** line). Classic is the original
implementation; the new `sdcb/tscs` is an independent project restarted from `typescript-go`. The
`v0.7.0` preview keeps the original `tscs` binary and archive names and package IDs:
`Sdcb.TypeScriptCS.Core` and `Sdcb.TypeScriptCS.Cli`. The historical `v0.2.0` release retains the
`tsc-cs` names.

## Install and use

### Standalone Native AOT executables

Download the `v0.7.0` archive for your platform from
[Releases](https://github.com/sdcb/tscs-classic/releases):

| Platform | Asset |
| --- | --- |
| Windows x64 / x86 / Arm64 | `tscs-0.7.0-win-x64.zip`, `tscs-0.7.0-win-x86.zip`, `tscs-0.7.0-win-arm64.zip` |
| Linux x64 / Arm64 | `tscs-0.7.0-linux-x64.zip`, `tscs-0.7.0-linux-arm64.zip` |
| macOS x64 / Apple silicon | `tscs-0.7.0-osx-x64.zip`, `tscs-0.7.0-osx-arm64.zip` |

Each archive extracts to a versioned folder containing the executable (`tscs.exe` on Windows,
`tscs` elsewhere), `LICENSE`, `THIRD_PARTY_NOTICES.md`, and a short `README.txt`. Verify downloads
with the attached `SHA256SUMS.txt`. The executables are self-contained and do not require the
.NET runtime. They are unsigned; Windows SmartScreen or macOS Gatekeeper may warn on first launch.

From inside the extracted directory, invoke the executable explicitly. In Windows PowerShell:

```powershell
.\tscs.exe --version
.\tscs.exe -p tsconfig.json
.\tscs.exe src/index.ts --outDir dist
.\tscs.exe -p tsconfig.json --noEmit
```

In a Linux or macOS shell:

```bash
./tscs --version
./tscs -p tsconfig.json
./tscs src/index.ts --outDir dist
./tscs -p tsconfig.json --noEmit
```

### .NET tool and class library packages

`Sdcb.TypeScriptCS.Core` and `Sdcb.TypeScriptCS.Cli` are NuGet packages distributed as release
assets on GitHub Releases and are **not published to nuget.org**. Download
`Sdcb.TypeScriptCS.Core.0.7.0.nupkg` and `Sdcb.TypeScriptCS.Cli.0.7.0.nupkg` (plus their symbol
packages) into a local `packages` folder and use that folder as a package source.

From the directory containing `./packages`, install the CLI as a local .NET tool:

```powershell
dotnet tool install --tool-path ./tools --add-source ./packages Sdcb.TypeScriptCS.Cli --version 0.7.0
.\tools\tscs.exe --version
```

On Linux or macOS, run `./tools/tscs --version` after installation. To add the compiler core
library (parser/AST, checker and emitters), run the following in the consuming project directory
and adjust `../packages` to the folder containing the downloaded `.nupkg` files:

```powershell
dotnet add package Sdcb.TypeScriptCS.Core --source ../packages --version 0.7.0
```

The `.NET tool` package and `Sdcb.TypeScriptCS.Core` target `net11.0` and require the .NET 11
runtime. The NuGet API surface is a preview and may change between releases.

### LINQPad samples

`Sdcb.TypeScriptCS.Core` ships runnable LINQPad 9 C# program queries in the package root under
`linqpad-samples/` (source: [`src/TypeScriptCS.Core/linqpad-samples`](src/TypeScriptCS.Core/linqpad-samples)).
The package carries the `linqpad-samples` NuGet tag, so free LINQPad editions can list them in the
NuGet package's Samples tree when the package is available from a configured NuGet source. If it
is not already available from your configured sources, add the folder containing the downloaded
`.nupkg` as a local NuGet source in LINQPad, and run it under a .NET 11 runtime (for example,
`lprun9 -fx=11.0`). The queries set `Prerelease="true"` so they resolve preview packages as well
as later stable releases.

- `quick-start.linq` — create, load, check and emit a minimal two-file TypeScript project.
- `parse-and-diagnostics.linq` — inspect a syntax tree and parser diagnostic ranges in memory.
- `tsconfig-inspector.linq` — inspect merged options, `files`/`include`/`exclude`, and config diagnostics.
- `emit-javascript-and-types.linq` — compare modern ESM output (JavaScript, declarations, source map)
  with an ES2017 CommonJS build.
- `compiler-timings.linq` — inspect `CompilationPhaseTimings` and `CompilationWorkMetrics` for a
  generated 16-module chain plus an entry module.
- `bundled-standard-library.linq` — browse the 108 embedded standard-library declarations and read one.

## Build from source

Requirements: [.NET SDK 11.0.101](https://dotnet.microsoft.com/) (pinned in `global.json`). Building
Native AOT executables additionally requires the platform C toolchain (MSVC on Windows, clang on
Linux, Xcode command line tools on macOS).

```bash
dotnet build TypeScriptCS.slnx -c Release
dotnet test TypeScriptCS.slnx -c Release --blame-hang-timeout 30s

# Native AOT publish for a specific runtime identifier
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r linux-x64 \
  -p:PublishAot=true --self-contained true -o artifacts/publish/linux-x64

# Packages
dotnet pack src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -o artifacts/packages
dotnet pack src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -o artifacts/packages
```

On Windows, `pwsh ./eng/verify.ps1 -PublishAot` runs tests, conformance self-checks, a Native AOT
publish and a smoke check. Differential benchmarking and conformance runs additionally need
Go 1.26.3 to build the pinned oracle (`pwsh ./eng/bootstrap-oracle.ps1`, `pwsh ./eng/benchmark.ps1`,
`pwsh ./eng/conformance.ps1`); the oracle scripts currently target Windows x64. Build and test
work on Windows, Linux and macOS.

The `v0.7.0` `tscs` CLI includes the narrow single-project watch mode documented below. The
packages and release archives do not include the standalone hosts under `tools/`; in particular,
`tscs-lsp` is source-built only for `net11.0`, not a released `tscs` subcommand or AOT asset. See
the concise English [developer guide](docs/developer-guide.md) for their build commands, usage
steps, supported modes and boundaries.

## Repository layout

```text
src/TypeScriptCS.Core/       Compiler core: Text, Syntax, Semantic, Emit, Project, Compilation; LINQPad samples
src/TypeScriptCS.Cli/        `tscs` command-line compiler
tests/TypeScriptCS.Tests/    xUnit test suite
tools/                       Experimental Watch/LSP hosts, observer, scenarios, WarmLab, conformance, harness
benchmarks/                  Frozen manifests, configs and smoke benchmark inputs
eng/                         Verification, conformance, benchmark and oracle scripts
docs/                        Architecture notes and experiment records
assets/                      Project icon (SVG source and PNG exports)
.github/workflows/           CI and tag-driven release workflows
upstream.lock.json           Pinned upstream and oracle versions
```

## Verification model

- **Pinned oracle** — changes are compared against a fixed `microsoft/typescript-go` commit and
  TypeScript submodule recorded in `upstream.lock.json`.
- **Byte-level output gates** — emitted JavaScript, declarations and source maps must match the
  oracle byte for byte before a benchmark sample or conformance result is accepted.
- **Frozen inputs** — manifests, baselines and expected outputs are immutable; differences caused
  by historical baseline files are retained and reported separately from implementation failures.
- **No copied compiler code** — the implementation is authored in this repository; existing C#
  ports may be studied for ideas but their compiler code is not copied.

## Known limitations

- This is an early preview, not a complete replacement for `tsc`. The `v0.7.0` CLI includes a
  narrow in-process `-w/--watch` for one tsconfig project, but no tsc-style incremental/build
  (`.tsbuildinfo` or project-reference build) or built-in language-server mode. The explicit
  experimental `--incremental-local` switch is accepted only with `--watch --noEmit` for
  diagnostics-only semantic-local reuse (no emit and no `.tsbuildinfo`). Watch takes compiler
  options only from tsconfig.json, rejects other compiler overrides, source-file mode and
  `--noEmit false|null` with TS6370, writes only changed artifact bytes and retains stale
  outputs. Independent tools under `tools/`—including the source-built-only stdio LSP host
  (`tscs-lsp`), standalone Watch host (`tscs-watch`), observer, LSP scenarios and WarmLab—are
  manually built `net11.0` developer projects, not released `tscs` subcommands, packages or
  AOT assets; see
  [Experimental watch, LSP and incremental tooling](#experimental-watch-lsp-and-incremental-tooling).
- Coverage remains partial: through `j03-a6`, Official949 retains 65 residuals, the frozen
  Vue/Hono projects retain 17 / 28, Blind105 retains 12 failures / 16 skips and 3 executed
  raw-stdout mismatches, TypeNeg matches 60/60 fixed Go diagnostic keys (not full diagnostic
  error text) while the frozen reference remains 59/60 (`056`), stripped-directive Vue retains
  17 extra diagnostics (Go 7 / candidate 24),
  `react-hook-form` retains 26 diagnostics while `ky` reaches 0, and the independent blind100
  audit is 68/28/4 with 0 improvements versus the expected at-least-3 target. The full official
  corpus is not exhausted, and known gaps include TS2774 short-circuit `&&` left-operand
  analysis, the pre-existing `relative-reexport-in-augmentation` TS2305 residual, the scopeFix
  invalid-augmentation-default declaration-site TS2344 gap, the historically recorded
  outer-entry memory boundary (bounded nine-case AOT Zod family verified; not all Zod passes),
  TS2526/TS2370/parser boundaries and the `file-order` probe. See
  [`docs/history/index.md`](docs/history/index.md), the
  [v0.7.0 release notes](docs/releases/v0.7.0.md), and the historical
  [v0.6.0](docs/releases/v0.6.0.md) and [v0.5.0](docs/releases/v0.5.0.md) release notes.
- Emit is tested on frozen real projects, but broad ecosystem compatibility is not yet proven.
- Neither `v0.5.0`, `v0.6.0` nor `v0.7.0` claims a performance result. The historical `v0.4.0`
  measurements remain slower than `74cf97b` on `medium` (+2.05%), `declarations` (+3.45%) and
  `huge-file` (+6.95%) by bidirectional geometric mean; the performance hold remains open, and
  synthetic workload results are not general compiler claims.
- The compiler tracks its pinned upstream snapshot, not the latest unreleased TypeScript features.
- NuGet packages are preview releases distributed as GitHub Release assets, not published to
  nuget.org; their public API is not yet stable, including the `InstantiationKey` key-type
  migration on `TypeAliasLinks.Instantiations` noted in the v0.7.0 release notes.

## Experimental watch, LSP and incremental tooling

The `v0.7.0` `tscs` CLI supports one narrow watch mode:
`tscs -w/--watch [-p <project-or-tsconfig>]` runs the shared Watch host in-process against one
tsconfig project. Compiler options come only from tsconfig.json; other CLI compiler overrides,
source-file mode and `--noEmit false|null` are rejected with TS6370. Watch emits by default
through the byte-compare writer used by `tscs-watch --emit` (only changed bytes are written and
stale/removed outputs are retained); `--noEmit` selects diagnostics-only. Its default contract has
no `--incremental`, `--build`, `.tsbuildinfo` or LSP mode; the explicit experimental
`--watch --noEmit --incremental-local` combination enables diagnostics-only semantic-local reuse
and never writes emit or `.tsbuildinfo`. The following entry points and the experimental CLI
switch make no maturity, editor-parity or performance claim (the `tools/` hosts are independent
source-built `net11.0` experiments):

| Entry point | Manual purpose | Important boundaries |
| --- | --- | --- |
| `tscs --watch --noEmit --incremental-local` (`src/TypeScriptCS.Cli`, experimental switch) | Explicit experimental semantic-local diagnostics over one tsconfig project; flag order is irrelevant | Must be combined with `--watch` and explicit `--noEmit true`; any occurrence without both conditions is `TS5023` before `--version`/`--help` early exits, while the exact combination keeps normal early-exit behavior. Diagnostics-only, fail-closed, no emit or `.tsbuildinfo`; not tsc `--incremental` and not a formal/default CLI mode. |
| `tscs-watch` (`tools/Watch`) | Full diagnostics by default; `--emit` writes only changed artifact bytes; `--incremental` opts into classic semantic diagnostics reuse; `--incremental-local` opts into experimental local semantic reuse | Standalone host, not `tsc --watch`; `--emit` is mutually exclusive with `--incremental` and `--incremental-local`; those two flags are also mutually exclusive; stale/removed outputs are retained; no persistent build state. |
| `tscs-lsp` (`tools/Lsp`, source-built only) | Minimal stdio LSP with hover, definition, type definition, references, rename, completion, signature help and document symbols | Not packaged or released as `tscs` or AOT assets. Default text sync is Full (`textDocumentSync: 1`); `--incremental` and `--incremental-local` opt into UTF-16 range sync (`2`), dynamic watched-file registration when supported and their respective semantic diagnostics sessions. Diagnostics are push-only; queries, multi-edit notifications and shutdown use cooperative cancellation; closing the last document retires the session. No emit, pull diagnostics or rich editor features. |
| `tscs-incremental-observer` (`tools/IncrementalObserver`) | Diagnostics-only differential observer for syntax reuse, classic semantic reuse and experimental semantic-local reuse | Uses internal sessions, never emits, requires a fresh output root with separated evidence trees; single-pass timings are not performance samples. |
| `tscs-lsp-scenarios` (`tools/LspScenarios`) | Serial real-process editing journeys against pinned Go `tsgo --lsp --stdio`, including capability negotiation and `$/cancelRequest` | One-iteration runs are functional checks only; 100-iteration runs belong on a quiet dedicated host; no small-run timing claim. |
| `tscs-lsp-warmlab` (`tools/LspWarmLab`) | Long-lived single-process, multi-round LSP differential; negotiates Full versus UTF-16 range sync and forwards `--incremental` or `--incremental-local` | Functional runs are not performance samples; 100-round runs belong on a quiet dedicated host; the artifact root must stay under `artifacts/day`. |

There is no `tsc`-style incremental build: the official CLI has no `--incremental`, `--build` or
`.tsbuildinfo` cache, including in `--watch` mode. The explicit experimental
`--watch --noEmit --incremental-local` switch provides in-memory semantic-local diagnostics
only; it does not persist build state or emit. Syntax
reuse (`SyntaxReuseSession`) is in-memory and distinct from the narrow, diagnostics-only
semantic reuse in
`SemanticIncrementalSession`. Classic `--incremental` skips unchanged closed acyclic components;
`--incremental-local` adds an experimental, fail-closed projection for one local edit. Both fall
back to full diagnostics at eligibility, recovery and guard boundaries, and neither provides a
persistent cache or semantic incremental emit. The LSP text-sync transport is Full by default and
switches to validated UTF-16 range edits only in either incremental diagnostics mode.

Reuse is deliberately narrow and fail-closed; common real projects can still fall back
completely. In recorded real-project observations, Hono is eligible under its fixed explicit
`types` closure and shows real source reuse with exact cold/warm diagnostics, library order and
callbacks; Vue remains conservatively `SessionIneligible` at the unresolved/dynamic
`estree-walker` edge with 0 source-skip generations; routing-controllers remains at its prior
boundary. Full `ts-essentials` still checks its 73-module component as a unit, while a derived
subset shows partial skipping (Experiments 0098, 0099 and 0131). These opt-in modes make no
general speedup or broad incremental-support claim. See the
[developer guide](docs/developer-guide.md) for eligibility boundaries, commands and a manual
editing walkthrough.

## Contributing and security

See [CONTRIBUTING.md](CONTRIBUTING.md) for build/test requirements, verification rules and pull
request expectations, the [developer guide](docs/developer-guide.md) for the experimental CLI,
watch, LSP and incremental workflows, and [SECURITY.md](SECURITY.md) for private vulnerability
reporting. Please do not open public issues containing security-sensitive details.

## License

Apache License 2.0 — see [LICENSE](LICENSE). Third-party notices, including the pinned standard
library declarations and icon font attribution, are in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
tsc# (`tscs`) is an independent project and is not affiliated with, sponsored by, or endorsed by
Microsoft. TypeScript and Microsoft are trademarks of Microsoft Corporation.
