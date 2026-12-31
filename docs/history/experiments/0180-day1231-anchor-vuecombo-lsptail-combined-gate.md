# Experiment 0180: day1231 anchor vueComboD + lspTailD combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean code HEAD
  `d71aa5e4bdf7a5d731cddeae559030790952f0fa` passed the complete serial gate in
  `artifacts/night/day7/runs/g0` against read-only day6 `runs/g0` (`5a4f36d`). Commit
  `500f049` migrates vueComboD + records 0175–0178; commit `d71aa5e` migrates lspTailD +
  record 0179; final documentation is recorded separately. No subagents, cross-thread
  messages, goals, network, cleanup/deletion of prior evidence, push, release, version/tag,
  deployment or weakened tests.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Migration/freeze: the four vueComboD product files are byte-identical to the terminal
  read-only `d31-vueFuzzD` files (`ModuleGraph.cs`, `IncrementalDependencyPlan.cs`,
  `IncrementalLocalReuse.cs`, `IncrementalSemanticSession.cs`). Its test file starts from the
  same anchor base and contains both the original vuePath additions and all vueComboD
  additions. lspTailD `ProjectSnapshot.cs` and lifecycle test also match their read-only
  sibling files. Historical vuePath/vueBday/vueFuzzD/vueGuardD and lspTailD records were
  renumbered 0175–0179; rejected/pre-fix counterexample boundaries in 0177 remain preserved.

## Targeted behaviour and counterexamples

- `OverlayOnlyUpdates_KeepLayerDepthBoundedAndIsolateFallbackState` **1/1**; combined
  Vue-local-reuse / snapshot-lifecycle / LSP-cancel-refresh / syntax-reuse cohort **88/88**.
- Real Vue six-generation sequence (`observations/vue-6gen`): baseline decision Baseline;
  all five updates `Incremental` with `LocalReuseApplied=true`, actual checker callbacks
  **14, 14, 28, 28, 14** (project/bundled split 1/13, 1/13, 1/27, 1/27, 1/13), cold=163,
  **shadow=0** every generation, diagnostics **41** every generation with cold/warm equality,
  library order equal, 123 reused source files per update, and no new diagnostics. Summary
  SHA-256 `2380248620888B6E66A5F10D5DDE4AF06FBEEF1A443BF74C6036462A86D5D1B6`.
- Real Vue API break/recovery (`observations/vue-api-break-recovery`): baseline diag 41
  callbacks 163; makeMap break/restore 58/41 diagnostics, isString break/restore 149/41,
  toDisplayString break/restore 45/41. Each of the six updates uses one conservative pinned
  checker pass **163** (actual=stats, no doubled 326), **shadow=0**, diagnostics/library order
  equal to cold; summary SHA-256
  `53D4B5B61346BAEBF528C894E518A1E11E909C5EBC04A81565A5F24686B64C70`.
- Counterexample matrix (`observations/matrix-r1`, 7 shapes / 37 generations): all
  `diagnosticsEqual=true`, `librariesEqual=true`, `initialLibrariesEqual=true`, **shadow 0**.
  Ambient source-import pollution, ambient re-export and ambient relative re-export fail
  closed to `FullRebuild` with zero shadow; cancellation recovery and cycle boundary remain
  consistent. Summary SHA-256
  `2A9F132FAD982D9E6E3E38DDE686BE011B8B96C5EA185049804DCAE4D4A83CB7`.
- Revisited isolated full Zod v4 `classic/schemas.ts` on the final AOT candidate under
  **1536 MiB process + 1536 MiB Job / 40 s**: Go **2**, candidate **2**, **2/2 exact
  blocks**, normalized stdout exact, exit match, no timeout/memory/input mutation (`runs/v4-classic-schemas.json`;
  audit SHA-256 `85B904CA4CB240287B36CBDA7CCA7E44CC5DF65A20B3A14C77634E6C334DFBCE`).
  This remains bounded isolated coverage, not a claim that all Zod passes; outer-entry OOM
  remains open. No performance claim is made.

## Authoritative combined gate `runs/g0`

- Day7 baseline pins SHA-256
  `692611D203D57C0CE3B192472BC34B4B1F07329BF85E65A7DEA222B5FD4B9E5E`; input manifest
  `8FE1AB1D39ED80E4E08F1615B15A8A2E6569E5958369D0354275F564D9A8E3CF`; read-only day6 g0
  evidence manifest `862B36C19A206EE2E4243ED3D47AEECFF4A2281AF2F24CEA4F9D980BF78422A5`
  (41 files). Script validation `runs/v02` parsed 0 errors, static pass, forbidden hits 0,
  guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, shared compilation/build servers disabled,
  offline NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `d71aa5e`.
- Single serial full xUnit **4,556/4,556** (`full.trx` SHA-256
  `92AE7A59FE2BD134D3CD4132B0CAE32903AAAB0C176AB4B447FDE79E3A798BC3`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,921,408 B**, SHA-256
  `74D0804EA79D493F7BEB9E09DB746B79CF61E6E10FB4D7CC5B50DA4B076677B6`, reports
  `Version 0.5.0` (local rebuild, not a GitHub release attachment).
- Probes: matrix 9/9 day6-g0-identical, emit 3/3 identical, alias 6/6 equivalent; SHA-256s
  `8ABCA52162107216C689E243DFA3436B8D0EEA34D9124956586525E3572C59F9`,
  `6D0AAC340170C51E9CD886CFCA22AD91F496866496495B5A062AF792D7B8BB24`, and
  `B7B3FE187097D921AF2657CB15B999988B527065C5F51609297D957E5DD3329B`.
- TypeNeg strictly unchanged: **49/60** Go-exact, candidate vs day6 g0 **60/60**, +0/-0
  diagnostics, 0 exact regressions; gate SHA-256
  `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30`.
- Blind105 strictly identical: **105/105** candidate/oracle/status projections, changed 0;
  **70 pass / 19 fail / 16 skip**, raw stdout exact **77/89** (12 mismatches, 16 skipped
  excluded); audit SHA-256
  `0589C3AD0E97C771F47FF6B77BC822BCE59D1D71D21174B490A1098C50C87F12`.
- Official949 strictly identical: **754 pass / 65 fail / 130 skip**, projection
  **949/949**, changed/improved 0, raw stdout exact **819/819**; audit SHA-256
  `EE825A8A6E6C17E4C9BF0598EC8171CCB9F295049625B7CEBCD811CE7175ABAE`.
- R6 check/emit: Hono **40**, Vue **41**, routing-controllers **0**, ts-essentials **0**,
  strictly unchanged vs day6 g0; 0 added/changed/removed in both variants, no new TS2411
  or interface diagnostics. Full-stdout v3 flags accepted (SHA-256
  `853AFFE57FC8ACA3A4431979021295742F32D0E048CCBA71F6B619A9E715F957`); direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed (audit
  SHA-256 `13C139449A9999A05C80EFBEA7814D3A0FDB4D14478232776FF8C5959E756251`).
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `D9981DB1A4708781C74329558F575D15E69115CCD2166123D74CC49D6C21BBA4`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `095D64160B838D091205AC04DB59C2EAB6AC7F0508E384276C3D52DE472911C3`; round summary SHA-256
  `864529E2DE53BE631F21ED53F9399BA113B2E56305118E830AF40FA8B55D3EEC`; run log SHA-256
  `1E56B15CA13D2C2AD7214735F6D4536B34D819FA053320773E40495B9CE3B55F`, exit **0**.

## Fresh observer/Hono

- Observer and Hono helper rebuilt against integrated Core SHA-256
  `F235977043AC15670D34E445937898C59C1A169C2F6F1128D64B056E2C5FDDE7` (0 warnings/errors).
  Default 320-step suite **6/345/3,477** (report SHA-256
  `5BDFBE93B305A52BD6393A3B48FBB1215AEAC23479595457C749C5301FABF4F4`); local suite
  **7/351/3,544** (report SHA-256
  `9690ABDB231218F57392529AA1488208D4981B7CBACC6134193710A5B71D6BDF`).
- Hono six-generation **6/6 PASS**, diagnostics `40, 40, 40, 40, 41, 40`, 47-library order
  equal, cold callbacks 204 each and warm `204→63→32→12→203→203`, callback consistency true;
  report SHA-256 `94137BE95B9EC6953BF6A5B6FAD298080D92CE3DC59E1C99E8765563048F128A`.

## Residuals

- No new regression was observed, so no rollback patch was required. Historical residuals
  remain: TypeNeg 49/60, blind105 19 failures / 16 skips (12 raw mismatches), official949 65,
  R6 Vue 41 / Hono 40, legacy `file-order`, reduction/overload wording, focused historical
  key-missing probe difference, and outer-entry Zod OOM. lspTailD evidence is limited to
  deterministic allocation/lifecycle observations, with no timing or performance claim.
