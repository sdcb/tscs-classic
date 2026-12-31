<img src="https://raw.githubusercontent.com/sdcb/tscs/main/assets/icon-512.png" width="64" align="right" alt="tsc# icon">

# tsc# [![CI](https://github.com/sdcb/tscs/actions/workflows/ci.yml/badge.svg)](https://github.com/sdcb/tscs/actions/workflows/ci.yml) [![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE) [![.NET 11](https://img.shields.io/badge/.NET-11-512BD4.svg)](global.json) [![Status: v0.5.0 preview](https://img.shields.io/badge/status-v0.5.0%20preview-orange.svg)](https://github.com/sdcb/tscs/releases)

An independent TypeScript compiler written in C# on .NET, published as Native AOT executables.

## Overview

tsc# (`tscs`) is a from-scratch C# implementation of the TypeScript compiler targeting
.NET 11. It aims to behave like the pinned `microsoft/typescript-go` compiler while exploring how
close a .NET Native AOT implementation can get to the practical compiler performance frontier.

The project is **early-stage (v0.5.0 preview)**. It is useful today for experimenting with a
native .NET TypeScript compiler, running its parser/checker/emitter, and reproducing its
differential verification workflow. It is not yet a drop-in replacement for `tsc`.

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

Evidence snapshot from clean `fed6f96` (`v0.5.0`), recorded in
[Experiment 0208](docs/history/experiments/0208-day1231-anchor-edgefixd-final-round-gate.md). It
integrates the frozen edgeFixD tree including typeOnlyD (Experiments 0206–0207) relative to
day10 `g0` (`5174a7d`, Experiment 0200). Every full-gate result below is strictly unchanged from
day10. The dedicated queryEdgeD matrix improves from the initial draft **7/12** (Experiment 0206)
to final **10/12** LF-normalized/diagnostic-tuple matches; only the `&&` left-operand TS2774
failures in cases 07 and 12 remain, while the original unconsumed `typeof f` type and shadowing
cases match Go and forced type-query resolution adds no unrelated error in that matrix. AOT six
Zod cases, original `classic/schemas.ts` and ordinary-generic `negative-interface-lazy3` match Go
exit/normalized stdout; real Vue six-generation reuse preserves callbacks **14/14/28/28/14**,
shadow **0**, **33** diagnostics and API break/recovery single **163** pass with shadow 0. The `0501AA2A…5862B5FF`,
`97FDE21D…7178B45A`, `DFF752A0…89F5C6BE`, `03D72666…BD5B0AD`, `C488B633…06D454D99`,
`6FDE0AC7…FCE39099`, `24AA1158…E3139BF`, `74D0804E…076677B6`, `51A00AF9…E82C3F3`,
`70AD50A0…E3B9953`, `11977D18…C2B07F05` and `EC38B5E6…D9B712FCD` executable hashes below are hashes of locally rebuilt gate binaries,
**not GitHub release attachments**; in particular `0501AA2A…5862B5FF` is a local rebuild exe
hash, not an attached GitHub asset. Released asset hashes come from the published release
checksum manifest. No performance claim is made.

| Gate | Result |
| --- | --- |
| Unit tests in the combined v0.5.0 gate (`dotnet test TypeScriptCS.slnx -c Release`) | **4,623/4,623 passed**; IncrementalTargeted **63/63** |
| Full Zod v4 `classic/schemas.ts` (isolated 1536 MiB process+Job, 40 s) | Go **2** / candidate **2**, **2/2 exact blocks**, normalized stdout exact; AOT bounded six-case Zod family and original `classic/schemas.ts` plus ordinary-generic `negative-interface-lazy3` all match Go exit/normalized stdout with inputs unchanged; this is bounded coverage, not that all Zod passes |
| TypeNeg | **49/60 Go-exact**, strictly unchanged vs day10 g0: candidate projection **60/60**, +0/-0 diagnostics, 0 exact regressions |
| Blind105 | **74 pass / 15 fail / 16 skip**; candidate/oracle/status projections **105/105** vs day10 g0, changed 0; retained day10 TS2300 improvement `mergesymbolreexportedtypealiasinstantiation`, raw stdout exact Go **81/89 executed** (8 mismatches; 16 skipped excluded); independent target audit passed |
| Official949 | 754 pass / 65 fail / 130 skip; strict adjacent projection **949/949 identical** vs day10 g0, 0 changed; raw stdout exact Go **819/819 executed** (130 skipped excluded) |
| R6 check/emit | Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0**, strictly unchanged vs day10 g0 with 0 added/changed/removed; direct-Go **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed |
| queryEdgeD / TS2774 | Final frozen tree **10/12** LF-normalized/diagnostic-tuple matches (initial draft **7/12**), raw **0/12** from line endings; only short-circuit `&&` cases 07/12 remain fail and are retained unchanged; Vue hidden-diagnostics regression class **19/19** |
| Brand index / TS2300 | Branded-index 21-case matrix **16/21** Go-exact retained unchanged vs day10 g0 (historical **12/21→16/21**, 0 regressions); five TS2300 module-augmentation Facts retain duplicate/reexport counterexamples |
| Vue incremental reuse | Real six-generation sequence: five `Incremental/local` updates, callbacks **14/14/28/28/14**, shadow **0**, **33** diagnostics, 123 reused sources; API break/recovery six updates each one **163**-callback conservative pass with shadow 0; seven-shape matrix all equal/shadow 0; stripped-directive Vue preserves Go's 7 real diagnostics at 7/7 location+code (6 exact, known Ref wording) |
| 320-step incremental observer | Default **6/345/3,477**, local **7/351/3,544**; actual Hono **6/6** (warm diagnostics 40,40,40,40,41,40; 47-library order equal; callbacks 204→63→32→12→203→203) |
| v0.5.0 Native AOT gate binaries | Candidate `fed6f96`: **19,960,832 bytes**, SHA-256 `EC38B5E6…D9B712FCD`; adjacent day10 `g0`: SHA-256 `11977D18…C2B07F05`; earlier hashes retained in STATE; all report `Version 0.5.0`; locally rebuilt gate hashes, not GitHub release attachments (`0501AA2A…5862B5FF` is explicitly a local rebuild exe hash, not a GitHub asset) |

Known residuals remain: TS2774 short-circuit `&&` left-operand omission in queryEdgeD cases 07/12, TypeNeg 49/60 (11 untouched mismatches), official949 65, R6 Vue 33 / Hono 39, blind105 15 failures / 16 skips
(8 executed raw-stdout mismatches), the pre-existing `relative-reexport-in-augmentation` TS2305 gap, `file-order`, outer-entry memory boundary history (the bounded
isolated full `classic/schemas.ts` output is two diagnostics; this does not mean all Zod
configurations pass), and TS2526/TS2370/parser boundaries. The curated, held-out, VSCode and robustness results in the
`v0.4.0` release notes remain historical v0.4.0 evidence and were not rerun or relabeled here.

## Historical `v0.4.0` performance snapshot

The `v0.3.1` absolute Go comparison is retained as historical data in
[Experiment 0018](docs/history/experiments/0018-tscs-structural-performance-sprint.md). On the
quiet 3800X host, the final `v0.4.0` release candidate was checked with a detached bidirectional
A/B against `74cf97b` (7 warmups / 15 samples per direction; 38.78 s; all four output
fingerprints matched):

| Workload | Forward ratio | Reverse-folded ratio | Bidirectional geometric mean |
| --- | ---: | ---: | ---: |
| `version` | 1.025× | 0.999× | 1.012× (+1.20%; mixed) |
| `medium` | 1.014× | 1.027× | 1.021× (+2.05%) |
| `declarations` | 1.037× | 1.032× | 1.034× (+3.45%) |
| `huge-file` | 1.043× | 1.096× | 1.070× (+6.95%) |

`medium`, `declarations` and `huge-file` are consistently slower relative to that baseline, so
the performance hold stays in place. The nightly pre-bump CLI benchmark did not pass its noise
gate, so no `v0.5.0` performance result is claimed; this preview neither replaces the historical
baseline above nor claims a performance pass or speedup.

## Branding and legacy names

The project brand is **tsc#** (repository and technical slug: **tscs**). Starting with `v0.3.0`,
release archives, executables and the `.NET tool` command use `tscs` (`tscs.exe` on Windows,
`tscs` elsewhere; archive prefix `tscs-`). The `v0.5.0` preview release keeps the same names and package
IDs: `Sdcb.TypeScriptCS.Core` and `Sdcb.TypeScriptCS.Cli`. The historical `v0.2.0` release retains
the `tsc-cs` names.

## Install and use

### Standalone Native AOT executables

Download the archive for your platform from [Releases](https://github.com/sdcb/tscs/releases):

| Platform | Asset |
| --- | --- |
| Windows x64 / x86 / Arm64 | `tscs-0.5.0-win-x64.zip`, `tscs-0.5.0-win-x86.zip`, `tscs-0.5.0-win-arm64.zip` |
| Linux x64 / Arm64 | `tscs-0.5.0-linux-x64.zip`, `tscs-0.5.0-linux-arm64.zip` |
| macOS x64 / Apple silicon | `tscs-0.5.0-osx-x64.zip`, `tscs-0.5.0-osx-arm64.zip` |

Each archive extracts to a versioned folder containing the executable (`tscs.exe` on Windows,
`tscs` elsewhere), `LICENSE`, `THIRD_PARTY_NOTICES.md`, and a short `README.txt`. Verify downloads
with the attached `SHA256SUMS.txt`. The executables are self-contained and do not require the
.NET runtime. They are unsigned; Windows SmartScreen or macOS Gatekeeper may warn on first launch.

```bash
tscs --version
tscs -p tsconfig.json
tscs src/index.ts --outDir dist
tscs -p tsconfig.json --noEmit
```

### .NET tool and class library packages

`Sdcb.TypeScriptCS.Core` and `Sdcb.TypeScriptCS.Cli` are currently distributed as release assets on
GitHub Releases, **not on nuget.org**. Download the `.nupkg` files from the release into a local
folder and use it as a package source:

```bash
# CLI as a local .NET tool
dotnet tool install --tool-path ./tools --add-source ./packages Sdcb.TypeScriptCS.Cli --version 0.5.0
./tools/tscs --version

# Compiler core library (parser/AST, checker, emitters)
dotnet add package Sdcb.TypeScriptCS.Core --source ./packages --version 0.5.0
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

The `v0.5.0` `tscs` CLI includes the narrow single-project watch mode documented below. The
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
  by historical baseline files are retained and reported separately from candidate failures.
- **No copied compiler code** — the implementation is authored in this repository; existing C#
  ports may be studied for ideas but their compiler code is not copied.

## Known limitations

- This is an early preview, not a complete replacement for `tsc`. The `v0.5.0` CLI adds narrow
  in-process `-w/--watch` for one tsconfig project, but no tsc-style incremental/build
  (`.tsbuildinfo` or project-reference build) or built-in language-server mode. The explicit
  review-stage `--incremental-local` switch is accepted only with `--watch --noEmit` for
  diagnostics-only semantic-local reuse (no emit and no `.tsbuildinfo`). Watch takes compiler
  options only from tsconfig.json, rejects other compiler overrides, source-file mode and
  `--noEmit false|null` with TS6370, writes only changed artifact bytes and retains stale
  outputs. Independent tools under `tools/`—including the source-built-only stdio LSP host
  (`tscs-lsp`), standalone Watch host (`tscs-watch`), observer, LSP scenarios and WarmLab—are
  manually built `net11.0` developer projects, not released `tscs` subcommands, packages or
  AOT assets; see
  [Experimental watch, LSP and incremental tooling](#experimental-watch-lsp-and-incremental-tooling).
- Coverage remains partial: official949 retains 65 residuals, R6 retains Vue 33 / Hono 39,
  blind105 retains 15 failures / 16 skips and 8 executed raw-stdout mismatches, the full
  official corpus is not exhausted, and known
  gaps include TS2774 short-circuit `&&` left-operand analysis, TypeNeg 49/60, the pre-existing `relative-reexport-in-augmentation` TS2305 residual, the historically recorded outer-entry memory boundary (bounded Zod cases verified; not all Zod passes), TS2526/TS2370/parser boundaries
  and the `file-order` probe. See [`docs/history/index.md`](docs/history/index.md) and
  [Experiment 0208](docs/history/experiments/0208-day1231-anchor-edgefixd-final-round-gate.md).
- Emit is tested on frozen real projects, but broad ecosystem compatibility is not yet proven.
- No `v0.5.0` performance gate passed: a nightly pre-bump CLI benchmark did not pass its noise
  gate. The historical `v0.4.0` candidate remains slower than `74cf97b` on `medium` (+2.05%),
  `declarations` (+3.45%) and `huge-file` (+6.95%) by bidirectional geometric mean; the
  performance hold remains open, and synthetic workload results are not general compiler claims.
- The compiler tracks its pinned upstream snapshot, not the latest TypeScript nightly features.
- NuGet packages are preview releases distributed as GitHub Release assets, not published to
  nuget.org; their public API is not yet stable.

## Experimental watch, LSP and incremental tooling

The `v0.5.0` `tscs` CLI supports one narrow watch mode:
`tscs -w/--watch [-p <project-or-tsconfig>]` runs the shared Watch host in-process against one
tsconfig project. Compiler options come only from tsconfig.json; other CLI compiler overrides,
source-file mode and `--noEmit false|null` are rejected with TS6370. Watch emits by default
through the byte-compare writer used by `tscs-watch --emit` (only changed bytes are written and
stale/removed outputs are retained); `--noEmit` selects diagnostics-only. Its default contract has
no `--incremental`, `--build`, `.tsbuildinfo` or LSP mode; the explicit review-stage
`--watch --noEmit --incremental-local` combination enables diagnostics-only semantic-local reuse
and never writes emit or `.tsbuildinfo`. The following entry points and the review-stage CLI
switch make no maturity, editor-parity or performance claim (the `tools/` hosts are independent
source-built `net11.0` experiments):

| Entry point | Manual purpose | Important boundaries |
| --- | --- | --- |
| `tscs --watch --noEmit --incremental-local` (`src/TypeScriptCS.Cli`, review-stage switch) | Explicit experimental semantic-local diagnostics over one tsconfig project; flag order is irrelevant | Must be combined with `--watch` and explicit `--noEmit true`; any occurrence without both conditions is `TS5023` before `--version`/`--help` early exits, while the exact combination keeps normal early-exit behavior. Diagnostics-only, fail-closed, no emit or `.tsbuildinfo`; not tsc `--incremental` and not a formal/default CLI mode. |
| `tscs-watch` (`tools/Watch`) | Full diagnostics by default; `--emit` writes only changed artifact bytes; `--incremental` opts into classic semantic diagnostics reuse; `--incremental-local` opts into experimental local semantic reuse | Standalone host, not `tsc --watch`; `--emit` is mutually exclusive with `--incremental` and `--incremental-local`; those two flags are also mutually exclusive; stale/removed outputs are retained; no persistent build state. |
| `tscs-lsp` (`tools/Lsp`, source-built only) | Minimal stdio LSP with hover, definition, type definition, references, rename, completion and signature help | Not packaged or released as `tscs` or AOT assets. Default text sync is Full (`textDocumentSync: 1`); `--incremental` and `--incremental-local` opt into UTF-16 range sync (`2`), watched-file refresh and their respective semantic diagnostics sessions. Diagnostics are push-only; queries, multi-edit notifications and shutdown use cooperative cancellation; closing the last document retires the session. No emit, pull diagnostics or rich editor features. |
| `tscs-incremental-observer` (`tools/IncrementalObserver`) | Diagnostics-only differential observer for syntax reuse, classic semantic reuse and experimental semantic-local reuse | Uses internal sessions, never emits, requires a fresh output root with separated evidence trees; single-pass timings are not performance samples. |
| `tscs-lsp-scenarios` (`tools/LspScenarios`) | Serial real-process editing journeys against pinned Go `tsgo --lsp --stdio`, including capability negotiation and `$/cancelRequest` | One-iteration runs are functional checks only; 100-iteration runs belong on a quiet dedicated host; no small-run timing claim. |
| `tscs-lsp-warmlab` (`tools/LspWarmLab`) | Long-lived single-process, multi-round LSP differential; negotiates Full versus UTF-16 range sync and forwards `--incremental` or `--incremental-local` | Functional runs are not performance samples; 100-round runs belong on a quiet dedicated host; the artifact root must stay under `artifacts/day`. |

There is no `tsc`-style incremental build: the official CLI has no `--incremental`, `--build` or
`.tsbuildinfo` cache, including in `--watch` mode. The explicit review-stage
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
