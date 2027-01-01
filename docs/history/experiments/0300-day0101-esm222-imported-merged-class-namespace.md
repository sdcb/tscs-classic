# Experiment 0300: day0101 esm222 imported merged class/namespace export= augmentation

> Integration provenance (2027-01-01): migrated from `j03-esm` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0300. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai), tscs 0.6.0 holiday sprint / `j03-esm` follow-up.
- Status: **Accepted uncommitted follow-up candidate** on base
  `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`, preserving Experiments 0297–0299 and
  their evidence. No commit, push, tag, release, version/config change, network,
  subagent, AOT build, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  read-only frozen rc6-g2 AOT candidate SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New inputs, baselines, pre/post candidates, audits, and TRX results are isolated
  under `artifacts/jan/esm222/`.

## Reproduction and confirmed regression

- The review snippet (`lib.ts` exports `class N` merged with `namespace N` containing
  `namespace M { interface X {} }`; `a.ts` does `import { N } from './lib'; export = N.M;`;
  `aug.ts` augments `./a`) was reproduced with `module: commonjs`, `target: es2015`,
  `esModuleInterop: true`, and `noEmit: true`.
- Fixed Go does **not** produce empty output for that exact interface-only snippet: it
  emits `a.ts(2,12) TS2339` (`Property 'M' does not exist on type 'typeof N'.`) and does
  not emit `TS2671`, so augmentation is still permitted. Frozen rc6-g2 emits nothing;
  the 0299 pre-fix candidate emits only the false `aug.ts(2,16) TS2671`.
- Using the same imported merged class/namespace shape with an instantiated namespace
  member (`export namespace M { export const X = 1; }`) gives the clean Go contract:
  fixed Go and frozen rc6-g2 both emit nothing, while the 0299 pre-fix candidate emits
  the new false `aug.ts(2,16) TS2671`. This is the confirmed direct regression used
  for the permanent positive test.
- Root cause: `ResolveExportEqualsNamespaceTarget` started with
  `ResolveNamespaceTargetBinder`, which only recognized `ModuleNamespaceType` directly
  and did not follow an imported/reexported alias to a class/namespace merged symbol's
  `MergedNamespaceValues`. `ResolveExportEqualsNamespaceRoot` now first keeps the direct
  path, then follows `ResolveCanonicalExportValueSymbol` and accepts either a direct
  `ModuleNamespaceType` or a merged namespace member whose type is
  `ModuleNamespaceType`. The same-name class-member negative control
  (`export namespace N { export class M {} }`) still reports `TS2671`.

## Rejected experiments and retained boundaries

- **Rejected recording the review snippet as expected-empty.** Independent fixed-Go
  execution shows the pre-existing `a.ts(2,12) TS2339`; the candidate/frozen empty output
  lacks that unrelated qualified export-value property diagnostic. The new code removes
  the false `TS2671`, but does not claim exact parity for the interface-only snippet and
  does not add an expected-empty permanent test for it.
- **Rejected allowing any imported merged class/namespace target unconditionally.**
  The imported `N.M` where `M` is a class remains a non-module augmentation target and
  must keep `TS2671`; the resolver only unwraps namespace binders carried by merged
  namespace declarations.
- Existing retained boundaries from 0297–0299 remain unchanged: qualified class
  `export =` downstream `TS2305` (and the related interface-only `TS2339` above),
  `cycle-export-equals` alias-cycle `TS2303`, and default+named `TS2614` behavior.

## Verification and evidence

- Offline single-node Release build (`-m:1 -nr:false`,
  `-p:UseSharedCompilation=false`): **0 warnings / 0 errors**. Final Core DLL SHA-256
  `4C6D01F00A698996F73DE5B594805C4EF82FBB296BEDDAD82586F819F6CF9C50`.
- Permanent regression class `EsmExportEqualsImportRegressionTests`: **23/23**,
  0 failed, 0 skipped; TRX SHA-256
  `9FA0B7DDC89EC1219BC55CB7BFC80A4E218DB1EB114217113F61509496DF9953`.
- Adjacent targeted cohort (23-Fact class plus `ModuleTests`,
  `ModuleAugmentationWaveTests`, `AliasCycleAdversarialRegressionTests`,
  `HeldoutExportEqualsMappedPropertyTests`, `ExportEqualsNamespaceTypeWaveTests`,
  `AmbientExportEqualsNamespaceMergeRegressionTests`,
  `NodeExportEqualsDefaultImportTests`,
  `HeldoutV8VerbatimModuleSyntaxImportEqualsTests`, and
  `AmbientRelativeImportExportRegressionTests`): **124/124**, 0 failed, 0 skipped;
  TRX SHA-256
  `D6EB4891005C29C1712989BC764DC1B2D968B2E6ADE3EEE963AB07F4E9363A98`.
- Targeted matrix: **5/6** cases match fixed Go after frozen-harness CRLF-to-LF
  normalization. Target `importnonexportedmember7` remains `a.ts TS1203` +
  `b.ts TS2595`; value-bearing imported merged class/namespace augmentation is clean;
  class-member negative control keeps `TS2671`; optional-qualified namespace and pure
  export-star controls remain unchanged. The sole difference is the documented
  interface-only `a.ts TS2339` retained boundary above. Audit SHA-256
  `84D72A51D4CA5EE8A57CAFD2F5C2C9A834C64AC851D2AC174DF2550BF3D79304`.
- Evidence map under `artifacts/jan/esm222/`: `inputs/`, `baselines/go/`,
  `baselines/frozen-rc6-g2/`, `candidate/pre-fix/`, `candidate/post-fix/`,
  `test-results/`, `audits/matrix-post-fix.json`, and `scripts/`.

## Limits

- No full xUnit, AOT build, blind105/official949/TypeNeg rerun, or performance sample
  was run; aggregate gate counts and performance are not claimed.
