# Experiment 0166: day1231 zKeyB final + zRelD independent verification and Over<T> matrix

Date: 2026-12-31 (Asia/Shanghai), day1231 / zFullB

- Status: **Independent verification PASS; retained uncommitted in the worktree.** This
  upgrade replaces the previous zodJoin overload-holder key identity with the final
  read-only d31-zodSafe zKeyB repair, retains the d31-zRelD recursive indexed-interface
  heritage fix, and includes the new fourth ZodKeyInstantiationBoundTests regression.
  zRelB was not taken while it is still under revalidation.
- Provenance: base clean HEAD before edits was
  315cf4e3ccd0e07463491cf6c281bb2327a26b4d (blindB + zodDefault); pinned typescript-go
  89d5d5b2849a0db0957065889ca58536fa6d2e4a; fixed oracle tsgo.exe SHA-256
  28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5.
  Candidate managed tscs.exe SHA-256 9862D8C386795EFABCC8AE4BB6E98F14CAE8161652DA422F549E070D8A4E1719,
  tscs.dll 90B601460AAF87F1B7CAEA74794C293BEEA6773BCDA57230FDC198C1824C6F54,
  TypeScriptCS.Core.dll 27775A0811FC9C6A0B194B0A41A7A1DBA41D73B4482E32FE024D6CE05A96F80B.
- Independent evidence root: artifacts/night/zFullB/, with inputs, Go baselines,
  candidate outputs, R6 outputs, work roots, scripts, backups and runs in separate
  paths. The existing artifacts/night/zFullD/ evidence was not modified. No network,
  full xUnit, commit, push, version/tag, release, deployment or performance claim was
  made.

## Exact combination and upgrade scope

- Source changes are the canonical key/receiver identity set (five files), except the
  synthetic overload holder in TypeResolver.AddOrMergeMemberProperty has no
  InstantiationKeyIdentity assignment; IsSyntheticOverloadHolder=true remains. This makes
  different instantiations of one overloaded declaration use distinct object identities.
- The three ResolveInterfaceMembers provisional-heritage checks from zRelD remain
  byte-for-byte in TypeResolver.cs. The final source matches the sibling zKeyB files,
  with TypeResolver.cs differing from the sibling only by the retained 24 zRelD lines.
- Exact combined candidate diff (5 source files + 2 test files, against HEAD):
  backup/combined-candidate.patch (37,992 bytes), SHA-256
  C57B7615EBE8B611FFEB3CE333973D4CA4C8BEEF75CE6F6E55608DE82B9EE066.
  Source-only patch SHA-256
  42B820B97FE5CE9E65E72102F41A5E14AB0AAA9A447BE11B8DA4E17D14219F80;
  test-only patch SHA-256
  6DBCEF83712F88A5F6EA742E8647B7D3FD74FA68867FE423EE1FF04622FABC0B.
  git diff --check is clean; manifest is backup/diff-manifest.json. Relative to the
  previous zFullD combined patch B4C97CED..., only the six-line holder identity block was
  removed and the fourth regression Fact was added.

## Bounded differential runs

Every run used a 1536 MiB process limit, 1536 MiB Windows Job Object limit and 40 s wall
timeout; all runs report jobAttachSucceeded=true and inputUnchanged=true.

| Case | Input digest | Go diag | Candidate diag | Per-block comparison | Evidence |
| --- | --- | ---: | ---: | --- | --- |
| Full Zod v4 classic/schemas.ts | 9900078A...F499397D (91 files, 857,374 B) | 2 | 2 | **2/2 exact blocks; normalized stdout exact** | runs/full-v4-classic-40s.json |
| Reduced sel-v4-pipe | B45A6D1A...58CF4554 (91 files, 848,759 B) | 6 | 6 | 6/6 locations; 5/6 exact blocks | runs/sel-v4-pipe-40s.json |
| Reduced reduce-v4-1848 | 7F92E4C1...485C8A9F2 (91 files, 849,135 B) | 6 | 6 | 6/6 locations; 5/6 exact blocks | runs/reduce-v4-1848-40s.json |
| Identity stress (same names, this, alias, overload) | 46A89514...A4571CB7 (4 files, 1,907 B) | 5 | 5 | **5/5 exact blocks** | runs/identity-stress-40s.json |
| Safety counterexamples | 183EA11C...0AEADFA (4 files, 2,319 B) | 7 | 7 | 7/7 locations+codes; 6/7 exact messages | runs/safety-counterexamples-40s.json |
| Recursive heritage positive | C7F42FFE...BDC5E3C (2 files, 1,398 B) | 0 | 0 | exact empty stdout | runs/recursive-heritage-positive-40s.json |
| Recursive heritage negative | DAB2A662...BB40FD4 (2 files, 1,398 B) | 2 | 2 | **2/2 exact blocks** | runs/recursive-heritage-negative-40s.json |
| zKeyB same-Over<T> collision | 9A4B1648...EC0733DF (2 files, 711 B) | 2 | 2 | **2/2 locations+codes**; message elaboration differs | runs/overload-generic-collision-40s.json |
| Same-Over<T> different-argument matrix | 5EDE5770...FC5E0A14 (2 files, 2,185 B) | 27 | 27 | **27/27 locations+codes**; message elaboration differs | runs/overload-generic-matrix-40s.json |

- Full Zod v4 exited 2 with the same two fixed-Go util.ts(317,99)/(318,11) TS2339
  captureStackTrace diagnostics, normalized stdout exact, no timeout or OOM; observed
  candidate elapsed 16,199.4 ms, peak process 1,216,466,944 B / Job 1,217,818,624 B.
  The two prior ZodJSONSchema TS2430 false positives remain removed by zRelD.
- Reductions retain only the pre-existing classic/schemas.ts(90,15) TS2552 versus TS2304
  ZodReadonly difference (both 6/6 locations; other five blocks exact). Observed
  candidates finished in 26,694 ms / 23,244 ms, both under the 40 s timeout and 1.5 GiB
  Job cap; these timings are observations, not performance claims.
- zKeyB collision now emits 2 TS2322 diagnostics at Go's main.ts(11,7) and (12,7)
  instead of the old 0-diagnostic collision acceptance. Go expands overload signatures
  in its message text, while tscs displays Boxed<f>; codes, positions and rejection
  behavior match.
- The independent matrix uses the same Over<T> with T = string, number, boolean,
  literal "a", { id: number } and string | number, 30 cross-argument assignments, one
  nested Boxed alias negative and six same-argument positive assignments. Both Go and
  candidate reject 26 cross directions plus the nested negative (27 diagnostics at
  identical positions/codes), accept the other four cross directions and all six
  positives, and differ only in overload-signature message elaboration.
- Per-diagnostic audit: runs/diagnostic-audit.json, SHA-256
  DE5AF7AE3CCC3F126C30997A40EE478A8075CEFCA7FB69A6267594C1B6E7F893.

## Build, targeted tests and R6

- Single-node Release build (-m:1 -nr:false): 0 warnings / 0 errors. No full xUnit run.
- Targeted xUnit results:
  - New migration tests (all four ZodKeyInstantiationBoundTests Facts plus both recursive
    heritage Facts): **6/6** passed (runs/xunit/new-migration.trx, SHA-256
    42336B73EE31D4638195FFCC59C88C90DFC86C336C087873C64FC2E9F8DDD3D2).
  - Related this/overload/cache cohort: **29/29** passed
    (runs/xunit/targeted-cohort.trx, SHA-256
    C501DCEB67BE9A3976F64B1C4EA24F4947144EE1C362BD598335958D84B705D6).
  - Interface/circular/mapped heritage cohort: **60/60** passed
    (runs/xunit/targeted-heritage.trx, SHA-256
    844B1F65FBD2EDA58AE47BB6037DF577060279983D08601E2B4E9C577567A21E).
- R6 check diagnostics: Vue 42, Hono 45, routing-controllers 0, ts-essentials 0;
  fixed-Go diagnostics are 0 for all four. Emit produced 922/922 artifacts
  (461 JS + 461 maps): 248 / 314 / 214 / 146. Audit runs/r6-audit.json (SHA-256
  01C55D23B171D779D186EC0EEF5FE2F31BDEBA4C6B8474F6C7CC3CDD023F318D) reports
  allGood=true, directGoByteExact=true and zeroChangedVsNight14=true.

## Remaining

- zRelB is intentionally not included while revalidation is pending. The reduced
  ZodReadonly TS2552/TS2304 difference, the safety-case overload wording difference, and
  the overload expansion wording difference in the zKeyB cases remain non-acceptance
  deltas: every tested rejection/accepted boundary and all diagnostic positions/codes
  match Go. The combination remains uncommitted for the integration owner; no performance
  claim is made.
