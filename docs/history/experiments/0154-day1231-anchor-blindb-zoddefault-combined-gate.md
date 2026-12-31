# Experiment 0154: day1231 anchor blindB + zodDefault combined full gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined evidence with retained audit-tooling false-negative** — clean HEAD
  `d0e932814b7ec9d292c5b313c7051814ac4caad5` completed all heavy stages once in
  `artifacts/night/day2/runs/d0` against read-only day1 `runs/c0` (`729fba6`). Per-item commits
  are `3a44667` (blindB, Experiments 0151–0152) and `d0e9328` (zodDefault, Experiment 0153).
  The initial audit stage retained a false-negative tooling failure; corrected audit `v2`
  re-evaluated only existing evidence and passed **34/34**.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No subagents,
  cross-thread messages, goals, network, cleanup/deletion of prior evidence, push, release,
  version/tag, deployment or weakened tests.

## Integration scope and baseline

- BlindB migrated the exact final sibling candidate: base blindFix and review-fix blindB layers
  (three Core files, two test classes), with rejected iterations retained in Experiments
  0151–0152. The review counterexamples passed candidate **6/6** exact to fixed Go vs day1
  baseline **0/6**. Targeted cohort **44/44**.
- zodDefault migrated exactly one `TsType.cs` line preserving `IsSyntheticOverloadHolder` and
  its four-Fact test; no `zodKey`/instance-key change. Targeted cohort **22/22**; fixed-Go
  matrix **7/7 semantic** (5/7 raw stdout exact, negative wording differences retained).
- `artifacts/night/day2/` separates 212 frozen inputs plus probe inputs, baseline pins and
  manifests, `runs/d0/`, fresh `observer/`, and fresh `joinedC/`. Baseline pins SHA-256
  `3BA28EBAC0F9D64F2E86376AB25930469E4ADBCBB373834A1E590709395DB20D`; input manifest
  `B9210DE83F080EAB217D194D41747D187EEA3DFB021BD44FB6FF6933E7D92270`; read-only c0 evidence
  manifest `797A288A37B1FAC77D0F3719ED1A1C0FB77E87BEFDDD714F0028C1E38659B3CB`.
- Day2 script validation on `runs/v01`: parse errors 0, static pass, forbidden hits 0, guards
  **15/15**, host DryRun pass; full DryRun `runs/dry0` exited 0.

## Authoritative heavy stages `runs/d0`

- Single-node Release build (`-m:1 -nr:false`, no shared compilation/build servers, offline
  NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `d0e9328`.
- Single serial full xUnit **4,504/4,504** (`full.trx` SHA-256
  `D0E41B9F06FA772E321F6A114B261BB7509B5561D63B99E014415875C44EB0BF`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/d0/publish/win-x64-aot-d0/tscs.exe`: **19,864,576 B**, SHA-256
  `DFF752A0C0329F66D7862F764294D2EB7D0CF6F4EC1556C978682BFD89F5C6BE`, reports
  `Version 0.5.0`. This is a locally rebuilt gate executable hash, not a GitHub attachment.
- Probes: matrix **9/9** c0-identical (8/9 Go-exact with unchanged legacy `file-order`),
  emit **3/3** c0-identical, alias **6/6** equivalent. TypeNeg **45/60** Go-exact and
  **60/60** c0-exact with **0** improved/regressed cases; gate SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- Blind105: exactly the three allowed day1-c0 fail-to-pass changes
  `blind13x6/control-flow/controlflowcaching-0085b47c`,
  `blind13x6/control-flow/taggedprimitivenarrowing-02fedbf1`, and
  `blind13x6/decorators/esdecoratorscontextualtypes-03552528`; candidate projections identical
  **102/105**, oracle projections **105/105**, changed **3**, added/removed **0**. Statuses
  **69 pass / 20 fail / 16 skip**; executed non-skip **89**, raw stdout exact Go **76/89**
  (13 mismatches, 16 double-missing skips excluded, 0 one-sided missing); strict 20 failures
  and 16 skips retained. Blind audit SHA-256
  `54FA8C1434DB1432F904808F320FAD0D339EBD5EF1892C344D7C3B3EC4DC28CC`; independent target audit
  SHA-256 `6C572810C893B1A44B0A296288260DBD4396C3B139DD1096A1D0D070049541F6`.
- Official949: **754 pass / 65 fail / 130 skip**, strict candidate projection **949/949**,
  changed **0**, improved **0**, oracle projections **949/949**; executed non-skip **819**, raw
  stdout exact Go **819/819**, 130 skips excluded. No official improvement or regression; audit
  SHA-256 `3707ED2D46CDDE8A499D5323519DF738826CC931C03593549E193C04D971EA3C`.
- R6: strict v2 diagnostic exit 0; Hono **45**, Vue **42**, routing-controllers **0**,
  ts-essentials **0**; added/changed/removed 0; authoritative v3 `noNewRegressions=true`,
  `allArtifactsIdentical=true` (SHA-256
  `CD876942514ECCC06CA955448273CEB9E7C602C70C1ADC7D3139D13B928A29B5`); direct-Go **922/922**
  byte-identical artifacts (461 JS + 461 maps), 0 changed/regressed vs c0; audit SHA-256
  `87BA35393D84A63FC4D285C18B36982C816A33E7BAF6AFCF497331B6063FB237`.
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `5835DC9558F413F6D0173DBACF85282B76BE9CAF05C7516BC56B476F33DEB848`).

## Audit false-negative retained and corrected

- The single `run-full-gates.ps1` invocation exited 1 only at `audit-anchor-round.ps1`: the
  day2 check used `@($officialSummary.addedIds).Count -eq 0` while the existing audit schema
  serializes `addedIds: 0` as a number, so PowerShell counted `0` as one element. The failed
  audit (`audits/adjacent-round-audit.json`, SHA-256
  `85EB7059343BB2AF88F74CE87C11F1062142EDA4F869B0C9A0F3E9C20B67F35D`, 34 checks / 2 false
  failures), the run log and exit 1 remain unchanged as rejected tooling evidence.
- After correcting only the check to `[int]$officialSummary.addedIds -eq 0` / `removedIds`, the
  audit was re-run against the completed d0 evidence with no product/build/test stage rerun:
  `audits/adjacent-round-audit-v2.json`, SHA-256
  `B6184CAD5A3F1C36D495D2F46C269A3D510B3ECB116C712F811DE86E4130ABD7`, passed **34/34**
  (212/212 inputs, 41/41 c0 evidence files, strict target allowlist, official/TypeNeg/R6 no
  regressions). Continuation record SHA-256
  `4187310B8DA0DCE128454EE0C677934ECD7BE16418612DC02536EA1503A2A23D`; round summary SHA-256
  `77C379E186512BD8D22CE0C63FC5FC8831BAD03B5F3B5A21E2C597CA599B88C1`. No old evidence was
  overwritten or deleted.

## Fresh observer/Hono and unchanged day1 baseline

- Fresh observer and joinedC builds against integrated Core DLL SHA-256
  `9D60BE09036989218A4BE0898D2A1ABAFCAAA896F0629615F561CE6037952D08` both passed 0 warnings /
  0 errors.
- 320-step default: **6/345/3,477** assertions, failed 0 (report SHA-256
  `7830C611F2C98170DB14555E6B71EB1BE8329EC2EE28644204277A8B7C73CA4E`); local:
  **7/351/3,544**, failed 0 (report SHA-256
  `57D0029A42C4C9DB85C1382933D5B6B4A1A6FD86585973076E6B287CA965E88A`).
- Hono six-generation: **6/6 PASS**, warm/cold diagnostics `45, 45, 45, 45, 46, 45`, 47-library
  order equal, checker callbacks `204→63→32→12→203→203`; report SHA-256
  `E9F3EBF92A7D2BCC49C81F8B3B88AC08E9F579D3E8DDA38B320BB91693114955`.
- Read-only day1 c0 checks remained unchanged: executable `97FDE21D…7178B45A`, round summary
  `48A41ACF…D58B4026`, adjacent audit `2360681B…0DA77D71`.

## Rejected/hold and residuals

- Rejected iterations remain in Experiments 0151–0153 (constituent-only intersection design,
  corrected line-count/CRLF probes, union-constraint/legacy-decorator review counterexamples,
  parameter-only rejection, and negative-matrix wording differences). No product regression
  occurred and no rollback patch was needed.
- No official949 or TypeNeg improvement occurred; both were checked per case/strictly and had
  zero changes/regressions. No new regression was admitted.
- Residuals: official949 65, R6 Vue 42 / Hono 45, blind105 20 failures / 16 skips with
  13 executed raw mismatches and the known `numericEnumMappedType` exit mismatch, TypeNeg
  45/60, legacy `file-order`, and prior parser/binder boundaries. No performance claim is made.
