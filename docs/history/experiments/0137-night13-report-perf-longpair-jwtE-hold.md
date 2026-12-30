# Experiment 0137: night13 reportPerf — longPair formal FAIL and archived jwtE independent HOLD

- **Night13 migration:** only this new reportPerf record from `../n31-reportLate` is migrated and renumbered from 0134 to 0137; the earlier source-tree 0122 reportLate document was already migrated as Experiment 0130 and is not repeated; docs-only measurement/rejection archive, combined gate is Experiment 0141.
Date: 2026-12-31 (Asia/Shanghai), night 1231 / reportPerf

- Status: **Documentation-only evidence archive.** The `longPair` formal verdict is **FAIL**; the independent `jwtVerify` disposition for `jwtE` is **HOLD**. Neither result is softened here, and no product fix or performance win is claimed.
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean); shared oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe`, 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Edit boundary: `night/n31-reportLate` already contained the uncommitted Experiment 0122 `reportLate` document and its index entry. Both were left unchanged. This task added only this English history record and one index row, numbered `0134` in its source tree to continue that tree's then-latest Experiment `0133`; night13 migrated it as Experiment 0137 without repeating the earlier reportLate 0122 record. No build, test, profiling, network access, full xUnit, commit, push, release, version/deployment edit, cleanup/deletion, subagent, cross-thread message, or goal was performed.
- Read-only evidence roots: `C:/Users/sdfly/tscs-workspaces/n31-longPair/artifacts/night/longPair/`, `C:/Users/sdfly/tscs-workspaces/n31-jwtA/artifacts/night/jwtE/`, and `C:/Users/sdfly/tscs-workspaces/n31-jwtTest/artifacts/night/jwtVerify/`. Key hashes were recomputed, and both evidence manifests were replayed read-only.

## 1. longPair: dawn3 versus night11 r11 bidirectional CLI non-regression

### Fixed artifacts and evidence chain

The experiment is one pre-registered, single-launch comparison of pinned Native AOT binaries over the frozen CLI workloads `version`, `medium`, `declarations`, and `huge-file`. Forward ran 9 warmups + 155 samples with dawn3 as oracle and r11 as candidate; reverse ran 9 + 155 with the roles swapped; preflight ran 0 + 1. No source or fixture was transferred, no build/test/profiling ran during sampling, and there was no retry or pooling.

| Role / evidence | Identity | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| Baseline dawn3 AOT | source commit `f82cd8a24d3d0fa2a49fee49eb46f766220edc65` | 17,449,472 | `681BD0E1D60A454BE5746DBA13B4A012A68F065A483A79D865B9E54B36352C6E` |
| Candidate night11 r11 AOT | source head `063e405973694c049f2bf47a4b3e6c6072cfa2a2` | 19,846,656 | `6ED6F9A8E076016397D140409F35F3A8861FE68DEC2C37E0E449A75254D8D7DC` |
| Harness EXE / DLL | pinned speedFinal harness | 74,240 / 581,120 | `776204168EE141926D6683CE478E2597266D1FAA25F7DAE84B257AF7C65F7E82` / `EABB5B5F9B9813CD510BA570D54204179783C214F08B0241E0F1D3E4538C350E` |
| Frozen analyzer | reused protocol script | 15,301 | `37630589F70F8C990BA4C3D2BE41A9F78D9E1AFDD0B35B02BF67EE2ADE1C30A6` |
| Raw results archive | `outputs/raw/night1231-longPair-results.zip`, 3,996 entries | 4,736,604 | `F65B1CAF3DFEBC16765747F2DB2765FC4D6C4D48F504CCE079372EA5E3DF2598` |

Evidence-chain findings and gaps:

- `inputs/preregistration.json` was fixed before remote creation (`D2C496903AAA74CA6E4329CEA18F14D9E10EFD2A749312C5E00D4796DE12AFA8`). It requires preserving every failure, forbids threshold relaxation/retry/pooling, and fixes 100,000 bootstrap iterations with seed 20261228. The 11-entry payload (14,526,777 B, `A9AFE4FD...9A4F6`) unpacked with 10/10 pin checks passed.
- dawn3 full-serial evidence is `3933/3933 passed` with TRX SHA-256 `B08A1ACE456B6D23E7EE6284283B8EFECA92E65051B158B5CDB46FC750CE055F`, recorded identically by the main-tree `speedFinal` and `cli11` pin files (`CC981FFE...7CB12` and `8C855ED7...C78B`). The actual dawn3 TRX lies outside the permitted shared evidence and was not read or copied. dawn3 predates the night round-audit format; no round-audit or adjacent-round-audit hash exists in the permitted evidence, and none is invented here. The report also notes that `speedPair` directly paired gateA `9e032c3`, so dawn3 is the earlier speedN/speedFinal baseline rather than speedPair's direct baseline.
- r11 gate evidence was copied read-only: full serial TRX `4468/4468/4468/0/0/0 Completed` (`C69520901463A0C9111B893785978799F524DBDDADF8D24C5E6991A65D99E11D`), round audit `51E2E31A...74A8DD` (24 gates as expected, blind105 strict exit 1 with one documented improvement), and adjacent audit `711DA39B...B856A` (26/26 checks, 0 failed). No r11 test was rerun.
- During the sampling window other work advanced `n31-integrate` from `d83e061` to `1504cb9`, while the pinned r11 AOT, metadata, TRX, and audit hashes stayed identical. `evidence/boundary-verification.json` passed 23/23 checks (including unchanged prior speedPair/speedN/speedLast/cli11 evidence), `evidence/final-input-verification.json` passed 12/12 pinned records plus all 10 boolean checks, and reconciliation found no remote preservation diffs.
- Replaying `SHA256SUMS.txt` read-only for this record checked **4,078/4,078 files, 0 missing/mismatched** (manifest SHA-256 `581D63135A350229B626556C0B2EDBEAB82938E332DDB93076A39B9AEC2860E3`).

### CPU, quiet host, and the one launch

Raw remote preflight records host name `3800X` but actual `Win32_Processor` model **AMD Ryzen 9 5950X 16-Core Processor**, AuthenticAMD, **16 physical cores / 32 logical processors**, `MaxClockSpeed=3401 MHz`; the report records Windows 10.0.26100 x64 and .NET 11.0.0. This is a 5950X, not a Ryzen 7 3800X.

The only runner launch used hidden WMI `Win32_Process.Create` and PID 13516. It began `2026-12-30T21:48:10.309Z` and completed `21:55:32.040Z`, total **441,716.591 ms** (preflight 2,095.838; forward 220,722.256; reverse 218,356.147). Quiet CPU samples were pre-launch `[4,7,6]` (max 7%), post-exit `[0,3,5]` (max 5%), and final remote check `[8,8,5]` (max 8%), all within 20%; all phases had 0 residual target processes. The runner exited 0 because the measurement completed; **the analytical verdict is FAIL**.

### Structural validity, divergence, and NoiseControl

- Structural validity passed: **1,316/1,316** main A/B pairs matched on exit code, stdout/stderr SHA-256, output fingerprint, and artifact digest; non-version diagnostics were 0; there were 0 timeouts, runtime-budget events, or memory-limit triggers. Maximum forward/reverse divergence was **2.4373%**, below 5%.
- NoiseControl covered 8 groups / 1,312 samples with a fixed raw p95-relative cap of 20% and absolute noise threshold disabled. Six groups passed; two reverse groups failed because of tail spread:

| NoiseControl group | p95 relative | Median relative | Result |
| --- | ---: | ---: | --- |
| forward Version / Medium / Declarations / HugeFile | 9.1715% / 12.7499% / 9.2666% / 12.4443% | — | PASS |
| reverse Version | 14.2695% | 3.3123% | PASS |
| reverse Medium | **43.4106%** | 1.7378% | **FAIL** |
| reverse Declarations | **35.1066%** | 2.9554% | **FAIL** |
| reverse HugeFile | 12.3079% | 3.9288% | PASS |

`analysis.json` sets `noisePass=false` and `maxNoiseP95Relative=0.4341064941764374`. The preregistered policy therefore forces a noise failure even though the medians are much smaller than the p95 tails.

### Folded compile gates and explicit failures

All ratios are candidate r11 / baseline dawn3; greater than 1 means r11 is slower.

| Gate | Folded ratio | 95% CI | Threshold | Point / CI-upper |
| --- | ---: | --- | ---: | --- |
| `version` | 1.009097 (+0.91%) | [1.004908, 1.014138] | 1.05 | PASS / PASS |
| `medium` | **1.024592 (+2.46%)** | **[1.021860, 1.027300]** | 1.02 | **FAIL / FAIL** |
| `declarations` | **1.032844 (+3.28%)** | **[1.026568, 1.037617]** | 1.02 | **FAIL / FAIL** |
| `huge-file` | **1.026602 (+2.66%)** | **[1.015231, 1.040819]** | 1.02 | **FAIL / FAIL** |
| `compile3` | **1.028007 (+2.80%)** | **[1.023382, 1.033054]** | 1.02 | **FAIL / FAIL** |
| `overall4` | 1.023246 (+2.32%) | [1.019729, 1.027208] | 1.05 | PASS / PASS |

Directional medians (candidate / baseline, ms) were: `version` forward 13.8403/13.6516, reverse 13.2793/13.2212; `medium` 66.1661/64.3295 and 64.4099/63.1068; `declarations` 48.1337/46.3876 and 44.5388/43.3228; `huge-file` 191.0390/188.3987 and 168.5077/162.1285. Both directions were slower on all three compile scenarios.

`verdict.json` is **FAIL** with `pass=false`, 116/127 checks passed and **11 failed**, and `failureCounts = {structural:0, noise:3, divergence:0, point:4, ci:4}`. The 11 retained reasons are: reverse Medium and reverse Declarations NoiseControl failures; the aggregate analysis-noise failure; point failures on `medium`, `declarations`, `huge-file`, and `compile3`; and CI-upper failures on those same four gates. `version` and `overall4` pass their looser 1.05 gates but are still point-estimate slowdowns (+0.91% and +2.32%), not performance gains. Ignoring the noise failure would not rescue the run: all four 1.02 point estimates and CI upper bounds already exceed the threshold.

### Boundary

This is a single-host, single-run, cumulative **dawn3 → night11 r11** CLI comparison over two fixed Native AOT binaries and four frozen CLI workloads. It is not a single-commit attribution, a CoreCLR/LSP/Watch/emit result, a cross-host claim, or a release/performance-gain statement. The formal FAIL and noisy reverse tail must remain attached to any citation of these numbers; no retry, sample deletion, or threshold change is allowed.

## 2. Archived rejection record: jwtE independent revalidation

### Workspace isolation and candidate state

`jwtE` is an isolated, uncommitted candidate in `C:/Users/sdfly/tscs-workspaces/n31-jwtA` on `night/n31-jwtA`, whose HEAD remains the night3 base `c771659c2d4010ba53a488d34f0a076c19095770`. Its worktree contains uncommitted Checker source edits, tests, and untracked history files, including `0119-jwtE-strict-subtype-regression-overhead-fix.md`; the AOT is retained under ignored `artifacts/night/jwtE/`. The `n31-integrate` mainline contains neither that jwtE history document nor a jwt artifact directory. Therefore **jwtE was not integrated into mainline** and remains preserved only in the independent workspace.

`jwtE`'s own final summary records `allGatesPass=true` for its candidate matrix: 179 cases, candidate exact 147 versus parent 55, 92 fixed-exact, 0 new regressions, targeted TRXs 13/13, 5/5, 108/108, and 140/140, plus its r6/guard checks. That self-assessment is not the acceptance decision: independent `jwtVerify` revalidation found reproducible counterexamples outside that pass claim and recorded **HOLD**.

### Independent verification pins and scope

Independent verification ran three fixed Native AOT executables with `--noEmit --strict --target ES2022 --skipLibCheck`; it did not rebuild the product, rerun the original 179-case matrix, run full xUnit, or change source/old evidence.

| Role | Path / identity | SHA-256 |
| --- | --- | --- |
| Fixed Go oracle | `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` |
| Parent AOT (night3 r3) | `C:/Users/sdfly/tscs-workspaces/n31-integrate/artifacts/night/night3/runs/r3/publish/win-x64-aot-r3/tscs.exe`, 17,917,440 B | `DD2C7ADB070375C01B5986208BEB7A7E5A65E7E012F07767FBDC2699B3621C6D` |
| `jwtE` candidate AOT | `C:/Users/sdfly/tscs-workspaces/n31-jwtA/artifacts/night/jwtE/runs/round1/publish/win-x64-aot-jwtE-r1/tscs.exe`, 17,941,504 B | `669B0EA2C551837BD2522CD104DFCD476E69B4377B404D817074AA51B0C762E0` |

`run-v1` covered 13 prior blockers plus 12 new probes = 25 cases: candidate exact **17/25**, parent exact **5/25**, timeouts 0. All 11 prior changed/new regressions and both Fibonacci DAG blockers were exact to Go (13/13 blockers); four new probes were also exact. `followup-v1` minimized the newly discovered divergences in five cases: candidate exact **0/5**, parent exact **0/5**, timeouts 0. The full `SHA256SUMS.txt` replayed **362/362 files, 0 missing/mismatched** (`EBB1D9E7207A34D3E2B4E4444ED912574C6D7B3E7B0FACAA0B2BEC50FA8BC475`).

### Newly confirmed regressions, incomplete fix, and inherited residuals

1. **New semantic regression — inherited private brands are ignored.** `followup-v1/01-private-brand-no-probe.ts` makes `ViewA extends BrandA` and `ViewB extends BrandB`, where the classes declare separate private `secret` members. Go and parent both exit 2 with two `TS2322` diagnostics (separate private-property declarations). `jwtE` exits **0 with no diagnostics**, wrongly admitting `ViewB` to `ViewA`. In `run-v1/06-class-private-brand-interfaces.ts`, Go/parent emit four diagnostics (two `TS2322` plus two `TS2339`); `jwtE` drops both brand errors and reports only two `TS2339` on `ViewA`. This is a new semantic regression relative to both parent and fixed Go.
2. **New false negative — computed `[-0]` versus explicit `"-0"`.** In `followup-v1/03-computed-negzero-explicit-string-good.ts`, Go and parent exit 2 with `3:14 TS2322` plus `3:45 TS1117` for the duplicate/incompatible object literal. `jwtE` exits **0 with no diagnostics**. Related `followup-v1/04` and `run-v1/08` show changed codes/multiplicity: extra `TS1117`, some `TS2418` replaced by `TS2322`, and loss of the object-assignment `TS2322` that Go and parent both report. This is a new false negative/regression, not merely message formatting.
3. **Incomplete target fix — numeric-enum `-0` remains unknown.** `followup-v1/02-computed-enum-negzero-good-only.ts` is accepted by Go (exit 0), while parent and `jwtE` both exit 2 with `TS2353` on `[Key.NegZero]`. In `run-v1/07`, the bad-value location improved from parent `TS2353` to Go's `TS2418`, but the valid-value location still retains the false-positive `TS2353` relative to Go. This is a missed part of the computed-numeric-key target, not a newly introduced regression versus parent.
4. **Inherited `this`-signature boundary.** `followup-v1/05-this-signature-call-receiver.ts` gets four `TS2684` diagnostics from Go (exit 2), while parent and `jwtE` both exit 0. In `run-v1/01`, `jwtE` also collapses `BaseThis | RichThis` to `BaseThis` in two `TS2339` messages where Go/parent show the union, while Go's two additional `TS2322` diagnostics are missing from both parent and candidate. Direct-`this`, generic-method, rest-method, and overloaded-callable probes remain parent-identical residuals rather than independent new jwtE regressions.

The independent diagnostic wall-clock probe (one warmup, then three serial samples; **not** a formal benchmark) shows the exponential DAG cost is gone: for `dag-fibonacci-26`, medians were Go 44.60 ms, parent 1,181.75 ms, jwtE 79.32 ms; for `dag-fibonacci-27`, Go 47.74 ms, parent 1,849.74 ms, jwtE 84.64 ms. Candidate stdout hashes matched Go in all three repetitions of both cases. This supports only bounded diagnostic scaling on those two inputs, not a general performance conclusion.

Balanced positive controls also passed: template-literal index compatibility, alias unions with optional/readonly, nested alias origin display, and accessor/readonly structural reduction matched Go where recorded. The 11 previously reported regressions and both DAG blockers are fixed; nevertheless, the two reproducible new semantic failures prevent acceptance.

### Disposition

**HOLD — do not integrate `jwtE`.** The repository retains the isolated candidate and its own pass claims, the independent `run-v1`/`followup-v1` outputs, and all five minimization inputs. No source change, cleanup, or mainline merge was performed by this record. A future repair must address the private-brand interface relation and computed `[-0]`/explicit `"-0"` identity, add the enum-member gap to its target checks, and rerun independent verification; this record makes no claim that such work occurred.

## Evidence hashes

| Evidence | SHA-256 |
| --- | --- |
| longPair `report.md` | `BF9A8F55D79F1D878A3C4F08906C6E6B958E76BBEC607F5078868115648A11BB` |
| longPair `inputs/preregistration.json` | `D2C496903AAA74CA6E4329CEA18F14D9E10EFD2A749312C5E00D4796DE12AFA8` |
| longPair payload zip | `A9AFE4FD7EEF91FD8295E164181FDFB31AA2531F7682301AA92FF4EC7589A4F6` |
| longPair raw results zip | `F65B1CAF3DFEBC16765747F2DB2765FC4D6C4D48F504CCE079372EA5E3DF2598` |
| longPair preflight / forward / reverse summaries | `B6255F20D60C99126FCB5D407B49A95410A01ABA4CB2B2D44A0DC280201E35AC` / `5224A90F5930C786D391BDE4E3E96C78857BA2FD76205FE4BB7ADB505EE61296` / `BDBE1C2DF9EAF444AA56287BABA679C4B689CCD650CCDBB426666F92F731C230` |
| longPair `analysis.json` / `verdict.json` | `CA753AA6086906E69F043A39D76B483FDE6CC5B7D28194E2644E1CD53A6C515E` / `FC7C60E4D59DFC99E2625C74128040057FC0F794B924C7A6764EDD9B2C1B884F` |
| longPair `SHA256SUMS.txt` | `581D63135A350229B626556C0B2EDBEAB82938E332DDB93076A39B9AEC2860E3` |
| jwtVerify `REPORT.md` / `SHA256SUMS.txt` | `485B09FC43CF8AFD0D8688981139BE818C3A2AF2A90FC04DBA7C9DF1EB2E6606` / `EBB1D9E7207A34D3E2B4E4444ED912574C6D7B3E7B0FACAA0B2BEC50FA8BC475` |
| jwtVerify `run-v1/summary.json` | `3D02D698E062F0E185184322A97A18E4BD49A64F80E1EB79C580D0DC25D4316F` |
| jwtVerify `followup-v1/summary.json` | `B13992F883B99961375D01E2E409136FE7ACDD12CEA2E7AAADA4575E30577869` |
| jwtVerify `timing-v1/timing.json` | `DBF9787EF3B0AB235DEF7764CD4820136E5E62970D6085AB2FA3DB9AD50EB408` |
| jwtVerify followup inputs 01 / 02 / 03 | `DF1AB0F1F2644EA87EA13D7BC993CB6DF45A4C53B295FF512B492E5984E178ED` / `80341508BA764075CAEB96B61B8AB27ACCCF2DA34E138E887D0535A2C6CDDA78` / `4740898BBD6FF2AF71E4BB8FAC9E27BE0526DA0BEDCDD33426B9988A68B27BC2` |
| jwtE candidate final summary | `C8C727DE6F8751D446EEED1E7D4DC993EC66301E0CD86049699094835E313D02` |
| jwtE / parent AOTs | `669B0EA2C551837BD2522CD104DFCD476E69B4377B404D817074AA51B0C762E0` / `DD2C7ADB070375C01B5986208BEB7A7E5A65E7E012F07767FBDC2699B3621C6D` |

## Remaining and disposition

- `longPair` remains a formal **FAIL** for both NoiseControl and point/CI gates. The reverse Medium/Declarations p95 tails are retained, the single run is not repeatable by policy without a new preregistration, and no performance gain or attribution to an individual change is supported.
- The dawn3 round-audit absence is an explicit evidence gap, not filled by invention; its identity rests on the AOT hash, commit, two shared pin files, and recorded TRX hash. r11's gate artifacts were read-only and hash-verified while `n31-integrate` advanced.
- `jwtE` remains **HOLD** in the independent `n31-jwtA` worktree and outside mainline. The private-brand interface leak and computed `[-0]`/explicit `"-0"` false negative are confirmed new regressions; numeric-enum `-0` is still unfixed; inherited `this` residuals remain.
- Future work requires new fixes and fresh independent verification; this record adds only historical documentation and preserves all failures and constraints verbatim.
