# Experiment 0247: night0101 scopeFix cross-module augmentation generic resolver provenance

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0244 on base `39b4546`; it is assigned anchor Experiment 0247 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 night shift / `p06-scopeFix`.
- Status: **Accepted uncommitted candidate** on base `39b4546`. It fixes the confirmed
  cross-module augmentation constraint/default resolver regression, adds five permanent
  tests, and preserves all prior evidence. No commit, push, release, tag, deployment,
  configuration, version, network, subagent, cross-thread message, goal, full xUnit run,
  or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Comparisons used read-only adjacent a3 g4 (`490d8ab`) and a4 g1 (`857f203` snapshot)
  outputs. New inputs, baseline captures, candidate runs, scripts, and audits live under
  `artifacts/night/scopeFix/`.

## Confirmation and rejected exact-only probe

- The reviewer snippet with only `declare const ok: Box<string>` produced exit 0 with no
  diagnostics on fixed Go, a3 g4, a4 g1, and the final candidate. Thus that snippet alone
  did not reproduce a false TS2344: when the use site had no `W`, a4 fell through to an
  unresolved/error-like constraint instead of `number`.
- Adding `Box<number>` still did not show a false diagnostic: Go reported only the expected
  `main.ts(4,24) TS2344`; a3 and a4 both missed it. This is retained as
  `inputs/cross-module-both/` and in the baseline probe runs.
- Adding a colliding local alias `type W = number` in `main.ts` exposed the new regression
  in `inputs/cross-module-main-w/`: Go reported only
  `main.ts(5,24) TS2344: Type 'number' does not satisfy the constraint 'string'`; a3 had no
  diagnostics; a4 falsely reported `main.ts(4,23) TS2344: Type 'string' does not satisfy
  the constraint 'number'` on the legal `Box<string>`; the final candidate matches Go.
- A default-value counterexample (`inputs/cross-module-default-w/`) also confirmed the
  regression: Go reported only `main.ts(6,7) TS2322` for assigning the string default to
  `number`; a3 reported TS2314 because no default was merged; a4 applied `W = number` from
  the use site and falsely rejected the legal string annotation at `main.ts(5,7)`; the
  final candidate matches Go.
- The static diagnosis is refined accordingly: a4 lost provenance when aggregating
  constraint/default syntax, and type-argument checking resolved the copied syntax through
  the current/use-site resolver fallback (not always the original interface resolver).
  Without a use-site `W`, that wrong lookup masked the bug as an unresolved constraint;
  with a same-name local alias it became the observable false TS2344.

## Accepted implementation

- `InterfaceSymbol.EffectiveTypeParameterList` now keeps each effective parameter's
  constraint source and default source as separate `(TypeParameterSyntax, TypeResolver)`
  pairs, including the original declaration resolver when no merge changes metadata.
- `ComputeEffectiveTypeParameters` records the first declaration that supplies each
  constraint or default together with that declaration's resolver, while preserving the
  earlier declaration's own part and declaration order.
- `TypeResolver` routes `CreateTypeArgumentMap`, both environment builders,
  `CompleteMissingTypeArguments`, type-parameter constraint fallback, instantiated defaults,
  and declaration-scope pushing through the corresponding source resolver.
  `BundledLibraryLoader` now passes declaration/resolver pairs to the aggregator.
- Five permanent Facts were added to `PolymorphicThisCycleRegressionTests`: use-site alias
  isolation, no-use-site-alias checking, default resolver provenance, two-parameter
  separate constraint/default resolvers, and earlier-declaration constraint/default
  survival when a later augmentation contributes neither.
- Retained rejected inputs include the `moduleResolution=node` probe (both Go and candidates
  reject it with TS5108) and the original-only snippet above. The first official949 launch
  failed before execution because the copied wrapper invoked the local engine without a
  local conformance runner build; its output remains at `runs/g1/official949/`. A fresh
  `runs/g1/official949-g2/` invocation used the read-only frozen main-tree engine/runner and
  completed all ten suites. No old evidence was deleted or overwritten.

## Verification and evidence

- Offline single-node Release restore/build (`-m:1 -nr:false`, local package source):
  0 warnings / 0 errors. Final Core DLL SHA-256
  `A24F4888839EC107CB3779A1CFDD78309876C30BED1F999544E5C6148020CD1B`.
- Native AOT final candidate: `runs/g1/publish/win-x64-aot-final/tscs.exe`,
  **20,064,768 B**, `Version 0.5.0`, SHA-256
  `2D8FCE150C0A33527624768B96507739017CC7E63B7FC976AF5AC6FCBA8483C4`.
- Permanent regression class: **25/25**; targeted adjacent cohort: **181/181**, 0 failed,
  0 skipped; TRX SHA-256
  `A77DD961C3BF1BE92606A74EA52D8240364BA5A275173332D8A69EF81520C6F2`.
- Cross-module multi-generic probe `inputs/cross-module-multi/` verifies node-authored
  constraint `string | number` and augmentation-authored default `string` with colliding
  main aliases; candidate matches Go at `main.ts(7,7) TS2322` and
  `main.ts(8,25) TS2344`. Reversed-order probe `inputs/cross-module-order-reversed/`
  matches Go at `main.ts(7,7) TS2322` and `main.ts(8,24) TS2344`.
- TypeNeg60: **59/60 Go-exact** (056 residual), **0 candidate changes** vs a4 g1.
- Frozen blind105: **76 pass / 13 fail / 16 skip**; skips excluded, raw ordinal stdout
  exact **83/89**, missing-both 0, one-sided 0; **0 changes** vs a4 g1.
- Frozen official949: **754 pass / 65 fail / 130 skip**, executed **819**; skips excluded,
  raw ordinal stdout exact **819/819**, missing-both 0, one-sided 0; **0 changes** across
  949 cases vs a4 g1. Exact audit: `runs/g1/audits/official949-g2-stdout.json`.
- R6 check and emit with the final AOT: Vue **23**, Hono **31**,
  routing-controllers **0**, ts-essentials **0**. Full diagnostics vs a4 g1 have 0 added,
  0 changed, 0 removed in both variants; vs scopePatchD g1 only the existing Vue -10 and
  Hono -8 removals remain. Direct-Go and baseline artifact audit: **922/922** byte-identical
  (461 JS + 461 maps), missing/extra/changed 0. Audit SHA-256
  `EBAE212D988267972267DD352363B0E3E5937C9E37F8F2F281804F64A7ADD0F1`.
- The historical `30e7774` baseline figures (TypeNeg 49/60, blind 74/15/16 raw 81/89,
  R6 Vue 33 / Hono 39) differ because base `39b4546` already contains the accepted a4
  combined snapshot (59/60, 76/13/16 raw 83/89, Vue 23 / Hono 31). This change preserves
  those a4 results exactly while fixing the newly confirmed augmentation resolver case.

## Retained remainders

- TypeNeg 056, blind105 13 failures / 16 skips, official949 65 failures / 130 skips, and
  R6 Vue 23 / Hono 31 remain unchanged. `inputs/cross-module-split-sources/` with an
  invalid augmentation default still omits Go's declaration-site TS2344 for the default
  violating the merged constraint; the final candidate now emits the two usage-site
  diagnostics Go reports and no longer emits the old false TS2304. That unrelated merged
  default-validation gap was not expanded in this scoped fix.
- No full xUnit run, commit, push, version/config change, or performance claim was made.
