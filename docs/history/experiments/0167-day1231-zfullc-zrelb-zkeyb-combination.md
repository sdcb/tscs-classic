# Experiment 0167: day1231 zRelB final + zKeyB independent verification

Date: 2026-12-31 (Asia/Shanghai), day1231 / zFullC

- Status: **Independent verification PASS; no new regression; retained uncommitted.**
  This combination replaces the interim zRelD heritage delta with the latest accepted
  d31-zRelD zRelB review-followup, retains the zKeyB final overload-holder repair, and
  reruns all three Zod inputs, the original safety and counterexample sets, the Over<T>
  matrix, and R6 against the previous zFullB combination.
- Provenance: base clean HEAD 315cf4e3ccd0e07463491cf6c281bb2327a26b4d (blindB +
  zodDefault); pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a; fixed
  oracle tsgo.exe SHA-256
  28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5.
  Candidate managed tscs.exe SHA-256
  9862D8C386795EFABCC8AE4BB6E98F14CAE8161652DA422F549E070D8A4E1719,
  tscs.dll 1F4D1FBDCEF7F8BD869A7E6D088FE52CEF2DD50ED27A9BF8EA950C624D7B5403,
  TypeScriptCS.Core.dll D83A5399EFF2F03B20A21C3B4F647F52640C75D9484997EA9EE5B4AF0F03F3EC.
- Independent evidence root: artifacts/night/zFullC/, with inputs, Go baselines,
  candidate outputs, R6 outputs/work roots, scripts, backups and runs separated.
  Existing artifacts/night/zFullD/ and artifacts/night/zFullB/ evidence was not modified.
  No network, full xUnit, commit, push, version/tag, release, deployment or performance
  claim was made.

## Exact combination and zRelB replacement

- zRelB final replaces the interim DeferredType-wide heritage rule with provisional
  handling only for indexed access over actively resolving aliases/interfaces/classes;
  persistent non-provisional deferred heritage reports TS2312, raw indexed heritage
  reports TS2499, and circular aliases suppress extra TS2312. It also adds the bounded
  deferred type-argument constraint replay queue, re-reads provisional interface members
  once and reports persistent cycles as TS2310, skips deferred bases in the assignability
  pass, and expands InterfaceHeritageAssignabilityWaveTests with six review-followup
  regression Facts.
- zKeyB is retained: the synthetic overload holder has no InstantiationKeyIdentity
  assignment while IsSyntheticOverloadHolder=true remains, all receiver/alias/interface
  identity propagation remains, and the fourth
  SameOverloadDeclarationWithDifferentGenericArgumentsKeepsDistinctIdentity Fact remains.
- Source files match zRelB final plus the zKeyB-only identity propagation; Checker.cs
  retains blindB's unrelated changes; InterfaceHeritageAssignabilityWaveTests.cs matches
  the zRelB final file exactly.
- Exact combined candidate diff (6 source files + 2 test files, against HEAD):
  backup/combined-candidate.patch (58,337 bytes), SHA-256
  9732CF591F2A15E887BBC292DEA5470133625FEAECBD4FC56A0644938347D10F.
  Source-only patch SHA-256
  B38BCFBAE812C3712B44F816B5667F18A4BC1C09946C6BE0F89E61E402225075;
  test-only patch SHA-256
  486ACF8680B61F6302784BD295DF6F347E9E787F414998522A0EF17DF3B57060.
  git diff --check is clean; manifest is backup/diff-manifest.json.

## Bounded differential runs

All nine runs used a 1536 MiB process limit, 1536 MiB Windows Job Object limit and 40 s
wall timeout; every run reports jobAttachSucceeded=true and inputUnchanged=true.

| Case | Go diag | Candidate diag | Per-block comparison | Evidence |
| --- | ---: | ---: | --- | --- |
| Full Zod v4 classic/schemas.ts | 2 | 2 | **2/2 exact blocks; normalized stdout exact** | runs/full-v4-classic-40s.json |
| Reduced sel-v4-pipe | 6 | 6 | 6/6 locations; 5/6 exact blocks | runs/sel-v4-pipe-40s.json |
| Reduced reduce-v4-1848 | 6 | 6 | 6/6 locations; 5/6 exact blocks | runs/reduce-v4-1848-40s.json |
| Identity stress | 5 | 5 | **5/5 exact blocks** | runs/identity-stress-40s.json |
| Safety counterexamples | 7 | 7 | 7/7 locations+codes; 6/7 exact messages | runs/safety-counterexamples-40s.json |
| Recursive heritage positive | 0 | 0 | exact empty stdout | runs/recursive-heritage-positive-40s.json |
| Recursive heritage negative | 2 | 2 | **2/2 exact blocks** | runs/recursive-heritage-negative-40s.json |
| zKeyB same-Over<T> collision | 2 | 2 | **2/2 locations+codes**; message elaboration differs | runs/overload-generic-collision-40s.json |
| Same-Over<T> different-argument matrix | 27 | 27 | **27/27 locations+codes**; message elaboration differs | runs/overload-generic-matrix-40s.json |

- Full Zod v4 exited 2 with the two fixed-Go util.ts(317,99)/(318,11) TS2339
  captureStackTrace diagnostics, normalized stdout exact, no timeout or OOM. Observed
  peak process 1,208,934,400 B / Job 1,210,290,176 B, elapsed 17,479.4 ms; the two prior
  ZodJSONSchema TS2430 false positives remain removed by zRelB.
- Reductions retain only the pre-existing classic/schemas.ts(90,15) TS2552 versus TS2304
  ZodReadonly difference (6/6 locations; other five blocks exact). Observed peaks were
  1,009,139,712 B and 1,021,755,392 B, both under 1.5 GiB Job and 40 s timeout; timings
  are observations only, not performance claims.
- All zKeyB collision and matrix acceptance/rejection boundaries match Go. The matrix
  rejects the same 26 cross-argument directions plus one nested negative (27/27
  positions/codes) and accepts the same four cross directions plus six same-argument
  positives; only overload-signature message elaboration differs.
- Per-diagnostic audit: runs/diagnostic-audit.json, SHA-256
  17876314AE3240B1A2BBF1337D4E50A2305B1132491948EAD818F646B4BAEAB3.

## Subitem comparison with zFullB and R6

- runs/zfullb-zfullc-comparison-v2.json, SHA-256
  D79C074AA4F51D40534902B24E3D3DFE6E71D4199391DC686D4C36359276CD6F reports
  noNewRegression=true with changedSubitems empty. All 9/9 bounded cases match zFullB on
  input digest, candidate exit code, diagnostic count, candidate and Go normalized
  stdout hashes, timeout/memory flags, inputUnchanged and Job attachment; diagnostic
  audit counts and exact/location/code/message totals also match.
- R6 check diagnostics: Vue 42, Hono 45, routing-controllers 0, ts-essentials 0;
  fixed-Go diagnostics are 0 for all four. Check stdout hashes and counts match zFullB.
  R6 emit produced 922/922 artifacts (461 JS + 461 maps): 248 / 314 / 214 / 146, each
  project's emitted file map is byte-identical to zFullB. Audit runs/r6-audit.json
  (SHA-256 EB2DA749F0C22D31D71628D3472C51D34B122683D981E6D2477182CCB39D260C)
  reports allGood=true, directGoByteExact=true and zeroChangedVsNight14=true.
- Build and targeted tests: single-node Release build (-m:1 -nr:false) passed 0 warnings /
  0 errors; new migration tests **12/12** (runs/xunit/new-migration.trx, SHA-256
  6D19ACD942B98C443BD0E84DF0133E35FC3E7ECC851C61E142DC231D7B68EA54);
  related cohort **35/35** (runs/xunit/targeted-cohort.trx, SHA-256
  6311D16E11D0651CAE86ADC6B8BE84F3DEE7BBD86C260CB34EC7134F6A6D3603);
  heritage cohort **66/66** (runs/xunit/targeted-heritage.trx, SHA-256
  BF0F4329AB0168C60D84E19A19C431F6F6161233026A6AD10C577DDA40F24919).
- A first comparison script run checked a nonexistent summary field for Job attachment
  and produced false unchanged=false entries; the original report is preserved and v2,
  which reads jobAttachSucceeded from each per-case result.json, is authoritative.

## Remaining

- No new regression versus zFullB was found. The reduced ZodReadonly TS2552/TS2304 delta
  and the overload-explanation wording deltas remain non-acceptance differences; all
  tested rejection and acceptance boundaries and diagnostic positions/codes match Go.
- The combined zRelB + zKeyB change remains uncommitted for the integration owner. No
  full xUnit run, commit, push, release or performance claim was made.
