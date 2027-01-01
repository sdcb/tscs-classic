# Experiment 0284: vFixFinal non-null/optional-chain aliased discriminant narrowing

> Integration provenance (2027-01-01): migrated from the `j03-vue` uncommitted final series; originally Experiment 0253 on that branch, renumbered to 0284. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `j03-vue` / `vFixFinal`.
- Status: **Accepted uncommitted repair** on base `8500b3e`, addressing the independent
  HOLD review of Experiment 0283. It fixes the over-reported TS2339 when an aliased
  condition compares `keyProp!.type` or `keyProp?.type` on a nullable union, adds two
  permanent Facts (19 total in the class), preserves all vflow/vflow2/vflowFinal/vFix
  gains, and records the existing baseline boundaries without expansion. No commit, push,
  tag, release, configuration/version change, network, subagent, cross-thread message,
  goal, AOT build, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  frozen 0.6.0 rc6 AOT `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  Isolated inputs, bounded three-way raw outputs, copied audit baselines, TRX, and final
  binding manifest live under `artifacts/jan/vFixFinal/`.

## Confirmed finding and accepted implementation

- Reviewer counterexample `const isDirKey = keyProp && keyProp!.type ===
  Kind.DIRECTIVE; if (!isDirKey) keyProp!.value = 'x'`: fixed Go has exit 0/no
  diagnostics; frozen 0.6.0 emits the old TS2339 and the pre-fix 0283 candidate also emits
  one TS2339 on `Attr | Dir`. Optional-chain forms `keyProp?.type` and
  `keyProp && keyProp?.type` likewise must remain clean after non-null/optional-chain
  nullish removal.
- The 0283 skip helper only checked whether the current root type contained nullish
  members. `TryGetStructuralFlowPath` had already unwrapped `!`, so `keyProp!.type` and
  `keyProp?.type` were wrongly skipped. `TryGetDiscriminantComparisonPath` now captures
  `rootNonNullAsserted` and rejects the nullish-skip path when either the root is non-null
  asserted or the property access is an optional-chain participant. Plain
  `keyProp.type` and explicit-undefined forms continue to take the Go-aligned skip path.
- Provenance: pinned Go `internal/checker/flow.go` `narrowTypeByDiscriminant` removes
  nullish members for `isNonNullAccess` and optional chains before discriminant filtering.
- Two permanent Facts were added to `VueControlFlowClusterRegressionTests`:
  `NonNullAndOptionalChainAliasedConditionsNarrowFalseBranches` (non-null, optional,
  `&&`+optional, reversed/parenthesized, reordered union, inline and true branches) and
  `PlainAndExplicitUndefinedAliasedConditionsStillReportMissingMember` (plain alias and
  explicit-undefined false branches keep two TS2339 on `Attr | Dir`).
- Rejected: the 0283 nullish-root skip without inspecting `!`/`?.`; rejected: removing
  the skip entirely (plain alias false branches would lose the vFix TS2339 fixes); rejected
  as scope expansion: the pre-existing assignment, non-contradiction alias-display and
  lower elaboration boundaries below.

## Matrix and baseline evidence

- `reviewer_nonnull.ts`: Go/frozen-rc6/final diagnostic counts **0/1/0**; final matches Go.
- `reviewer_optional_chain.ts`: Go/frozen-rc6/final **0/5/0**; final matches Go across
  optional alias, `&&`+optional, reversed non-null, and both true branches. The pre-fix
  subset was observed reporting two TS2339 errors (lines 15 and 33).
- `nonnull_optional_matrix.ts`: Go/final clean across flat `AB`, reordered `Dir | Attr`,
  non-null false, optional false, `&&`+optional false, reversed parenthesized, inline
  false and non-null/optional true branches; frozen rc6 retains its old errors.
- `negated_alias_controls.ts`: Go/final exact, two TS2339 on `Attr | Dir` for plain alias
  and explicit-undefined forms, proving the skip fix did not disable true diagnostics.
- All five copied `checka3` audit baselines reproduce `a2==Go` on four controls and the old
  true-branch gap in `variants`; `a3` differs on all five. Live 0283 matrices
  (`aliased_enum_false*`, `alias_branch_matrix`, `alias_negation_extra`) match Go exactly;
  `alias_display`/`alias_nested_display` preserve `ElementNode`/`Inner`; Vue
  `vue_slot_display` preserves the `ElementNode` first line and rc6 two-line form.
- vflowFinal contradiction/alias/order matrix still matches Go; `matrix_boundaries.ts:25`,
  `matrix_display.ts`, and Go's extra Vue elaboration line remain the same pre-existing
  boundaries recorded in Experiments 0265/0283. Wide-overlap, flow-positive and utils
  alias gains remain intact.
- Isolated real Vue R6: Go **0**, frozen rc6 **23**, vflowFinal prefix **17**, final **17**;
  exact six removals, zero additions, final stdout byte-identical to prefix. Stripped
  replay: Go **7**, rc6 **30**, prefix **24**, final **24**, byte-identical to prefix,
  7/7 Go positions retained, residual 17 matches R6. Input digests unchanged.
- Every batch probe ran with a Windows Job attached: **2 GiB** process+Job memory limit,
  15 s small-probe / 120 s project-probe timeout, and **2 MiB** capped stdout and stderr;
  no timeout or output-limit event occurred. Raw outputs carry the enforcement metadata.

## Verification, BuildSlot and binding evidence

- Every heavy build/test command was executed from the tree root through
  `. ../j03-another/artifacts/jan/permit/BuildSlot.ps1; Invoke-JanBuild -Action { ... }`.
  Release build `-m:1 -nr:false --no-restore`: **0 warnings / 0 errors**. Final candidate
  binding before/after all evidence runs is identical.
- Final binding: `TypeScriptCS.Core.dll`
  `52682f28907adbf76cfaa8017c501da4f5083f6245367d70dbd37133db03d1a0`;
  `tscs.exe` `bf01af5144185266aa9e98591fd395c6851ea59870610e5c319cf0e5e5e00c7d`;
  `tscs.dll` `9d1cb30b9bf11b54fb6d8bb4b6309903e99dd3f373db92ec21feae4207b6bdde`;
  Release tree `7535a73408bbec764fec683ec579b6d72438c2dc18896b1ae02d746d487a01f6`
  (8 files); `Checker.Flow.cs`
  `d98d0e315aad9c35564a3497723e06216d985717057f439fcf9bc656ab0cff04`,
  `Checker.cs` `c8c958d110299efc00bc68170b0e0fbb9e699d643859eb47502be58261900e33`,
  regression test file `a7f61a2e6e809b3bc51941bd7eac35ad510cbf181206702e220b82bfdc89b005`.
- TRX under `artifacts/jan/vFixFinal/trx/`: new class **19/19**, targeted
  `Flow|Narrow|Aliased|Discriminant` **489/489**, targeted `Enum|Const` **589/589**, all 0
  failed/skipped. Hashes: `vFixFinal-new-tests.trx`
  `a387abc520ed504a2022139fb3c6011a8783dfd6e2a087aff0bea85a1dcb2c6e`,
  `vFixFinal-flow-cohort.trx`
  `dc4774fb1bbf77db5ececcf4dc81914cabb29814f5f67ef0373eb877c02b503c`,
  `vFixFinal-enum-const.trx`
  `11373aefd726b8b7999f4e5a3341a3cf54e8b5396ff9e8c67ea861bee09a277f`.
- Manifest: `artifacts/jan/vFixFinal/evidence/final_evidence.json`; collectors:
  `collect_final_evidence.py` and Job runner `bounded_runner.py` under
  `artifacts/jan/vFixFinal/scripts/`; raw outputs under `artifacts/jan/vFixFinal/outputs/`.

## Remaining pre-existing boundaries and limits

- `matrix_boundaries.ts:25`: parent assignment followed by contradictory guards still
  lacks Go's TS2339 on `never` (frozen rc6 and final emit TS2367 only).
- `matrix_display.ts`: non-contradictory wide-union mismatch still displays flattened
  `A | B | C` instead of Go's `Flat`/`Nested`.
- `vue_slot_display.ts`: Go emits a deeper third elaboration line after the preserved
  `ElementNode`/`SlotNode` lines; rc6 and final share the shorter form.
- The remaining 17 non-flow Vue residuals, Hono, blind105, official949, TypeNeg, the 1,104
  artifact projection, full xUnit and AOT were not rerun. No performance claim is made.
