# Experiment 0267: j03-neg2 follow-up review of merged heritage shells and five missing properties

> Integration provenance (2027-01-01): migrated from the `j03-neg` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0267. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), `j03-neg` independent `neg2` follow-up slice.
- Status: **Accepted uncommitted follow-up candidate**. The two direct semantic gaps found by
  independent review of Experiment 0266 are reproduced against fixed Go and the frozen
  rc6-g2 baseline, fixed with scoped changes, and locked by four new permanent Facts.
  Experiment 0266 and its evidence remain unchanged.
- Provenance: base HEAD `8500b3e` plus the uncommitted Experiment 0266 candidate; pinned
  `typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen rc6-g2 baseline
  SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Scope: no commit, push, tag, release, version change, AOT publish, full xUnit run, network
  source, GPU use, or performance sample. All new probes and evidence are under
  `artifacts/jan/neg2/`.

## Confirmed blockers

1. **Inherited members of a later merged declaration were absent from relation shells.**
   For `Dict` split across two declarations, where the later declaration extends
   `RequiredBase { required: string }` and the earlier declaration owns the recursive
   `kind?: typeof useDict`, fixed Go reports `use-dict.ts(6,11) TS2741` for missing
   `required`. The frozen rc6-g2 baseline and the pre-fix Experiment 0266 candidate both
   exited 0 because `TryGetProvisionalInterfaceRelationProperties` read inherited properties
   only from the active declaration's `ProvisionalProperties`.
2. **Exactly five missing required members dropped the fifth name.**
   With cyclic `Dict` requiring `p1` through `p5`, fixed Go reports `TS2739` listing all five
   names. The pre-fix candidate stored at most four names and printed
   `p1, p2, p3, p4`. Pinned `relater.go` `reportUnmatchedProperty` lists all names when
   `len(props) <= 5` and truncates to four names with the remaining count only when
   `len(props) > 5`.

## Accepted changes

1. **Resolve base property names for non-active merged declarations** (`TypeResolver.cs`).
   When relation shells are requested for a declaration without an active resolution and
   that declaration has `extends`, each base is resolved under diagnostic suppression through
   `MaterializeHeritageBase` / `ResolveTypeForGrammarCheck`. Resolved object-base properties,
   and flattened properties from resolved intersection bases, are merged into the same
   relation-only shell list before that declaration's own shells. Provisional bases are
   skipped instead of recursively enumerating shells; cached real member tables, assignment
   timing, and the active-declaration path are unchanged.
2. **Match Go's five-versus-more missing-property boundary** (`TsType.cs`). The intersection
   missing-member aggregation now retains up to five names. Counts of two through five join
   every missing name under TS2739; counts above five retain the first four names and
   `and (count - 4) more` under TS2740.

## Rejected and not adopted

- **Recursive shell lookup through provisional bases (not adopted).** Re-entering
  `GetProvisionalRelationProperties` for a base whose own table is provisional could recurse
  across cyclic `extends`; the accepted helper reads a resolved base table and skips a
  provisional one, preserving the prior conservative boundary.
- **Broad formatter rewrite outside the new intersection aggregation (not adopted).** The
  pre-existing `IsObjectAssignableTo` formatter was left unchanged to keep this follow-up
  scoped to the two reproduced regressions. The new `IsIntersectionAssignableToObject`
  aggregation is covered at counts 5 and 6.

## Evidence

- **Three-way reproduction audit:** four `neg2` probes run against fixed Go, frozen rc6-g2
  baseline, and final candidate. Final candidate matches Go on all **4/4**; the frozen
  baseline differs on the three failing cyclic cases and matches only the valid positive
  case. Audit SHA-256
  `1392968284B1F30FB582F3E561D0C6440720657762BFCFBE51570A47DA51440A`
  (`artifacts/jan/neg2/audits/baseline-candidate-go.json`).
- **Permanent regressions:** four new Facts in `PolymorphicThisCycleRegressionTests`:
  later merged declaration missing inherited member (TS2741), satisfied inherited member
  positive control (exit 0), exactly five missing names (TS2739 lists all five), and six
  missing names (TS2740 first four plus `and 2 more`). Smallest new-Fact run: **4/4 PASS**.
- **Targeted xUnit:** full `PolymorphicThisCycleRegressionTests` **37/37 PASS**, TRX
  SHA-256 `8D368ECA56479438C419EF1A2EC96774D62A6785EFB2E001EBE1CDEB08BC93FC`; the same 12
  adjacent relation/index/diagnostic classes as Experiment 0266 **89/89 PASS**, TRX SHA-256
  `EB5456C2E3AED78C369CB1928BF0EC01FF50EEE03F5BCE358653BA86E0DB70BC`; eight heritage and
  merged-declaration classes **63/63 PASS**, TRX SHA-256
  `1161B5261E55EB77A03D49B144AD9C3BBC81132C43FF4F15F56E42BD77B8FCAF`. Zero skipped.
- **Probe audit:** all 8 probes from Experiment 0266 plus the 4 new `neg2` probes match fixed
  Go on normalized stdout and exit status, **12/12**, SHA-256
  `D4F61948EA8B5B8B95F4A533C91C5A5C41D9368EF6D5C7405301D9BF2975AE77`
  (`artifacts/jan/neg2/audits/probe-comparison.json`).
- **Frozen TypeNeg60 recheck:** **60/60 diagnostic-key exact**, zero skip and zero
  one-sided missing; unchanged 60 exit-status matches. Normalized stdout text remains
  **48/60** with the same four text improvements vs frozen candidate (004, 007, 047, 056)
  and the same 12 pre-existing message-only differences. Summary SHA-256
  `C13B4F676009186B3E325F844FEFB4DE84DE7F395F4657686CCFE32259076695`
  (`artifacts/jan/neg2/runs/type-neg-cli-01/summary.json`).
- **Offline build:** single-node Release build with `-m:1 -nr:false` and
  `-p:UseSharedCompilation=false`: 0 warnings / 0 errors. Final Core DLL SHA-256
  `FFBF551F82E33D38AF751E7C8163D4F1C82D2337B476EFBBA3DE2A917FDD738A`; CLI DLL SHA-256
  `642EA940B8DB36489353E6EE8A7A76097AFE53E6E0CB1561522B6DBD53C6730C`.
- `git diff --check` passes. Experiment 0266 record is preserved; this record and the history
  index append the follow-up evidence.

## Limits

Full serial xUnit, Native AOT, blind105, official949, R6 check/emit, and performance
measurements remain outside this constrained slice. The working tree remains uncommitted;
the 12 pre-existing TypeNeg message-only differences remain out of scope.
