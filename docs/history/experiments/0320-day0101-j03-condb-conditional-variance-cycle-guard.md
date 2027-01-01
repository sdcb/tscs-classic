# Experiment 0320: day0101 j03-condB conditional variance cycle guard
> Integration provenance (2027-01-01): migrated from `j03-condB` uncommitted final change; originally Experiment 0317 on that branch, renumbered to 0320. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-condB` focused repair.
- Status: **Accepted local focused repair.** Offline Release builds and targeted xUnit
  passed; bounded executable probes passed. Version remains **0.6.0**. No commit, push,
  tag, release, AOT, full xUnit, full blind105/official949/TypeNeg gate, performance
  sample, or performance claim was made.
- Base: `92b9714588f69970d4bdbbd5e77e0471d6c8595a` on `holiday/j03-condB` (a4
  integration product `5164c656269f76a7ddc71755d1cd630897404fa0`).
- Provenance verified read-only: pinned Go HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed Go SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, frozen
  rc6-g2 AOT SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.

## Migration from b7c1ad1

Only the product and regression-test changes from `b7c1ad1` were migrated onto the a4
base; that commit's history document and index edit were not copied.

- `Checker.cs`: deferred diagnostic recheck for top-level arrow initializers resolved
  under suppression.
- `DeferredTypes.cs`: materialize only the selected conditional branch, while keeping
  both-branch forcing for `any` and distributed-union paths.
- `Symbols.cs`: later-library own-method declaration group ordering for merged
  interfaces.
- `TypeResolver.cs`: keep deferred/inconclusive conditional operands lazy and gate
  branch diagnostics on an unresolved environment.
- `TsType.cs`: `keyof T` comparable base-constraint handling.
- `tests/TypeScriptCS.Tests/ConditionalNoSpinRegressionTests.cs`: migrated verbatim
  (Git blob `56f19de77fd6c20a4da1e05e812b77cf2d6d9306`).

## Vue crash diagnosis

The bounded repo-local replay used the same materialized Vue input as the read-only a5
probe logs. The a4 baseline completed in bounded execution with exit 2, 17 diagnostics,
5,874 stdout bytes, empty stderr, and raw stdout SHA-256
`93065E18D44CBC97FE796E1EFD83D01FC6FF891DAD716AA6A32EE26177ABC4B5`.

The migrated candidate reproduced the a5 failure mode:

- The a5 probe logs recorded CLR exit code `-532462766` (not timeout or memory limit).
- A repo-local no-guard variant (`artifacts/jan/coB/candidates/variant-no-defer-decision`)
  crashed at 81.42 s with exit `-532462766`, no timeout, no memory-limit signal, and
  28,781,929 stderr bytes. The bounded probe stored only the first 262,144 bytes.
- The captured stderr named `System.InsufficientExecutionStackException` in
  `TypeRelations.MayContainVarianceArgument` /
  `TryCollectVarianceOccurrencesCore` / `TryInferArgumentVarianceByOccurrences`.
- Root cause: migrated conditional laziness makes more conditional members stay
  deferred. `MayContainVarianceArgument` conservatively reports a deferred conditional
  as possibly containing the measured argument, declaration-variance inference can fall
  back to the occurrence walk, and that fallback did not keep its generic symbol in the
  existing active-symbol set. Mutually recursive generic interfaces (Vue's VNode and
  related types) therefore recursed through the fallback until the CLR stack was
  exhausted.

## Accepted repair

`TypeRelations.TryInferArgumentVarianceCore` now keeps the matched source/target
generic symbol active for the duration of `TryInferArgumentVarianceByOccurrences`,
returning false on re-entry and removing the symbol in `finally`. This reuses the
existing variance-cycle set and follows pinned
`internal/checker/relater.go` `getVariancesWorker`, which returns an empty digest for a
recursive variance query. Conditional branch laziness, the same-key instantiation guard,
and Go's genuine recursive `TS2589` behavior were preserved.

## Rejected alternatives

- **Remove only `deferDecision`:** retained `deferredOperands` laziness but still
  reproduced the 81.42 s `InsufficientExecutionStackException` crash. Rejected; the
  full `b7c1ad1` `TypeResolver` decision logic was restored and the uncovered variance
  fallback cycle was fixed instead.
- **Leave the conservative deferred-conditional probe without fallback cycle tracking:**
  this is the crashing original path. Rejected.
- **Raise time/memory budgets or special-case Vue/types:** not attempted as a fix; all
  probes retained the 100 s Vue / 15 s reduced timeout and 1 GiB process / 2 GiB Job
  limits, with a 256 KiB output cap per stream. No test, gate, baseline, or expected
  result was weakened.

## Verification

Offline single-node Release restore/build used only the local package cache,
`-m:1 -nr:false`, shared compilation/build servers and NuGet audit disabled:
**0 warnings / 0 errors**. Final candidate under
`artifacts/jan/coB/candidates/final-r2/`:

- `tscs.exe` SHA-256
  `F479211D7775E635E8692D9E955DEDC738D17AEA7B0CB180B43F639415277FD2`;
- `tscs.dll` SHA-256
  `47927353643C22DD8540E0475849E575D6C25A0307FBDD3074A6423D3BA906B8`;
- `TypeScriptCS.Core.dll` SHA-256
  `EC6934D7EC76FCC3B7C631BFB67CACD1C4D2BAA55B1C89B85780D906037D95A7`.

Targeted xUnit, each wrapped by the cross-process build permit:

- `ConditionalNoSpinRegressionTests`: **5/5 passed**, TRX
  `artifacts/jan/coB/test-results/conditional-nospin-r2.trx` (8,704 bytes, SHA-256
  `15981CF9518AAC569690C2AD3DAF64D1C03ACA042DEE34BEF588E39260C293DC`).
- Core adjacent cohort (conditional, variance, recursive, depth, instantiation,
  assertion, overload, caching, contextual, initializer, deferred, type-relation,
  bundled-library, interface-merge): **926/926 passed**, TRX
  `artifacts/jan/coB/test-results/core-adjacent-r2.trx` (1,341,528 bytes, SHA-256
  `4484010A61469D0E531E5E3738B3F09B80175D52B3CAD2998D649EA98B594051`).

Bounded executable probes (Windows Job attached on every run; 1,024 MiB process /
2,048 MiB Job limits):

- **Vue:** final candidate exit 2 in 29.48 s, 5,874 stdout bytes, **17** diagnostics,
  empty stderr, no timeout/memory signal; raw stdout SHA-256 is byte-identical to the
  a4 baseline (`93065E18…ABC4B5`). Fixed Go exits 0 with empty stdout/stderr. Timing is
  a bounded-run observation only, not a performance comparison.
- **Old blind target**
  `blind13x6/conditional/conditionaltypedoesntspinforever-0a30a6a0`: a4 emitted
  14 diagnostics including five `TS2589`; final emits **12 diagnostics with zero
  `TS2589`**, normalized stdout SHA-256
  `2F4896DD93D118BA5220227D90DC59B3AC3359B50CED0010290EA38F6EA9995C`, exactly matching
  pinned Go. Direct Windows capture differs only by native CRLF bytes (candidate 1,702;
  Go 1,690).
- **Real reduced replays** (Go / a4 / final): no-spin branch final exit 0, empty output,
  matches Go (a4 had one `TS2589`); same-key loop final and Go both retain one
  `TS2589` at the same normalized output hash; `keyof` assertion final exit 0 matches
  Go (a4 had two TS2352 diagnostics); `Object.keys` final normalized output matches
  Go's later declaration-group `object` wording while a4's `{}` wording differed.

All accepted bounded probes have `jobAttachSucceeded=true`, no timeout, no memory
limit exceeded, and no final-candidate output truncation. Consolidated evidence:
`artifacts/jan/coB/reports/verification-summary.json`, SHA-256
`6E37535E6244BE69073A7BB320616BDD01B2E26697A4DA5C104D1E4837D6A929`.

## Limits

This closes the targeted conditional regressions, the Vue CLR stack-overflow crash,
and the migrated b7 probe set only. It does not establish new blind105/official949/R6/
TypeNeg aggregate totals; those full gates were not run. Hono and other full-suite
metrics, AOT, and performance claims remain outside this focused validation.
