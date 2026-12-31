# Project state

Updated: 2026-12-31

## Phase

Open-source preview (`v0.5.0`) of tsc# (`tscs`), an independent C#/.NET implementation of
the TypeScript compiler. The project compares behavior against one pinned Go oracle and explores
the practical .NET Native AOT performance frontier. No numeric parity target and no
upstream-tracking commitment.

## Frozen inputs

- `typescript-go`: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
- TypeScript submodule: `5848bc5157b22ff7f4e3369f4645a514a433b15f`
- Go oracle toolchain: 1.26.3
- .NET SDK used for release builds: 11.0.101 (development runtime 11.0.1)
- Primary benchmark platform: quiet Windows Server 2025 x64 host 3800X, AMD Ryzen 9 5950X
  16C/32T (fixed 3401 MHz), 128 GiB RAM; binaries built with .NET SDK 11.0.101

## Working end to end

- UTF-8 source text and byte spans with BOM/UTF-16 decoding, line mapping and position projection
- scanner and typed parser for modern TypeScript and TSX; depth guards against stack exhaustion;
  all 108 bundled libraries parse with zero syntax diagnostics
- multi-file module graph/binder, relative resolution, `node_modules` package resolution
  (`types`, `typings`, `exports`, `imports`), `tsconfig` `baseUrl`/`paths` aliases, recursive
  `extends`, `${configDir}`, `include`/`exclude`, `declarationDir`
- structural, generic, class, module and control-flow checking with `tsgo 7.1` exit conventions
- JavaScript (including downlevel transforms and CommonJS/ESM forms), declaration, declaration-map
  and V3 source-map emit
- `tscs` CLI (renamed from historical `tsc-cs` in v0.3.0), Native AOT publish, narrow single-project
  `-w/--watch` with safe changed-byte emit, explicit diagnostics-only
  `--watch --noEmit --incremental-local`, and `Sdcb.TypeScriptCS.Core` / `Sdcb.TypeScriptCS.Cli`
  packages attached to tag-driven GitHub Releases
- source-built `net11.0` experimental hosts under `tools/`, including `tscs-lsp`, `tscs-watch`,
  the incremental observer, LSP scenarios and WarmLab; these are not packaged or released as `tscs`
- six runnable LINQPad 9 program queries packed under `linqpad-samples/` in Core with the
  `linqpad-samples` NuGet tag and verified against a .NET 11 query host
- Native AOT performance sprint: contextual object-literal certificate reuse, parallel
  checking of eligible isolated modules, certified literal object declaration fast paths,
  a bounded pure inline-object type shape cache, parser/scanner and JavaScript emit hot
  paths, and bounded parallel emit generation with sequential source-order writes
- all 108 pinned standard-library declaration files embedded as resources (SHA-256 verified);
  generated catalog of all 2,130 pinned upstream diagnostic templates
- paired differential benchmark harness with byte-level output, work metrics, elapsed/CPU/RSS and
  noise-control reporting
- reproducible four-tool black-box benchmark runner with quiet-host gates and all supported mode
  comparisons (tsgo, tsc-rs 0.9.0, tsrs 7.1.0) and explicit N/A evidence
- manifest-driven conformance runner over pinned official compiler cases, including frozen
  held-out v1-v8 and 16 frozen real projects
- deterministic robustness harness covering malformed UTF-8, deep nesting, long tokens,
  diagnostic storms, large inputs, module graphs and seed-driven token soup

## Current v0.6 a2 combined baseline snapshot (product version v0.5.0, 2027-01-01)

- clean combined gate: gate HEAD `4248ff5` (items `cca791d` inc, `533d340` vue,
  `a41854a` forin, `783579d` real extension baseline docs, `8982a49` kyFix; `4248ff5` only
  aligned two existing inc telemetry expectations), recorded in
  [Experiment 0222](docs/history/experiments/0222-day1231-anchor-a2-combined-gate.md). The
  direct adjacent comparison is `a1/runs/g1` (`ea42004`, 4,631 tests); the round's historical
  product baseline remains `30e7774` / 4,624 tests. No version or product-identity change
- Offline single-node Release build: 0 warnings / 0 errors; serial xUnit **4,642/4,642 passed**
  (4,624 historical baseline + 7 a1 tests + 11 new permanent tests); IncrementalTargeted
  **63/63**; item targeted cohorts **96/96** inc, **58/58** Vue, **21/21** forin, **3/3** kyFix
- local rebuilt Native AOT `win-x64` gate binary: combined `4248ff5` **19,973,120 bytes**,
  SHA-256 `68FE517184E2A24A2F3F845D53E2245D235482EC9DD58FB221C214C6C5AF3AC1`, reporting
  `Version 0.5.0`; previous a1 baseline was 19,942,912 bytes /
  `311EE63A8B43E55C5391CA1D0A3F4A8F1C32421DBEFC33D4B18F661053712277`
- combined non-semantic gates: TypeNeg **49/60 Go-exact** (candidate projection 60/60),
  blind105 **74 pass / 15 fail / 16 skip** with raw stdout **81/89 executed** (8 mismatches,
  16 double-missing skips excluded), official949 **754 pass / 65 fail / 130 skip** with raw
  **819/819 executed** (130 skips excluded); all unchanged against a1; LSP/Watch PASS; main
  adjacent audit **33/33 PASS**
- R6 check/emit: Vue **33→28**, Hono **39**, routing-controllers **0**, ts-essentials **0**;
  exactly five allow-listed Vue removals (`parser.ts(1044,10) TS2405`,
  `parser.ts(1045,19) TS2454`, `cacheStatic.ts(122,13) TS2345`,
  `transformText.ts(102,15) TS2345`, `vSlot.ts(362,11) TS2345`), 0 added, 0 changed, filtered
  stdout byte-identical for all other content, check==emit; strict v2 comparison failure is
  retained and independently audited; direct-Go artifacts remain **922/922** (461 JS + 461 maps)
  with 0 regressions vs a1
- `inc` callback verification: Vue six-generation callbacks **14/14/28/28/14**, Vue API-break
  states **163** each, Hono cold 204 each / warm **204→63→32→12→203→203**, shadow 0 and exact
  library/order equality; two existing Watch/LSP telemetry expectations were updated to the new
  exact `localReuseApplied=true` behavior in `4248ff5` without changing checked/skipped/entries
  or cold parity; the failed g1 WatchSafeEmit timing assertion passed isolated 1/1 unchanged
- Real Vue six-generation has **28** diagnostics; API break/recovery diagnostics are
  **28,45,28,136,28,32,28** with no local reuse; Hono remains **6/6** with diagnostics
  **39,39,39,39,40,39**. 320-step observer: default **6/345/3,477**, local **7/351/3,544**, 0
  failed assertions
- Bounded AOT Zod **9/9** under **1536 MiB process+Job / 40 s** (eight preserved cases plus
  `usage-classic-minimal`): all exit 2 with normalized stdout exact, unchanged inputs, attached
  Job and no timeout/OOM (peaks 1,153.8 MiB process / 1,155.1 MiB Job); raw exact 0/9 only from
  Go LF vs candidate CRLF
- Stripped-directive Vue: Go **7**, candidate **35**, **7/7** location/code matches, **6/7**
  exact blocks (known `useModel.ts(111,3)` `Ref` wording), **28** residual extras (down from 33);
  frozen extension replay 3 projects / 5 variants revalidated: `type-fest` passes, `ky` retains
  7 diagnostics with emit **62/62** byte-identical, `react-hook-form` retains 27 diagnostics with
  emit **120/120** byte-identical; diagnostics unchanged and binaries unchanged during replay
- Experiment 0214 corrected (`9782a22`): `key-format-equivalence.json` is verifier process
  metadata only, not a direct zero-mismatch result; the claim is attributed to the verifier
  report and permanent tests
- residuals remain: TypeNeg 49/60, official949 65, R6 Vue 28 / Hono 39, blind105 15 failures /
  16 skips with 8 executed raw-stdout mismatches, the pre-existing TS2305 augmentation gap,
  outer-entry memory boundary historically recorded, TS2526/TS2370/parser boundaries and the
  `file-order` probe; `ky` 7 and `react-hook-form` 27 diagnostic gaps remain intentionally
  unsuppressed; no performance claim or speedup is made

## Historical `v0.4.0` snapshot (2026-12-26)

- compiler source freeze: `a7508c5`; release candidate `ed88c6a` adds version metadata `0.4.0`,
  docs, LINQPad samples and packaging checks; GitHub marks the `v0.4.0` release as a pre-release
- xUnit tests at release prep: **2,903 passed / 0 failed / 0 skipped** (2,902 frozen-anchor tests
  plus the LINQPad sample contract test)
- curated gate (209 configurations): 179 passed / 27 retained oracle-baseline discrepancies /
  3 skipped; 0 candidate-vs-oracle failures, 0 regressions
- frozen held-out v1-v9: 574 passed / 39 retained oracle-baseline discrepancies / 127 skipped;
  0 candidate-vs-oracle mismatches
- VSCode subset: 5/5 raw exact; real projects `20261223`: 4/4 PASS (raw exact 1/4,
  CRLF-only differences otherwise; LF-normalized 4/4 exact); zod: 8.34-8.96 s, 590.54-590.89 MiB,
  exact two `TS2339` diagnostics
- robustness: 432/432 cases across 16 seeds; 864/864 normal exits, 0 timeouts or abnormal exits
- frozen release Native AOT `win-x64` binary: 16,638,976 bytes, SHA-256
  `C1384289E7497DC14A592DBFCC3F310B9B602526DF3C692C89E0355A36EA2C94`
- detached 3800X bidirectional A/B vs `74cf97b` (38.78 s, 1% start load): forward/folded ratios
  `version` 1.025x/0.999x, `medium` 1.014x/1.027x, `declarations` 1.037x/1.032x,
  `huge-file` 1.043x/1.096x; geometric means 1.012x/1.021x/1.034x/1.070x; all four output
  fingerprints matched and the performance hold remains
- formal frozen-AOT reruns for real-project batches r3-r6 remain outstanding; r6 exploratory is
  0/4; audit ledger has 3 confirmed blockers, 114 confirmed should-fix entries and partial coverage

This `v0.4.0` evidence and its performance baseline remain historical. See
[`docs/history/index.md`](docs/history/index.md) for the chronological history and document map,
and `docs/` for architecture notes and experiment records.

## Known limitations

Still an early preview rather than a complete `tsc` replacement, with no full compiler-API
compatibility and an unstable public NuGet API; the Watch, LSP and incremental boundaries above
remain experimental. Coverage is partial: the v0.5.0 baseline gate retains TS2774 short-circuit `&&` analysis, TypeNeg 49/60, official949 65, R6 Vue 28 /
Hono 39, blind105 15 failures / 16 skips (8 executed raw-stdout mismatches), the pre-existing TS2305 augmentation gap, outer-entry memory boundary historically recorded (bounded nine-case AOT Zod family verified; not all Zod passes),
TS2526/TS2370/parser boundaries and the `file-order` probe. No `v0.5.0` quiet-host performance
gate passed: a nightly pre-bump CLI benchmark did not pass its noise gate, and no speedup is
claimed. The historical `v0.4.0` candidate remains slower than `74cf97b` on `medium` (+2.05%),
`declarations` (+3.45%) and `huge-file` (+6.95%) by bidirectional geometric mean, so the
performance hold stays open and `v0.5.0` is a preview milestone rather than a parity claim. See
[`docs/history/index.md`](docs/history/index.md),
[Experiment 0222](docs/history/experiments/0222-day1231-anchor-a2-combined-gate.md) for the
current v0.6 a2 combined baseline,
[Experiment 0216](docs/history/experiments/0216-day1231-anchor-a1-combined-gate.md) for the
preceding a1 combined baseline,
[Experiment 0212](docs/history/experiments/0212-day1231-anchor-v06-night-baseline-gate.md)
for the preceding night anchor baseline, and
[Experiment 0208](docs/history/experiments/0208-day1231-anchor-edgefixd-final-round-gate.md)
for the preceding day11 product gate.
