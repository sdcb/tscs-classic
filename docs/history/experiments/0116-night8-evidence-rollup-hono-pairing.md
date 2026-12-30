# Experiment 0116: Night 1231 historical evidence rollup: formal CLI, real LSP, multi-GC memory and real Hono incremental efficiency

Date: 2026-12-31 (Asia/Shanghai), night 1231 / evidenceN
- Night8 migration: historical evidence record renumbered as Experiment 0116 without product change; original read-only evidence remains under `../n31-evidenceN/artifacts/night/{evidenceN,evidence2}/`; immutable copies with verified `SHA256SUMS.txt` are preserved under `artifacts/night/night8/evidenceN/` and `artifacts/night/night8/evidence2/`; combined acceptance is Experiment 0117.

- Worktree: `C:/Users/sdfly/tscs-workspaces/n31-evidenceN`, branch
  `night/n31-evidenceN`, base `886a39eb70f959af0c69784f3f1b2725b4b00dc3`.
- Status: **historical documentation-and-evidence record only, assigned Experiment 0116; no product change.** No product source, test, build, profiling, new timing sample, network, commit,
  push, version, deployment or cleanup action was performed for this record.
- Pinned oracle: `C:/Users/sdfly/source/repos/typescript-go` at clean
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree `tsgo.exe`
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` is 29,468,672 B with SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: read-only verification of the six night-1231 sibling evidence roots
  `../n31-speedN/artifacts/night/speedN`, `../n31-speedPair/artifacts/night/speedPair`,
  `../n31-watchPair/artifacts/night/watchPair`, `../n31-warmN/artifacts/night/warmN` and
  `../n31-memN/artifacts/night/memN`, plus the continuation probe
  `../n31-honoPerf/artifacts/night/honoPerf` and the named main-tree shared evidence at absolute
  paths under `C:/Users/sdfly/source/repos/tscs/artifacts/day/{speedFinal,warmMem}`.
- Independent evidence layout: first pass under
  `artifacts/night/night8/evidenceN/{inputs,baselines,outputs}/` and continuation hardware/Hono evidence
  under `artifacts/night/night8/evidence2/{inputs,baselines,outputs}/`, each with `SHA256SUMS.txt`; raw
  sibling evidence remains untouched and is not copied or pooled.

The formal CLI record contains one valid-sampling **FAIL** (`speedN`) and two **PASS** comparisons
(`speedPair`, `watchPair`). The real LSP record (`warmN`) is one descriptive 100+3 single-PID
observation, with no formal performance claim. The memory follow-up (`memN`) is a diagnostic
500+3 single-PID multi-GC validation showing that `warmN`'s large single post-GC CWT count is a
collection-lag intermediate state rather than evidence of continued linear retention through 500
rounds. These are different measurement classes and must not be combined into one performance
score.

The real Hono continuation (`honoPerf`) adds a same-pin, descriptive cold-snapshot vs
post-baseline-update probe at gate code `e796488`: 5 scenarios x (3 warmup + 15 measured) =
90/90 correctness/integrity PASS, with `formalClaim=false`. Three safe-leaf/stable scenarios
show lower update cost in this probe; the two API invalidation/recovery scenarios are **negative
latency results**, and all numbers exclude initial session construction from the local arm.

### Hardware naming correction

The shared benchmark host (SSH `zhoujie@192.168.1.4`) has **computer name `3800X`**, but its
actual CPU is **AMD Ryzen 9 5950X 16-Core Processor, 16 cores / 32 logical processors**
(Windows Server 2025 Datacenter 10.0.26100, .NET 11.0.1, x64, workstation GC). This is
independently recorded in raw preflight and worker-status files inspected here:
`artifacts/night/night8/evidence2/baselines/hardware-and-pins.json` lists six raw sources and hashes,
including `remote-inventory-before-create.json`, launch transcript, worker status, prepare
summary, local verification and preregistration. Accordingly, every `3800X host` reference in
this document denotes the **host label**, not a Ryzen 3800X CPU model. Earlier experiment
records and sibling reports were not edited.

## Evidence integrity and provenance

All six sibling worktrees were clean when read. Their evidence roots were hashed in place; no
file was rewritten or removed. The manifest check parses every supplied SHA-256 entry, recomputes
the file digest and checks for missing, mismatching and unlisted task files. A canonical task-tree
digest (SHA-256 of ordinal-sorted `<digest>  <relative-path>\n` records over all regular files) is
also recorded in `baselines/sibling-manifest-verification.json` and
`evidence2/baselines/honoPerf-hash-verification.json`.

| Task | Read-only evidence root | Comparison / purpose | Verdict | Hash verification |
| --- | --- | --- | --- | --- |
| `speedN` | `../n31-speedN/artifacts/night/speedN/` | `dawn3 -> night1-combined`, cumulative formal CLI | **FAIL** | **4,069/4,069** manifest entries match; 4,070 files / 154,090,896 B; report `3A906F7F...49D`; raw results ZIP `4C0EF3C6...F766` |
| `speedPair` | `../n31-speedPair/artifacts/night/speedPair/` | `gateA 9e032c3 -> night1-combined`, direct adjacent-phase formal CLI | **PASS** | **4,076/4,076** entries match; 4,077 files / 155,341,395 B; report `ACE43959...09D8`; raw results ZIP `5F5CFA89...8FF9` |
| `watchPair` | `../n31-watchPair/artifacts/night/watchPair/` | `night3 r3 -> night4 r4c`, adjacent combined-phase formal CLI | **PASS** | **4,070/4,070** entries match; 4,071 files / 157,503,940 B; report `96D33F07...226A`; raw results ZIP `BA974995...CC66` |
| `warmN` | `../n31-warmN/artifacts/night/warmN/` | night3 tscs vs fixed Go, real stdio 100+3 LSP observation | **PASS** (descriptive) | **479/479** entries match; 481 files / 103,340,576 B; report `B74AEB98...AA15`; raw results ZIP `4836737B...2B41`; `evidence/final-local-state.json` was created after the manifest seal and is the one unlisted task file |
| `memN` | `../n31-memN/artifacts/night/memN/` | 500+3 single-PID forced-GC diagnostic validation | **PASS** (diagnostic) | No top-level manifest is present; all 3,635 files / 405,677,462 B were hashed for the canonical tree digest, key raw outputs were independently hashed, and the task's `external-reference-hashes.json` matched its named warmN/warmMem files |
| `honoPerf` | `../n31-honoPerf/artifacts/night/honoPerf/` | fixed gate `e796488`, real Hono 5-scenario cold-snapshot vs warm-update descriptive probe | **PASS** validity/correctness only (`formalClaim=false`) | **326/326** archive-manifest files match; 345 files / 5,629,649 B; report `865B7563...036B5`; raw results ZIP `2EC8EB1A...C5D1` (332 entries); recomputed evidence tree `48B4CECC...7741` and Hono input tree `523B8A71...47D3` |

`honoPerf` has no top-level task manifest. Its 326-file `archive-manifest.json` matched the
extracted evidence **326/326** by byte count and SHA-256, the 332-entry results ZIP matched
`2EC8EB1AD829412E9E72AA7E4F15FE9434E57B7B76180AAB4E5CFA16DD4FC5D1`, and both evidence-tree
and Hono input-tree SHA-256 values were recomputed from extracted bytes. The sealed product ZIP
and enclosed probe binary are pinned consistently by preregistration, local/remote preflight and
transfer verification, but neither binary is present in the read-only evidence root for direct
rehashing here.

Directly verified executable and Harness pins (copied evidence or main-tree shared evidence):

| Artifact | Bytes | SHA-256 |
| --- | ---: | --- |
| `dawn3` AOT | 17,449,472 | `681BD0E1D60A454BE5746DBA13B4A012A68F065A483A79D865B9E54B36352C6E` |
| `gateA 9e032c3` AOT | 17,899,008 | `0560CFCAF0417EE50DED6F3A4ED500586622E3665DFE084DE3AA3E178D6A7591` |
| `night1-combined 7279de5` AOT | 17,904,128 | `E61A5D0F2F1F0FCE726C6A15A82B61947C8F9A653E93939D1576B84A37948F14` |
| historical `speedFinal` int8 AOT (main shared evidence) | 17,883,648 | `CECC898834E7FFE2E21C90F00DDE8441C0E128F1EF949D825A931166FC6F94E8` |
| `night3 r3` AOT | 17,917,440 | `DD2C7ADB070375C01B5986208BEB7A7E5A65E7E012F07767FBDC2699B3621C6D` |
| `night4 r4c` AOT | 18,805,760 | `8C8980109E51A421E7B83BC0DBA46BE0C4FC47E06EB6EDE35209F172302E8BCD` |
| fixed Harness EXE / DLL | 74,240 / 581,120 | `776204168EE141926D6683CE478E2597266D1FAA25F7DAE84B257AF7C65F7E82` / `EABB5B5F9B9813CD510BA570D54204179783C214F08B0241E0F1D3E4538C350E` |

Copied metadata, round-audit summaries and adjacent-round audits for `gateA`, `night1`,
`night3 r3` and `night4 r4c` also matched their report-recorded SHA-256 values. The external
full-gate TRX files cited by the sibling reports were outside this record's read-only evidence
scope and were not reopened here; this rollup verifies the evidence roots, copied `tscs.exe` /
Harness / metadata / audit bytes, raw verdicts, summaries, ZIP archives and metrics that were
present in those roots. It does not claim an independent re-execution of the earlier full gates.
The main tree advanced concurrently through read-only integration activity (`886a39e` at initial
inspection, later `4cb9884` and `b72d898` at read-only checks, all clean); fixed `tsgo.exe` and
shared evidence files were rehashed unchanged, and this task wrote nothing there.

## Formal CLI non-regression experiments

The three night-1231 formal rounds reuse the frozen `cli11` / `speedFinal` protocol on the host
named `3800X` (actual CPU AMD Ryzen 9 5950X 16-Core Processor; `zhoujie@192.168.1.4`): four
fixed Native AOT CLI workloads
`version/medium/declarations/huge-file`; preflight 0+1; forward and reverse 9 warmups + 155
samples per direction; 120,000 ms per-run timeout; 180,000/1,800,000 ms phase budgets; 2,048 MiB
process / 4,096 MiB Job limits; `serverGc=false`; `candidateUsesDotnet=false`; hidden WMI launch;
pre/post quiet CPU <=20%; zero residual processes; eight NoiseControl groups (1,312 samples)
with raw p95 relative <=20% (absolute threshold disabled); forward/reverse divergence <=5%;
folded point and 95% CI upper gates 1.02 for compile scenes/`compile3` and 1.05 for
`version`/`overall4`; bootstrap B=100,000, seed 20261228, log-scale type-7 CI. Each experiment was
launched once, had no retry and did not pool samples with another round or with historical
evidence.

| Experiment | Runner PID / elapsed | Main A/B equivalence | Noise max / divergence max | Quiet CPU max (pre/post/final) | Residual | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| `speedN` | 16952 / 431,033.331 ms | 1,316/1,316 pairs equal; non-version diagnostics 0 | 11.8848% / 1.2678% | 6% / 9% / 9% | 0/0/0 | **FAIL** (structural 0, noise 0, divergence 0, point 3, CI 4; 7/127 checks fail) |
| `speedPair` | 14764 / 438,835.381 ms | 1,316/1,316 pairs equal; non-version diagnostics 0 | 12.0200% / 1.0930% | 6% / 8% / 6% | 0/0/0 | **PASS** (all 127 checks) |
| `watchPair` | 15240 / 441,030.551 ms | 1,316/1,316 pairs equal; non-version diagnostics 0 | 12.0350% / 1.2848% | 7% / 9% / 9% | 0/0/0 | **PASS** (all 127 checks) |

All three runners exited 0; `TimedOut=false`, `RuntimeBudgetExceeded=false` and
`MemoryLimitExceeded=false` for every phase. `speedPair` retained a local post-download
directory-check failure in `evidence/formal-run-invocation.json`; recovery only unpacked the
already downloaded raw ZIP after verifying its hash and manifest. The remote runner was not
restarted and no sample was added.

Folded candidate/baseline ratios; values below 1.0 favor the candidate. CI is the 95% paired
bootstrap interval for that single run. The `speedFinal` column is pre-existing main-tree
evidence (`C:/Users/sdfly/source/repos/tscs/artifacts/day/speedFinal`), verified here only as a
descriptive reference; it is a separate `int8 / dawn3` experiment and is not a new night-1231
paired result.

| Metric (upper gate) | `speedFinal` int8/dawn3 (historical) | `speedN` night1/dawn3 (cumulative) | `speedPair` night1/gateA (adjacent) | `watchPair` night4/night3 (adjacent) |
| --- | ---: | ---: | ---: | ---: |
| `version` (1.05) | 0.998650 [0.994412, 1.007681] | 0.999762 [0.992239, 1.004323] | 1.000740 [0.993770, 1.007642] | 0.994042 [0.989098, 0.999663] |
| `medium` (1.02) | 1.014229 [1.011104, 1.018159] | 1.017880 [1.013405, **1.021496**] | 1.004536 [1.001615, 1.006994] | **1.012081** [1.007777, 1.015074] |
| `declarations` (1.02) | 1.018745 [1.009403, **1.024195**] | **1.023877** [1.018779, **1.029126**] | 1.006299 [0.999984, 1.010253] | 0.999633 [0.992961, 1.005331] |
| `huge-file` (1.02) | **1.028357** [1.019538, **1.043930**] | **1.054058** [1.036944, **1.065693**] | **0.986666** [0.980761, 0.997727] | 0.998408 [0.990996, 1.005180] |
| `compile3` (1.02) | **1.020426** [1.016063, **1.025973**] | **1.031817** [1.025741, **1.035929**] | 0.999128 [0.996046, 1.002972] | 1.003355 [0.999549, 1.006366] |
| `overall4` (1.05) | 1.014938 [1.011738, 1.019942] | 1.023708 [1.018481, 1.026789] | 0.999530 [0.996712, 1.002801] | 1.001019 [0.997969, 1.003586] |
| Verdict | **FAIL** (point 2 / CI 3) | **FAIL** (point 3 / CI 4) | **PASS** | **PASS** |

### What failed, what passed and what each phase measures

**`speedN` is cumulative and failed after valid sampling.** It compares `night1-combined`
(`7279de5`, AOT `E61A5D0F...8F14`) with the older `dawn3` baseline (`681BD0E1...52C6E`).
Noise, divergence, structural/equivalence and residual checks all passed; the verdict is a
genuine non-regression gate failure rather than an invalid noisy sample. `declarations`
(1.023877), `huge-file` (1.054058) and `compile3` (1.031817) exceed the 1.02 point gate, while
the CI upper bound also exceeds 1.02 for `medium` (1.021496, despite its 1.017880 point passing)
and for `declarations`, `huge-file` and `compile3`. Both directions point the same way for the
failed compile scenes (`huge-file` forward/reverse ratios 1.051729 / 1.056392; `declarations`
1.025377 / 1.022378). `version` (0.999762) and `overall4` (1.023708) pass their wider gates.

**`speedPair` is the direct adjacent-phase pair and passed.** It compares the same
`night1-combined` AOT directly with its immediate `gateA 9e032c3` predecessor
(`0560CFCA...A7591`). All six folded metrics pass; the notable observed decrease is `huge-file`
0.986666 (95% CI [0.980761, 0.997727], i.e. about 1.33% lower point time under this protocol),
with forward/reverse ratios 0.985133 / 0.988201. `compile3` 0.999128 and `overall4` 0.999530 are
near parity. The CLI `src/` delta from `gateA` to `night1` is only three non-Checker `cliA`
files (+76/-11: `JavaScriptEmitter.ClassReferences.cs`, `TsType.cs`, `TypeResolver.cs`); the rest
of that commit range is `tools/LspWarmLab` and documentation. Thus the adjacent phase itself
does not reproduce `speedN`'s slowdown, and the large `speedN` discrepancy relative to `dawn3`
is consistent with a regression already present before `gateA` (the earlier cumulative
`dawn3 -> gateA` interval). It does not identify or bisect the specific historical commit in
that interval, and the independent-round point ratios are not algebraically combined into a
formal factor or inter-candidate A/B test.

**`speedFinal` and `speedN` are descriptive references, never a night1-vs-int8 pairing.** Both
used `dawn3`, but their candidates differ (`int8` versus `night1-combined`) and their samples are
independent. `speedFinal` also fails (point 2 / CI 3: `declarations` CI, `huge-file` point+CI,
`compile3` point+CI). Comparing their separately reported ratios shows larger point estimates
for `night1` in all scenes (for example `huge-file` +2.57 percentage points and `compile3` +
1.14 points versus `speedFinal`), but that is descriptive only; attributing the difference to a
particular candidate or commit would require a new direct comparison.

**`watchPair` is the adjacent night3-to-night4 combined phase and passed, but is not a Watch
feature benchmark.** It compares `night4 r4c` (`886a39e` docs / `c70bfee` source, AOT
`8C898010...EBCD`) with `night3 r3` (`c771659` / `c370da5`, AOT `DD2C7ADB...1C6D`) across the
same four non-Watch CLI workloads. `medium` shows a small increase: 1.012081 with CI
[1.007777, 1.015074], below the pre-registered 1.02 threshold but with a CI above parity. The
other metrics pass; `version` is 0.994042, `compile3` 1.003355 and `overall4` 1.001019. The
`src/` delta is seven files (+229/-17) and includes both `vueMore` contextual typing and `hostD`
Watch/shared Watch.Core changes. The `medium` result can therefore be attributed only to that
combined adjacent increment, not to Watch alone or `vueMore` alone. This round says nothing
about Watch runtime cost, Watch correctness, or incremental CLI behavior because Watch mode
itself was not a workload.

### Statistical and scope boundaries

- Each formal verdict is one pre-registered 9+155 launch. The 100,000-replicate bootstrap CI is
  a within-run paired interval conditional on that run's samples; it is not a between-run
  confidence interval over machines, days or independent launches. Noise and divergence gates
  validate the sampled environment but do not convert a single run into a universal guarantee.
- `speedN` and `speedFinal` are separate candidates against the same baseline; `speedN` and
  `speedPair` share a candidate but use different baselines. No samples were merged, reused as
  retries, or re-judged under a looser threshold.
- The formal result covers only this `3800X`-named host (Ryzen 9 5950X), the named Native AOT executables, the four fixed
  CLI scenes and the frozen Harness protocol. It does not cover CoreCLR, emitted-file timing,
  Watch/LSP runtime, other machines, Linux/macOS, or a release/performance claim. Profiling and
  retries were prohibited during these tasks, so no specific code path was isolated.

## Real LSP observation (`warmN`)

`warmN` is one real-stdio long-lived editing journey on the same `3800X`-named host (actual
Ryzen 9 5950X): 3 warmups + 100
measured rounds, `tscs-first` serial order, quiet safeguards, 15,000 ms timeout, two-module
default scenario, `--incremental-local` on `tscs-lsp` (CoreCLR Release build at `c771659` /
source `c370da5`) against fixed native `tsgo.exe` (`89d5d5b`). Each server used one PID for all
103 rounds (tscs **11368**, Go **9412**), exited gracefully and reclaimed resources with zero
residuals. tscs, Go and differential results all passed **100/100 measured + 3/3 warmup** with
**0 critical differences, 0 timeouts and 0 server errors**; timeout-guard self-check passed. The
929 informational differences are protocol/observable differences, not correctness failures:
both sides advertise `textDocumentSyncKind=2` (incremental), but tscs uses push diagnostics and
Go uses pull diagnostics. WarmMem fixture inputs matched `warmN` **21/21** by SHA-256, and the
default scenario remained `two-module`.

The raw checker telemetry (`1,034/1,034` lines parsed) shows `checked=2,068`, `skipped=0`,
`localReuseApplied=false` on every line, `GraphCaptureUnsupported:103`,
`SessionIneligible:103` and `planFallbacks=none`. Instrumentation changed to
`observed=true:1,034`, `entries=1,965` and `detail=parse-errors:206 + none:828`; that is an
observation/fallback-classification change, not an increase in real checker skips. The separately
rebuilt warmN `TypeScriptCS.Core.dll` (8,390,656 B; SHA-256 `5F1C7990...C2D5`; MVID
`0f8a0b33-1a6b-4b80-82dd-9c4bbebcfb34`) contains compC-related metadata names that the warmMem
binary (8,369,664 B; `2FFF9A03...FA95`; MVID `0f4b1027-563c-4a96-a583-14c956ecd8cb`) lacks. The
fixture completion probe `account.;` exercises that empty-member-name path, so the timing change
below is directionally consistent with the new Checker; it is not isolated causal proof.

Latency table (nearest-rank ms; warmMem is main-tree evidence, warmN is this sibling run):

| Operation (measured samples) | warmMem tscs P50 / P95 / P99 | warmN tscs P50 / P95 / P99 | warmN vs warmMem P50 / P95 / P99 | warmN Go P50 | warmN tscs/Go P50 |
| --- | ---: | ---: | ---: | ---: | ---: |
| whole round (100) | 50.9000 / 60.7440 / 61.2438 | 45.9356 / 49.6868 / 57.8324 | -9.75% / -18.20% / -5.57% | 18.2628 | 2.5153x |
| `edit.diagnostics` (900) | 3.6341 / 4.3364 / 5.4997 | 3.5873 / 4.2045 / 5.0912 | -1.29% / -3.04% / -7.43% | 1.2986 | 2.7624x |
| `edit.changeWrite` (1,000) | 0.0447 / 0.0745 / 0.0871 | 0.0473 / 0.0736 / 0.0845 | +5.82% / -1.21% / -2.99% | 0.0189 | 2.5026x |
| `diagnostics.observe` (1,800) | 3.5276 / 4.2123 / 5.3777 | 3.4696 / 4.0385 / 4.8528 | -1.64% / -4.13% / -9.76% | 1.1774 | 2.9468x |
| `health.process` (100) | 0.8601 / 1.2179 / 1.2806 | 0.9370 / 1.3354 / 1.3626 | +8.94% / +9.65% / +6.40% | 0.8254 | 1.1352x |
| `query.definition` (100) | 1.1510 / 1.4164 / 1.4751 | 1.1847 / 1.5414 / 2.3078 | +2.93% / +8.83% / +56.45% | 0.4318 | 2.7436x |
| **`query.completion` (100)** | **11.2882 / 14.3522 / 17.0430** | **6.3314 / 7.0244 / 7.5331** | **-43.91% / -51.06% / -55.80%** | **0.9124** | **6.9393x** |
| `query.signatureHelp` (200) | 1.0789 / 1.3612 / 1.5370 | 1.1053 / 1.3860 / 2.2497 | +2.45% / +1.82% / +46.37% | 0.4936 | 2.2393x |
| `query.hover` (100) | 1.0991 / 1.3451 / 1.5330 | 1.1152 / 1.4004 / 2.0637 | +1.46% / +4.11% / +34.62% | 0.5206 | 2.1421x |

Whole-round P50 fell from 50.9000 to 45.9356 ms (-9.75%) and completion P50 fell from 11.2882
to 6.3314 ms (-43.91%); completion's tscs/Go P50 ratio moved from 12.47x to 6.94x. Query
latency ratios are cross-runtime observations (CoreCLR tscs vs native Go) and push vs pull is
also a protocol difference, so they are not like-for-like regression gates. `definition`,
`signatureHelp` and `hover` P99 values rose materially (+56.45%, +46.37%, +34.62%) while their
P50 values moved only +1.46% to +2.93%; with one sample sequence these tail changes are not
enough to confirm a regression. Fixed-Go drift between the two separately launched runs was
about +0.79% to +1.06% P50 on regular operations but +14.50% on `health.process`, and Go's
working-set drift rose from 13.24% to 17.07%; this illustrates why small differences are not
treated as deterministic.

Resource observations: tscs working set moved 86.2773 -> 90.3867 MiB (+4.76%;
warmMem grew +10.66%), private memory 45.2305 -> 43.6016 MiB (-3.60%, versus +5.24%), peak working set was
94.1758 MiB (warmMem 101.4961 MiB), and threads remained 14. The post-timing single GC probe
reported 3,753,387 B / 25,186 objects (warmMem 3,210,847 B / 19,612 objects: +16.90% / +28.42%),
dump 744,874 B (+14.31%), and nested CWT container counts 287 versus 96 in warmMem for the
tracked cache shapes; standalone `SemanticProgramContext`, `Checker` and `DiagnosticBag` rows
were not listed. That snapshot is not proof of zero live instances because heapstat omits some
small types, and `memN` below directly tests whether the count persists.

Measurement boundaries for `warmN`:

- It is a single descriptive 100+3 sequence with no repetitions, randomization, confidence
  interval, preregistered threshold or between-run error model. Percentiles are nearest-rank
  over within-run samples and warmup rounds are excluded from the 100 measured rounds.
- `warmMem -> warmN` is **cumulative** across int11, int12, night1, night2 and night3 product
  changes, and the `LspWarmLab` harness binary also changed (fixture bytes stayed 21/21 equal).
  The completion drop cannot be attributed solely to compC; the new binary/probe alignment is
  consistent evidence, not an ablation.
- `localReuseApplied=false` and `skipped=0` throughout this two-module fixture, so this run
  does not validate real local-reuse checker skipping or the new connected/components scenarios.
  It is limited to this `3800X`-named host (Ryzen 9 5950X), this fixture, this CoreCLR Release
  build and this Go pin.

## Multi-generation GC validation (`memN`)

`memN` is a diagnostic follow-up at clean `c771659` (separate Release build; the task report
records Core.dll SHA-256 `BBF5BC88...8682`, distinct from warmN's `5F1C7990...C2D5` build of
the same source; no product source change). It ran three long-lived real-stdio
`--incremental-local`, two-module, `tscs-first`,
quiet journeys with 15,000 ms timeout and one PID per server:

| Run | Purpose | tscs / Go PID | Rounds | Health / critical / errors / timeouts | Extra GC probing |
| --- | --- | --- | --- | --- | --- |
| `memN-500p3-settle-r1` | steady-state multi-pass verification | 13156 / 12052 | 3 warmup + 500 measured | 503/503 health; 0 / 0 / 0; 4,529 informational | 4 forced `dotnet-gcdump collect/report` passes at each of 10 round-end checkpoints (process rounds 3, 13, 28, 53, 103, 203, 303, 403, 453, 503), plus built-in final pass |
| `memN-500p3-r1` | single-GC 500-round comparison | 29140 / 12416 | 3 warmup + 500 measured | 503/503 health; 0 / 0 / 0; 4,529 informational | one forced GC snapshot at checkpoints (pass-1 intermediate state) plus final built-in probe |
| `memN-control-100p3` | 100+3 single post-GC control | 32880 / 21704 | 3 warmup + 100 measured | 103/103 health; 0 / 0 / 0; 929 informational | no mid-run checkpoint; final built-in post-GC probe |

All runs passed with `singleProcessPerServer=true`, `sameProcessForAllRounds=true`, graceful
exit and zero residual descendants; checkpoint JSONs for the steady run also recorded
`serviceAliveBefore/After=true` and only PID 13156 while probes ran. Raw checkpoint heapstat
files agree with `outputs/analysis/checkpoints-all.csv` for heap bytes, object counts and CWT
counts. The steady run's convergence is:

| Process / measured round | pass 1 (each of 4 CWT types / heap B) | pass 2 | pass 3 | pass 4 |
| --- | --- | --- | --- | --- |
| 3 / 0 | 76 / 3,052,313 | 22 / 2,945,665 | 0 / 2,902,657 | 0 / 2,902,657 |
| 103 / 100 | 251 / 3,560,693 | 32 / 3,156,269 | 0 / 2,967,245 | 0 / 2,967,245 |
| 503 / 500 | 251 / 3,266,009 | 32 / 2,861,585 | 0 / 2,672,233 | 0 / 2,672,233 |

Key findings:

- **All 10 steady checkpoints converge to zero CWT shells at pass 4** (and the final built-in
  pass 5 equals pass 4 at 2,672,233 B / 16,676 objects). No standalone `SemanticProgramContext`,
  `Checker` or `DiagnosticBag` row appears in steady heapstat output (the CSV records 0);
  active session objects
  stay bounded (`ProjectSession=2`, `SemanticIncrementalGeneration=2`, `ProjectSnapshot=4`,
  `ProjectAnalysis=1`, `SemanticDiagnosticCacheEntry=4`, `SourceFileSyntax=4`, `SourceText=6`).
- **No continued linear live growth through 500 rounds was found in this diagnostic.** Pass-4
  heap across the 10 checkpoints lies in `2,642,173-2,967,245 B`; from 100 to 500 measured
  rounds the final heap actually fell 295,012 B (-9.94%), and 200 -> 500 changed only +200 B
  / +6 objects within the 30,060 B band. Pass 1 itself is non-monotonic: the single-GC run
  peaked at 3,802,953 B at round 300 (objects peaking at 25,422 at round 25; CWT per type
  peaking at 312) and ended at 3,593,305 B / 22,429 objects / 194 CWT, below its peak.
- **The warmN single-post-GC magnitude reproduces as a non-steady intermediate.** A same-commit
  100+3 control without mid-run checkpoints gave 3,799,005 B / 26,095 objects / 326 CWT, close
  to warmN's 3,753,387 / 25,186 / 287 and warmMem's 3,210,847 / 19,612 / 96. It therefore
  reproduces a collection-point state, not a persistent live-root measurement.
- **Minimal .NET 11 CWT experiment matches the pass 1 -> 3 pattern.** Using
  `GC.Collect(MaxGeneration, Forced, blocking: true, compacting: true)`, one dead owner's CWT
  table/value remained visible to `WeakReference` at GC 1 and GC 2 but was zero at GC 3; 100
  dead owners showed `100 -> 100 -> 0` across GC 1/2/3. This is consistent with GC/dependency
  handle/CWT cleanup lag requiring multiple forced collections (the earlier memFix closed the
  strong-back-edge retention found in Experiment 0068; memN sees no standalone Checker rows).

Scope boundaries: `memN` is a diagnostic check on this two-module fixture and machine, not a
timing result (no P50 is used as a performance claim), not a code bisection of the 96 -> 287
historical delta, and not a proof that every possible object type is zero (heapstat omits tiny
types). It establishes that the observed CWT shells are collectable intermediate artifacts and
that there is no demonstrated unbounded linear retention over 500 rounds; it did not modify
product code or propose a leak fix.

## Real Hono incremental-efficiency descriptive pairing (`honoPerf`)

`honoPerf` is a same-pin descriptive probe of real Hono incremental semantic-local reuse at
product gate code **`e7964882ffe4925c283f93839d940fb5bf0ccd0d`** (night5 `runs/r5b`; the full
gate was not rerun by this evidence task). Raw preflight records `239/239` package source files
matching that pin, a 286-file package manifest (`3DEA3024...1407`) and probe
`tscs-incremental-observer.exe` (`6307CC7E...168B`), with the same fixed Go/`tsgo.exe` oracle.
The package ZIP hash is recorded consistently as `E5CAC91A...8216` (37,925,439 B). The input is
one fixed real Hono project of 281 files (tree SHA-256 `523B8A71...47D3`) and a deterministic
single-overlay edit sequence (`307D1958...3021`). The probe ran on the host named `3800X`, whose
actual CPU is the AMD Ryzen 9 5950X (16C/32T), under .NET 11.0.1 x64 and workstation GC
(`isServerGc=false`).

The sole formal launch was hidden WMI PID 6200 (child PID 5588), started at
`2026-12-30T18:55:44Z`, exited 0 after 1,428,581.496 ms with no timeout, no retry, pre/post CPU
maxima 6% / 6% (<=20%), zero residual target processes and all 94 sibling directories preserved.
Pre-sampling script-only corrections were retained; neither had started a worker, probe or
sample. The archive contains 332 ZIP entries and 326 manifest-verified evidence files.

### Protocol, warmups and timing boundary

- Five scenarios each executed **3 warmup pairs + 15 measured pairs = 18 recorded pairs**
  (**90/90** total recorded pairs passed); seed `20261231`, fixed alternating `cold-first` /
  `local-first` order. Across all 90 recorded slots the split was 45 cold-first / 45 local-first;
  among the **75 measured pairs** it was 37 cold-first / 38 local-first (warmups: 8 / 7). The
  sibling report's 45/45 sentence therefore covers all 90 recorded pairs, not the 75 measured
  pairs alone.
- **Local timing covers update only, not initial session construction.** Before the local arm's
  GC reset, allocation-counter reset and `Stopwatch.StartNew()`, every pair created
  `SemanticIncrementalSession` and ran `CreateForDiagnosticsAsync(projectRoot, BaseOverlay)` to
  build and verify the baseline (actual baseline callbacks 157/47/204). The measured interval is
  `session.UpdateForDiagnosticsAsync(...)` only. Process startup, input copying, forced full GC,
  diagnostic normalization/comparison, verification, disposal and JSON serialization are also
  outside the timer. The cold arm's timer covers from-zero
  `ProjectSnapshot.CreateForDiagnosticsAsync(...)`.
- Allocation is process-wide exact `GC.GetTotalAllocatedBytes(precise:true)` delta; every timed
  arm has a forced full GC immediately before it, outside the timer. P50/P95 are nearest-rank
  descriptive quantiles of the **15 measured pairs** (warmups excluded); at n=15, P95 is the
  maximum. Ratios are `local / cold`, so values below 1 mean local is lower in this sample.

### Independent 15-pair descriptive results

All table values below were independently recomputed from the five `samples.json` files
(75 measured pairs) and matched `analysis/summary-analysis.json`; all 15 warmup pairs were
separately verified for the 90/90 total and excluded from quantiles.
`artifacts/night/night8/evidence2/outputs/` records the recalculation. MiB uses 1,048,576 B.

| Scenario | checked / skipped | cold latency P50 / P95 ms | local update latency P50 / P95 ms | latency ratio P50 / P95 | cold alloc P50 / P95 MiB | local update alloc P50 / P95 MiB | allocation ratio P50 / P95 | local faster / lower allocation |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `safe-leaf-cyclic` | 21 / 245 | 5923.790 / 6005.304 | 1401.436 / 1545.943 | 0.239304 / 0.260670 | 5759.68 / 5759.83 | 1410.94 / 1414.29 | 0.244966 / 0.245557 | 15/15 ; 15/15 |
| `independent-safe-leaf` | 1 / 265 | 5799.362 / 5939.248 | 93.468 / 100.726 | 0.016107 / 0.017369 | 5759.72 / 5759.83 | 66.31 / 66.44 | 0.011514 / 0.011536 | 15/15 ; 15/15 |
| `stable-export-body` | 1 / 265 | 5790.425 / 5916.745 | 90.429 / 92.086 | 0.015639 / 0.016125 | 5759.69 / 5759.91 | 64.09 / 64.13 | 0.011127 / 0.011135 | 15/15 ; 15/15 |
| `api-invalidation` | 156 / 110 | 5779.052 / 5915.184 | 5897.054 / 6004.305 | **1.023669 / 1.037124** | 5759.71 / 5759.93 | 5753.09 / 5753.23 | 0.998860 / 0.998895 | **0/15** ; 15/15 |
| `api-recovery` | 156 / 110 | 5768.709 / 5897.975 | 5775.445 / 5922.969 | **1.011091 / 1.029653** | 5759.73 / 5762.68 | 5753.13 / 5753.40 | 0.998854 / 0.998922 | **4/15** ; 15/15 |

Paired geometric-mean ratios and order-split P50 directions agree with the aggregate reading:

| Scenario | latency geometric-mean ratio | allocation geometric-mean ratio | measured cold-first / local-first latency P50 |
| --- | ---: | ---: | --- |
| `safe-leaf-cyclic` | 0.242124 | 0.245010 | 0.251659 (7) / 0.235589 (8) |
| `independent-safe-leaf` | 0.016208 | 0.011519 | 0.015984 (8) / 0.016137 (7) |
| `stable-export-body` | 0.015704 | 0.011126 | 0.015620 (7) / 0.015747 (8) |
| `api-invalidation` | 1.019107 | 0.998851 | 1.005383 (8) / 1.027984 (7) |
| `api-recovery` | 1.010835 | 0.998819 | 1.011091 (7) / 1.008841 (8) |

### Correctness gates and the API negative results

All **90/90** pairs passed exact diagnostic-content equality, 47-library set and order equality,
actual Checker-callback parity with reported stats (and cold parity where required),
`IncrementalReuseAcceptance.Compare`, cold/warm baseline stability, baseline setup and category
expectation; `fallbackReasons` was empty in all pairs and the plan-level record was only
`CycleDetected:2`. The Hono fixture itself has non-zero diagnostics (53 baseline; 54 after API
invalidation), so raw arms record `hasErrors=true` / exit code 2; validity is diagnostic
equivalence and expected change, not a zero-diagnostic process exit.

- **Safety/stability scenarios show lower post-baseline update cost in this probe.**
  `safe-leaf-cyclic`, `independent-safe-leaf` and `stable-export-body` use
  `localReuseApplied=true`, check only 21/1/1 of 266 modules (skip 245/265/265), and reduce actual
  Checker callbacks from cold `157/47/204` to `21/42/63` / `1/31/32` / `1/11/12` while
  diagnostics stay 53 -> 53. Their 15-pair latency ratios are 0.239304, 0.016107 and 0.015639;
  allocation ratios are 0.244966, 0.011514 and 0.011127, with 15/15 pairs lower on both metrics.
  This is evidence of lower update time/allocation after an already-built baseline, not a
  latency claim for session creation or an arbitrary edit.
- **`api-invalidation` and `api-recovery` are negative latency results.** Both keep
  `localReuseApplied=false`, still check 156/266 modules (skip 110), and reduce actual Checker
  callbacks only from `157/47/204` to `156/47/203` (one fewer project callback; all 47 bundled
  libraries remain). Their expected diagnostics change 53 -> 54 and 54 -> 53. Latency ratios are
  **1.023669 / 1.037124** (invalidation, 0/15 pairs faster) and **1.011091 / 1.029653**
  (recovery, 4/15 pairs faster): no median or tail latency acceleration was observed. Allocation
  is only ~0.11% lower (ratios 0.998860 / 0.998854, about 6.6 MiB at P50). The probe reports
  scenario PASS for validity/correctness; it must not be read as an API speedup.

### Scope and statistical limits

- This is **one fixed real Hono input, five deterministic single-overlay edits, one launch**.
  It does not represent other projects, edit sizes, multi-edit sequences, Watch/LSP/emit,
  CLI/process startup, cold CLI work, `.tsbuildinfo`, or Go latency; no Go comparison was run.
- **15 measured pairs per scenario are descriptive only** (75 measured pairs total; the 15
  warmup pairs are excluded from quantiles). There are no confidence intervals, significance
  tests, randomized order or repeated-run variance model; `formalClaim=false`. Fixed alternating
  order agrees in direction but does not create a general statistical result. P95 at n=15 is the
  sample maximum.
- Local update excludes the baseline construction described above, while cold starts from zero;
  the two columns therefore compare two defined API scopes, not full session/end-to-end cost.
  Conclusions are limited to this host (computer name `3800X`, actual Ryzen 9 5950X), Windows
  Server 2025, .NET 11.0.1 x64 workstation GC and gate pin `e796488`. They are not a release or
  general performance claim, and the full gate/TRX was not rerun for this record.

## Cumulative versus adjacent, and what remains open

| Interval / comparison | Class | Evidence and permitted reading |
| --- | --- | --- |
| `dawn3 -> night1-combined` | **Cumulative** multi-commit baseline-to-candidate comparison | `speedN` formal CLI **FAIL**: includes the earlier `dawn3 -> gateA` interval plus the adjacent `cliA` phase. Valid sampling; no single commit attributed. |
| `gateA 9e032c3 -> night1-combined 7279de5` | **Adjacent phase** (direct pair) | `speedPair` formal CLI **PASS**; `src/` delta only the three `cliA` files plus liveB tools/docs outside CLI `src/`. Supports locating the observed cumulative slow-down before `gateA`; does not bisect `dawn3 -> gateA`. |
| `night3 r3 -> night4 r4c` | **Adjacent combined phase** (direct pair) | `watchPair` formal CLI **PASS** on non-Watch scenes; seven `src/` files combine `vueMore` + `hostD` Watch. `medium` +1.208% point remains below the 1.02 gate; neither Watch nor `vueMore` is isolated. |
| `int8 (speedFinal) -> night1` | Not directly paired | Separate `int8/dawn3` and `night1/dawn3` ratios are descriptive only; no claim about a direct candidate difference or individual commit. |
| `warmMem -> warmN` real LSP | **Cumulative**, single-run descriptive | Spans int11/int12/night1/night2/night3 and harness binary changes; 100+3 only, no formal statistical or causal claim. Completion alignment with compC is suggestive only. |
| `warmN` single post-GC vs `memN` multi-GC | Same-commit measurement-method refinement | No product code delta; `memN` shows repeated forced GC reduces CWT shells to zero across checkpoints, so single-snapshot magnitude is not steady-state retention. |
| `honoPerf` cold snapshot vs post-baseline local update at `e796488` | Same-pin **method/scope contrast** (not a version increment) | 5 scenarios x (3 warmup + 15 measured), 90/90 correctness PASS, `formalClaim=false`; 3 safe-leaf/stable update scenarios show lower update cost, while API invalidation/recovery show no observed latency acceleration. Local excludes baseline/session construction; only one Hono fixture. |

Open items, stated without inflating the results:

1. The historical `dawn3 -> gateA` slowdown seen in `speedN` remains unexplained at commit/code
   level. A direct `dawn3` vs `gateA` experiment or an authorized profiling/ablation round is
   needed to locate it; `speedPair` finds no slowdown in the adjacent `cliA` phase under its
   protocol but does not retest old evidence or establish a universal cause.
2. `watchPair`'s `medium` +1.208% point lies below the gate but its CI is above 1.0; a
   Watch-only or `vueMore`-only ablation, and coverage of Watch/LSP/emit/CoreCLR/other machines,
   remain unmeasured. The result is not a release performance claim.
3. `warmN` remains a single cumulative 100+3 descriptive observation; formal inference would
   require repeated/randomized pre-registered sampling. Its two-module fixture never applied
   local reuse (`skipped=0`); connected/components or a dedicated multi-component fixture is
   still needed to exercise real checker skipping.
4. The exact code-vs-GC-phase contribution to the historical 96 -> 287 CWT magnitude was not
   bisected. If that increment must be attributed, compare endpoints under the same machine and
   multi-pass GC scheme (at least three forced passes); current evidence already rejects the
   claim of continued linear retention through 500 rounds.
5. External full-gate TRX files named in sibling reports were not reopened in this evidence-only
   task; the sealed Hono product ZIP was likewise not present in the read-only evidence root.
   The directly verified hashes and raw outputs are recorded under `artifacts/night/night8/evidenceN/`
   and `artifacts/night/night8/evidence2/`.
6. `honoPerf`'s safe-leaf/stable reductions and API negatives come from one fixed Hono input
   and **15 descriptive measured pairs per scenario** after an existing baseline; they need
   repeated/randomized multi-project trials and a separate end-to-end/session-inclusive design
   before any formal or general performance claim. The API negative results remain explicit and
   are not replaced by the allocation-only ~0.11% decrease.

## Independent evidence map

- `artifacts/night/night8/evidenceN/inputs/source-scope.json`: read-only source roots, clean sibling
  heads, report pins and scope constraints.
- `artifacts/night/night8/evidenceN/baselines/reference-pins.json`: fixed Go/main-tree pins, executable
  and Harness hashes, copied metadata/audit pins and reported build-pin boundaries.
- `artifacts/night/night8/evidenceN/baselines/sibling-manifest-verification.json`: per-task tree
  digests, manifest entry counts, report hashes and key raw verdict/summary/metric/ZIP hashes.
- `artifacts/night/night8/evidenceN/outputs/consolidated-findings.json`: normalized formal CLI gates,
  LSP observation and GC convergence data used in this document.
- `artifacts/night/night8/evidenceN/SHA256SUMS.txt`: hashes for the new independent evidence files.
- `artifacts/night/night8/evidence2/inputs/source-scope.json`: read-only `honoPerf` source/report pins
  and continuation constraints.
- `artifacts/night/night8/evidence2/baselines/hardware-and-pins.json`: independent raw hardware
  observations (computer name `3800X` vs actual Ryzen 9 5950X), gate/package/output pins and
  execution provenance.
- `artifacts/night/night8/evidence2/baselines/honoPerf-hash-verification.json`: task-tree digest,
  326/326 archive-manifest verification, recomputed tree/input hashes and per-scenario raw hashes.
- `artifacts/night/night8/evidence2/outputs/honoPerf-independent-reanalysis.json`: independently
  recomputed 15-pair P50/P95 values, correctness gates, API negative results and timing/statistical
  boundaries.
- `artifacts/night/night8/evidence2/SHA256SUMS.txt`: hashes for the continuation evidence files.

Original evidence remains at the read-only sibling roots and main-tree absolute paths above;
no old evidence, earlier `evidenceN` files, product source, tests or reports were altered,
replaced, cleaned or moved.


