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

## Current v0.6 night-anchor baseline snapshot (product version v0.5.0, 2026-12-31)

- clean evidence anchor: `30e7774`, recorded in
  [Experiment 0212](docs/history/experiments/0212-day1231-anchor-v06-night-baseline-gate.md),
  independently revalidating the actual 0211 integration against the read-only day11 `g0`
  baseline and `d31-scopePatchD g1`. The five-file commit (`+149/-11`) is the local merge point;
  the candidate files are byte-identical to `scopePatchD`, and the older 0211 “uncommitted”
  wording is preserved as historical snapshot text. No version or product change was made.
- Retained from Experiment 0208 (not rerun in this anchor): edgeFixD queryEdgeD final frozen tree **10/12** LF-normalized/diagnostic-tuple matches versus
  the initial typeOnlyD draft **7/12** in Experiment 0206; raw byte exact **0/12** from line
  endings. Only short-circuit `&&` left-operand TS2774 cases 07/12 remain DIFF and are retained
  unchanged. Original unconsumed `if(f){type T=typeof f;}`, shadowing and scope/alias/recursion
  shapes match Go; forced type-query resolution adds no unrelated error in this matrix. Vue
  hidden-diagnostics regression class **19/19** passed with no assertion weakened
- Offline single-node Release build: 0 warnings / 0 errors; serial xUnit **4,624/4,624 passed**;
  IncrementalTargeted **63/63**
- Bounded AOT Zod eight-case family (`classic-plus-coerce`, `-coerce-number`, `-coerce-string`,
  `-coerce-types-only`, `classic-plus-compat`, `v4-classic-outer`, `v4-classic-schemas`,
  `negative-interface-lazy3`) under isolated **1536 MiB process+Job / 40 s**: **8/8** exit and
  normalized stdout exact versus fixed Go, inputs unchanged, Job attached, no timeout/OOM
  (peak 1,148.6 MiB process / 1,149.9 MiB Job); raw exact 0/8 only from Go LF vs candidate
  CRLF. This is bounded coverage only, not a claim that all Zod passes; outer-entry memory
  boundary stays historically recorded
- TypeNeg: **49/60 Go-exact**, strictly unchanged vs day11 `g0`; candidate projection **60/60**,
  +0/-0 diagnostics, 0 exact regressions
- blind105: **74 pass / 15 fail / 16 skip**; candidate/oracle/status projections **105/105** vs
  day11 `g0`, changed 0; raw stdout exact **81/89** executed, 8 mismatches, 16 double-missing
  skips excluded, independently audited
- official949: 754 pass / 65 fail / 130 skip; strict adjacent projection **949/949 identical** vs
  day11 `g0`, 0 changed; raw stdout exact Go **819/819 executed** (130 skipped excluded)
- R6 check/emit: Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0**,
  strictly unchanged vs day11 `g0` and `scopePatchD g1` with 0 added/changed/removed;
  direct-Go **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed
  versus both references; full-stdout comparison versus `g1` has `noNewRegressions=true`
- Brand index / TS2300 and seven-shape/stripped-directive checks were not rerun in this anchor;
  their Experiment 0208 evidence is retained (brand-index matrix **16/21** Go-exact; stripped
  Vue real diagnostics 7/7 location+code with known `Ref` wording)
- Vue incremental reuse independently reverified: real six-generation five local reuse updates
  with callbacks **14/14/28/28/14**, shadow **0**, **33** diagnostics, 123 reused sources;
  API break/recovery six updates each one conservative **163**-callback pass with shadow 0 and
  diagnostics **33,50,33,141,33,37,33**; cold/warm/library equality true
- 320-step observer: default **6/345/3,477**, local **7/351/3,544**, both passed with 0 failed
  assertions; real Hono **6/6** passed with diagnostics **39,39,39,39,40,39**, cold callbacks
  204 each, warm callbacks **204→63→32→12→203→203**, 47-library order equal and consistency
  true (correcting the stale 40/41 figure previously in this snapshot)
- local rebuilt Native AOT `win-x64` gate binary: candidate `30e7774` **19,961,856 bytes**,
  SHA-256 `4B534F077424106CA4EBB751A8467ADF56D5EEC20A5120AA4CAA5CDED10BC0C2`, reporting
  `Version 0.5.0`; read-only day11 `g0` reference SHA-256
  `EC38B5E685C240E7B4FD39FD72FE6B53F8EE215CAC12DCAF1C1C150D9B712FCD`. These are local gate
  rebuild hashes, not GitHub release assets; Experiment 0211's independently built AOT
  `8123E6BB…C3EDBB` is retained as its own evidence
- residuals remain: retained TS2774 short-circuit `&&` left-operand omission in queryEdgeD
  cases 07/12 (not rerun here; see Experiments 0208–0211), TypeNeg 49/60 (11 untouched
  mismatches), official949 65, R6 Vue 33 / Hono 39, blind105 15 failures / 16 skips with 8
  executed raw-stdout mismatches, the pre-existing `relative-reexport-in-augmentation` TS2305
  gap, outer-entry memory boundary historically recorded (bounded eight-case Zod family
  verified; not all Zod passes), TS2526/TS2370/parser boundaries and the `file-order` probe;
  no performance claim or speedup is made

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
Hono 39, blind105 15 failures / 16 skips (8 executed raw-stdout mismatches), the pre-existing TS2305 augmentation gap, outer-entry memory boundary historically recorded (bounded Zod cases verified; not all Zod passes),
TS2526/TS2370/parser boundaries and the `file-order` probe. No `v0.5.0` quiet-host performance
gate passed: a nightly pre-bump CLI benchmark did not pass its noise gate, and no speedup is
claimed. The historical `v0.4.0` candidate remains slower than `74cf97b` on `medium` (+2.05%),
`declarations` (+3.45%) and `huge-file` (+6.95%) by bidirectional geometric mean, so the
performance hold stays open and `v0.5.0` is a preview milestone rather than a parity claim. See
[`docs/history/index.md`](docs/history/index.md),
[Experiment 0212](docs/history/experiments/0212-day1231-anchor-v06-night-baseline-gate.md) for
the current v0.6 night anchor baseline, and
[Experiment 0208](docs/history/experiments/0208-day1231-anchor-edgefixd-final-round-gate.md)
for the preceding day11 product gate.
