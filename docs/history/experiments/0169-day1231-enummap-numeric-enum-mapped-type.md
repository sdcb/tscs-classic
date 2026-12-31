# Experiment 0169: day1231 enumMap numeric enum mapped type exit parity

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / enumMap.
- Status: **Accepted local candidate, intentionally uncommitted**. Starting HEAD
  `72f6fe787ae566251707f9b1b1e8b2cb8f143c2a` with a clean worktree; this task forbids commits,
  push, release, version changes, full xUnit, network access, cleanup, or changes to sibling
  trees. Work stayed in `d31-enumMap` and the final candidate remains Version `0.5.0`.
- Fixed oracle: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (TypeScript submodule
  `5848bc5157b22ff7f4e3369f4645a514a433b15f`), shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope guard: the three cases already being fixed in read-only sibling
  `../d31-blindFix` (sibling record Experiment 0147, migrated as Experiment 0151: `controlFlowCaching`, `taggedPrimitiveNarrowing`, and
  `esDecoratorsContextualTypes`) were not changed or claimed here. They remain fail in this
  worktree's frozen-105 projection.
- Independent evidence: `artifacts/night/enumMap/` with separate `inputs/`, `baselines/`,
  `outputs/`, `reports/`, `scripts/`, and `logs/`. Frozen inputs are the main-tree copies
  `manifest.json` SHA-256 `E382683F453E33A14099264E21AFCF3270F1B6249855741FBAAF944C4D0D1ADB`
  and `selection-lock.json` SHA-256
  `D71DA89D41575AE378123353E9DF12621ACF73B439EBB57679F3A8A96F7853CC`; the copied r14
  baseline results SHA-256 is `3BBEDE7F03616D9425384B6A0A9FB963010E5399A0B71BFE69E391648DFCA3DA`.

## Root cause and accepted change

The frozen `blind13x6/mapped/numericenummappedtype-034a94f1` case was the only remaining
exit-code mismatch after the three blindFix cases: candidate exited 2 with a false TS2322 at
`const x: E.ONE = e`, while the pinned oracle exited 0 with empty stdout. The candidate had
three stale enum/mapped assumptions:

1. A computed enum member was represented as a one-member union around the parent `EnumType`,
   so the parent enum reduced to `E.THREE | E` and `const e: E = E.ONE` could not narrow to a
   distinct `E.ONE` member.
2. `resolveMappedTypeMembers` did not expand fully known numeric enum keys into finite
   value-named properties, did not fold computed enum members to a numeric index signature,
   and lost duplicate numeric member entries.
3. Literal-key helpers read the display text (`E.ONE`) instead of the enum member's underlying
   value (`"0"` / `"x"`), so mapped properties were keyed by the wrong text.

The accepted fix models the pinned Go rules directly:

- `EnumType` now retains `MemberName` for computed members and an ordered
  `EnumNumericMember` list (including duplicate values). Enum relation, identity, and flow
  comparison include the member identity; `createComputedEnumType`-equivalent members keep
  their own numeric enum identity.
- `TypeOperations.EnumerateMappedKeyTypes` expands known numeric enum members into finite
  numeric-literal keys, while `NormalizeMappedIndexKey` turns computed `TypeFlagsEnum`-like
  keys into a `number` index signature. Repeated destinations merge with
  `CombineMappedPropertyTypes`, preserving unions for duplicate properties.
- Literal-key extraction uses `UnderlyingValue ?? Value`, fixing numeric and string enum
  member property names across mapped types and indexed access.
- Flow equality filtering keeps computed member identity, and constructor-only readonly
  writable property names include resolved computed names such as
  `ReactiveFlags.IS_SHALLOW -> "__v_isShallow"` so writes through `this[key]` follow the
  pinned `isAssignmentToReadonlyEntity` exemption.

## Rejected iterations retained

- The first filtered test run (`outputs/targeted/v1/`) failed 2/7 only because the new tests
  expected lines 6 and 8 instead of 5 and 7. Only the expectations were corrected; the v2/v4/v5
  runs pass all 8 tests.
- The Plan B wrapper attempt in `outputs/blind105-post-fix/` was rejected by its temporary-clean
  guard (engine exit 2) because the candidate worktree intentionally holds uncommitted source.
  The frozen conformance runner was then invoked directly against the unchanged manifest/lock
  inputs.
- The first R6 iteration (`outputs/r6-check-enumMap/`, `outputs/r6-emit-enumMap/`, and
  `reports/r6-audit.json`) was **rejected**: it removed the old Vue `errorHandling.ts` TS2353
  false positive but introduced a false TS2540 at `ref.ts(126,10)` because the constructor
  readonly-write exemption did not know the resolved computed property name. The subsequent
  resolved-name fix removed that regression; the final2 evidence below has 0 added
  diagnostics and 0 emit-file deltas.

## Targeted verification

- Offline single-node Release build (`dotnet build ... -c Release --no-restore -m:1 -nr:false
  -p:UseSharedCompilation=false --disable-build-servers`) completed with 0 warnings / 0 errors.
  Final candidate hashes: `tscs.exe`
  `194AC5D3335013969B41382D65A9150A1068673A102554E9EF7F86F9E8402153`, `tscs.dll`
  `87AC5AC011F58D0BAA47C52F26D1FBDD810D46E7D2B586616FC42A6878EB047D`, Core DLL
  `29296FC094CC7FC97531A43E466AB5935F60EDCF8A5689937467E9F9A82076A4`.
- New `NumericEnumMappedTypeRegressionTests`: **8/8** pass,
  `outputs/targeted/v5/numeric-enum-map-targeted-v5.trx` SHA-256
  `CFFEB02245E087C6ECCDBE3A5740DED476B9A295A699530B37434388E69CF098`. It covers the full
  original case, literal numeric keys and wrong value type, ambient numeric-enum numeric index,
  computed enum union merge, duplicate enum mapped property iteration, remapped duplicate
  destination union, ambient mixed-enum positive/negative narrowing, and the constructor
  readonly exemption/outside-constructor TS2540 negative.
- Adjacent targeted cohort (enum semantics/switch/condition/numeric value, computed enum keys,
  mapped union/type/relation, keyof mapped, index-signature writes): **70/70** pass,
  `outputs/targeted-adjacent/v3/numeric-enum-map-adjacent-v3.trx` SHA-256
  `12A55C1F57C8641683929035E7653A78252DE8789F78DF8739AD0C48CDBE37F3`.

## Frozen 105

- Final run: `outputs/blind105-final2/` (`results.json` SHA-256
  `1B51CEB665F00B8C26FE854D6622A447F3209AFF1D6CA4515CF8DE87C0453632`) audited by
  `reports/blind105-final2-audit.json` SHA-256
  `F863166FD9244A560674EC8B95CB7B0612F4251B3B451AF6547EC9C71F13C739`.
- Status: **66 pass / 23 fail / 16 skip → 67 pass / 22 fail / 16 skip** (105 total).
  Candidate full projections: 104 identical / 1 changed / 0 added / 0 removed; oracle full
  projections: 105/105 identical. The only changed case is
  `blind13x6/mapped/numericenummappedtype-034a94f1`, fail → pass, with empty stdout matching Go.
- Raw stdout comparison, excluding the 16 double-missing skipped cases as required by the
  current correction in `docs/history/index.md`: **73/89 → 74/89 executed raw stdout exact**,
  with 15 executed mismatches remaining (the audit's flat count is 90 = 74 executed + 16
  double-missing skips and is not cited as an executed total).
- Pre-fix independent evidence is retained in `outputs/blind105-pre-fix/` (66/23/16); the
  candidate target failure and oracle output are in `inputs/case/` and `outputs/pre-fix/`.

## R6 check/emit and 922-byte comparison

- Final check/emit outputs: `outputs/r6-check-enumMap-final2/` and
  `outputs/r6-emit-enumMap-final2/`; final audit `reports/r6-final2-audit.json` SHA-256
  `BC8ACE81989F50237624D9694BF6CC8267D67AAD355FB203A86D5A2AE14F89A7`.
- Check/emit candidate diagnostic counts are Vue **42 → 41**, Hono **45 → 45**,
  routing-controllers **0 → 0**, ts-essentials **0 → 0**. This is one diagnostic improvement and
  zero regressions: `reports/r6-baseline-delta.json` SHA-256
  `19537AA43EC49981597D5FC605EEFD1521C19FA3B67653D19ECCF8AF80950B18` records the only stdout
  delta as `removedCount=1`, `addedCount=0` — removal of the old false Vue
  `errorHandling.ts(49,3)` TS2353. Other projects are exact to r14. The strict baseline audit
  therefore reports `allExactBaseline=false` solely for this intentional improvement; it is
  not an artifact or diagnostic regression.
- Emit files: **922/922 byte-identical to direct Go** (Vue 248, Hono 314,
  routing-controllers 214, ts-essentials 146), 0 missing, 0 extra, 0 changed versus Go;
  0 changed versus the r14 baseline and 0 regression files. `directGo922Exact=true` in the
  final audit. No performance claim is made.
- Final Core DLL SHA-256 `29296F…76A4` matches both `blind105-final2` and `r6-*-final2` tool
  identity payloads.

## Residuals

- This worktree retains 22 fail / 16 skip in frozen 105 and 3 remaining exit-code mismatches
  from the original r14 set (the three cases owned by sibling `../d31-blindFix`); no sibling
  changes were imported or overwritten.
- R6 still retains candidate-only diagnostics relative to Go (Vue 41, Hono 45; baseline Vue was
  42, so this round improves Vue by one). R6 check/emit are intentionally not claimed as exact
  to the old r14 diagnostic baseline because the numeric-enum fix removes one old Vue false
  positive.
- General missing-element-access TS7053 reporting remains a pre-existing broader checker gap:
  probes with out-of-range mapped numeric keys in `inputs/probes/` still expose it. The
  product regression tests assert the supported negative type/duplicate/readonly boundaries and
  no existing test was weakened or removed; the frozen 105 target itself does not require that
  unrelated TS7053 path.
