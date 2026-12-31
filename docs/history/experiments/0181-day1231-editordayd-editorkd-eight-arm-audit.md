# Experiment 0181: day1231 editorDayD/editorOKD eight-arm LSP evidence audit

Date: 2026-12-31 (Asia/Shanghai), day1231 / editorDayD + editorOKD
- Migration note: migrated from read-only sibling `d31-rollD`; renumbered 0172→0181. `3800X` is the benchmark host label, while historical host records identify the actual CPU as AMD Ryzen 9 5950X (16C/32T); it must not be read as a literal Ryzen 7 3800X model. This is a docs-only audit with no performance claim.

- Status: **Docs-only evidence audit; no product, test, harness, version, or raw-evidence
  edit.** `editorDayD` is a formal preregistered **FAIL** before arm01 (0/8 arms completed,
  0 formal samples, 0 server instances). `editorOKD` is one completed single-launch
  **descriptive 8-arm observation** (execution, semantic, telemetry, and residual checks
  PASS), with no formal threshold, significance, attribution, or performance claim.
- Versions and candidates: both attempts compare **Version 0.5.0** baseline `v0.5.0`
  (`72f6fe787ae566251707f9b1b1e8b2cb8f143c2a`, also the `rel050-rc050` preview) against
  day1 candidate `24110ea638af3eda9751d3bd1c08921db7343cf0` (product integration `729fba6`,
  later carried into final day4 `72ccb99ef61d71cd099aa5e4bac4cc4fefc51834` and final day5
  `70a1b5293017e2c3f22e00ccbf051066dae163f1`; all remain Version 0.5.0). The
  `72f6fe7..24110ea` product delta includes both the 4-line `refreshFromDisk` propagation
  in `ProjectSession.cs` and the already-gated 41-line coldPath `ModuleBinder` allocation
  change; the remaining delta is documentation/tests. This audit is not a measurement of
  `refreshFromDisk` in isolation.
- Fixed oracle and binaries: pinned Go checkout
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (29,468,672 B).
  Both candidates use `tscs-lsp.exe` SHA-256
  `0E574FDBCE39C619D6E66CA67E6CBDEEF90E9A80436F5AA373C7C8B0E19ACA31`; `v0.5.0` has
  `tscs-lsp.dll` `1B7AC8C3F8A3142B4FEEA1C909310D202133192A7FECA87FAF3C014C1F6F988A`
  and `TypeScriptCS.Core.dll`
  `6ECBF4086D9C080BADEF2B2B09C0A3C8AEC236CD6900FE006EC690A1E3D93CD2`; day1 has
  `tscs-lsp.dll` `4EB6C4782B44879E8F31678321EF1D60960DE9023E6DF2D9CBABA4D65D7282AE`
  and `TypeScriptCS.Core.dll`
  `E6F8A82AE3EB504DD3C69DA55D85F0BFE58E3A296591EA4ADDCC4A1550A96144`. Both runs use
  the same day1-built harness `tscs-lsp-warmlab.dll`.
- Evidence roots (read-only for this audit):
  `../d31-editorDayD/artifacts/night/editorDayD/` and
  `../d31-editorDayD/artifacts/night/editorOKD/`. Inputs, Go baselines, candidate outputs,
  logs, extracted results, metrics, and failure inventories stay in separate subdirectories
  and were not modified.

## Preregistered design and actual execution

- Both preregistrations are JSON SHA-256 `D24DD2543BBA097C6F61A4940602E0E2BD9A010B72E9DA914718BD627AED3FE5`
  (`editorDayD`) and `98D92BF4FAE7DB0D68FA4DF2138503E3A3804FD4DF2EA0653AF9987DDC502588`
  (`editorOKD`). Each declares `descriptiveOnly=true`, `performanceClaim=false`,
  `formalThreshold=false`, ABBA BAAB eight-arm order (`arm01 A -> arm02 B -> arm03 B ->
  arm04 A -> arm05 B -> arm06 A -> arm07 A -> arm08 B`), tscs-first, 100 measured rounds +
  3 warmup rounds per arm, and four separate adjacent pairs.
- Per-arm measured counts are 100 for `health.process`, `query.definition`, `query.hover`,
  `query.completion`, and `round.total`, and 900 for `edit.diagnostics`; warmups are excluded.
  Ratios are reported per adjacent pair as `day1 / v0.5.0`; raw samples are not pooled,
  and no p-value, confidence interval, or pseudo-replication inference is performed.
- **`editorDayD` actual outcome:** the payload omitted the two root-discovery markers
  `AGENTS.md` and `TypeScriptCS.slnx` (53 entries / 52 pins, versus the corrected 55 entries /
  54 pins). After pin verification, the single formal runner reached `arm01` and the harness
  exited 2 after 498.689 ms with `Unable to locate the tscs repository root
  (TypeScriptCS.slnx + AGENTS.md)`; the runner exited 1 after 1,306.849 ms. No arm artifact
  or `tscs-lsp`/`tsgo` server process was created. Per the no-retry rule, no reload, second
  launch, or rerun occurred. The failed root held 66 files / 76,263,701 B; precheck CPU
  max was 5% (threshold 20%), final CPU max 10%, target and task-root processes were 0,
  and all 104 prior top-level directories remained (105 total after adding only this task
  root). This attempt has **no P50/P95, ratio, drift, or performance result**.
- **`editorOKD` actual outcome:** the corrected payload included both root markers and
  passed 54/54 pins plus pre-launch and runner-internal `rootDiscoveryMarkersVerified`
  checks. A non-measurement local smoke (1 measured + 0 warmup per version) passed and was
  excluded. The sole formal launch completed all 8 arms in 80,551.826 ms (runner exit 0,
  `phase=complete`), with every arm reporting 100 measured + 3 warmup rounds, 21 unchanged
  fixture files, `pass=true`, and 0 critical differences.

## P95 observations and observed drift

All values below are per-arm nearest-rank P95 (ms, warmups excluded), not pooled across
arms. Three operations with protocol-relevant change pressure are shown; all six
operations are in `metrics/summary-table.txt`.

| Operation | tscs P95 range across 8 arms | max/min | Unchanged Go P95 range | max/min |
| --- | ---: | ---: | ---: | ---: |
| `edit.diagnostics` (n=900/arm) | 4.2696-5.4312 | 1.272063 | 2.2866-2.5684 | 1.123240 |
| `query.completion` (n=100/arm) | 3.9612-5.5403 | 1.398642 | 1.4380-2.0244 | 1.407789 |
| `round.total` (n=100/arm) | 47.9413-59.9551 | 1.250594 | 21.7813-24.9470 | 1.145340 |

Adjacent-pair P95 ratios (`day1 / v0.5.0`) in fixed pair order `pair01..pair04`:

| Operation | Pair 01 | Pair 02 | Pair 03 | Pair 04 |
| --- | ---: | ---: | ---: | ---: |
| `edit.diagnostics` | 1.196218 | 1.036832 | 1.232762 | 1.190035 |
| `query.completion` | 1.212447 | 1.128586 | 1.328764 | 1.236840 |
| `round.total` | 1.247743 | 1.109179 | 1.203148 | 1.079393 |

- All four adjacent P95 ratios are above 1 for these three operations, but the direction
  is not uniform at P50: `edit.diagnostics` P50 ratios are
  `1.014633 / 0.957194 / 0.950822 / 0.963793` (3/4 below 1), and `round.total` P50 ratios are
  `1.066609 / 1.002600 / 0.979352 / 0.979389` (2/4 above and 2/4 below 1); completion P50
  ratios are `1.131439 / 1.060667 / 1.017837 / 1.001502`.
- The unchanged Go control shows substantial time/host drift: its completion P95 ratios are
  `1.109402 / 0.742492 / 0.974717 / 1.224364`, its health P50 ratios are
  `0.998521 / 1.371925 / 1.190107 / 0.780070`, and its completion P95 max/min across arms
  (1.407789) is essentially the same as tscs completion P95 max/min (1.398642). These
  observations support follow-up only; they do not establish a stable gain or regression
  from the day1 candidate or attribute an effect to `refreshFromDisk`.

## Semantic, telemetry, instance, and machine boundaries

- Semantic checks passed on every arm: 103 rounds x 16 canonical steps = **1,648/1,648**
  exact against fixed Go per arm (**13,184/13,184** total), differential canonical equality
  103/103, critical difference 0, completion label profile `active,id,name,nickname` for all
  824 rounds with 0 missing/unexpected labels, and 28 cross-arm canonical projection pairs
  **46,144/46,144** exact. Checker callback telemetry was **1,034/1,034** lines per arm
  (4 `Baseline` + 1,030 `FullRebuild`), 17 fields, 0 invariant errors, and each arm matched
  the reference sequence line-for-line after normalization.
- **Instance count:** exactly **16 server sessions = 8 tscs + 8 Go**, one single process per
  server per arm, each reused for all 103 rounds (`processStarts=1` for both servers on all
  8 arms). All 16 sessions exited cleanly with code 0, no forced cleanup, no descendants,
  and every residual check (before arm01, after each arm, and final) reported 0. Precheck,
  post-exit, and final host checks had 0 target/task-root processes; CPU maxima were 9%,
  7%, and 8% respectively, all at or below the 20% quiet threshold.
- **Machine and protocol boundary:** all usable measurements come from one quiet benchmark
  host (machine label `3800X`), one hidden runner, one formal launch, strictly serialized
  arms with no retry and no parallel workload. Limits were 15,000 ms per step, 180,000 ms
  per arm, 3,600,000 ms total, 2,048 MiB process and 4,096 MiB Job; none was exceeded.
  Prior top-level roots were preserved (105 -> 106) and the retained new root held 2,850
  files. Results are descriptive for this single host/candidate pair and do not generalize
  across machines or serve as a formal performance gate.
- No source changed, so r6 check/emit and the 922-byte comparison are not applicable to
  this docs-only audit. Follow-up of the P95 pattern requires a new independent
  preregistration and must not pool or reuse these samples as a formal threshold.

## Evidence index

- `editorDayD`: `inputs/preregistration.json`; `evidence/launch-transcript.json`,
  `evidence/run-completion-wait.json`, `evidence/remote-precheck.json`,
  `evidence/remote-failure-inventory.json`; failure logs and status under
  `remote-results-failure/` (`status/result.json` SHA-256
  `6FA46435FDFA8112F9AB769688197C2155A0ECBB22A6F99EE8D6615BB6C68CE9`).
- `editorOKD`: `inputs/preregistration.json`; `evidence/remote-precheck.json`,
  `evidence/local-payload-smoke.json`, `evidence/launch-transcript.json`,
  `evidence/run-completion-wait.json`, `evidence/postcheck.json`,
  `evidence/finalcheck.json`, `evidence/remote-final-inventory.json`;
  `metrics/summary-table.txt`, `metrics/per-arm-latency.json`,
  `metrics/paired-comparisons.json` (SHA-256
  `B1FCCAE65FA6818E90F23D5312404643CECC1E6D8D57C74336FAC5F0F7B5209A`),
  `metrics/comparison.json`, `metrics/semantic-audit.json`,
  `metrics/telemetry-callback-audit.json`, `metrics/residual-audit.json` (SHA-256
  `7973E428C993FAE0F95C5E46718DDF360F19F00D976BE0042635CF3A089AE10D`), and
  `remote-results/extracted/`.
