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

## Current v0.6 a1 combined baseline snapshot (product version v0.5.0, 2027-01-01)

- clean combined gate: gate HEAD `ea42004` (item commits `c71fadc` lsp, `99a6726` zMem,
  `46c6296` zRel; `ea42004` only normalized 0213's trailing newline), recorded in
  [Experiment 0216](docs/history/experiments/0216-day1231-anchor-a1-combined-gate.md) and
  compared against the read-only [Experiment 0212](docs/history/experiments/0212-day1231-anchor-v06-night-baseline-gate.md)
  anchor g1 at product `30e7774`. Source and test migrations are byte-identical to the read-only
  p06-lsp/p06-zMem/p06-zRel worktrees; no item required rollback and no version or product
  identity changed
- Offline single-node Release build: 0 warnings / 0 errors; serial xUnit **4,631/4,631 passed**
  (4,624 baseline + 7 new tests); IncrementalTargeted **63/63**; item targeted cohorts **208/208**
  (lsp), **23/23** (zMem), **11/11** (zRel)
- local rebuilt Native AOT `win-x64` gate binary: combined `ea42004` **19,942,912 bytes**,
  SHA-256 `311EE63A8B43E55C5391CA1D0A3F4A8F1C32421DBEFC33D4B18F661053712277`, reporting
  `Version 0.5.0`; previous `30e7774` anchor g1 was 19,961,856 bytes /
  `4B534F077424106CA4EBB751A8467ADF56D5EEC20A5120AA4CAA5CDED10BC0C2`
- non-semantic combined invariants: TypeNeg **49/60 Go-exact** (candidate projection 60/60,
  +0/-0), blind105 **74 pass / 15 fail / 16 skip** with raw stdout **81/89 executed** (8
  mismatches, 16 double-missing skips excluded), official949 **754 pass / 65 fail / 130 skip**
  with raw **819/819 executed** (130 skips excluded), and R6 check/emit Vue **33**, Hono **39**,
  routing-controllers **0**, ts-essentials **0**; all strict projections have **0 changed cases**
  and **0 regressions** versus anchor-g1 and `scopePatchD g1`
- R6 direct-Go artifact audit: **922/922** byte-identical artifacts (461 JS + 461 maps), 0
  missing/extra/changed; full-stdout comparisons vs anchor-g1 and `scopePatchD g1` have
  `noNewRegressions=true`; LSP/Watch host smokes pass; adjacent/main audit **33/33 PASS**
- Vue incremental reuse: real six-generation five local reuse updates with callbacks
  **14/14/28/28/14**, shadow **0**, **33** diagnostics, 123 reused sources; API break/recovery
  six updates each one conservative **163**-callback pass with shadow 0 and diagnostics
  **33,50,33,141,33,37,33**; cold/warm/library equality true
- 320-step observer: default **6/345/3,477**, local **7/351/3,544**, 0 failed assertions; real
  Hono **6/6** passed with diagnostics **39,39,39,39,40,39**, cold callbacks 204 each, warm
  **204→63→32→12→203→203**, 47-library order equal and consistency true
- Bounded AOT Zod **9/9** under isolated **1536 MiB process+Job / 40 s**: the eight preserved
  cases plus `usage-classic-minimal` all exited 2 with normalized stdout exact, unchanged
  inputs, attached Job and no timeout/OOM (peaks 1,159.0 MiB process / 1,160.3 MiB Job); raw
  exact 0/9 only from Go LF vs candidate CRLF. This is bounded coverage only, not a claim that
  all Zod passes
- identity/thread/concurrency review: the zMem flat writer preserves the full canonical key
  string and exact identity discriminators with per-call pooled buffers returned in `finally`;
  zRel comparers keep `ReferenceEquals` equality with atomically cached identity hashes and
  lazy probe-first polymorphic-`this` substitution; lsp captured counts are immutable and each
  view keeps isolated concurrent fallback state. Targeted identity/thread/parallel tests and
  the combined 4,631-test suite passed
- retained from Experiment 0208 (not rerun in this snapshot): edgeFixD queryEdgeD **10/12**
  with only TS2774 short-circuit `&&` cases 07/12 open, brand-index matrix **16/21**, and
  stripped-directive Vue real diagnostics 7/7 location+code with known `Ref` wording
- residuals remain: TypeNeg 49/60, official949 65, R6 Vue 33 / Hono 39, blind105 15 failures /
  16 skips with 8 executed raw-stdout mismatches, the pre-existing TS2305 augmentation gap,
  outer-entry memory boundary historically recorded, TS2526/TS2370/parser boundaries and the
  `file-order` probe; no performance claim or speedup is made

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
remain experimental. Coverage is partial: the v0.5.0 baseline gate retains TS2774 short-circuit `&&` analysis, TypeNeg 49/60, official949 65, R6 Vue 33 /
Hono 39, blind105 15 failures / 16 skips (8 executed raw-stdout mismatches), the pre-existing TS2305 augmentation gap, outer-entry memory boundary historically recorded (bounded nine-case AOT Zod family verified; not all Zod passes),
TS2526/TS2370/parser boundaries and the `file-order` probe. No `v0.5.0` quiet-host performance
gate passed: a nightly pre-bump CLI benchmark did not pass its noise gate, and no speedup is
claimed. The historical `v0.4.0` candidate remains slower than `74cf97b` on `medium` (+2.05%),
`declarations` (+3.45%) and `huge-file` (+6.95%) by bidirectional geometric mean, so the
performance hold stays open and `v0.5.0` is a preview milestone rather than a parity claim. See
[`docs/history/index.md`](docs/history/index.md),
[Experiment 0216](docs/history/experiments/0216-day1231-anchor-a1-combined-gate.md) for the
current v0.6 a1 combined baseline,
[Experiment 0212](docs/history/experiments/0212-day1231-anchor-v06-night-baseline-gate.md)
for the preceding night anchor baseline, and
[Experiment 0208](docs/history/experiments/0208-day1231-anchor-edgefixd-final-round-gate.md)
for the preceding day11 product gate.
