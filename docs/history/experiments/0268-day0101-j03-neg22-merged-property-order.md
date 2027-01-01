# Experiment 0268: j03-neg22 follow-up on merged property order and namespace review claim

> Integration provenance (2027-01-01): migrated from the `j03-neg` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0268. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), `j03-neg` independent `neg22` follow-up slice.
- Status: **Accepted uncommitted follow-up candidate**. The review's property-order blocker
  is reproduced and fixed. The cross-file namespace blocker is not reproducible: fixed Go,
  frozen rc6-g2 baseline, and pre-fix candidate all emit the same TS2741. The separately
  noted single-object five-missing boundary is independently reproduced and recorded without
  expanding this slice. Experiments 0266 and 0267 remain unchanged.
- Provenance: base HEAD `8500b3e` plus the uncommitted Experiments 0266/0267 candidate;
  pinned `typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen rc6-g2 baseline
  SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Scope: no commit, push, tag, release, version change, AOT publish, full xUnit run, network
  source, GPU use, or performance sample. New probes, audits, and logs are under
  `artifacts/jan/neg22/`.

## Review disposition

1. **Cross-file namespace merged heritage (not reproducible, no code change).** For three
   script files declaring `namespace N`, with `Dict` split across `a.ts` and `b.ts` and
   `b.ts` extending `RequiredBase`, fixed Go emits
   `c.ts(6,13) TS2741: Property 'required' is missing in type 'A & B' but required in type 'Dict'.`
   The frozen rc6-g2 baseline and the pre-fix candidate (SHA-256 prefix `642EA940B8DB`)
   emit the identical diagnostic and exit 2. The static claim that missing
   `PushDeclarationNamespace` causes this candidate to exit 0 is therefore rejected by
   direct measurement; a permanent Fact locks the observed behavior.
2. **Merged declared properties must precede inherited properties (confirmed and fixed).**
   With cyclic `Dict` declaring `p1` in the first declaration and extending `RequiredBase`
   (`r1`) while declaring `p2` in the second, fixed Go reports
   `TS2739 ...: p1, p2, r1`. The frozen baseline exits 0 and the pre-fix candidate reports
   `p1, r1, p2` because its non-active declaration appended inherited shells before its own
   shells.
3. **Single-object five-missing boundary (old boundary, recorded separately).** A cyclic
   `Dict` with required `p1` through `p5` and a single-interface source `A` yields
   `TS2739` with all five names on fixed Go, exit 0 on the frozen baseline, and
   `p1, p2, p3, p4` on the current candidate through the pre-existing
   `IsObjectAssignableTo` formatter. This path was not introduced or widened in this slice,
   and is retained as a measured boundary rather than changed speculatively.

## Accepted changes

- **Separate declared and inherited shell groups** (`TypeResolver.cs`).
  `TryGetProvisionalInterfaceRelationProperties` now returns declared shells and inherited
  shells separately. Active inherited tables and resolved bases of non-active merged
  declarations populate the inherited group; each declaration's own property signatures
  populate the declared group.
- **Merge all declarations before appending inherited shells** (`Symbols.cs`).
  `TryGetProvisionalRelationProperties` merges declared shells in declaration order across
  all merged declarations, then appends inherited shells whose keys were not explicitly
  declared. This mirrors pinned Go `internal/checker/checker.go` `getNamedMembers`, which
  places explicit merged members before inherited members. First-occurrence positions remain
  stable and duplicate keys within a group keep the previous replacement behavior.

## Rejected and not adopted

- **Adding `PushDeclarationNamespace` for the reported namespace failure (rejected as
  unnecessary for the measured counterexample).** The exact reviewed input already matched
  Go and the frozen baseline on the pre-fix candidate; no speculative scope change was made.
- **Fixing the old `IsObjectAssignableTo` four-name truncation in this slice (not adopted).**
  The independent probe confirms the existing boundary, but the review did not use it as a
  hold basis and changing the older formatter would broaden this follow-up beyond the
  confirmed ordering regression.

## Evidence

- **Three-way negative/positive probes:** four `neg22` probes run against fixed Go, frozen
  rc6-g2 baseline, and final candidate. Namespace merged heritage matches Go on all three
  versions. Property-order negative moves from pre-fix `p1, r1, p2` to Go-identical
  `p1, p2, r1`; satisfied property-order positive exits 0. Final candidate matches Go on
  **3/4** probes, with the sole mismatch being the recorded old single-object five-missing
  boundary. Audit SHA-256
  `BA9EF6B6EE6DA56BE0C61CF369418AE483E4FD606CFCBA26117F0D4C6FD38F78`
  (`artifacts/jan/neg22/audits/baseline-candidate-go.json`).
- **Cumulative probes:** all 8 Experiment 0266 probes, 4 Experiment 0267 probes, and 4
  `neg22` probes re-run against fixed Go: **15/16** exact stdout and exit status; the only
  mismatch is `neg22/single-object-five-missing`. Audit SHA-256
  `5AA097833243DCAAB0CE7D05A1DBE175C32695723DBED11DB145C0EA7F609E4B`
  (`artifacts/jan/neg22/audits/probe-comparison.json`).
- **Permanent tests:** three new Facts cover cross-file namespace merged heritage behavior,
  declared-before-inherited ordering, and the satisfied ordering positive control. Smallest
  new-Fact run **3/3 PASS**. Full `PolymorphicThisCycleRegressionTests` is now **40/40
  PASS**, TRX SHA-256 `4E32C4A793532F4253A26EB8C6543BB77F32B379DE701F6C52806C63D4051C15`.
- **Adjacent xUnit:** the same 12 relation/index/diagnostic classes **89/89 PASS**, TRX
  SHA-256 `7C20AEBBC20E890CD31CA738B082E1054F811CD06D1D99BDB73DE04E33D44DD2`; eight
  heritage/merge classes **63/63 PASS**, TRX SHA-256
  `3B032ED995D554019EB46CC16950B7CFF8159242D3169628607DB17FFCA649F4`. Zero skipped.
- **Frozen TypeNeg60:** **60/60 diagnostic-key exact**, 60 exit-status matches, zero skip and
  zero one-sided missing; normalized stdout remains **48/60** with the same four text
  improvements (004, 007, 047, 056) and same 12 pre-existing message-only differences.
  Summary SHA-256 `10EFC9CD7936107938CE8FB8C1F4175615E3359C81032F4898584278FC2BF24E`
  (`artifacts/jan/neg22/runs/type-neg-cli-01/summary.json`).
- **Offline build:** single-node Release build with `-m:1 -nr:false` and
  `-p:UseSharedCompilation=false`: 0 warnings / 0 errors. Final Core DLL SHA-256
  `A9074589A649FFF1C185E206A2C7F0B39776388C34092B8C516C0B188556368A`; CLI DLL SHA-256
  `94C7CF9EB9C8D23F3F88A2B44E64AF36D11DEE77B571799E03C49EE5ACB73C19`.
- `git diff --check` passes; Experiments 0266 and 0267 are preserved and this record plus the
  index append the follow-up evidence.

## Limits

Full serial xUnit, Native AOT, blind105, official949, R6 check/emit, and performance
measurements remain outside this constrained slice. The working tree remains uncommitted;
the old single-object five-missing boundary and the 12 pre-existing TypeNeg message-only
differences remain outside this change.
