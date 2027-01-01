# Experiment 0269: j03-neg222 primitive apparent-member handling in intersection missing scan

> Integration provenance (2027-01-01): migrated from the `j03-neg` uncommitted final series; originally Experiment 0252 on that branch, renumbered to 0269. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), `j03-neg` independent `neg222` follow-up slice.
- Status: **Accepted uncommitted follow-up candidate**. The review's new regression is
  reproduced and removed: the current candidate no longer adds `length` as a second missing
  property when `string.length` is an apparent source member. Fixed Go's actual output differs
  from the static review claim and from the frozen rc6-g2 baseline; that pre-existing
  diagnostic-shape boundary and the previously measured old boundaries are recorded without
  broadening this change.
- Provenance: base HEAD `8500b3e` plus the uncommitted Experiments 0266-0268 candidate;
  pinned `typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen rc6-g2 baseline
  SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Scope: no commit, push, tag, release, version change, AOT publish, full xUnit run, network
  source, GPU use, or performance sample. New probes, audits, and test logs are under
  `artifacts/jan/neg222/`.

## Confirmed regression and actual oracle

For:

```ts
interface Target { missing: string; length: number }
declare const s: string & { z: number }
const t: Target = s
```

- Current pre-fix candidate (Core DLL SHA-256
  `A9074589A649FFF1C185E206A2C7F0B39776388C34092B8C516C0B188556368A` and CLI DLL prefix
  `94C7CF9E`) emitted `TS2739: ... missing, length`, wrongly counting `string.length` as a
  second missing property in the newly added multi-missing pre-scan.
- Frozen rc6-g2 baseline emits a single `TS2741` for `missing`.
- Fixed Go actually emits `TS2322: Type 'string & { z: number; }' is not assignable to type
  'Target'.` with the chained line `Property 'missing' is missing in type 'String & { z:
  number; }' but required in type 'Target'.` Thus the static review claim that Go and the
  baseline both emit direct TS2741 is not exact; the outer-chain difference already exists
  in the frozen baseline.
- Final candidate restores the frozen baseline's single `TS2741` for `missing` and no longer
  reports `length`. This removes the newly introduced TS2739 regression while avoiding a
  broad rewrite of existing primitive-intersection error wrapping.

Two further probes measure old boundaries shared by frozen baseline and final candidate:

- `interface Target { length: number }` with `declare const s: string & { z: number }`:
  fixed Go exits 0, while baseline and candidate both emit `TS2741` for `length` because the
  pre-existing main intersection property pass does not consume primitive apparent members.
- The old single-object five-missing fixture from Experiment 0268 still prints four names on
  baseline/candidate versus all five on Go; it remains unchanged and outside this fix.

## Accepted change

- **Include primitive apparent properties in the missing-property pre-scan** (`TsType.cs`).
  `IntersectionProvidesProperty` now maps primitive intersection constituents through the
  existing `TryGetPrimitiveApparentType` and accepts properties exposed by that apparent
  object, also consulting the existing string-apparent resolver. This mirrors pinned Go
  `getPropertiesOfUnionOrIntersectionType` -> `getPropertiesOfType` ->
  `getReducedApparentType` for deciding whether a later target property is absent. The main
  property relation and diagnostic-chain wrapper are intentionally unchanged.

## Rejected and not adopted

- **Assuming fixed Go emits direct TS2741 and encoding that as the oracle (rejected by direct
  run).** The measured Go output is an outer TS2322 chain. The permanent test locks the
  restored baseline/no-second-missing regression rather than misquoting Go.
- **Changing the main intersection member pass to resolve all primitive apparent values
  (not adopted).** The `{ length: number }` probe confirms a pre-existing gap in both frozen
  baseline and candidate; expanding the task to that boundary would alter broader primitive
  intersection semantics beyond the new pre-scan regression.
- **Changing the old single-object missing-property formatter (not adopted).** It remains a
  separately recorded boundary from Experiment 0268.

## Evidence

- **Permanent tests:** new `IntersectionPrimitiveApparentRelationRegressionTests` contains
  three Facts: the reviewed long-form `missing,length` regression, an explicit-`length`
  negative control, and a fully satisfied positive assignment. Smallest run **3/3 PASS**,
  TRX SHA-256 `F0252E34B9AF49311FC1B15AE7536EEA925248C41D4BF5C1E1CF45257CF6AA93`.
- **Three-way audit:** three `neg222` probes run against fixed Go, frozen rc6-g2 baseline,
  and final candidate. Candidate matches frozen baseline on **3/3** probes, proving the new
  TS2739 regression is gone. Candidate matches Go on **1/3** (explicit-length control); the
  two mismatches are the documented pre-existing outer-chain and length-only boundaries.
  Audit SHA-256 `5148B4721F51558D2331DF1F672D612C0EDDC1CB9CFD139197CA8F8A78C8D6A1`
  (`artifacts/jan/neg222/audits/baseline-go-candidate.json`).
- **Cumulative probe audit:** 19 probes from rounds 0266-0269, **16/19** exact Go stdout and
  exit; mismatches are `neg22/single-object-five-missing` and the two documented `neg222`
  old boundaries. Audit SHA-256
  `734DF6EF751BEBF09B538AAF06453F743B3002C2E876A3B3D8E877F56ADE7997`
  (`artifacts/jan/neg222/audits/probe-comparison.json`).
- **Targeted xUnit:** full `PolymorphicThisCycleRegressionTests` **40/40 PASS**, TRX SHA-256
  `151B6A8078A094BBDCDAACB192A4A19A5BE7F201592490151CF8C03E65FEE33B`; expanded adjacent
  relation/index/diagnostic cohort (previous 12 classes plus new test class) **92/92 PASS**,
  TRX SHA-256 `65548C9FE4DD68B763497DE134C2A78EDB7C225EB33ACEBC2BFB560AB65D3ED4`;
  heritage/merge cohort **63/63 PASS**, TRX SHA-256
  `7921B2BC690B176E9E59234AA2F7CF1CB82609D32916CEC037500372EE23003E`; primitive/intersection
  related classes **43/43 PASS**, TRX SHA-256
  `4391FFEA348460F823B7EFC221470A694DB59F2F36989B8CCE6BF25F5A8CD6E5`. Zero skipped.
- **Frozen TypeNeg60:** **60/60 diagnostic-key exact**, 60 exit-status matches, zero skip and
  zero one-sided missing; normalized stdout remains **48/60** with the same four improved
  texts and same 12 pre-existing message-only differences. Summary SHA-256
  `B26BFD5A2F4AEF108D570814A79489CECFC18FA0D4DECD65ED50E8875CC4AD94`
  (`artifacts/jan/neg222/runs/type-neg-cli-01/summary.json`).
- **Offline build:** single-node Release build with `-m:1 -nr:false` and
  `-p:UseSharedCompilation=false`: 0 warnings / 0 errors. Final Core DLL SHA-256
  `9D71346E4E7B03830FD7BB3F038F93AB936BA5EBA9BF2278CED743E870A49DBF`; CLI DLL SHA-256
  `94C7CF9EB9C8D23F3F88A2B44E64AF36D11DEE77B571799E03C49EE5ACB73C19`.
- `git diff --check` passes. Experiments 0266-0268 remain unchanged; this record and the
  history index append the evidence.

## Limits

Full serial xUnit, Native AOT, blind105, official949, R6 check/emit, and performance
measurements remain outside this constrained slice. The working tree remains uncommitted;
the outer TS2322 diagnostic chain for primitive intersections, the `string.length`-only
boundary, the single-object five-missing formatter, and 12 TypeNeg message-only differences
remain outside this change.
