# Experiment 0258: weak22 primitive wrapper weak-gate coverage

> Integration provenance (2027-01-01): migrated from the `j03-real` uncommitted final weak22 series; originally Experiment 0251 on that branch, renumbered to 0258. Combined integration is Experiment 0262.
>
> Erratum (2027-01-01): the sibling draft's "13 positives at lines 26–38" was a counting typo. The matrix has **12 positives at lines 26–37** and **8 negatives at lines 39–46**; the permanent test and Go/candidate rows are unchanged.

Date: 2027-01-01 (Asia/Shanghai)

- Starting state: uncommitted Experiments 0256–0257 on `holiday/j03-real` at `8500b3e`. Fixed Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **Accepted local uncommitted review correction.** Earlier 0256/0257 records remain preserved and their ky/RHF gains are retained. No commit, push, tag, release, version change, AOT, full xUnit, conformance suite or performance claim.

## Independently confirmed regression

- Fixed Go accepts `number & {_?: never}` against `{weakMember?: any}` when `declare global { interface Number { weakMember?: number } }` is present. The frozen rc6-g2 baseline compiled CLI also accepts it because old code skipped intersection-source weak gates; the 0257 candidate before this correction rejected it with TS2559 because only String used a dynamic active-checker resolver.
- The same omission affects `Number`, `Boolean`, `BigInt`, and `Symbol`, their literal intersections (`1`, `true`, `1n`, unique symbol), built-in wrapper members, and global wrapper augmentations. Fixed Go accepts all positive matrix cases and rejects module-local wrapper members, unrelated disjoint targets, and Object-only global augmentation members.
- Go reports TS2322 rather than TS2559 for boolean negative controls because boolean follows its union representation; the candidate rejects both with TS2559. Both reject, so this diagnostic-code preference was recorded as an existing orthogonal boundary rather than broadened into this change.

## Accepted correction

- `src/TypeScriptCS.Core/Semantic/TsType.cs`: generalize the weak-gate hook from String-only to `PrimitiveWrapperPropertyResolver`, applied to primitive and literal intersections. Static apparent tables remain as fallback; non-primitive intersection handling is unchanged.
- `src/TypeScriptCS.Core/Semantic/Checker.cs`: install a provisional wrapper-only resolver for active global/local wrapper interfaces. String keeps its existing string-wrapper path; Number, Boolean, BigInt, and Symbol reuse the loaded/provisional wrapper interface lookup with `includeObject: false`, so Object-only members are not admitted. The general string property resolver retains its prior Object behavior.
- `tests/TypeScriptCS.Tests/WeakPrimitiveIntersectionRegressionTests.cs`: add a seventh Fact covering positive primitives, literals, unique symbol, built-ins and global augmentations, plus negative module-local, Object-only and disjoint controls.

## Rejected or avoided experiments

- Hardcoding additional wrapper member names or extending only String was rejected because global declaration merging is dynamic and applies to every wrapper interface.
- Reusing the general object-including wrapper resolver in the weak gate was rejected because fixed Go accepts a global String augmentation but rejects a global Object augmentation on the same primitive intersection.
- Changing boolean intersection representation or TS2322/TS2559 preference was rejected as an orthogonal pre-existing boundary; permanent coverage checks rejection while exact focused probes demonstrate Go/CLI stdout equality on all wrapper positives and seven non-boolean negative controls.

## Verification

- Offline single-node Release restore/build (`-m:1 -nr:false`, shared compilation/build servers disabled): 0 warnings / 0 errors. Final framework-dependent CLI hashes: `tscs.exe` `BF01AF51…00C7D`, `TypeScriptCS.Core.dll` `710C772C…17AB41`, `tscs.dll` `F66FBADD…5E719` (full hashes in evidence report).
- Focused probes: `reverse-wrapper-positives` exact exit-0 parity; `reverse-wrapper-controls` exact parity on seven TS2559 negatives; prior `reverse-string-apparent`, `weak-positives`, and `weak-controls` remain exact.
- Expanded main matrix accepts all 12 wrapper positives (source lines 26–37) and rejects all 8 negatives (lines 39–46) in both Go and candidate; only the two boolean negative error-code preferences differ as recorded above.
- Targeted xUnit: weak/optional/non-nullable cohort **23/23** and existing String/Set cohort **7/7**, 0 failed, 0 skipped.
- Compiled-CLI frozen ky/RHF replay: ky **6→3**, RHF **27→26**, **0 added**, emit artifacts byte-identical at ky **62/62** and RHF **120/120**.
- Baseline context remains blind105 **76/13/16** raw **83/89**, official949 **754/65/130** raw **819/819**, TypeNeg **59/60**, Vue **23**, Hono **31**; those full gates were not rerun.

## Evidence

- `artifacts/jan/weak22/inputs/` contains the full wrapper matrix and focused exact positive/control probes.
- `artifacts/jan/weak22/runs/targeted/` contains offline build outputs and TRX logs.
- `artifacts/jan/weak22/runs/real-replay/r1/` contains the final compiled-CLI ky/RHF replay and artifact comparisons.
- `artifacts/jan/weak22/REPORT.md` records full hashes and detailed observed output.
