# Experiment 0265: vflowFinal contradictory descendant guard reaches never

> Integration provenance (2027-01-01): migrated from the `j03-vue` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0265. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `j03-vue` / `vflowFinal`.
- Status: **Accepted uncommitted repair** on base `8500b3e`, superseding the vflow2
  candidate recorded in Experiment 0264 for contradictory descendant guards. It fixes the
  reviewer-confirmed missing TS2339 after a second contradictory guard, adds two permanent
  Facts (15 total in the class), preserves all vflow/vflow2 gains, and records two
  pre-existing baseline boundaries without expanding scope. No commit, push, tag, release,
  configuration/version change, network, subagent, cross-thread message, goal, AOT build,
  full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Frozen 0.6.0 rc6 AOT baseline
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New isolated inputs, four-way raw matrix outputs (Go, frozen rc6, vflow2 prefix,
  final), TRX, scripts, and final hash manifest live under `artifacts/jan/vflowFinal/`.

## Reviewer finding and independent reproduction

- The reviewer counterexample uses `kind` and `sub` literal discriminants on `A | B | C`:
  `if (h.x.kind === "a" && h.x.sub === "y") return h.x.a`.
- Fixed Go emits `TS2367` at `8:27` plus `TS2339` on type `never` at `9:16`; frozen 0.6.0
  also emits both diagnostics (with its old `All` display for TS2339). The vflow2 prefix
  candidate emitted only `TS2367`, proving a new missing-diagnostic regression.
- Cause: the vflow2 fixed-point loop stopped at `kept.Length == 1`, and
  `IsDescendantDiscriminantConstraint` rejected a single candidate. After `kind === "a"`
  reduced the flow type to `A`, the contradictory `sub === "y"` guard was skipped instead
  of narrowing `A` to `never`.

## Accepted implementation

- `Checker.Flow.cs` `NarrowPathTypeByDescendantConstraints` now continues constraint
  processing while `kept.Length > 0`; discriminant eligibility is checked against both the
  original flattened declared union and the current candidate set. Per fixed Go
  `getDiscriminantPropertyAccess`, the declared union remains the eligibility source when
  the computed type is its subset, so a later contradictory guard still filters the
  single-member result.
- When a discriminant constraint eliminates all candidates, the helper returns
  `PrimitiveType.Never` instead of falling back to the raw union, matching fixed Go's
  `narrowTypeByDiscriminant` result and `never` diagnostics.
- Two permanent Facts were added to `VueControlFlowClusterRegressionTests`:
  `ContradictorySecondDescendantGuardReachesNeverAndValidPathsStayClean` and
  `DescendantContradictionMatrixCoversAliasesOrderEnumAndBoolean` (15 Facts total).
- Rejected: the vflow2 loop bound and single-member eligibility check above. Rejected:
  returning the raw union on an empty candidate set (it could keep a TS2339 but would not
  match Go's `never` diagnostic or display). Rejected as scope expansion: changing the two
  pre-existing baseline boundaries listed below.

## Variant matrix and baseline distinction

All matrix runs captured raw stdout/stderr/exit for fixed Go, frozen 0.6.0 AOT, the frozen
vflow2 prefix candidate, and the final candidate:

- `reviewer_contradiction.ts`: Go/rc6/prefix/final block counts **2/2/1/2**; prefix omits
  TS2339 (new regression), final matches Go canonical output exactly with type `never`.
- `matrix_aliases.ts` (flat, nested, and inline union aliases plus valid paths): block
  counts **6/6/3/6**; prefix omits all three TS2339; final matches Go canonical output
  exactly. The old frozen candidate also had an unrelated valid-path nested-alias error.
- `matrix_order_boolean_enum.ts` (reversed condition order, reordered union, enum and
  boolean literals, plus valid paths): block counts **8/8/4/8**; prefix omits four TS2339;
  final matches Go canonical output exactly. Frozen rc6 had different old displays
  (`All`, flattened unions, TS2551).
- `matrix_boundaries.ts`: optional-discriminant path is clean on all four; missing-property
  path keeps both Go TS2339 diagnostics on prefix/final (frozen rc6 kept only one); assigned
  parent contradiction at line 25 remains a pre-existing gap (see below).
- `matrix_display.ts`: non-contradictory wide-union assignment keeps Go TS2322 on all, but
  Go displays aliases `Flat`/`Nested` while rc6, prefix, and final display flattened
  `A | B | C`; pre-existing display boundary unchanged.
- `wide_overlap_counterexample.ts` and `wide_overlap_variants.ts`: Go, rc6, prefix, and
  final all retain TS2322 at the vflow2 review location(s); vflow2 direct target preserved.
- `flow_positive.ts`/`utils_alias_use.ts`: Go, prefix and final clean, frozen rc6 keeps old
  failures; `flow_negative.ts` clean on all; `utils_alias_wrong.ts` retained on Go/prefix/
  final. Original six-diagnostic control-flow gains preserved.
- Isolated Vue R6: Go **0**, frozen rc6 **23**, vflow2 prefix **17**, final **17**; removed
  exact six, added 0, final stdout byte-identical to prefix. Isolated stripped replay: Go
  **7**, frozen rc6 **30**, prefix **24**, final **24**; same exact six removals, 7/7 Go
  positions/codes retained, final stdout byte-identical to prefix. Inputs digest-unchanged.

## Pre-existing boundaries recorded only

- `matrix_boundaries.ts:25` (assigning `h.x` before contradictory descendant guards): Go
  emits TS2367 plus TS2339 on `never`; frozen rc6, vflow2 prefix, and final all emit only
  TS2367. The gap exists in both baseline and prefix and is outside this regression fix, so
  it is recorded without code expansion.
- `matrix_display.ts`: diagnostic alias display for non-contradictory wide-union mismatch
  is flattened in rc6/prefix/final versus Go's named aliases. This display difference also
  exists in the baseline and prefix and is recorded only.

## Verification and binding evidence

- Offline local-cache restore and single-node Release build
  `-m:1 -nr:false --no-restore`: **0 warnings / 0 errors**. Evidence ran after the final
  build; candidate binding before/after all runs is identical.
- Final binding: `TypeScriptCS.Core.dll`
  `f203e25f0a664b8fce653f0c8e94be302ed627321b6abebf1427a981e2a0b7e4`;
  `tscs.exe` `bf01af5144185266aa9e98591fd395c6851ea59870610e5c319cf0e5e5e00c7d`;
  `tscs.dll` `b938c90659e84da7b1f5d085bb73e4c5379e0c5bd172a813638db8ea1177c97e`;
  Release tree `92472e3738cc754b3e1c3b4fdac20a7cda441183814973b3bb9baad46d905f98`
  (8 files); `Checker.Flow.cs`
  `31c5c03acca216d2a0cb66b996a6220744e5ff489e4fa089f877d610dcef8467`,
  `Checker.cs` `c8c958d110299efc00bc68170b0e0fbb9e699d643859eb47502be58261900e33`,
  test file `586a680c4d796239190d6e1d46da36bd448d88466063950216de3f9fd7744b6e`.
  The frozen vflow2 prefix binary binding matches the Experiment 0264 manifest exactly.
- TRX under `artifacts/jan/vflowFinal/trx/`: new class **15/15**, targeted
  `Flow|Narrow|Aliased|Discriminant` **485/485**, targeted `Enum|Const` **588/588**, all
  0 failed/skipped. Hashes: `vflowFinal-new-tests.trx`
  `2fdec5f84aae561a9f0cc2e90991e7d6eddcf329cda68a531d125a92278e0ae9`,
  `vflowFinal-flow-cohort.trx`
  `a646126079b682edfaf3863281d3689b56159f0855d018e7abf6bd57c966aa19`,
  `vflowFinal-enum-const.trx`
  `6960a9ee741835382b71294bdc6723d649af32c9c5b0126762963adfe97fbd1b`.
- Full manifest and raw-output hashes: `artifacts/jan/vflowFinal/evidence/final_evidence.json`;
  collector `artifacts/jan/vflowFinal/scripts/collect_final_evidence.py`; raw outputs under
  `artifacts/jan/vflowFinal/outputs/`.

## Limits

Only the contradictory-descendant regression and its permanent tests were changed. The
remaining seventeen non-flow Vue residuals, Hono, blind105, official949, TypeNeg, the 1,104
artifact projection, full xUnit, and AOT were not rerun; no performance claim was made.
