# Experiment 0133: night12 speedLast CLI A/B measurement record (r9 vs r10)

- Date: 2026-12-31 (Asia/Shanghai), night 1231 / night12.
- Status: **Docs-only measurement record — speedLast protocol PASS, no measurable CLI speedup or slowdown.** No product, test, baseline, or sibling evidence was changed; source conclusions and hashes were read from `../n31-speedLast/artifacts/night/speedLast/report.md` (SHA-256 `408F1A0BC849CFD3CEF2A742DC9006A75246FC0C382E0DA9D455740C4DEDEDDB`).
- Fixed Go/oracle pins remained `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and `tsgo.exe` `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Host identity correction: **`3800X` is only the benchmark host's computer name** (`zhoujie@192.168.1.4`); the actual CPU is **AMD Ryzen 9 5950X 16-Core Processor (16 cores / 32 logical processors)**, as corrected in Experiment 0116 and the shared evidence rollups. It is not a Ryzen 7 3800X CPU model. The measurements below are single-host descriptive/A-B observations and not a cross-host or release-wide performance claim.

## Protocol and outcomes

- One preregistered hidden-launch run, no retry or mixing: preflight 0+1, forward 9+155, reverse 9+155; 120,000 ms per-run timeout, 180,000/1,800,000 ms budgets, 2048 MiB process / 4096 MiB Job limits, `serverGc=false`, `candidateUsesDotnet=false`; quiet CPU checks ≤20%; 8 NoiseControl groups / 1,312 samples; bootstrap 100,000, seed 20261228. All checks passed with **structural 0 / noise 0 / divergence 0 / point 0 / ci 0**.
- **No measurable benefit:** `overall4` **1.000908** (+0.091% candidate slower; 95% CI **[0.997348, 1.004003]**), `compile3` **1.002095** (+0.210%; CI **[0.997954, 1.006048]**), `huge-file` **1.004467** (+0.447%; CI **[0.996949, 1.011364]**), `declarations` **1.003967** (+0.397%; CI **[0.997320, 1.009970]**), `medium` **0.997865** (−0.214%; CI **[0.991293, 1.004433]**), `version` **0.997355** (−0.265%; CI **[0.990643, 1.002635]**). Every CI crosses 1.0; no metric reaches the 2% / 5% thresholds. This neither claims a speedup nor a meaningful slowdown.
- Validity: 1,316 main A/B pairs (preflight 4 + forward 656 + reverse 656) all equivalent; maximum raw p95 noise **18.1042% ≤20%**; maximum bidirectional divergence **0.6401% ≤5%**; 0 timeouts/budget/memory violations; preflight/forward/reverse residuals 0. Non-version scenarios had 0 diagnostics.
- The r9→r10 compiler source delta was only `src/TypeScriptCS.Core/Session/IFileSystem.cs` (+48/−18, night10 speedB safe per-logical-flow `ExecutionContext` single-read consolidation) plus test-only `SessionBoundaryEdgeProbes.cs` (+128/−0) and docs. No emit/checker/Watch source delta was present; rejected 0082 global-counter path was not involved. The result therefore measures speedB's safe read consolidation alone and found no distinguishable CLI timing gain.

## Fixed artifacts and key hashes

| Item | Identity / result |
| --- | --- |
| r9 baseline AOT | `1E86171FFC6029F7F947399B00A0444D6A1AE2BACF0F1192133EA11F73BCE095`, 19,774,976 B, source `1dc4dfa`, 4,452/4,452, TRX `DDCBED3EFB0CC1BE1B921A14CABC209F9BB63C927773AC03487CB40298D57EB3` |
| r10 candidate AOT | `1C37579AC29E864C36977F7352ECF9A7B70AB837C097F74BCB2BAD2324042839`, 19,774,976 B, source `a837c75`, 4,454/4,454, TRX `62703C65095098D37DB82C5415D10F975F427C59171FE8443878550CD635B1A0` |
| r9 round/adjacent audit | `7E84027849C1B618B88ED2BFB5B6BE23E4A2334004A954B76A7D1ABA19044E89` / `ADE5B5A13D3E19355EAB22DAE84933896582EFB06BE93EBE91D1BE69B7167539` |
| r10 round/adjacent audit | `DAC5822CA7FA144F6D0ADA9D568A0B9D820090784AA39CB20EA501C1054D844C` / `D33E568D1B7538BB1A04EF90EF53A447021D304BC6D92D3C98CBE0D82CB977CD` |
| Harness EXE / DLL | `776204168EE141926D6683CE478E2597266D1FAA25F7DAE84B257AF7C65F7E82` / `EABB5B5F9B9813CD510BA570D54204179783C214F08B0241E0F1D3E4538C350E` |
| Preregistration (`inputs/preregistration.json`) | `F4C770D51780F51B21B6E1B1516F0BD8A295A158BF6FA877359B8790A2FE59C0` |
| Payload zip (15,459,248 B) | `B366519F2EB6C7201B124BCA30BAE0FC8B39BC7B97AEF466E553073B64BF9D05` |
| Analysis (`analysis.json`, 6,073 B) | `C91677C9F6714FA179BFAA3E8AE112D0A8DB0B5407A784A50E8AFD6E2D2E245E` |
| Verdict (`verdict.json`, 32,581 B) | `FC9D9BAC658C6D1807873FE6A17BDD8F93E70332B42E89B159DC21D3E11AEB2F` |
| Raw archive (`night1231-speedLast-results.zip`, 4,738,484 B) | `FD547DB0B81B9F2A80873752FB0E1B43BB930EAEFFE207B48B42944DC42A93E1` |
| Preflight summary (19,030 B) | `B9770E029E45A195BCF2BA622B5868B8DD8E97EAF0D9854332D0FAB3A08FC18A` |
| Forward summary (1,533,050 B) | `9BDD810E5C88CAD56EBDA70DBB77E3FB03884EBD0DBE7371787E1EB0664CF6BC` |
| Reverse summary (1,532,985 B) | `6C8F4E1D62FDABEDE9F25896AF57B068ACE6B4D2949F92DD4692D05DC16B9142` |

The complete report, raw archive, transfer/remote verification, boundary checks and original remote root `C:\\Users\\Administrator\\tscs-perf\\night1231-speedLast` remain preserved read-only in the source evidence; no remote operation was repeated in night12.
