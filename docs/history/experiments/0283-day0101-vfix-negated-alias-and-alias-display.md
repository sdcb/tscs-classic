# Experiment 0283: vFix negated aliased-enum narrowing and alias display preservation

> Integration provenance (2027-01-01): migrated from the `j03-vue` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0283. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `j03-vue` / `vFix`.
- Status: **Accepted uncommitted repair** on base `8500b3e`, addressing the two new
  regressions confirmed by independent `checka3` audit. It restores Go behavior for negated
  aliased enum guards, preserves intact union-alias display during descendant narrowing,
  adds two permanent Facts (17 total in the class), and keeps the full vflow/vflow2/
  vflowFinal gains. No commit, push, tag, release, configuration/version change, network,
  subagent, cross-thread message, goal, AOT build, full xUnit run, or performance claim was
  made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  frozen 0.6.0 rc6 AOT `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
  New isolated inputs, three-way raw outputs, copied audit baselines, TRX, and binding
  manifest live under `artifacts/jan/vFix/`.

## Confirmed regressions and accepted implementation

- **Negated aliased enum condition:** `const isDirKey = keyProp && keyProp.type ===
  Kind.DIRECTIVE; if (!isDirKey) keyProp!.value = 'x'` must retain `Attr | Dir` and report
  TS2339. Go/frozen rc6 did so; the prior candidate exited 0. The fix in
  `Checker.Flow.cs` skips inlining the false branch of an aliased `&&` when a compared
  discriminant-property literal concerns a reference whose current union still has a
  nullish constituent. This mirrors Go `narrowType` for `&&` false (each operand is
  narrowed from the original type, and a discriminant comparison cannot narrow the
  nullish union). True-branch aliases, defined (non-nullish) aliases, inline conditions,
  reversed comparisons and parenthesized forms retain their Go narrowing.
- **Alias display preservation:** filtering `Child = ElementNode | Comment` must yield
  `ElementNode`, not expanded `A | B`. `NarrowPathTypeByDescendantConstraints` now rebuilds
  via recursive projection `ProjectDescendantNarrowedMember`: an intact alias subtree is
  returned as the original alias member, while only partially narrowed aliases expand to
  surviving members; contradiction still yields `never`, and wide non-discriminant unions
  remain untouched. This preserves `ElementNode`, nested `Inner`, and the earlier nested
  alias/contradiction fixes simultaneously.
- Two permanent Facts were added to `VueControlFlowClusterRegressionTests`
  (`NegatedAliasedEnumConditionKeepsBothUnionMembers`,
  `DescendantNarrowingPreservesIntactAliasDisplay`). The earlier
  `IndexedTypeGuardDoesNotHideUnguardedSlotMember` assertion was strengthened from merely
  containing `SlotNode` to requiring the Go/rc6 `ElementNode` first diagnostic line.
- Rejected: accepting enum property access as an alias literal without guarding the
  nullish false branch; rejected: reverting the enum alias gain entirely (it would lose
  the valid true-branch/vFor improvement); rejected: flatten-and-`new UnionType` rebuild
  (loses aliases); rejected as scope expansion: the pre-existing assignment, non-
  contradiction alias-display and deeper elaboration gaps listed below.

## Independent reproduction and variant matrix

- Read-only audit baselines from `j03-audit/checka3` were copied unchanged. For the four
  confirmed controls, `a2` equals Go; `a2` differs from Go only on the old true-branch
  nullable gap in `variants`; `a3` differs on all five regression inputs.
- Live Go/frozen-rc6/final checks:
  - `aliased_enum_false_nonnull.ts`: **1/1/1** diagnostics, final matches Go canonical
    TS2339 on `Attr | Dir`.
  - `aliased_enum_false_min.ts`: **2/2/2**, final matches Go TS18048 + TS2339.
  - `aliased_enum_false.ts`: **6/6/6**, final matches Go canonical.
  - `aliased_enum_variants.ts`: final **8/8** diagnostics matches Go canonical (the frozen
    rc6 still has the older true-branch nullable narrowing gap).
  - `alias_branch_matrix.ts` and `alias_negation_extra.ts` (including `!==`, `flag &&`,
    defined, reversed, parenthesized, inline and true-branch paths): final matches Go.
  - `alias_display.ts` and `alias_nested_display.ts`: Go/rc6/final canonical identical,
    displaying `ElementNode` and `Inner`.
  - `vue_slot_display.ts`: final first line is Go/rc6 `Type 'ElementNode' ...`; final equals
    rc6 canonical. Go's extra deeper elaboration line is an unchanged baseline gap.
  - Earlier vflowFinal contradiction/alias/order matrix, wide-overlap counterexamples,
    `flow_positive.ts`/`utils_alias_use.ts` gains and negative fixtures remain intact.
- Real isolated Vue R6: Go **0**, frozen rc6 **23**, vflowFinal prefix **17**, final **17**;
  exact six removals, zero additions, final stdout byte-identical to vflowFinal prefix.
  Stripped replay: Go **7**, rc6 **30**, prefix **24**, final **24**; final byte-identical to
  prefix, same six removals, 7/7 Go positions retained, residual 17 matches R6. Isolated
  input digests unchanged.

## Verification and binding evidence

- Offline local-cache restore and single-node Release build
  `-m:1 -nr:false --no-restore`: **0 warnings / 0 errors**. Candidate binding before/after
  all evidence runs is identical.
- Final binding: `TypeScriptCS.Core.dll`
  `bdb6459461c11491d7426eccdfb60a6b00e37f9b3955215661fa74adc0188b94`;
  `tscs.exe` `bf01af5144185266aa9e98591fd395c6851ea59870610e5c319cf0e5e5e00c7d`;
  `tscs.dll` `9d1cb30b9bf11b54fb6d8bb4b6309903e99dd3f373db92ec21feae4207b6bdde`;
  Release tree `c3b7ff961ed7d36e545602eadcef2d4667fd5a2387d039620612c64d402f5d45`
  (8 files); `Checker.Flow.cs`
  `87bba67a95d88492921b4ef89012a27182209e8979a64241e2424632f13c62ea`,
  `Checker.cs` `c8c958d110299efc00bc68170b0e0fbb9e699d643859eb47502be58261900e33`,
  regression test file `dc405f0ae0c7509e5a3ff1e8ec67c6f1c7bb83f9a1f9a4d90eae4085b1d07789`.
- TRX under `artifacts/jan/vFix/trx/`: new class **17/17**, targeted
  `Flow|Narrow|Aliased|Discriminant` **487/487**, targeted `Enum|Const` **589/589**, all 0
  failed/skipped. Hashes: `vFix-new-tests.trx`
  `c61c0f0de736601bec86624a3b17a6d07484419010869d196e42c28db9f7ff73`,
  `vFix-flow-cohort.trx`
  `39946b57804409c3428b9c3c04a82ca035e9b1c03321a01f62eb4917f459002d`,
  `vFix-enum-const.trx`
  `339515c730dbc0de75002f62564940d1e89a49239fe86c19e67dab061245997d`.
- Manifest: `artifacts/jan/vFix/evidence/final_evidence.json`; collector:
  `artifacts/jan/vFix/scripts/collect_final_evidence.py`; raw outputs under
  `artifacts/jan/vFix/outputs/`.

## Pre-existing boundaries recorded only

- `matrix_boundaries.ts:25`: parent assignment followed by contradictory guards still
  lacks Go's TS2339 on `never` in frozen rc6 and final (both emit TS2367 only).
- `matrix_display.ts`: non-contradictory wide-union mismatch still displays flattened
  `A | B | C` instead of Go's `Flat`/`Nested` aliases.
- `vue_slot_display.ts`: Go emits an additional third elaboration line after the
  preserved `ElementNode`/`SlotNode` lines; rc6 and final share the shorter two-line form.

## Limits

Only the two confirmed regressions and their permanent tests were changed. The remaining
17 non-flow Vue residuals, Hono, blind105, official949, TypeNeg, the 1,104 artifact
projection, full xUnit and AOT were not rerun; no performance claim was made.
