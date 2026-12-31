# Experiment 0215: day1231 zRel CPU profiling and polymorphic-this recomputation

- Date: 2026-12-31 (Asia/Shanghai), day1231 / zRel.
- Status: **Accepted candidate migrated into `p06-anchor`.** The exact identity-comparer and
  lazy polymorphic-`this` source/test change was migrated from read-only `p06-zRel`, renumbered
  from the conflicting sibling 0212 number; targeted verification was rerun in this tree before
  the item commit and the combined full gate is Experiment 0216. No push, release, tag,
  deployment, configuration change, version change, or performance claim was made.
- Provenance: pinned `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe` 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Evidence is isolated under `artifacts/night/zRel/`.

## CPU location and source change

- Read-only reference traces from `lazyWideD` and independent CoreCLR diagnostic sampling
  of the `30e7774` source on the real frozen `v4-classic-outer` and
  `usage-classic-minimal` inputs placed the work in `ResolveInterfaceMembers`, the
  `IsAssignableTo`/`IsObjectAssignableTo`/`IsFunctionAssignableTo` relation path, and
  `TypeSubstituter.ApplyCore`/`ContainsIdentity`. The host was shared during sampling, so
  the traces are location evidence only and are not promoted to timing results.
- `TypeRelations` and `ObjectType` hot reference-keyed sets and maps now reuse the existing
  cached `EnsureIdentityHashCode` comparer while keeping `ReferenceEquals` equality. This
  covers property-resolution reentrancy guards, deferred-materialization guards, relation
  substitution caches, polymorphic-`this` active sets, and intersection comparison guards.
  The cached integer is only a dictionary bucket hash; equality remains exact object
  identity. No probabilistic hash-only cache key, public contract, or cache lifetime was
  introduced.
- `TypeRelations.ContainsPolymorphicThis` reuses the pooled exact `ContainsIdentity` active
  set. Inherited properties, index signatures, call/construct signatures, and provisional
  property queries probe first and call `SubstituteThisKnownAffected` only on a positive
  result, removing the second full `ContainsIdentity` scan that `SubstituteThis` performed.
  `GetDerivedThisType()` remains lazy and is evaluated only after the probe succeeds.
- `LazyInterfaceMemberResolverRegressionTests` gained two semantic negatives: an inherited
  `clone(): this` mismatch must preserve the derived receiver (`Derived` versus
  `WrongDerived`), and distinct `Wrap<string, number>` / `Wrap<number, string>` generic
  instantiations must still report a cross-assignment TS2322.

## Rejected experiment and retained failures

- The first implementation passed `GetDerivedThisType()` as an eager argument to a combined
  `TrySubstituteThis` helper. It created derived-`this` bindings for unaffected inherited
  members and caused `usage-classic-minimal` to hit the 40,000 ms diagnostic trace timeout
  (40,284.7 ms, exit -1, peak Job 1,137.7 MiB, input unchanged). That evidence is retained
  unchanged under `artifacts/night/zRel/profile/impl-r1/`; the candidate was rejected and
  replaced with the lazy probe-first flow above.
- Rejected by design and not implemented: persistent or hash-only substitution keys with
  collision risk, overflow/unbounded cross-check caches, and relaxing the 1,536 MiB or 40 s
  Zod limits. Initial harness and test-expectation corrections remain under
  `profile/base/`, `profile/base-r2/`, and `runs/impl/xunit/lazy-poly-targeted-r1..r3.trx`.

## Verification

- Targeted offline single-node Release xUnit (`-m:1 -nr:false`, shared compilation disabled):
  **11/11 passed**, 0 failed, 0 skipped, TRX
  `runs/impl/xunit/lazy-poly-targeted-r5.trx` (SHA-256
  `B15EFFAB7ACAE73D639858AE11C0A77C7383BC358CB460F55F50F6166D3769D8`).
- Final Native AOT build: 19,963,392 B, SHA-256
  `9A92F6B6FF8304C3332D4CE6A720F19654757C90D559EF4468A7F35501897DAC`,
  reporting `Version 0.5.0` (`runs/final/build/aot/metadata.json`).
- Nine frozen Zod cases ran serially against fixed Go, each under **1,536 MiB process + Job
  and 40 s**: `v4-classic-outer`, `usage-classic-minimal`, `v4-classic-schemas`,
  `classic-plus-coerce`, `classic-plus-coerce-types-only`, `classic-plus-coerce-string`,
  `classic-plus-coerce-number`, `classic-plus-compat`, and
  `negative-interface-lazy3`. **9/9 passed** with matching exit codes, LF-normalized stdout,
  stderr and diagnostic counts, unchanged inputs, and no timeout or limit hit. The eight
  positive cases reported two diagnostics; the negative case reported four. Observations:
  `v4-classic-outer` 16,644.6 ms / 1,146.8 MiB and `usage-classic-minimal`
  24,792.2 ms / 1,160.6 MiB. These are boundary observations, not performance claims.
  Summary: `runs/zod-summary.json` (SHA-256
  `952931F457204F17C283EC6EF668866D4424B3C766485E3CDBFB0740ECC58C63`); inputs,
  fixed-Go baselines, and candidate outputs are separated under `inputs/`, `baseline/go/`,
  and `outputs/aot-final/`.
- R6 default check and emit completed without timeout: Vue **33**, Hono **39**,
  routing-controllers **0**, ts-essentials **0** candidate diagnostics in both runs.
  Strict four-project comparison against the read-only day11 baseline and the earlier
  scopePatchD run reports `allFourProjectsCheckAndEmitEquivalent=true`, with all check/emit
  outputs byte-identical and zero changes (`runs/final/comparisons/r6-vs-day11.json`,
  SHA-256 `CDF6B9602123B1A6CFD5654283153236BBD53F24C56268CF8A48A31E028E9D87`).
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS + **461** maps),
  0 missing, 0 extra, 0 changed from Go, 0 changed/regressed from the day11 baseline
  (`runs/final/comparisons/r6-artifacts-direct-go.json`, SHA-256
  `0AFD12308E517B422739AAF49403D7ABD6380C58D810921670F2CE359E1E9116`).

## Remaining boundaries

- The baseline 4,624-test full xUnit suite, TypeNeg 49/60, blind105 74/15/16 (raw 81/89),
  official949 754/65/130 (raw 819/819), and other full-gate metrics were not rerun; only the
  targeted cohort, nine bounded Zod cases, R6 check/emit, and 922-artifact audit were run.
- Diagnostic CoreCLR traces (`profile/base-r3/` and `profile/impl-r2/`) were taken on a
  shared host. The rejected trace remains a timeout boundary; no stable timing result or
  performance claim is established.
- Existing R6 Vue/Hono diagnostic residuals and historical correctness residuals are
  unchanged. No full-version bump, deployment, network access, subagent, goal, or
  cross-thread message was used.
