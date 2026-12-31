# Experiment 0233: day0101 a5Prep combined all4 and final neg3 preflight

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0232; it is assigned anchor Experiment 0233 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 night shift / `p06-a5Prep`.
- Status: **Accepted uncommitted preflight candidate** on base `490d8abf7b9af4d235575e1c32c1845279243611`. This composes the `p06-all4` product/tests with the final `p06-neg` neg3 working-tree source and regression test. Candidate logic was not edited during integration. No commit, push, release, tag, deployment, configuration change, version change, full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; `p06-all4` frozen patch SHA-256 `7B9D791936C02E964B00B0928E032B9CF9E61FF66A7759A75161A5D447294C27`; captured final neg3 source patch SHA-256 `EAF3836893F7F73DB47722A5D7B66BF5EE3D79C4B77AB0643C2DCE2FF0A64019`. Native AOT candidate is 20,044,800 B, SHA-256 `19D9DFA954ECA728334D27ABE1F47B76BEEAD2189B255F0DD1EA4A8FB2193E2A`, reporting `Version 0.5.0`.

## Candidate composition and conflict check

- `p06-all4` contributes 13 files: 8 product files and 5 test files (one revised and four added).
- The final `p06-neg` working tree was captured after the neg2 freeze; it touches three files later than the neg2 evidence and its permanent `PolymorphicThisCycleRegressionTests` class has 20 facts. Source hashes are recorded in `artifacts/night/a5Prep/inputs/source-snapshot.json`. The historical `neg/` and `neg2/` evidence was read only and retained unchanged.
- Both patches passed individual checks on `490d8ab`. Applying `all4` to a temporary target index and then checking the captured neg3 source patch passed with no textual conflict. The final working tree equals that merged target index exactly; `git diff --check` passed.
- The overlapping product files retain both sets of changes: `p06-all4`'s Flow/Helpers/Classes/retention work and final `p06-neg`'s Symbols and TypeResolver changes compose without altering either candidate's logic. A first mechanical all-in-one patch translation failed only because an ambiguous duplicated TypeResolver hunk lacked enough context; applying the unchanged reverse diff against the staged target resolved tooling context, with zero product edits. No compiler-logic experiment was rejected.

## Verification

- Offline single-node Release restore/build for tests (`-m:1 -nr:false`): 0 warnings, 0 errors. Targeted xUnit cohort: **176/176 passed**, 0 failed, 0 skipped (all4 46 + final neg3 neighborhood 130).
- TypeNeg60 with read-only pinned inputs and fixed Go: **59/60 Go-exact**; 056 remains the only residual. Against read-only `d31-scopePatchD g1` reference: 50/60 exact, with the 49 baseline exact cases retained and ten improvements.
- Frozen blind105: **76 pass / 13 fail / 16 skip**; raw stdout audit excludes 16 skips, fail-closes on missing/null fields, and reports **83/89** ordinal exact matches, 0 missing-both and 0 one-sided.
- Real Zod9: **9/9** normalized stdout exact and exitMatch, all inputs unchanged, 0 timeout/OOM; raw stdout exact is 0/9 under the normalized gate.
- Real R6 check and emit both report **Vue 23 / Hono 31 / routing-controllers 0 / ts-essentials 0**. Full-stdout comparison to `scopePatchD g1` has added 0 / changed 0, with Vue removing 10 and Hono removing 8 diagnostics; no new regressions.
- Direct-Go artifact audit: **922/922** byte-identical (461 JS + 461 maps), 0 missing, 0 extra, 0 changed from baseline, 0 regressions.
- Vue API break/recovery shadow: all 7 generations have shadow 0 and equal cold/warm diagnostics; gen3 is `Incremental` with 133 diagnostics, 0 shadow and `callbacksConserved=true`.

## Evidence and remainders

- Rollup: `artifacts/night/a5Prep/summary.json`; inputs: `artifacts/night/a5Prep/inputs/source-snapshot.json`; captured source patch and conflict index: `artifacts/night/a5Prep/conflicts/`.
- Build/tests/AOT/TypeNeg/blind/R6/Vue evidence: `artifacts/night/a5Prep/runs/g1/`; audit files: `artifacts/night/a5Prep/audits/`; scripts: `artifacts/night/a5Prep/scripts/`.
- Residuals are TypeNeg 056, blind105 13 failures / 16 skips / 6 executed raw mismatches, and R6 Vue 23 / Hono 31. Official949 and full xUnit were not rerun in this preflight. Evidence is diagnostic only; no performance claim is made.
