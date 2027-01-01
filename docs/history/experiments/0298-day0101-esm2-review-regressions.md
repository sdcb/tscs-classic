# Experiment 0298: day0101 esm2 independent-review regression fixes

> Integration provenance (2027-01-01): migrated from `j03-esm` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0298. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai), tscs 0.6.0 holiday sprint / `j03-esm` follow-up.
- Status: **Accepted uncommitted follow-up candidate** on base
  `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`, preserving Experiment 0297 and its
  original evidence. No commit, push, tag, release, version/config change, network,
  subagent, AOT build, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  read-only frozen rc6-g2 AOT candidate SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New inputs, baselines, pre/post candidates, audits, and TRX results are isolated
  under `artifacts/jan/esm2/`.

## Confirmed review regressions

- **Pure `export *` cycle dropped `TS2305`.** For `a.ts: export * from './b'`,
  `b.ts: export * from './a'`, `c.ts: import { Foo } from './a'`, fixed Go and the
  frozen rc6-g2 candidate both emit `c.ts(1,10) TS2305`; the 0297 pre-fix candidate
  emitted nothing. The blanket `Circular` skip treated a legal export-star cycle as
  an alias cycle. `ResolveExportCore` now distinguishes explicit named re-export
  edges from star edges: a pure star back-edge returns `NotFound`, while a path that
  traversed a named re-export remains `Circular`. The mixed probe
  `a.ts: export { Foo } from './b'; b.ts: export * from './a'` still matches Go with
  only `a.ts(1,10) TS2303`, and a star cycle with an actual exported member stays
  clean.
- **Qualified namespace `export =` augmentation was rejected.** For
  `namespace N { export namespace M { export interface X {} } } export = N.M;`,
  fixed Go allows augmentation of `./a` and emits only `a.ts(2,1) TS1203`; the 0297
  pre-fix candidate added a false `aug.ts(2,16) TS2671` (frozen rc6-g2 emitted
  nothing). `AllowsModuleAugmentation` now resolves a non-optional property-access
  chain from its root identifier through nested namespace binders before applying the
  namespace check. A qualified class target still reports `TS2671`.

## Rejected experiments and retained boundaries

- **Rejected treating every export-star back-edge as `NotFound`.** The independent
  Go `mixed-star-named-cycle` probe requires the explicit named re-export edge to
  remain `Circular` and suppress downstream `TS2305`; therefore the fix tracks whether
  any explicit named re-export edge was traversed instead of using a star-only flag.
- **Retained pre-existing qualified class `export =` member gap.** Negative control
  `namespace N { export class Foo {} } export = N.Foo` plus augmentation matches Go at
  `a.ts TS1203` and `aug.ts TS2671`, but the post-fix candidate still omits downstream
  `c.ts TS2305` because the older `_exportEqualsUnknown` fallback accepts arbitrary
  named imports from qualified class `export =` expressions. Frozen rc6-g2 also
  omitted that diagnostic; fixing qualified export-value binding was not expanded
  beyond the confirmed augmentation regression.
- The 0297 retained `cycle-export-equals` `TS2303` gap and default+named `TS2614`
  behavior are unchanged; Experiment 0297 remains intact as historical evidence.

## Verification and evidence

- Offline single-node Release restore/build (`-m:1 -nr:false`,
  `-p:UseSharedCompilation=false`): **0 warnings / 0 errors**. Final Core DLL SHA-256
  `0DCBB14E9B889A8E7F0556B492E1CF7B5D1936FC7F808F4DF5E41B946050DFA7`.
- Permanent regression class `EsmExportEqualsImportRegressionTests`: **19/19**,
  0 failed, 0 skipped; TRX SHA-256
  `846C13DE21621330AD1625725B0F16FA42D41797A53E55D8F50E98E635A978AF`.
- Adjacent targeted cohort (the 19-Fact class plus `ModuleTests`,
  `ModuleAugmentationWaveTests`, `AliasCycleAdversarialRegressionTests`,
  `HeldoutExportEqualsMappedPropertyTests`, `ExportEqualsNamespaceTypeWaveTests`,
  `AmbientExportEqualsNamespaceMergeRegressionTests`,
  `NodeExportEqualsDefaultImportTests`,
  `HeldoutV8VerbatimModuleSyntaxImportEqualsTests`, and
  `AmbientRelativeImportExportRegressionTests`): **120/120**, 0 failed, 0 skipped;
  TRX SHA-256
  `016CCB159F65ACA711040C7D03326ABB8A9A1715324EF518CDA68B8AC26D271D`.
- Targeted matrix: **9/10** cases match fixed Go after the same CRLF-to-LF normalization
  used by the frozen harness. Target `importnonexportedmember7` remains
  `a.ts(2,1) TS1203` + `b.ts(1,10) TS2595`; both review regressions and their positive/
  mixed controls match. The sole difference is the retained
  `qualified-export-equals-class-augment` downstream `c.ts TS2305` gap above. Audit
  SHA-256 `FEB161B396A2FA810265502D4B20713540FFB78297D7A8B49915314E2BCC2B60`.
- Evidence map under `artifacts/jan/esm2/`: `inputs/`, `baselines/go/`,
  `baselines/frozen-rc6-g2/`, `candidate/pre-fix/`, `candidate/post-fix/`,
  `test-results/`, `audits/matrix-post-fix.json`, and `scripts/`.

## Limits

- No full xUnit, AOT build, blind105/official949/TypeNeg rerun, or performance sample
  was run; aggregate gate counts and performance are not claimed.
