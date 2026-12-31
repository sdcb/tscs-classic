# Experiment 0164: day1231 coldPairD formal cold-start CLI comparison

- Date: 2026-12-31 (Asia/Shanghai), day 1231.
- Status: **Formal verdict FAIL (noise gate); performance claim rejected/withheld.**
  Point estimates and CI gates passed, but the forward `HugeFile` NoiseControl p95
  relative difference (28.3418%) exceeded the preregistered 20% limit. No retry or threshold
  change was made. No product source, test, version, tag, release, deployment or push changed.
- Purpose: independently measure the cold-start CLI effect of fixed day1 candidate `c0`
  relative to fixed anchor `a0`, motivated by the merged-export allocation reduction in
  Experiment 0148. The preregistered comparison is the direct fixed-gate AOT pair; it is not
  an isolated attribution to one allocation site.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Frozen analyzer
  `37630589F70F8C990BA4C3D2BE41A9F78D9E1AFDD0B35B02BF67EE2ADE1C30A6`.

## Fixed inputs and read-only gate verification

| Role | Commit / AOT | TRX | Audits |
| --- | --- | --- | --- |
| Baseline anchor `a0` | `72f6fe7`; `0501AA2A…5862B5FF`, 19,859,968 B | **4,487/4,487** `451805AE…58A702` | round `3E88BF28…96BE2`; adjacent **31/31** `82479E01…511C3` |
| Candidate day1 `c0` | `729fba6`; `97FDE21D…7178B45A`, 19,859,968 B | **4,490/4,490** `D5EEF534…BEBC5` | round `48A41ACF…B4026`; adjacent **31/31** `2360681B…77D71` |

Both fixed TRX files were `Completed` with failed/error/timeout/aborted/not-executed all 0;
metadata and audit hashes were verified read-only from `d31-anchor` before transfer. No test,
build or profiling ran during sampling.

## Preregistered protocol and host

- Reused the frozen cli11/speedFinal/speedLast/longPair/nightPair protocol unchanged:
  `version/medium/declarations/huge-file`; preflight 0+1; forward and reverse 9+155;
  1,316 A/B pairs; 8 NoiseControl groups / 1,312 samples; 120,000 ms timeout;
  180,000/1,800,000 ms phases; 2048 MiB process / 4096 MiB job limits;
  `serverGc=false`; `candidateUsesDotnet=false`; hidden WMI launch; quiet CPU <=20%; residual 0;
  100,000 bootstrap iterations with seed 20261228 and order-stratified xorshift32 paired
  bootstrap, log-scale type-7 95% CI.
- One preregistered launch, no auto-retry and no pooling with earlier evidence. The frozen
  payload (11 entries, 15,526,914 B, SHA-256
  `4274D17B…4067FA0E`) and preregistration (`CFEFA832…403D29AC`) were verified before launch.
- Host `3800X`: actual CPU **AMD Ryzen 9 5950X 16-Core Processor**, 32 logical processors,
  PowerShell 7.6.11, Windows 10.0.26100 x64. Runner elapsed 447,637.6 ms (preflight 2,166.8 ms;
  forward 234,380.7 ms; reverse 210,561.6 ms).

## Results

Formal verdict **FAIL**; failure counts were structural **0**, noise **2**, divergence **0**,
point **0**, CI **0**. All 1,316 A/B pairs were equivalent, non-version WorkMetrics diagnostics
were 0, cross-direction WorkMetrics/output fingerprints matched, and maximum forward/reverse
divergence was 0.003908 (0.391%), below the 5% limit. The two noise failures were the forward
`HugeFile` group and its aggregate `analysis-noise-pass` check.

| Metric (candidate / baseline) | Folded ratio | 95% CI | Threshold | Point / CI upper |
| --- | ---: | ---: | ---: | --- |
| version | 0.999616 | [0.994320, 1.007678] | 1.05 | PASS / PASS |
| medium | 0.996729 | [0.993397, 0.999833] | 1.02 | PASS / PASS |
| declarations | 1.002554 | [0.997510, 1.007743] | 1.02 | PASS / PASS |
| huge-file | 0.968929 | [0.955775, 0.980952] | 1.02 | PASS / PASS |
| compile3 | 0.989294 | [0.984393, 0.993927] | 1.02 | PASS / PASS |
| overall4 | 0.991865 | [0.988043, 0.995947] | 1.05 | PASS / PASS |

| Scenario | Forward candidate / baseline median ms | Reverse candidate / baseline median ms | Divergence |
| --- | ---: | ---: | ---: |
| version | 14.2057 / 14.2390 | 13.4178 / 13.3967 | 0.391% |
| medium | 68.7991 / 68.9734 | 64.6576 / 64.9182 | 0.149% |
| declarations | 48.7058 / 48.5854 | 44.5728 / 44.4559 | 0.015% |
| huge-file | 189.4301 / 195.6822 | 162.0754 / 167.1210 | 0.181% |

| NoiseControl | p95 relative | Result |
| --- | ---: | --- |
| forward / Version | 10.4318% | PASS |
| forward / Medium | 11.9559% | PASS |
| forward / Declarations | 13.9600% | PASS |
| forward / HugeFile | **28.3418%** | **FAIL** |
| reverse / Version | 9.7595% | PASS |
| reverse / Medium | 12.2505% | PASS |
| reverse / Declarations | 12.8922% | PASS |
| reverse / HugeFile | 15.8231% | PASS |

The observed direction was mixed by scenario (medium and huge-file lower, declarations slightly
higher, version flat). Although all point and CI upper gates passed, the formal noise failure
means these values do not support a performance claim. The fixed day1 candidate also contains
the LSP-host `ProjectSession.cs` change; the CLI project does not reference that LSP project,
and this direct gate pair does not establish timing causality for any single commit.

## Residuals and retained evidence

- Actual host CPU samples: pre-launch `[2, 5, 7]` (max 7%), post-exit `[0, 6, 6]` (max 6%),
  final remote check `[6, 7, 6]` (max 7%); all within 20%. Target process count was 0 at all
  checks; preflight/forward/reverse residual counts were **0/0/0**; post-exit clean.
- Remote preservation recorded 103 pre-existing top-level entries before and after with zero
  diffs (before/after SHA-256 `753E88F4…825A8` / `006BF6E5…CFF8E`); only the new specified
  target root was created. Local boundary verification confirmed Go/HEAD pins, fixed anchor
  inputs, main tree and nightPair/cli11 evidence remained unchanged. The initial boundary v1
  failed and is retained verbatim; corrected v2 passes 21/21 checks and records concurrent
  read-only `d31-anchor` day3 output growth while every fixed a0/c0 input hash stayed identical.
- Raw results ZIP SHA-256 `8F563C6160694D599DA762E49FCC1FF81FBE7E9E73CA8B787B9775C4ABA4B151`
  (4,737,712 B, 3,996 entries); `analysis.json`
  `1C22A874…DE14C2B8`; `verdict.json` `19784D6D…0331109`.
- Independent local evidence, raw remote copy, report and manifest remain under ignored
  `artifacts/night/coldPairD/` and the new remote root `tscs-perf/day1231-coldPairD`.

Remaining: the noise-gate failure blocks any speedup statement and no retry was permitted.
Existing correctness residuals and all prior evidence remain unchanged.
