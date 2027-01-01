# Experiment 0299: day0101 esm22 optional qualified export= augmentation

> Integration provenance (2027-01-01): migrated from `j03-esm` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0299. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai), tscs 0.6.0 holiday sprint / `j03-esm` follow-up.
- Status: **Accepted uncommitted follow-up candidate** on base
  `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`, preserving Experiments 0297 and 0298
  and their evidence. No commit, push, tag, release, version/config change, network,
  subagent, AOT build, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  read-only frozen rc6-g2 AOT candidate SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New inputs, baselines, pre/post candidates, audits, and TRX results are isolated
  under `artifacts/jan/esm22/`.

## Confirmed review regression

- Input: `a.ts` declares
  `namespace N { export namespace M { export interface X {} } } export = N?.M;`
  and `aug.ts` imports `./a` then augments it with `interface Extra { value: number; }`.
- Fixed Go emits only `a.ts(2,1) TS1203`; the frozen rc6-g2 AOT candidate emits
  nothing; the 0298 pre-fix candidate emits `a.ts(2,1) TS1203` plus a false
  `aug.ts(2,16) TS2671`.
- Pinned Go `internal/ast.IsPropertyAccessEntityNameExpression` does not exclude the
  optional `QuestionDotToken`; `ExpressionIsAlias` therefore accepts `N?.M` and
  `resolveQualifiedName` resolves it to namespace `M`, so augmentation is allowed.
- `ResolveExportEqualsNamespaceTarget` previously stopped only on `IsOptional: false`
  property accesses. The fix accepts optional property-access segments in the same
  identifier-rooted chain before resolving nested namespace binders. The negative
  control `export = N?.Foo` for a class still resolves to no namespace binder and keeps
  `TS2671` (fixed Go and candidate both emit `a.ts TS1203` + `aug.ts TS2671`).

## Rejected experiments and retained boundaries

- **Rejected keeping the `IsOptional: false` restriction.** It is directly contradicted
  by fixed Go on `export = N?.M`, which allows augmentation with only `TS1203`.
- **Rejected accepting any optional property chain as augmentable.** The
  `export = N?.Foo` class negative control must remain rejected with `TS2671`; the fix
  still requires the chain to resolve to a namespace/module binder.
- Existing retained boundaries from 0297/0298 are unchanged: qualified class
  `export =` downstream `TS2305`, `cycle-export-equals` alias-cycle `TS2303`, and
  default+named `TS2614` behavior. No unrelated binder/checker path was expanded.

## Verification and evidence

- Offline single-node Release build (`-m:1 -nr:false`,
  `-p:UseSharedCompilation=false`): **0 warnings / 0 errors**. Final Core DLL SHA-256
  `FD2702DD826355D437CB554064C618B0A5A8395B7460399BD2B3E3D5C4AA6E4E`.
- Permanent regression class `EsmExportEqualsImportRegressionTests`: **21/21**,
  0 failed, 0 skipped; TRX SHA-256
  `892DB4C0431CE57B30DE8BE8AEF482C33A0B75D324D4D5E725D1D49C800A5921`.
- Adjacent targeted cohort (21-Fact class plus `ModuleTests`,
  `ModuleAugmentationWaveTests`, `AliasCycleAdversarialRegressionTests`,
  `HeldoutExportEqualsMappedPropertyTests`, `ExportEqualsNamespaceTypeWaveTests`,
  `AmbientExportEqualsNamespaceMergeRegressionTests`,
  `NodeExportEqualsDefaultImportTests`,
  `HeldoutV8VerbatimModuleSyntaxImportEqualsTests`, and
  `AmbientRelativeImportExportRegressionTests`): **122/122**, 0 failed, 0 skipped;
  TRX SHA-256
  `CE82319AD7740F9C5738C1EFE51F142EE1B137A6225D294A1C6DCBF8C368C88F`.
- Targeted matrix: **6/6** cases match fixed Go after the frozen-harness
  CRLF-to-LF normalization. Target `importnonexportedmember7` remains
  `a.ts(2,1) TS1203` + `b.ts(1,10) TS2595`; optional namespace augmentation is now
  `a.ts TS1203` only; optional class augmentation remains `a.ts TS1203` +
  `aug.ts TS2671`; 0298 star/mixed-cycle and non-optional namespace controls remain
  unchanged. Audit SHA-256
  `7F4198DC216B05CC302DB89B4B15550EC649A5A6B90A41CAE326C49F6AA0FCC5`.
- Evidence map under `artifacts/jan/esm22/`: `inputs/`, `baselines/go/`,
  `baselines/frozen-rc6-g2/`, `candidate/pre-fix/`, `candidate/post-fix/`,
  `test-results/`, `audits/matrix-post-fix.json`, and `scripts/`.

## Limits

- No full xUnit, AOT build, blind105/official949/TypeNeg rerun, or performance sample
  was run; aggregate gate counts and performance are not claimed.
