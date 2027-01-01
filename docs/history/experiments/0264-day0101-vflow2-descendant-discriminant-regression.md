# Experiment 0264: vflow2 descendant-discriminant regression repair and evidence binding

> Integration provenance (2027-01-01): migrated from the `j03-vue` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0264. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `j03-vue` / `vflow2`.
- Status: **Accepted uncommitted repair** on base `8500b3e`, superseding the earlier
  vflow candidate recorded in Experiment 0263. It fixes the reviewer-confirmed new
  TS2322漏诊 regression, adds two permanent Facts (13 total in the class), preserves the
  six-diagnostic Vue gain, and binds final raw output/TRX to the rebuilt checker assembly.
  No commit, push, tag, release, configuration/version change, network, subagent,
  cross-thread message, goal, AOT build, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Frozen 0.6.0 rc6 AOT baseline `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New isolated inputs, raw candidate/baseline/oracle stdout, TRX, scripts, and the
  final hash manifest live under `artifacts/jan/vflow2/`.

## Reviewer finding and independent reproduction

- The reviewer's counterexample uses `All = C | AB`, `AB = A | B`, with overlapping wide
  property unions `A.y = string | number`, `B.y = string | boolean`,
  `C.y = boolean | number`, and `typeof h.x.y === "string" || typeof h.x.y === "boolean"`
  followed by `const b: B = h.x`.
- Before repair, fixed Go and frozen 0.6.0 AOT both exited 2 with TS2322 at line 10;
  the prior vflow candidate exited 0. The prior vflow helper flattened `C | AB` and used
  symmetric whole-union assignability, so it removed `A` and `C` even though `y` is a wide
  overlapping union, not a non-uniform literal discriminant. Fixed Go's
  `isDiscriminantProperty` is false for `y`, so `h.x` must remain `All` and TS2322 must be
  retained.
- The earlier vflow evidence also bound only `tscs.exe`, not the rebuilt
  `TypeScriptCS.Core.dll`, and its audit preceded the final checker rebuild. That evidence
  method was rejected for final acceptance; vflow2 reruns after the final build and binds
  all checker/runtime hashes.

## Accepted implementation

- `Checker.Flow.cs` `NarrowPathTypeByDescendantConstraints` now applies a descendant
  constraint only when its leaf property is a discriminant of the current candidate
  members (`IsDescendantDiscriminantConstraint`: `IsDiscriminantKeyProperty` or the
  existing tuple/array `length` case). Constraints are applied to progressively narrowed
  candidates until fixed point, so multi-step discriminant chains such as `type` then
  `callee` still work while non-discriminant wide properties are ignored.
- Once eligible, member property types are filtered with `TypeRelations.AreComparable`,
  matching Go's `narrowTypeByDiscriminant` comparability contract instead of symmetric
  whole-union `IsAssignableTo`; nested union aliases are flattened only after eligibility.
- Two permanent Facts were added to `VueControlFlowClusterRegressionTests`:
  `WideOverlappingDescendantPropertiesDoNotFilterNestedUnion` (both single `typeof` and
  `typeof || typeof` retain TS2322 at lines 10 and 16) and
  `LiteralDiscriminantDescendantStillNarrowsNestedUnion` (literal `kind` discriminants still
  narrow without error). The class has 13 Facts.
- Rejected: retaining symmetric whole-union assignability or flattening without a
  discriminant gate left the confirmed漏诊. Rejected: relying on the old vflow audit as
  final evidence because it did not bind `TypeScriptCS.Core.dll` or run after the final
  rebuild.

## Verification and binding evidence

- Offline local-cache restore, then single-node Release build
  `-m:1 -nr:false --no-restore`: **0 warnings / 0 errors**.
- Final Release binding (captured before and after all evidence runs, unchanged):
  `TypeScriptCS.Core.dll` SHA-256
  `165a048f175279f9e0e6745e9cf66de250b75e69b1adf01bc852fe119ed534bc`;
  `tscs.dll` `b938c90659e84da7b1f5d085bb73e4c5379e0c5bd172a813638db8ea1177c97e`;
  `tscs.exe` `bf01af5144185266aa9e98591fd395c6851ea59870610e5c319cf0e5e5e00c7d`;
  Release tree digest `25d13e64b883026fbabe073063c09fa2bfe2ce8ef5dc37e7722b0566be4958ac`
  (8 files); `Checker.Flow.cs`
  `dfd580ef52d45a1f593b4e56f904ad76f90a56b26f25c65976423ec5ded33d7a`,
  `Checker.cs` `c8c958d110299efc00bc68170b0e0fbb9e699d643859eb47502be58261900e33`,
  regression test file `4ec4b1e2d5dce103bf71640dcca337567e1baea31b5dc6707ec65f6dba30725c`.
- TRX evidence under `artifacts/jan/vflow2/trx/`: new class **13/13 passed**
  (`vflow2-new-tests.trx`, SHA-256 `03327fb5…723e460`), targeted
  `Flow|Narrow|Aliased|Discriminant` **483/483 passed** (`vflow2-flow-cohort.trx`,
  `f07a8c05…7c33bce`), targeted `Enum|Const` **587/587 passed**
  (`vflow2-enum-const.trx`, `49fc013f…1cf9db3`), all 0 failed/skipped.
- Fixture runs captured raw stdout/stderr/exit for fixed Go, frozen 0.6.0 AOT, and final
  candidate: review counterexample exits **2 / 2 / 2** with TS2322 at `10:11`; variant
  fixture retains TS2322 at lines 10 and 16 for both `typeof` forms; positive
  `flow_positive.ts` and `utils_alias_use.ts` are clean on Go and final (frozen rc6 keeps
  the old failures); negative fixtures remain clean or retain their expected diagnostics.
- Isolated real Vue R6 check (input digest unchanged): Go **0**, frozen rc6 **23**, final
  candidate **17**; exactly the six control-flow diagnostics removed, **0 added**, 17
  remaining canonical blocks identical. Isolated stripped replay: Go **7**, frozen
  candidate **30**, final candidate **24**; same six removed, 0 added, 7/7 Go
  positions/codes retained (6/7 exact blocks, historical wording gap unchanged), residual
  17 equals R6 remaining. Final candidate audit stdout SHA-256 for R6 is
  `93065e18…7abc4b5` and frozen rc6 raw is `ba84148c…5c703`.
- Final manifest: `artifacts/jan/vflow2/evidence/final_evidence.json`; collector:
  `artifacts/jan/vflow2/scripts/collect_final_evidence.py`; raw outputs under
  `artifacts/jan/vflow2/outputs/`.

## Limits

Only the descendant-discriminant regression and its permanent tests were changed. The
remaining seventeen non-flow Vue residuals, Hono, blind105, official949, TypeNeg, the
1,104 artifact projection, AOT build, and full xUnit gate were not rerun; no performance
claim was made.
