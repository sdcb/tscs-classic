# Experiment 0165: day1231 zodJoin key candidate + recursive heritage independent verification

Date: 2026-12-31 (Asia/Shanghai), day1231 / zFullD

- Status: **Independent verification PASS; retained uncommitted in the worktree.** This
  verification migrated the read-only ../d31-zodSafe zodJoin key candidate and the
  read-only ../d31-zRelD recursive indexed-interface heritage fix onto the clean
  315cf4e3 tree already containing blindB (3a44667) and zodDefault (d0e9328).
  The full Zod v4 run now matches fixed Go's two diagnostics, and R6 check/emit produced
  922/922 direct-Go byte-identical artifacts with zero changes versus night14.
- Provenance: pinned typescript-go
  89d5d5b2849a0db0957065889ca58536fa6d2e4a; fixed oracle tsgo.exe SHA-256
  28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5.
  Candidate managed tscs.exe SHA-256 9862D8C3...A4E1719, tscs.dll
  90B60146...824C6F54, TypeScriptCS.Core.dll F5380739...DDC257AF9.
- Independent evidence root: artifacts/night/zFullD/, with inputs, Go baselines,
  candidate outputs, R6 outputs, work roots, scripts, backups and runs in separate
  paths. No network, full xUnit, commit, push, version/tag, release, deployment, cleanup
  of old evidence, or performance claim was made.

## Exact combination and migration scope

- Base HEAD before edits: 315cf4e3ccd0e07463491cf6c281bb2327a26b4d (clean d0e9328,
  which already contains the blindB and zodDefault layers).
- Product source changes are the five-file canonical instantiation-key/receiver-identity
  set from d31-zodSafe plus the three provisional-heritage checks in
  ResolveInterfaceMembers from d31-zRelD, all in the same worktree without a commit.
- Exact combined candidate diff (5 source files + 2 test files, against HEAD):
  backup/combined-candidate.patch (37,707 bytes), SHA-256
  B4C97CED08FB1054268CFF6BC107338C70CBDBF4548C4196B264023AC23697F8.
  Source-only patch SHA-256
  A05CC4E69EA2F952C8C4D443B6B230D638BD2B69874622A33D435C717A6E4E29;
  test-only patch SHA-256
  C5ABE3A605F6A9D298B7FC9F70E9FB16B38B6C9E8DD90AA6C099BE9D76F158D3.
  git diff --check is clean; manifest is backup/diff-manifest.json.
- zodDefault's existing IsSyntheticOverloadHolder line in ApplyObject was preserved
  while adding InstantiationKeyIdentity; the final five files match the sibling's
  combined key/default source, and TypeResolver.cs is the exact union with zRelD.

## Bounded full-input and reduced differential runs

All runs used the same 1536 MiB process limit, 1536 MiB Windows Job Object limit and
40 s wall timeout; every bounded input digest was unchanged after the run. Candidate
outputs, Go baselines and inputs stayed in separate directories.

| Case | Input digest | Go diagnostics | Candidate diagnostics | Per-block comparison | Evidence |
| --- | --- | ---: | ---: | --- | --- |
| Full Zod v4 classic/schemas.ts | 9900078A...F499397D (91 files, 857,374 B) | 2 | 2 | **2/2 exact blocks; normalized stdout exact** | runs/full-v4-classic-40s-v2.json |
| Reduced sel-v4-pipe | B45A6D1A...58CF4554 (91 files, 848,759 B) | 6 | 6 | 6/6 locations, **5/6 exact blocks** | runs/sel-v4-pipe-40s.json |
| Reduced reduce-v4-1848 | 7F92E4C1...485C8A9F2 (91 files, 849,135 B) | 6 | 6 | 6/6 locations, **5/6 exact blocks** | runs/reduce-v4-1848-40s.json |
| Identity stress (cross-module same names, this, alias, overload) | 46A89514...A4571CB7 (4 files) | 5 | 5 | **5/5 exact blocks** | runs/identity-stress-40s.json |
| Independent safety counterexamples | 183EA11C...0AEADFA (4 files) | 7 | 7 | 7/7 locations+codes; 6/7 exact messages | runs/safety-counterexamples-40s.json |
| Recursive heritage positive | C7F42FFE...BDC5E3C (2 files) | 0 | 0 | exact empty stdout | runs/recursive-heritage-positive-40s.json |
| Recursive heritage negative | DAB2A662...BB40FD4 (2 files) | 2 | 2 | **2/2 exact blocks** | runs/recursive-heritage-negative-40s.json |

- The full Zod v4 candidate finished without timeout or memory limit in 14,648.7 ms with
  1,217,245,184 B peak process / 1,218,588,672 B peak Job memory. The two diagnostics are
  the fixed-Go util.ts(317,99) and (318,11) TS2339 captureStackTrace messages; the
  prior two ZodJSONSchema TS2430 false positives are gone after the heritage fix.
- The two reduced runs keep the known pre-existing difference at
  classic/schemas.ts(90,15): candidate emits TS2304 while Go emits TS2552 with the
  Did you mean 'Readonly'? suggestion. All other five blocks match Go exactly. The
  candidate peak process memory was 1,011,982,336 B for sel-v4-pipe and
  1,029,283,840 B for reduce-v4-1848.
- The independent safety suite directly exercises cross-declaration same-name generics,
  distinct conditional aliases and branches, recursive conditional aliases, polymorphic
  this receivers, and distinct overload-holder identities. All seven diagnostics have
  the exact Go codes and locations; the sole message difference is the overload
  diagnostic wording (Types of property 'load' are incompatible versus Go's
  The types returned by 'load(...)' are incompatible).
- Per-diagnostic audit: runs/diagnostic-audit.json, SHA-256
  B342CF8D1742769B37DB76BA04E9BE5C6723A077AE6FC4961E6D3CB72D5AA449.

## Build, targeted tests, and R6

- Single-node Release build of the CLI project (-m:1 -nr:false): 0 warnings /
  0 errors. The full test suite was deliberately not run.
- Targeted xUnit results:
  - New key/heritage tests: **5/5** passed (runs/xunit/new-migration.trx, SHA-256
    698C2A1B5F0F477CB8C6D0591DFBD2A6A34BEEDB203990F7A4C31BFA2AE9E1F2).
  - Related this/overload/cache cohort: **28/28** passed
    (runs/xunit/targeted-cohort.trx, SHA-256
    B554CEF539480707FAFE5BDC4F7AF09B87EC21B95E948FC08CE604393B175197).
  - Interface/circular/mapped heritage cohort: **60/60** passed
    (runs/xunit/targeted-heritage.trx, SHA-256
    557D395D0E8B1DDF83826B122F9C39A6E6C96EAF6C40D81F1465CF07E1577A3B).
- R6 check diagnostics: Vue **42**, Hono **45**, routing-controllers **0**,
  ts-essentials **0**; fixed-Go diagnostics are 0 for all four. R6 emit produced
  **922/922** artifacts (**461 JS + 461 maps**): 248 / 314 / 214 / 146.
  Audit runs/r6-audit.json (SHA-256
  C20D676DAB4D8C73E96C03D510E7F950D39AC566E3D12CB32B471DDAEB1F5DD1) reports
  directGoByteExact=true and zeroChangedVsNight14=true.

## Harness notes and remaining

- An initial bounded runner invocation used an over-escaped diagnostic-count regex and
  therefore recorded diag=0 in runs/full-v4-classic-40s.json; its raw stdout and
  baseline were retained unchanged, and the corrected rerun
  runs/full-v4-classic-40s-v2.json is authoritative. An initial R6 wrapper call was
  safely refused before compiler execution because the isolated work root was not yet
  assigned; the corrected wrapper then completed check and emit.
- Remaining known differences are limited to the pre-existing reduced ZodReadonly
  TS2552/TS2304 difference (reported above) and the overload diagnostic phrasing in the
  independent safety case; neither hides an acceptance regression. The combined change
  remains uncommitted for the integration owner. No performance claim is made.
