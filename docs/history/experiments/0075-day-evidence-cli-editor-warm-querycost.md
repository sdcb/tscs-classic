# Experiment 0075: day evidence — formal CLI failures, editor LSP measurement boundaries, warmBase/warmFinal and queryCost rejection

Date: 2026-12-30 (Asia/Shanghai)

- Worktree: `tscs-day-dayevidence-1230` on `main`, recording base `472914c` (Experiment 0067
  docs commit; code pin `2aee38f`). **`472914c` is pre-memFix**: the memFix change (integrated as
  `38fdc6d` in `../tscs-day-integrate-1230`) is not in this worktree and is not included in the
  `warmFinal` build. This is a **documentation-only** record; no source, test, project, version or
  deployment file is changed.
- Integrated numbering: originally drafted as provisional Experiment 0068 in the read-only
  `../tscs-day-dayevidence-1230` worktree. This tree already contains memProbe Experiment 0068
  (`5f1e2c9`), int10 Experiment 0069 (`769c16b`) and the int11 imports 0070–0074, so this
  documentation-only record is integrated as **Experiment 0075**. The historical measurements
  and read-only evidence paths below are unchanged.
- Pinned behavioral oracle: `../typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean); frozen
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, 29,468,672 B.
- Status: **evidence record only (no integration, no formal performance claim).** Both formal
  CLI non-regression rounds are **FAIL**; the editor, `warmBase` and `warmFinal` runs are single-run
  observations with explicit measurement boundaries; the isolated `queryCost` syntax-reuse patch
  is **rejected / not merged** while its fixture attribution is retained.
- Scope: completed evidence under read-only sibling roots
  `../tscs/artifacts/day/{speed1,speedFinal,editorBase,editorHost,editorLib,warmBase,warmFinal}` and
  `../tscs-day-querycost-1230/artifacts/day/queryCost`. `memProbe` is handled separately and is not
  repeated here.
- Verification: pins and statistics were cross-checked read-only against the underlying
  `verdict.json`, `analysis.json`, pin/verification JSON, `summary.json`, metrics JSON,
  telemetry/comparison JSON, `attribution.json` and `targeted-final.trx`; this follow-up adds
  completed `warmFinal` evidence only. No build, xUnit, profiling, sampling, network, commit or
  push was performed for this record. Original evidence was not modified and
  inputs/outputs/baselines remain separated in their evidence roots.

## Formal CLI non-regression (`speed1` and `speedFinal`)

Both rounds are single independent formal CLI non-regression experiments on the 3800X machine
(`zhoujie@192.168.1.4`), reusing the frozen `artifacts/plan-b/cli11` / `cliPrecise` protocol
unchanged: workloads `version/medium/declarations/huge-file`, preflight 0 warmup + 1 sample,
forward and reverse 9 warmups + 155 measured samples per direction, 120,000 ms per-run timeout,
180,000/1,800,000 ms phase budgets, 2,048 MiB process and 4,096 MiB Job memory limits,
`serverGc=false`, `candidateUsesDotnet=false`, hidden WMI launch, pre/post quiet CPU <=20%, zero
residual processes, 8 NoiseControl groups / 1,312 samples with raw p95 relative <=20% (absolute
threshold disabled), forward/reverse divergence <=5%, folded point and 95% CI upper gates (1.05
for `version`/`overall4`, 1.02 for `medium`/`declarations`/`huge-file` and `compile3`), and
bootstrap 100,000 / seed 20261228. Each round launched once, did not retry, did not pool with
prior samples, and neither built/tested nor profiled during sampling.

| Role | Source (read-only) | SHA-256 | Bytes | Same-source full-serial evidence |
| --- | --- | --- | ---: | --- |
| Baseline AOT (dawn3, both rounds) | `../tscs-wt-plan-b-safe-20261229/artifacts/plan-b/dawn3/publish/win-x64-aot-dawn3/tscs.exe` | `681BD0E1D60A454BE5746DBA13B4A012A68F065A483A79D865B9E54B36352C6E` | 17,449,472 | `f82cd8a24d3d0fa2a49fee49eb46f766220edc65`; 3,933/3,933; TRX `B08A1ACE…5055F` |
| `speed1` candidate AOT (int2 round-int2) | `../tscs-day-integrate-1230/artifacts/day/int2/runs/round-int2/publish/win-x64-aot-round-int2/tscs.exe` | `E87E9065729F13C941E576EE35CCE7F09F686DF251CFEE78576490C37540167D` | 17,758,208 | `62646fa2ae1dedbf621913e473bc83f27f798e53`; 4,167/4,167; TRX `C1D7AF09…8AED` |
| `speedFinal` candidate AOT (int8 round-int8) | `../tscs-day-integrate-1230/artifacts/day/int8/runs/round-int8/publish/win-x64-aot-round-int8/tscs.exe` | `CECC898834E7FFE2E21C90F00DDE8441C0E128F1EF949D825A931166FC6F94E8` | 17,883,648 | AOT `a84f4578ccbd8c7aa1e78b6eda7049d4c8c6bfb9`; main `bc8bc5897e3cfca340cd3282ab59d84fe68d3286`; 4,284/4,284; TRX `7CCD5808…0D799A15` |
| Harness (d2freeze) | EXE / DLL / deps / runtimeconfig | `776204168EE141926D6683CE478E2597266D1FAA25F7DAE84B257AF7C65F7E82` / `EABB5B5F9B9813CD510BA570D54204179783C214F08B0241E0F1D3E4538C350E` / `4595BCFFDE282B958DF2033DC155FCFACA83B17546B869DDDC8B283BE4F1543A` / `7BAAA10DC21F2A7CF009E76DE09F1A2F706CDFB2139AF15629791D7D2CB7FD4F` | 74,240 / 581,120 / 430 / 342 | MVID `dfc97b9c-1161-4135-8089-191553c65507`; schema/timing 2 |
| Fixed Go oracle (identity only) | `../typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a` + `../tscs/artifacts/tools/tsgo.exe` | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` | 29,468,672 | not executed in the Harness A/B |

- `speed1` pins: `evidence/pin-verification.json` passed for 35 inputs and 67 old-evidence
  hashes; payload `day1230-speed1-payload.zip` was 11 files, 13,690,585 B,
  `2B548C96F51BA30DCF41BEC0191DCF81206A67DE32C8E4CA476BF2182E0EAA03`; 10 remote pins
  passed; results zip 3,996 entries, 4,735,012 B,
  `13152C656593C1FA0A84B2FE40B54AA4CF68001AF73FF373FEA002CE9EA10304`; preregistration
  `43AE434F4F56D613BC1DF4B684D4CA0AC97945BBD327C06486141BF5119074EB`; `analyze.ps1` unchanged
  `37630589F70F8C990BA4C3D2BE41A9F78D9E1AFDD0B35B02BF67EE2ADE1C30A6`.
- `speedFinal` pins: `evidence/pin-verification.json` passed for 35 inputs and 82 old-evidence
  hashes; payload `day1230-speedFinal-payload.zip` was 11 files, 13,744,170 B,
  `6FCE5B428E7D69FABB2BDE068263199E8FBA786D2CE8BA04BA88BFC812FA0001`; 10 remote pins
  passed; results zip 3,996 entries, 4,735,302 B,
  `352416EC06BDB411BF273F891275852CB74CF2EFB1A96ED3035DEC4256FA5362`; preregistration
  `F4CFB8496D52A18936203B3E0BAC9C1E12E6E7126A963530CB0F4E4E666173EA`; `analyze.ps1` unchanged
  `37630589F70F8C990BA4C3D2BE41A9F78D9E1AFDD0B35B02BF67EE2ADE1C30A6`.

### `speed1` (dawn3 vs int2 round-int2) — FAIL

Verdict: **FAIL**, failure counts structural 0 / noise 2 / divergence 0 / point 3 / ci 3;
116/124 checks passed. Eight failure reasons were retained: `noise-p95-reverse-HugeFile`,
`analysis-noise-pass`, and `gate-point`/`gate-ci` for `declarations`, `huge-file` and `compile3`.

| Metric | Point estimate | 95% CI (log-scale type-7) | Point / CI upper gate (threshold) |
| --- | ---: | --- | --- |
| version folded | 1.004314 | [0.997577, 1.011787] | PASS / PASS (1.05) |
| medium folded | 1.007637 | [1.003795, 1.013545] | PASS / PASS (1.02) |
| declarations folded | **1.026656** | **[1.019429, 1.035854]** | **FAIL / FAIL** (1.02) |
| huge-file folded | **1.027874** | **[1.008694, 1.045883]** | **FAIL / FAIL** (1.02) |
| compile3 | **1.020680** | **[1.014381, 1.027709]** | **FAIL / FAIL** (1.02) |
| overall4 | 1.016563 | [1.011522, 1.022263] | PASS / PASS (1.05) |

- Noise failure: `reverse/HugeFile` NoiseControl raw p95 relative **21.1850% > 20%**
  (absolute threshold disabled), triggering both noise checks; the other seven groups were
  <=12.4882%. Because the noise gate failed, the timing samples do not satisfy the pre-registered
  clean-noise precondition; the observed differences are recorded as-is and cannot be used for
  causal attribution or a benefit claim.
- Equivalence and isolation: 1,316/1,316 main A/B pairs (preflight 4 + forward 656 + reverse 656)
  matched on exit code, stdout/stderr SHA-256, OutputFingerprint and ArtifactsDigest; non-version
  Diagnostics were 0; maximum forward/reverse divergence **2.0776% <=5%**; preflight/forward/
  reverse residual 0. Hidden WMI launch ran runner PID 1540 for 431,988.811 ms (preflight
  2,027.09 / forward 221,396.22 / reverse 208,038.54 ms); quiet CPU pre `[0,5,7]` max 7%,
  post `[0,6,6]` max 6%, final `[3,2,12]` max 12%.
- Boundary: single run, no retry, no profiling, no sample pooling; covers only 3800X, these two
  Native AOT binaries and the four fixed CLI scenarios; not other machines, CoreCLR, emit or a
  release/performance claim. This same FAIL was already recorded read-only in [Experiment 0061](0061-correct3-mixed-index-array-concat-integration.md);
  the report hash matches Experiment 0061, the verdict JSON hash was checked here, and the original
  evidence remains untouched.

### `speedFinal` (dawn3 vs int8 round-int8) — FAIL

Verdict: **FAIL**, failure counts structural 0 / noise 0 / divergence 0 / point 2 / ci 3;
119/124 checks passed. Five failure reasons were retained: `gate-point-huge-file`,
`gate-ci-declarations`, `gate-ci-huge-file`, `gate-point-compile3` and `gate-ci-compile3`.

| Metric | Point estimate | 95% CI (log-scale type-7) | Point / CI upper gate (threshold) |
| --- | ---: | --- | --- |
| version folded | 0.998650 | [0.994412, 1.007681] | PASS / PASS (1.05) |
| medium folded | 1.014229 | [1.011104, 1.018159] | PASS / PASS (1.02) |
| declarations folded | 1.018745 | **[1.009403, 1.024195]** | PASS / **FAIL** (1.02) |
| huge-file folded | **1.028357** | **[1.019538, 1.043930]** | **FAIL / FAIL** (1.02) |
| compile3 | **1.020426** | **[1.016063, 1.025973]** | **FAIL / FAIL** (1.02) |
| overall4 | 1.014938 | [1.011738, 1.019942] | PASS / PASS (1.05) |

- Equivalence and isolation: 1,316/1,316 main A/B pairs matched on exit code, stdout/stderr
  SHA-256, OutputFingerprint and ArtifactsDigest; non-version Diagnostics were 0; all eight
  NoiseControl groups passed with maximum raw p95 relative **12.6453% <=20%**; maximum
  forward/reverse divergence **1.0503% <=5%**; preflight/forward/reverse residual 0. Hidden WMI
  launch ran runner PID 11036 for 434,489.373 ms (preflight 2,019.450 / forward 220,566.546 /
  reverse 211,366.471 ms); quiet CPU pre `[8,10,6]` max 10%, post `[0,5,7]` max 7%, final
  `[6,7,9]` max 9%.
- Boundary: noise, divergence, structural and equivalence gates passed, so this is a valid-
  sampling non-regression gate failure; profiling/retry were forbidden and no specific commit or
  code path was identified. Covers only 3800X, these two Native AOT binaries and the four fixed
  CLI scenarios; not other machines, CoreCLR, emit or a release/performance claim. `speed1` and
  `cliPrecise`/`cli8`/`cli9`/`cli11` were kept verbatim and were not pooled or re-judged.

## Editor LSP measurement conditions and boundaries (`editorBase`, `editorHost`, `editorLib`)

All three runs are single 100-measured + 3-warmup real-stdio editing journeys on the 3800X
machine against the fixed `tsgo.exe` (`28FF1FEF…36E5`, 29,468,672 B). Candidate `tscs-lsp` ran
in **default mode** (no `--incremental`): `tools/Lsp/Program.cs` (1,624 B, SHA-256
`A9241F93038B8C0250BAF49CB30360B866A0AB5628122A5E898C51C6BCDCE1B8`) declares
`incrementalDiagnostics = false`, only explicit `--incremental` enables it, and the unmodified
`run-formal.ps1` (`4008CB3444E6DFB3C2EDC17F52987F76414A2CC95D0CC30A07CC03809E78CEDF`, 3,832 B)
passes no such switch. Protocol: alternating serial run order, 15,000 ms timeout, cancel filler
15,000 lines / delay 5 ms / rapid input 12 chars, nearest-rank percentiles, warmup excluded, one
hidden WMI launch per experiment, no build/test/profiling/parallel load during sampling, and a
timeout-guard self-check (500 ms timeout, forced tree cleanup, 0 residual). Each run had 200
measured service processes (100 tscs + 100 Go), all exit code 0 with `resourceReclaimed=true`,
`forcedTreeCleanups=0`, active processes 0 and residual 0; inputs/outputs/baselines were stored
separately.

Shared measurement boundaries:

- **Protocol difference is informational, not a correctness failure:** tscs used full sync
  (`textDocumentSyncKind=1`) + push diagnostics, while Go used incremental sync (kind 2) + pull
  diagnostics. The same seven informational classes occurred in every round (700 measured + 21
  warmup): `capabilities.textDocumentSyncKind`, `capabilities.diagnosticMode`,
  `capabilities.serverInfo`, `query.hover.text`, and three diagnostic `messageAndSource` entries
  (`source=tscs` vs `source=ts`). Critical differences stayed 0. Cross-service latency is a
  baseline observation only, not a same-protocol comparison; regression checks should compare
  the same implementation across versions.
- **Cold-start boundary:** `initialize` latency excludes the OS `Process.Start` spawn;
  `total.journey` includes spawn, the journey, shutdown and evidence finalization. The harness
  has no separate spawn-only timestamp, so `initialize` cannot be read as full spawn-to-ready.
- **Go pin mirror boundary:** the remote `typescript-go` path was a metadata-only pin mirror
  (30 git files, 55,535 skip-worktree index entries, 10,185,933 B; exact commit/tree objects,
  no source blobs), used only for `git rev-parse/status`. The tested oracle was the fixed
  `tsgo.exe` hash; the mirror is not a full Go source checkout or build.
- **Statistical boundary:** one 100+3 sequence per candidate, no confidence intervals, paired
  bootstrap, threshold test or statistical-significance claim; no profiling or causal attribution.
  Coverage is limited to 3800X default mode; `--incremental`, long-lived WarmLab, CLI, emit and
  other editor projects were not exercised here.

### Frozen candidates and provenance

| Run | Candidate commit / role | Frozen binary pins | Payload / preregistration | Launch and elapsed |
| --- | --- | --- | --- | --- |
| `editorBase` | `853e4271864a75e862dfd279ee250fcd51790dc8` (baseline LSP) | `tscs-lsp.exe` `552670832BC0F9B3813D94BC3DDF2897F297429015A0E9969B5647A28CDBA02D` (73,728 B); Core `70A3A9FD7160315924161D6278455270E5DA20DE6D62D17522767AF530ED957D` (8,221,184 B); harness `7C3DE277…9828` / `F7E4B434…D4B3` | payload `5C29B0E3D3D821D3C759A10D0CBD56881021725E1732F3D7DF360325327A0DB5` (51 items, 15,897,610 B); attempt3 50 content pins pass | hidden launch PID 10480; formal 82,586.049 ms (82.1 s), runner 83,794.113 ms; 2 failed preflight attempts preserved |
| `editorHost` | `782154d3f7ac3c288761e51631d173ee9dfa7091` (diagnostic default-mode candidate) | `tscs-lsp.exe` `25B7E69EF1AD92A7BD75EB27C791ADC5C27945D22520107036B1B9294C9A2FD8` (73,728 B); `tscs-lsp.dll` `1425F0159CD5F9E3C41C59DC470F8FB6B1EA238155B0FE4F046BBFBA5399913E`; Core `E2BF55F586AA55A09CC4F70993C1B77A880C5D7124ACDA07795458FB7ADA70B1` (8,346,624 B); harness `58343936…054B` / `A066BD90…2111` | payload `FDA56A29235D016243408EA7766E63B72F4338B142A605842B80E4A1DCDD5C13` (51 items, 15,954,250 B); 50 pins pass | hidden launch PID 3588; formal 83,656.638 ms, runner 84,862.610 ms |
| `editorLib` | `752fca6a529f36c1ba2fbff85d5e321712435889` (default-mode candidate with libs1 cache) | `tscs-lsp.exe` `494F9FC48FFE7D143BF32DF5708A07D8229416D60A21A3A234F62781F6F4CF3C` (73,728 B); `tscs-lsp.dll` `FD1B56C5D7A3970AAB77CFCB0B3CB2E40627BC70A088B40542152DC12CD250FA`; Core `CA2C9A36A7679F99FDFEA581B94503970C0B977C2ECED08D55FBAEDB0878F9F9` (8,354,816 B); harness `58343936…054B` / `A066BD90…2111` | payload `773060648A4825A7751285B073A5DA6B0D165FA9E32A6E8F01DECB786269816C` (51 items, 15,957,559 B); 51 unpacked items / 50 pins pass; prereg `A1CA8CCE3B776F0776B07E8FBB37E9FEA3CC8A34BEDDC0061D35F2F42D8D5717` | hidden launch PID 3684; formal 70,626.008 ms, runner 71,789.923 ms |

- `editorBase` was built locally at `853e427` (`tools/Lsp` 37.13 s, `tools/LspScenarios` 1.82 s,
  both 0 warnings/0 errors); the shared tree was later fast-forwarded externally to `602a810`
  and `cc4a90f`, after the frozen payload had been sealed. Attempt 1 (14:37:03, 780.57 ms) and
  attempt 2 (14:46:54, 779.29 ms) were harness `ParseOptions` preflight failures with 0 LSP runs
  and no `summary.json`; both are preserved under `attempt1-preflight-failure/` and
  `attempt2-preflight-failure/`. Attempt 3 was the sole formal sampling run.
- `editorHost` copied the frozen Release payload while the sibling worktree was at `782154d`;
  the sibling later advanced externally to docs-only `9e63ae8` and then `752fca6` with a
  rebuild. The 50 frozen content pins and payload manifest remained unchanged; candidate live
  sibling drift is separated in `post-verification-final.json` and
  `evidence/candidate-source-verification.json`.
- `editorLib` copied `752fca6` with hash, byte-count and UTC compile-time checks before freezing:
  Core compiled `2026-12-30T09:15:48.3982436Z`, `tscs-lsp` `09:15:54.7688283/7908344Z`,
  harness `05:25:16.252368/2753811Z`. An early local preflight misread an absent top-level
  `passed` field in `round-audit-summary.json` as false; it was preserved under `preflight/`
  without touching the remote root, then corrected to `diagnosticOnly=false` from the seven
  gate booleans true and Experiment 0064. After sampling, the shared sibling was externally
  modified and rebuilt; the frozen payload remained hash-identical, with the timestamp and
  summary-parser artifacts explained in `evidence/post-verification-correction.json`.
- `editorHost` is **diagnosticOnly=true**: local round-int6-r2 had 4,252/4,252 full serial xUnit
  but no completed Linux/full CI result was available locally and network access was limited to
  the benchmark host, so it is diagnostic only. `editorLib` is **diagnosticOnly=false** because
  `752fca6` completed round-int7 (4,260/4,260 full serial xUnit and seven audits true, Experiment
  0064) before preregistration; it is still a single-machine 100+3 comparison with no release or
  formal performance-regression claim.

### Correctness and differential results

| Run | tscs measured / warmup | Go measured / warmup | Differential measured / warmup | critical / timeouts / server errors | informational measured / warmup |
| --- | --- | --- | --- | --- | --- |
| `editorBase` | 100/100 / 3/3 | 100/100 / 3/3 | 100/100 / 3/3 | 0 / 0 / 0 | 700 / 21 |
| `editorHost` | 100/100 / 3/3 | 100/100 / 3/3 | 100/100 / 3/3 | 0 / 0 / 0 | 700 / 21 |
| `editorLib` | 100/100 / 3/3 | 100/100 / 3/3 | 100/100 / 3/3 | 0 / 0 / 0 | 700 / 21 |

### Latency and resource observations

Selected tscs stages (ms, nearest-rank P50 / P95 / P99; `query.definition` has n=300, all other
listed stages n=100; the complete 21-stage tables are in the reports and metrics JSON):

| Stage (tscs) | `editorBase` | `editorHost` | `editorLib` |
| --- | --- | --- | --- |
| `initialize` | 77.5097 / 79.9322 / 81.6216 | 79.3249 / 81.5579 / 83.4518 | 78.6952 / 82.5111 / 85.2732 |
| `diagnostics.open.model` | 324.7072 / 330.3468 / 334.9427 | 329.5041 / 334.9736 / 341.5177 | 338.6401 / 354.9700 / 359.4310 |
| `diagnostics.open.main` | 21.5582 / 22.2486 / 22.3488 | 21.1339 / 22.1674 / 22.6900 | 11.0247 / 11.6855 / 11.9814 |
| `diagnostics.edit.local.error` | 18.6646 / 19.2886 / 19.4915 | 18.2490 / 18.8963 / 20.1516 | 8.0899 / 8.6273 / 8.9443 |
| `diagnostics.edit.local.fix` | 14.6420 / 15.3724 / 15.5881 | 14.2208 / 15.1126 / 15.4210 | 1.6437 / 2.0526 / 2.2500 |
| `diagnostics.edit.cross.main.fix` | 11.9386 / 12.3710 / 12.5954 | 11.5605 / 12.1434 / 12.3437 | 1.6489 / 1.8408 / 2.0600 |
| `diagnostics.close.document` | 12.2577 / 12.9391 / 13.1394 | 15.0326 / 15.7237 / 16.8867 | 5.1511 / 5.3661 / 5.6842 |
| `query.hover` | 40.1162 / 41.2006 / 41.8916 | 42.2506 / 43.4242 / 44.4122 | 31.9983 / 33.6804 / 34.0544 |
| `total.journey` | 695.5896 / 706.3744 / 718.7169 | 704.6883 / 716.0503 / 730.6144 | 578.1365 / 599.8110 / 609.4939 |

- **`editorHost` vs `editorBase`:** most main edit stages stayed within about ±3%. Notable
  observations: `diagnostics.close.document` P50 15.0326 vs 12.2577 ms (ratio 1.226, +22.64%),
  P95 ratio 1.215, P99 ratio 1.285; `query.hover` +5.3% P50; `total.journey` +1.3% P50. Fixed Go
  drifted only slightly (`initialize` P50 14.5387 vs 14.4689 ms, +0.5%; `total.journey` P50
  86.1161 vs 85.3339 ms, +0.9%, P99 +1.1%), supporting limited same-host drift rather than a
  statistical control. No significance, threshold or causal claim is made.
- **`editorLib` vs both baselines:** `total.journey` P50/P95/P99 was 578.1365 / 599.8110 /
  609.4939 ms, ratios 0.831 / 0.849 / 0.848 vs `editorBase` and 0.820 / 0.838 / 0.834 vs
  `editorHost`. P50 ratios vs `editorBase` for diagnostic stages: `edit.local.fix` 0.112,
  `cross.main.fix` 0.138, `closeProbe` 0.143, `rapid.input` 0.219, `close.reopen` 0.201,
  `close.document` 0.420, `edit.local.error` 0.433, `open.main` 0.511, `cross.model` /
  `cross.main.error` 0.536; `cancel.restore` 0.834 and `query.hover` 0.798. Stages still higher
  than baseline (P50 / P95 / P99 ratios): `diagnostics.open.model` 1.043 / 1.075 / 1.073 vs
  `editorBase` (1.028 / 1.060 / 1.052 vs `editorHost`); `initialize` 1.015 / 1.032 / 1.045 vs
  `editorBase` (0.992 / 1.012 / 1.022 vs `editorHost`); `query.references` and `query.rename` were near flat at P50
  but about +3–11% at P95/P99 vs `editorHost`. `editorLib` includes the libs1 bundled library
  cache, but this single run does not attribute stage changes to that or any other code path.

| Resource (tscs per journey) | `editorBase` | `editorHost` | `editorLib` |
| --- | ---: | ---: | ---: |
| Peak working set P50 / P95 / P99 / max (MiB) | 78.6289 / 79.6836 / 79.9375 / 79.9531 | 78.5625 / 79.9141 / 80.0664 / 80.3984 | 74.2266 / 74.4531 / 74.4961 / 74.7812 |
| CPU P50 / P95 / P99 (ms) | 703.125 / 765.625 / 781.250 | 718.750 / 781.250 / 796.875 | 593.750 / 625.000 / 640.625 |

Fixed Go peak working set P50/P95/P99/max was 45.4883/46.0820/46.5352/46.6758 MiB (`editorBase`),
45.4961/46.3984/46.8398/46.8477 MiB (`editorHost`) and 45.3945/46.0273/46.4102/46.4336 MiB
(`editorLib`); Go CPU P50 was 109.375 ms in all three; Go `total.journey` P50 was 85.3339 /
86.1161 / 84.7597 ms. `editorHost` peak WS changed by −0.08% / +0.29% / +0.16% / +0.56% at
P50 / P95 / P99 / max vs `editorBase`, and CPU P50 rose +2.22%. `editorLib` peak WS was about
−5.5% at P50 and −7.0% at max vs `editorHost`, and CPU P50 fell from 718.750 to 593.750 ms.

Evidence hashes: `editorBase` summary `4AE89600A95F3999BAB6308B806EC4F56C5DECC95E39BAEA69E66CE8CB8372A7`,
run-manifest `6F4EED190E221351AA47E6B27A5B084195E2EC7003B6C1117161435AFB64B1BB`; `editorHost`
summary `BF91066D1578CDD31D475BE9D61D1EC191264A5F0122D3EF14F401502CE6C6C5`, run-manifest
`6171EAF351D8F1FF26F8BD8032B5583296555BC10322E0A9DDC042594FF9937D`; `editorLib` summary
`448AF03B79E1412BC4E4F129FF9BC2B553A50BD18B31E27C435FFFDD3BDA9458`, run-manifest
`7408D8B35504AE64DA494AF80D1707DCB8E30E095170C4C0EDC2EBED2C0D7092`. Raw separation counts:
`editorBase` inputs 828 files / 219,420 B, outputs 417 / 70,691,354 B, Go baselines 309 /
75,723,619 B, 206 protocol JSONL 137,444,379 B; `editorHost` outputs 417 / 70,697,473 B,
baselines 309 / 75,554,781 B, 206 JSONL 137,243,793 B; `editorLib` outputs 417 / 70,667,190 B,
baselines 309 / 75,503,137 B, 206 JSONL 137,176,293 B.

## `warmBase`: `983e214` long-lived `--incremental` 100+3

Built offline in the shared main tree at `983e214624607d8e043d5de54d9d33f756abd579` (clean at
build/freeze) with single-node Release builds of `tools/Lsp` and `tools/LspWarmLab` (0 warnings /
0 errors). After sampling ended at 17:58:28, the shared main tree was externally fast-forwarded
to `bc8bc5897e3cfca340cd3282ab59d84fe68d3286` at 18:00:29; the frozen inputs and remote evidence
were unaffected. Pinned Go `89d5d5b…` and `tsgo.exe` `28FF1FEF…36E5` (29,468,672 B).

| Input | SHA-256 | Bytes |
| --- | --- | ---: |
| `tscs-lsp.exe` (`983e214` Release) | `35DBC3F04A44F1242CCFFB74BF69FF0752DA4C302BE36B791345E1EF7F089368` | 73,728 |
| `tscs-lsp.dll` | `4D645752ACF3A81E1436B32489E41ADA83645736509B9F5EAB741407F9D30227` | 108,544 |
| `TypeScriptCS.Core.dll` | `EC1196FA4D4E8D2C92C4854AA5FD7EB275070BD134F0E31461FE4E11AE5AAEC3` | 8,354,816 |
| `tscs-lsp-warmlab.exe` | `3005CD196A12325C6A7CC8E67F45B21B268D20AC724F6164F8276C00B96496B4` | 74,240 |
| `tscs-lsp-warmlab.dll` | `57E7DDD8DDC6CB110F2AF923B1037C399CC8441C4576168EE58FD240C794FD69` | 333,824 |
| frozen `tools/LspWarmLab/run-formal.ps1` | `20356B25EEF5A18760A8A7B6D8B261D09C33CCEB764704DBF12414AA161EAD55` | 3,849 |
| fixed `tsgo.exe` | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` | 29,468,672 |

Payload was 51 files, 15,984,451 B, SHA-256
`B689F0A4E17278324201FD7DEE2A10911680EDA3E1872BB8DA80F205DAB546D8`; preregistration
`5272C6BD36E722D19DC4BB8E2D1196EECD63CFA2180FDEFEEE326B355BC6CAD8`; all 50 pins passed. The
later live-worktree `run-formal.ps1` changed externally to 4,086 B / `D257C54D…226A`, while the
frozen, uploaded and remote-pinned script remained 3,849 B / `20356B25…1EAD55`. The original
local-pins and local-final-verification files for the stale head were preserved; v2 passed.

Run result: **PASS** on one hidden WMI launch (runner PID 13272). tscs PID 7636 and Go PID 7176
each served all 103 rounds in one process (100 measured + 3 warmup), with 103/103 health checks,
graceful exit code 0, `resourceReclaimed=true`, residual 0. tscs 100/100, Go 100/100, differential
100/100, warmup 3/3; critical differences 0, timeouts 0, server errors 0; informational 1,033
(10 per-round classes × 103 plus 3 session-level); timeout guard PASS. Precheck CPU max 9%,
launch-before precheck max 10%, post-exit 4%, final 6%, all <=20%. Summary took 10,716.8 ms; `run-formal.ps1` 11,238.268 ms;
runner total 11,797.945 ms. Summary SHA-256
`1FB16361C518A37555553977AB6526756B234F05C400803E8750F7861F62C354`, run-manifest
`FEA1D65C9348A03CBF05FD0D67E2CD883B293586A8A6340461AC394F7B7A83E3`; results zip 8,875,005 B,
370 entries, `9691C792CAF62DF699D35EA23548A86C1D36E18B03A3B0E1BFA7AF5A2E3E91E8`.

Protocol and telemetry: `--incremental` was passed to `tscs-lsp.exe`, yet tscs still advertised
full sync (`textDocumentSyncKind=1`) + push diagnostics while Go advertised incremental (kind 2) +
pull diagnostics. Both had `didOpen` 4 / `didChange` 1,030 / `didClose` 0 and 206 query requests;
tscs had 2,066 diagnostic pushes / 0 pulls, Go had 2 pushes / 2,066 pulls; 0 errors/timeouts.
`tscs` stderr (251,408 B, 1,034 lines) was entirely incremental decision telemetry: 4 `Baseline`
+ 1,030 `FullRebuild`. Across the 1,030 edits, 927 were `eligible=true` (824 `observed=true`,
`activeComponents=1`; 103 `SessionIneligible:1`) and 103 were `eligible=false`
(`GraphCaptureUnsupported:1`, `config-declaration-or-parse-boundary`); the 4 Baseline lines make
931 `eligible=true` overall. All 1,034 lines had `planFallbacks=none`, `skippedComponents=0` and
`cyclic=0`; `fallbacks=none` appeared on 828 lines (4 Baseline + 824 observed edits).

Initialization (n=1) and first process round (`warmup-0001`, n=1, not in the measured distribution):

- Cold process: tscs spawn 3.4117 ms, `initialize` + `initialized` 78.3681 ms, total 81.7798 ms;
  Go 4.8243 / 17.3686 / 22.1929 ms.
- `warmup-0001`: tscs total 237.5159 ms (cross-error diagnostics 67.7466, definition 35.6827,
  completion 71.2533, signatureHelp 3.9546, health hover 2.9026 ms); Go total 22.0720 ms
  (3.1812, 0.6855, 1.2264, 0.6574, 1.2115 ms). Warmup totals tscs 237.5159 / 54.5618 / 45.6787,
  Go 22.0720 / 18.4768 / 20.1860 ms. First measured round `round-0001`: tscs total 46.3734 ms
  (cross-error 3.0250 ms), Go 17.2129 ms (1.3142 ms).

Measured 100 rounds (ms, nearest-rank P50 / P95 / P99):

| Operation / metric | n | tscs | Go |
| --- | ---: | --- | --- |
| Round total | 100 | 53.7529 / 64.4245 / 74.3750 | 17.8814 / 22.1222 / 27.4814 |
| `edit.diagnostics` | 900 | 3.5777 / 4.4335 / 10.1827 | 1.2839 / 2.3222 / 2.8321 |
| `edit.changeWrite` | 1,000 | 0.0416 / 0.0707 / 0.0811 | 0.0179 / 0.0266 / 0.0325 |
| `diagnostics.observe` | 1,800 | 3.4853 / 4.1708 / 7.4308 | 1.1677 / 2.1202 / 2.7832 |
| `diagnostics.pullRequest` | 1,800 | — | 0.7402 / 1.3819 / 2.1937 |
| `health.process` | 100 | 0.9239 / 1.2568 / 1.3260 | 0.6719 / 1.1293 / 1.2037 |
| `definition` | 100 | 1.1907 / 1.6637 / 2.0111 | 0.4276 / 1.3445 / 1.5098 |
| `completion` | 100 | 14.0914 / 16.8123 / 22.3469 | 0.8851 / 1.7284 / 2.1644 |
| `signatureHelp` | 200 | 1.0806 / 1.3146 / 3.6083 | 0.4833 / 1.5767 / 1.8547 |
| `hover` | 100 | 1.0906 / 1.2828 / 1.3372 | 0.5290 / 1.5106 / 1.7814 |

Memory and GC: external process-tree sampling (`activeProcesses=2`, root launcher + console host),
MiB, tscs vs Go: after initialize WS/private 28.6055/7.6367 vs 13.7422/48.8164; first measured
round (process round 4) 88.6523/47.8398 vs 39.5625/72.5859; last measured round (process round
103) 149.4141/102.1172 vs 45.1016/77.4531; measured 100-round peak WS 152.9961 vs 46.3516;
first-to-last drift WS +60.7617 MiB (+68.5393%) / private +54.2773 MiB (+113.4564%) for tscs,
Go +5.5391 MiB (+14.0008%) / +4.8672 MiB (+6.7054%); threads/handles first-to-last tscs 14→15 /
250→254, Go 38→39 / 306→312; after-timing CPU 7,156.25 vs 3,750.00 ms. Post-timing `dotnet-gcdump`
probe succeeded: collect 1,003.9541 ms, report 199.0204 ms, dump 14,404,620 B, GC heap
56,445,863 B (~53.831 MiB) / 730,025 objects; after-probe WS 156.5000 MiB, private 105.2969 MiB,
peak 175.4883 MiB. The probe ran after timing and did not perturb measured latency samples; Go
`gcProbe.applicable=false`.

Boundaries and corrections: single 100+3 run, no confidence interval, bootstrap or threshold; no
profiling or causal attribution for tscs higher hot diagnostics/completion/round duration or for
the observed working-set/private growth (recorded as the most notable resource observation, without
attribution or retest). `--incremental` only toggles the tscs diagnostics incremental switch; the
wire protocol remains full-sync + push vs Go incremental + pull. The first analysis pass sorted
`round-*.json` before `warmup-*.json` and mislabeled `round-0001` as the first round; warmup totals
and measured statistics were already correct. First-pass `warmbase-metrics.json` and
`analysis-table.txt` are preserved, and this record uses v2 (`warmbase-metrics-v2.json`). The first
upload attempt failed before execution and its misplaced verification script (7,227 B) is
preserved with `evidence/upload-attempt1-failure.txt`. No full xUnit, commit, push, release,
version or deployment change was made by `warmBase`.

- `warmFinal` (`472914c`/`2aee38f`, pre-memFix, `--incremental-local`) is recorded next; the
  comparison between `warmBase` and `warmFinal` changes both code and sync protocol.

## `warmFinal`: `472914c` (code `2aee38f`, pre-memFix) long-lived `--incremental-local` 100+3

`warmFinal` was built at `472914c9ca1d47118a91fb197e9f84b27597252e` (code pin
`2aee38facfdeddeafaee47d509f832a4f14e8b5e`), which is **pre-memFix**: memFix is not included
in this worktree or in the `warmFinal` build. The shared main tree was clean before and after the
run. Pinned Go was `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean) and `tsgo.exe`
`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (29,468,672 B).

Offline single-node Release builds of `tools/Lsp` (35.37 s) and `tools/LspWarmLab` (2.28 s)
completed with 0 warnings / 0 errors, writing only normal `bin/obj`:

| Input | SHA-256 | Bytes |
| --- | --- | ---: |
| `tscs-lsp.exe` (`472914c` Release) | `EFE484322D4C92E7BF4F1F2C199369FA9A0846D8A285D13C9F5BDB253250E20D` | 73,728 |
| `tscs-lsp.dll` | `BBFDF1170611BFF55DCFDEB2E7093479574DDF46F5E02BF9DF873AB2BF8BF6AE` | 116,736 |
| `TypeScriptCS.Core.dll` | `E57EB5D0E2054F7964580CDD782E8DF40BEA5CA11DC8439AA0C94554D7DA9D12` | 8,369,664 |
| `tscs-lsp-warmlab.exe` | `503C37196F1BD854F7C221DB55F077340873CDCAD4B73C4EDA8146BC0C2E7425` | 74,240 |
| `tscs-lsp-warmlab.dll` | `EE10E1C312616C8A79928FE276E67F60E2F9A62CC854EEE767314833455ED9CC` | 335,360 |
| `run-formal.ps1` (unmodified) | `D257C54D90D744884B8DE262F7BE68F8627D83876082A87D2A4E51438C97226A` | 4,086 |
| fixed `tsgo.exe` | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` | 29,468,672 |

Payload `transfer/day1230-warmFinal-payload.zip` had 51 files, 50 file pins, 15,995,434 B and
SHA-256 `A21F8C4C186DE18E944984F8BEB35BD2B3DE9A6B289D858FC84EF0B848924AC0`; pins SHA-256
`C885FBCF78BA841E40226BF80C3F86DEE10EB9AF79F6358137787C1602687C68`; preregistration
`296CAFCAB66BBCCBFE7AF227284E8E8F8AD8D3B0EC98944E135F2EDB60708844`. Results zip was
8,864,427 B, 370 entries, SHA-256
`1216AD18F5EA2185989A8E26D21258A8426E7E52602D3825711DFABF9871C68B`; summary
`914F0F581BCCB3965BCB66835E58C50005C335A83C068B97AE3584354F37C53D`; run-manifest
`982966ED7D90BA9F7692F4D1D2EDCC9A979155E7C00C68EE5075715208475A07`; local final
verification 468 files / 123,057,900 B, main `472914c` clean. Remote final inventory was 409
files / 122,713,990 B and retained all 88 previously existing top-level directories.

Run result: **PASS** on one hidden WMI launch (runner PID 11672; requested
`2026-12-30T10:48:00.0586414Z`, completed `10:48:12.1783558Z`, formal tool 11,184.454 ms,
runner total 11,787.97 ms, exit 0). tscs PID 620 and Go PID 5880 each served all 103 rounds in
one process (100 measured + 3 warmup), 103/103 health checks each, graceful exit code 0,
`resourceReclaimed=true`, residual 0. tscs 100/100, Go 100/100, differential 100/100, warmup 3/3;
critical differences 0, timeouts 0, server errors 0; informational 929; timeout guard PASS.
Precheck CPU max 8% (`[0,8,5]`), launch-before max 5% (`[1,5,5]`), post-exit max 7% (`[7,5,6]`),
final max 7% (`[7,7,6]`), all <=20%. Remote precheck at 18:40:01 found the target root absent and
recorded 88 existing top-level directories; the new root was created only after precheck.

Protocol and telemetry: `--incremental-local` was passed to `tscs-lsp.exe`; tscs advertised
`textDocumentSyncKind=2` (incremental / range sync) with push diagnostics, while Go advertised
incremental (kind 2) with pull diagnostics. Both had `didOpen` 4 / `didChange` 1,030 /
`didClose` 0, requests/responses 517/517 (tscs) and 2,583/2,583 (Go), and 206 query requests; tscs
had 2,066 diagnostic pushes / 0 pulls, Go had 2 pushes / 2,066 pulls; 0 errors/timeouts.
Informational differences were 929: nine per-round classes × 103 = 927, plus cold
`diagnosticMode` 1 and `transport.pushPullCounts` 1. This is 104 fewer than `warmBase` (1,033):
the syncKind difference (1) and per-round `editSyncModes` difference (103) disappeared.

`tscs` stderr (`session.stderr.log`, 309,312 B, 1,034 lines, all parsed) recorded 4 `Baseline` +
1,030 `FullRebuild`, with `localReuse=experimental-enabled` on all 1,034 lines but
**`localReuseApplied=false` on 1,034/1,034**, **`skipped=0`**, `checked=2,068`, `entries=2,068`.
Across the 1,030 edits, 927 were `eligible=true` (824 `observed=true`, `activeComponents=1`;
103 `SessionIneligible:1`) and 103 were `eligible=false` (`GraphCaptureUnsupported:1`, detail
`config-declaration-or-parse-boundary`); the 4 Baseline lines make 931 `eligible=true` overall.
All 1,034 lines had `planFallbacks=none`, `skippedComponents=0`, `cyclic=0`; `fallbacks=none`
appeared on 828 lines (4 Baseline + 824 observed edits). The recomputed `warmBase` telemetry was
identical apart from the added `localReuse` fields (4 Baseline + 1,030 FullRebuild, skipped 0,
checked 2,068, entries 2,068, GraphCaptureUnsupported 103, SessionIneligible 103). Thus this
two-module WarmLab fixture recorded **zero actual checker file skips and zero
`localReuseApplied=true`**; there were no `LocalReuseGuardFailed` or `PlannerFullRebuild`
fallbacks, but the fixture did not cover the real local-reuse skip path. The fixture was not
changed to force skips and no rerun or assertion weakening was performed; a separate
multi-component/multi-dependency fixture is needed to verify real checker skip and local-reuse
fallbacks.

Initialization (cold process, n=1):

| Stage (ms) | warmFinal tscs | warmFinal Go | warmBase tscs | warmBase Go |
| --- | ---: | ---: | ---: | ---: |
| process spawn | 3.0369 | 4.2373 | 3.4117 | 4.8243 |
| `initialize` + `initialized` | 78.5256 | 16.9562 | 78.3681 | 17.3686 |
| total | 81.5625 | 21.1935 | 81.7798 | 22.1929 |

First process round (`warmup-0001`, n=1, excluded from measured distribution): warmFinal tscs total
236.5549 ms (cross-error diagnostics 71.2890, definition 34.7645, completion 68.4437,
signatureHelp 3.9154, health hover 3.0267) vs Go 21.3931 ms (2.0845, 0.5156, 1.3479, 0.7668,
0.6449). Warmup totals tscs 236.5549 / 52.5226 / 46.8813 ms; Go 21.3931 / 19.4146 / 19.3451 ms.
First measured round `round-0001`: tscs 47.1905 ms (cross-error 3.1747 ms), Go 18.2286 ms
(1.5459 ms).

Measured 100 rounds (ms, nearest-rank P50 / P95 / P99):

| Operation / metric | n | warmFinal tscs | warmBase tscs | Go (warmFinal) | final/base P50 | final/Go P50 |
| --- | ---: | --- | --- | --- | ---: | ---: |
| Round total | 100 | 54.2654 / 63.1928 / 69.7083 | 53.7529 / 64.4245 / 74.3750 | 17.9857 / 22.1091 / 27.8202 | 1.0095 | 3.0171 |
| `edit.diagnostics` | 900 | 3.6183 / 4.7523 / 7.5729 | 3.5777 / 4.4335 / 10.1827 | 1.2780 / 2.3572 / 2.9365 | 1.0113 | 2.8312 |
| `edit.changeWrite` | 1,000 | 0.0425 / 0.0679 / 0.0828 | 0.0416 / 0.0707 / 0.0811 | 0.0174 / 0.0251 / 0.0298 | 1.0216 | 2.4425 |
| `diagnostics.observe` | 1,800 | 3.5207 / 4.4176 / 7.3508 | 3.4853 / 4.1708 / 7.4308 | 1.1580 / 2.1449 / 2.7439 | 1.0102 | 3.0403 |
| `diagnostics.pullRequest` (Go) | 1,800 | — | — | 0.6836 / 1.4802 / 2.2782 | — | — |
| `health.process` | 100 | 0.8754 / 1.1706 / 1.2430 | 0.9239 / 1.2568 / 1.3260 | 0.7497 / 1.0451 / 1.1390 | 0.9475 | 1.1677 |
| `definition` | 100 | 1.1535 / 1.4239 / 2.9177 | 1.1907 / 1.6637 / 2.0111 | 0.4319 / 1.3715 / 1.6411 | 0.9688 | 2.6708 |
| `completion` | 100 | 14.2589 / 20.6323 / 30.9934 | 14.0914 / 16.8123 / 22.3469 | 0.9009 / 1.5858 / 2.0610 | 1.0119 | 15.8274 |
| `signatureHelp` | 200 | 1.1073 / 1.2644 / 1.4460 | 1.0806 / 1.3146 / 3.6083 | 0.4773 / 1.4764 / 1.8093 | 1.0247 | 2.3199 |
| `hover` | 100 | 1.1091 / 1.3450 / 1.6171 | 1.0906 / 1.2828 / 1.3372 | 0.5246 / 1.7120 / 2.0791 | 1.0170 | 2.1142 |

Discrepancy note: the `warmFinal` report table lists Go `diagnostics.pullRequest` as
0.7402 / 1.3819 / 2.1937 ms, which is the `warmBase` value. Both
`metrics/warmfinal-metrics.json` and `metrics/comparison-warmbase-go.json` record warmFinal Go
`diagnostics.pullRequest` as **0.6836 / 1.4802 / 2.2782 ms** (n=1,800); this record uses the
metrics/comparison JSON values and leaves the original report unchanged. The report and these
JSON files agree on all other rows above.

This table is a single descriptive comparison only. `warmBase` used earlier code `983e214` with
`--incremental` (full sync), while `warmFinal` used `472914c`/code `2aee38f` with
`--incremental-local` (range sync); latency differences mix code and protocol changes and cannot
be attributed causally. No profiling was performed; completion remains the most visible tscs
high-latency query (15.83× Go P50 in this run, descriptive only).

Memory, CPU, GC and resources (external process-tree sampling, `activeProcesses=2`, MiB):

| Resource | warmFinal tscs | warmFinal Go | warmBase tscs | warmBase Go |
| --- | ---: | ---: | ---: | ---: |
| After initialize WS / private | 28.6641 / 7.7188 | 13.8555 / 48.6719 | 28.6055 / 7.6367 | 13.7422 / 48.8164 |
| First measured round WS / private | 88.4492 / 47.9219 | 40.6016 / 74.6094 | 88.6523 / 47.8398 | 39.5625 / 72.5859 |
| Last measured round WS / private | 144.6914 / 96.5938 | 45.2305 / 77.9141 | 149.4141 / 102.1172 | 45.1016 / 77.4531 |
| Measured peak WS | 149.2188 | 46.3672 | 152.9961 | 46.3516 |
| First-to-last WS drift | +56.2422 (+63.5870%) | +4.6289 (+11.4008%) | +60.7617 (+68.5393%) | +5.5391 (+14.0008%) |
| First-to-last private drift | +48.6719 (+101.5486%) | +3.3047 (+4.4293%) | +54.2773 (+113.4564%) | +4.8672 (+6.7054%) |
| Threads / handles first-to-last | 14→15 / 250→254 | 36→38 / 300→312 | 14→15 / 250→254 | 38→39 / 306→312 |
| After-timing CPU (ms) | 7,203.125 | 4,859.375 | 7,156.25 | 3,750.00 |

Post-timing `dotnet-gcdump` probe succeeded and did not affect measured latency: collect
1,004.8333 ms, report 186.4851 ms, dump 14,442,216 B, GC heap 56,663,155 B (~54.0382 MiB) /
732,034 objects; versus `warmBase` 56,445,863 B / 730,025 objects, differences are +217,292 B
(+0.38%) / +2,009 objects (+0.28%). After-probe WS 144.2930 MiB, private 92.3438 MiB, peak
171.4883 MiB; Go `gcProbe.applicable=false`. tscs working set and private memory still rose
substantially over the 100 rounds (absolute deltas about 4–5.5 MiB lower than `warmBase`, a
single-run observation). Because `472914c` is **pre-memFix**, these numbers describe a
pre-memFix build only and do not measure or attribute any memFix effect; no leak attribution or
retest was performed.

Corrections and boundaries: the first analysis table formatter mislabeled server exit codes
(all 0) as timeouts/serverErrors on the transport line; `warmfinal-metrics.json` was correct, v1
`evidence/analysis-table.txt` is preserved, and `evidence/analysis-correction.json` records the
correction with both v1/v2 hashes `056B33622B7EEA452B76B9A7C84E2A1CFE67774CEEEA140E5AF89C69F7794847`
(rendered values happen to be identical because the exit codes were 0). The first local
`remote-final-inventory.ps1` aggregation failed after the read-only SSH returned because a
`PSCustomObject` property cannot be added directly; the failure is preserved in
`evidence/remote-final-inventory-attempt1-local-aggregation-error.txt`, and the read-only
inventory rerun succeeded after `Add-Member`. No remote change or formal rerun occurred.
Single 100+3 run, no confidence intervals, paired bootstrap, repeated sampling or threshold;
only 3800X, this pre-memFix build, the current WarmLab fixture and default Go oracle; no CoreCLR,
emit or other projects. The run did not execute full xUnit (int9 4,302/4,302 is pre-existing
evidence), commit, push, release, version or deployment change. `warmFinal` and `warmBase`
differ in both code and sync protocol, so their small latency differences are descriptive only,
and the two-module fixture leaves actual checker skipping/local-reuse unverified.

## `queryCost`: rejected experiment (attribution retained)

Isolated sibling worktree `../tscs-day-querycost-1230` on branch `day/querycost-1230` at base
`bc8bc5897e3cfca340cd3282ab59d84fe68d3286` (Experiment 0066), pinned Go `89d5d5b…` and
`tsgo.exe` `28FF1FEF…36E5`. The worktree has uncommitted changes in `SourceSyntaxCache.cs`,
`IncrementalSemanticSession.cs`, `ProjectSession.cs`, `HostSyntaxReuseTests.cs` and
`docs/history/index.md`, plus an untracked draft `0067-lsp-query-syntax-reuse.md`. None of these
changes were merged into this tree or main. Decision: **rejected / not merged**; the query-cost
attribution below is retained as evidence for future work.

Attribution data (read-only reuse of `warmBase` plus local probes):

| Measurement | Baseline | Syntax reuse | Notes |
| --- | ---: | ---: | --- |
| `warmBase` 100-round summary completion / hover P50 (ms) | 14.0914 / 1.0906 | — | Re-read measured protocol: completion total P50 14.0501, wait 5.2097 + post-publish 8.7341; hover total 1.0316 |
| Core probe completion `ProjectAnalysis.CreateAsync` P50 (ms) | 8.1395 | 8.0180 | 30 measured + 3 warmup, same fixture; completion query body 0.0316 → 0.0310 |
| Core probe completion repeat query P50 (ms) | 0.0165 | 0.0154 | Same-analysis repeat; syntax reuse does not remove fresh analysis cost |
| Core probe clean hover `ProjectAnalysis.CreateAsync` P50 (ms) | 0.7177 | 0.6753 | Hover query 0.0103 → 0.0102; repeat hover 0.0018 → 0.0018 |
| WarmLab `--incremental` 20+3 separate runs | completion 16.6299 / hover 1.4086 (`20261230-baseline-20`) | completion 18.2133 / hover 1.6400 (`20261230-syntaxreuse-20`) | Protocol split P50 ms: baseline 7.6059 wait + 8.8214 post-publish; syntax reuse 8.1100 + 10.4350; shared-host drift, diagnostic only |

- The completion probe changes `account.name;` to `account.;`, so the published snapshot has a
  blocking syntax error. `CompileProjectCore` enters `PopulateQueryIndexForSyntaxErrorModules`,
  running query-only checker recovery per module and then restoring diagnostics. On this fixture
  and probe, analysis creation is about 8 ms versus about 0.72 ms for clean hover, while the query
  body is under 0.04 ms; thus post-publish completion time in this fixture is dominated by the fresh
  `ProjectAnalysis` rebuild, with checker recovery accounting for most of it (the report estimates
  about 99% of post-publish time in this probe lies in analysis construction including the checker),
  rather than by `QueryCompletion` or parsing. This attribution is scoped to the measured fixture and does not
  generalize to other projects or workloads.
- The two WarmLab `--incremental` small samples (20 measured + 3 warmup, single process, 100%
  differential pass, 0 critical differences, 233 informational differences each, 0 timeouts /
  server errors, timeout-guard PASS) ran on a shared local host with unrelated build/test
  processes. The second sample was uniformly slower by about 10–16%, so these are attribution-only
  samples: no acceleration or formal performance conclusion is drawn, and the syntax-reuse sample
  showed no end-to-end improvement.
- Isolated patch scope: `SyntaxReuseSession` tracks in-flight generations so disposal waits before
  dropping the cache; `SemanticIncrementalSession` exposes the existing syntax-cache generation for
  query analysis; `ProjectSession` runs `ProjectAnalysis.CreateAsync` inside the current syntax
  cache generation (validated by exact path, parse flags and raw bytes); `HostSyntaxReuseTests`
  checks cache hit and diagnostic consistency. No Binder, symbols, types, Checker, `ProjectAnalysis`
  or diagnostic bag is shared across snapshots; old-generation lease, cancellation, staleness and
  diagnostic-isolation semantics are unchanged. Offline single-node Release build was 0 warnings /
  0 errors; targeted xUnit was **62/62** passed (TRX
  `artifacts/day/queryCost/evidence/trx/targeted-final.trx`, SHA-256
  `912A6BF05875367389ED8BB9F874171072C0EF62AF1A70B7798AB3363D87F3F5`, counters total=executed=passed=62,
  failed/error/timeout=0, outcome `Completed`). No full xUnit gate was run.
- Non-merge rationale: syntax-only reuse addresses a small parse share and leaves the dominant
  fresh checker recovery unresolved (Core probe completion creation 8.1395 → 8.0180 ms while the
  WarmLab small samples showed no end-to-end gain under shared-host drift). The patch has only
  targeted verification (62/62) and no quiet-dedicated-host full correctness gate or larger
  sample. Cross-snapshot reuse of `ProjectAnalysis` or Binder products was not adopted because
  those contain generation-local mutable state and would threaten old-lease isolation, staleness,
  cancellation and diagnostic consistency; further work requires a separately designed and
  strictly guarded checker/semantic reuse path, followed by the normal full correctness gate on a
  quiet dedicated host before any integration or performance claim.
- Attribution pins: base `bc8bc58…`, final Core DLL `16AA365CA3DC76BC70C941EEAA3F72CC7508D2A94D6E9BD890ECBB6FF9146539`,
  final LSP DLL `6163EF6DFCE12ED7C503E7FE784277FC6157DDBD54AD1A7B0E23E65FEC3065CD`, targeted TRX
  `912A6BF05875367389ED8BB9F874171072C0EF62AF1A70B7798AB3363D87F3F5`; baseline/syntax-reuse Core
  probe DLLs `0A1C61187610397B06582E8B30F17E01619C70FA5C7C40BBE9D7B4EDE3A77260` and
  `1128655F18C0039C68CFAFCC6A0EAEE052DF6B0D0376B671FBA80081311B548F`.

## Evidence index and hashes

| Read-only sibling root | Report and key statistics evidence | SHA-256 |
| --- | --- | --- |
| `../tscs/artifacts/day/speed1/` | `report.md` (10,722 B); `remote-results/verdict.json` (29,122 B) | `B29610ADBA0BA3A52DBD8FA1A42CE797B575D1FEB76F8E7AC987AE0D4B792A81`; `F954FEDC0406DFAB10836D1754E4CD2C21365377F337943A763D7EF73BA51CCB` |
| `../tscs/artifacts/day/speedFinal/` | `report.md` (10,854 B); `remote-results/verdict.json` (29,044 B) | `54CBA9462F653218BB0EC2152A49825032D5DA91047804D40D53EBEBED4F0E94`; `B3B2544C07EF22123CD42ED161C0502EEC893CDEFAD35651575539B37D575FFA` |
| `../tscs/artifacts/day/editorBase/` | `report.md` (13,772 B); `baseline-metrics.json` (28,065 B) | `5489C5E3E122A44C21F15462D4A262E5F42581B29BD5D2D3518EE2559B54DF8F`; `B45F131DBA1FCF30C1FF16D7F005DB8AE40E90A27D05BA8C8AFDFB20FAFF7B1C` |
| `../tscs/artifacts/day/editorHost/` | `report.md` (12,996 B); `metrics/candidate-metrics.json` (28,553 B) | `44BA9442BE86862A8FEB9738733636CA5E11284C7838513DFC2A7B963114CFCF`; `F478602AE4F1EA94D45747C7E06C687D5840F3F23A74FE419E45B186FA70D1DB` |
| `../tscs/artifacts/day/editorLib/` | `report.md` (15,477 B); `metrics/candidate-metrics.json` (29,227 B) | `6AC23141F89F76FA3DC89AE339D52551733C8047AB86B3EE13AF791361220E27`; `583B356729D894107B04F328BAC0F458FF3E5585EC72FD889C967B5911907BA7` |
| `../tscs/artifacts/day/warmBase/` | `report.md` (13,625 B); `metrics/warmbase-metrics-v2.json` (31,774 B); `metrics/tscs-incremental-telemetry.json` (1,026 B) | `F4059BE043D687E54EA8538B2A089CDDEFE92CB48D2579D2E28BE763208C6495`; `BD6DFF2D8BA71E3553E406FD83CCC621B170113DACAC78D55BB5E27C0666ABF3`; `9531AA04BCA599A0CD424DB36A39A62E5490CA30D43361EA783E51F52D414EB5` |
| `../tscs/artifacts/day/warmFinal/` | `report.md` (16,750 B); `metrics/warmfinal-metrics.json` (31,525 B); `metrics/tscs-local-telemetry.json` (2,141 B) | `21345378EB9CC9EDB4BF03437C2BA72C03E201896563689BF531F30A5929CD70`; `0CA410C928D06BBA5E7338A59F8DFFFD3A007344566946327BE69814D187DF05`; `BE338D9AA446C4553F422269D1680E0489E4E95077871FB96F7904A6F42C4C39` |
| `../tscs-day-querycost-1230/artifacts/day/queryCost/` | `report.md` (5,790 B); `evidence/attribution.json` (8,937 B); `evidence/trx/targeted-final.trx` (99,918 B) | `D6F041A55249FCF330C629E68A1AC12385C65A4BA6E0B3854B26789816C66FCE`; `93DC7149CDDE52B0B4E9D2CC4B430D6FEFBEA93B6A207A787E2EA853CABA8AAC`; `912A6BF05875367389ED8BB9F874171072C0EF62AF1A70B7798AB3363D87F3F5` |

- `speed1` / `speedFinal`: `remote-results/{analysis.json,verdict.json}` and
  `remote-results/report/{preflight,forward,reverse}/summary.json`; `evidence/pin-verification.json`,
  `transfer/inputs/preregistration.json`, `provenance/post-verification.json`; old
  `cliPrecise`/`cli8`/`cli9`/`cli11` evidence retained.
- `editorBase`: `attempt3/remote-results/extracted/` contains separated inputs/outputs/baselines;
  `baseline-metrics.json`; `attempt3/evidence/preregistration.json`; preserved
  `attempt1-preflight-failure/` and `attempt2-preflight-failure/`.
- `editorHost`: `metrics/candidate-metrics.json`, `comparison/editorbase-comparison.json`
  (`16C5C9D5FB4D8AE3D233F23EE2031B47A944117D0AF26EDDB791F52F34DC244B`), `evidence/preregistration.json`,
  `evidence/local-pins.json`, `evidence/candidate-source-verification.json`,
  `evidence/post-verification-final.json`; remote results zip 18,420,191 B, 1,580 entries,
  `2A8453F583B41041E7684A657B214F3FFAFC5998776E3D44EFD69AF431865600`.
- `editorLib`: `metrics/candidate-metrics.json`, `comparison/editorbase-comparison.json`,
  `comparison/editorhost-comparison.json`, `comparison/three-way-comparison.json`,
  `evidence/preregistration.json`, `evidence/local-pins.json`, `evidence/preflight-correction.json`,
  `evidence/post-verification-correction.json`, `evidence/post-verification-final.json`; remote
  results zip 18,409,949 B, 1,580 entries,
  `61487E92FA04E7EBA205F322395897218C75B483480792F50ABE31B562E9BB36`.
- `warmBase`: `inputs/preregistration.json`, `evidence/local-pins-v2.json`,
  `evidence/local-final-verification-v2.json`, `evidence/analysis-correction.json`,
  `evidence/post-verification-correction.json`, `evidence/remote-final-inventory.json`,
  `metrics/warmbase-metrics-v2.json`, `metrics/tscs-incremental-telemetry.json`; v1 files preserved.
- `warmFinal`: `inputs/preregistration.json` (`296CAFCAB66BBCCBFE7AF227284E8E8F8AD8D3B0EC98944E135F2EDB60708844`),
  `evidence/local-pins.json`, `evidence/local-final-verification.json`,
  `evidence/analysis-correction.json`, `evidence/remote-final-inventory.json`,
  `metrics/warmfinal-metrics.json`, `metrics/tscs-local-telemetry.json`,
  `metrics/warmbase-telemetry-recomputed.json`, `metrics/comparison-warmbase-go.json`;
  `evidence/analysis-table.txt` v1 preserved; payload/results zip hashes listed above; remote final
  inventory 409 files / 122,713,990 B.
- `queryCost`: `inputs/20261230-{baseline,syntaxreuse}-20/`,
  `outputs/20261230-{baseline,syntaxreuse}-20/`, `baselines/20261230-{baseline,syntaxreuse}-20/`,
  `baselines/coreprobe-baseline-bin/`, `outputs/core-probe-{baseline,syntaxreuse}.json`,
  `evidence/attribution.json`, `evidence/trx/targeted-final.trx`, `scripts/CoreProbe/`,
  `scripts/analyze-evidence.ps1`.

Integration status: this documentation-only record is preserved as Experiment 0075. Its original
measurements remain pre-memFix at `472914c`; the post-memFix `warmMem` comparison and the
`472914c` real `--incremental-local` `liveSkip` evidence are appended below without altering
the original data or conclusions. `memProbe` remains the separate Experiment 0068 record. No
product source, test, version or deployment change came from this record.

## int11 appended references (post-integration notes)

### `warmMem`: post-memFix same-machine comparison

The post-fix same-machine report at `../tscs/artifacts/day/warmMem/report.md` compares the
pre-memFix int9 `warmFinal` build with the int10 memFix `warmMem` build on the same host,
protocol and fixed Go pin, using 100+3 single-PID `--incremental-local` runs. Post-GC live heap
went from **56,663,155 B / 732,034 objects** (`warmFinal`) to **3,210,847 B / 19,612 objects**
(`warmMem`), a reduction of 53,452,308 B (-94.33%) and 712,422 objects (-97.32%). First-to-last
measured working-set drift changed from **+56.2422 MiB** to **+9.2656 MiB**, and private-memory
drift from **+48.6719 MiB** to **+2.4023 MiB**. Both runs had zero critical differences, zero
server errors/timeouts, and range-sync protocol with tscs push versus Go pull.

That two-module WarmLab fixture did not exercise local reuse: all 1,034 checker telemetry lines
reported `localReuseApplied=false`, `skipped=0`, and checked/entries 2,068; the apparent
latency improvement is therefore **not** attributed to skip/fallback changes or asserted as a
performance claim. The report's summary SHA-256 is
`3F36E4FEB2D67AA5BC81D4022DE1FDAA59B3B8B1A15D402A6CC9CEE3BD6FB84D`.

### `liveSkip`: real 12-generation LSP local reuse on `472914c`

The read-only `../tscs-day-liveskip-1230/artifacts/day/liveSkip/README.md` closes that fixture
gap with real stdio `tscs-lsp --incremental-local` on `472914c`: an 11-edit UTF-16 range
sequence across 12 generations (including baseline), an independent real `--incremental`
control, fresh cold LSP push diagnostics and fixed `tsgo.exe` oracle comparison. Results were
**302/302 assertions PASS**, 12/12 generations exact cold parity, and 12/12 tscs Go code/location/
message parity. Real `localReuseApplied=true` occurred on generations **1, 2, 3, 6, 9**
(`observed=true`, checked/skipped/entries 1/5/1 for those safe edits); full conservative fallback
occurred on generations **7 and 8**, with `GraphCaptureUnsupported` after a parse error and
`SessionIneligible` during recovery. Generation 9 resumed local reuse after the rebuild.
The same evidence includes a 320-step `semantic-local-suite` run at **7 scenarios / 351
generations / 2,842/2,842** assertions. This is functional checker-skip evidence only, not a
speed claim.
