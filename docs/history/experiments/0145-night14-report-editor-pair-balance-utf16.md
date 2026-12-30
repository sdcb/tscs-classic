# Experiment 0145: night14 reportWatch — editorPair order drift, editorBalance eight-arm audit, lspUtf UTF-16 counterexample, and emitReal r04 default Watch

- Night14 migration: only this new reportWatch record 0145 is migrated from `../n31-reportLate`; the two earlier source records (0122 reportLate, 0134 reportPerf) were already migrated as Experiments 0130/0137 and are not repeated; docs-only measurement audit, combined acceptance is Experiment 0146.
Date: 2026-12-31 (Asia/Shanghai), night 1231 / reportEditor

- Status: **Documentation-only evidence audit.** The final accepted runs in all four evidence streams pass their functional/protocol/audit checks; the earlier `lspUtf` r1/r2 and `emitReal` calibration failures remain retained. Timing spans are descriptive observations only, and this record makes **no speed-up, regression, or causal performance conclusion**.
- Provenance: fixed Go checkout at commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Edit boundary: the existing uncommitted Experiments 0122 and 0134 and their index content were left unchanged. This task added only this English history file and one `docs/history/index.md` row, numbered `0145` per the requested floor (the shared integration history was through `0140` when this record was written). No build, test, profiling, network access, full xUnit, commit, push, release, version/deployment edit, cleanup/deletion, subagent, cross-thread message, or goal was performed.
- Read-only evidence roots: `../n31-editorPair/artifacts/night/editorPair/`, `../n31-editorBalance/artifacts/night/editorBalance/`, `../n31-lspUtf/artifacts/night/lspUtf/`, and `../n31-emitReal/artifacts/night/emitReal/runs/r04/` (plus retained calibration runs `r02`, `r03`, and `r03-verify`). No personal machine, account, network address, or user-directory identifiers are reproduced here; only aggregate hardware, build, timing, and integrity evidence is recorded.

## Shared candidate, hardware, and measurement boundary

The editor observations compare two fixed snapshots:

- **night11 A**: HEAD `d83e061d0042891535741791ae7cf7021e452567`, code pin `063e405973694c049f2bf47a4b3e6c6072cfa2a2`, Release Core DLL SHA-256 `D166D0D7674D08E498B2035D14DCB1353DCF4D5F7CDB22D28B26E5C3BDDF048E`.
- **night12 B**: HEAD `6aee05c56a95018427241aea73fb3682429f4c9f`, code pin `599fb55b9785d35fe9858cef62d0c346ecb6a4ab`, Release Core DLL SHA-256 `0B4B52D7422F377FDDC77A65DFE98C894838FF8EAB82C25B6C7B2D68B13FA841`.

The only product delta is `IncrementalSemanticSession.cs` plus its test: on all-active plans without selective local reuse, night12 reuses the already captured same-generation `ModuleGraph` and avoids a second `ModuleGraph.Build`; bind/check/diagnostics/checkpoint callbacks remain fresh. Both `tscs-lsp.exe` apphosts have SHA-256 `349A5421E955515DA0264CB1146872A365D8CB72E4DA6BBEBF37E38CE4AE79BE`.

The raw editor manifests report 32 logical processors and `AMD64 Family 25 Model 33 Stepping 0, AuthenticAMD` on Windows 10.0.26100 x64 with `.NET 11.0.0`. This agrees with the established hardware correction in [Experiment 0116](0116-night8-evidence-rollup-hono-pairing.md): the shared measurement CPU is **AMD Ryzen 9 5950X 16-Core Processor (16 physical cores / 32 logical processors)**. All conclusions are limited to this single host, default two-module CoreCLR Release `tscs-lsp --incremental-local` fixture, and the fixed Go oracle. The fixture never triggers real checker reuse: both versions report `localReuseApplied=false` and `skipped=0` throughout. No AOT LSP, CLI, emit, multi-component library-order, or cross-host claim follows.

The real Watch stream is a separate functional surface on the same fixed HEAD `6aee05c56a95018427241aea73fb3682429f4c9f` and fixed Go oracle, using the Windows x64 R12 Native AOT `tscs.exe` (19,847,168 B, SHA-256 `7C90475A61A4C52D91591A3054CB6A36891139F334E92BB0A86E70363AC209E2`, Version 0.4.0) over real `ts-essentials@9.4.2`. It adds no timing claim and does not alter the editor LSP or UTF-16 conclusions.

## 1. editorPair: one fixed-order two-arm observation

### Protocol and measured values

The single formal launch ran night11 first and night12 second, each with 3 warmups + 100 measured rounds, one persistent PID per server, serial `tscs-first`, quiet thresholds, 15,000 ms operation timeout, and no retry or parallel workload. Both arms had incremental sync, tscs push / Go pull, 0 critical differences, 929 informational presentation/path/transport differences, 103/103 health checks, 0 timeouts/server errors, and identical 21-file fixture hashes.

The table gives nearest-rank P50/P95 milliseconds. Deltas are night12 relative to night11; Go control deltas come from the unchanged oracle running in the same arms.

| Metric (n) | night11 tscs P50/P95 | night12 tscs P50/P95 | tscs delta P50/P95 | Go control delta P50/P95 |
| --- | --- | --- | --- | --- |
| `round.total` (100) | 45.3184 / 51.5744 | 46.8532 / 53.6477 | +3.39% / +4.02% | +3.03% / +3.48% |
| `edit.diagnostics` (900) | 3.7673 / 4.6782 | 3.8539 / 4.6361 | +2.30% / −0.90% | −0.46% / +4.02% |
| `query.completion` (100) | 3.4552 / 3.9558 | 3.7206 / 4.5656 | +7.68% / +15.42% | +1.53% / −8.42% |

Supporting observations: `edit.changeWrite` was 0.0479/0.0768 → 0.0480/0.0775 ms (+0.21%/+0.91%) and `diagnostics.observe` was 3.6462/4.4924 → 3.7408/4.4730 ms (+2.59%/−0.43%). In the same second arm, non-target queries also shifted upward: definition P50 +14.73%, signatureHelp P50 +12.37%, hover P50 +10.73%, and health.process P50 +4.41%, while Go health.process P50 rose +20.80%.

The unchanged-Go control moved in the same direction as `round.total`; the tscs/Go difference-in-differences ratios were 1.0034 (P50) and 1.0052 (P95). The pre-registered descriptive noise descriptors were: `edit.diagnostics` bootstrap ratio P50 1.023 [1.013, 1.035] and P95 0.991 [0.928, 1.054]; completion P50 1.077 [1.056, 1.101] and P95 1.154 [0.969, 1.380] (10,000 paired round-block resamples, seed 20261231, descriptive only). The broad simultaneous movement of non-target queries and Go controls means this fixed-order observation cannot attribute a latency change to the `599fb55` hunk and does not establish either a benefit or a stable regression.

### Stepwise agreement, residuals, and retained execution note

- Each arm matched Go on **1,648/1,648** canonical steps (103 rounds × 16 steps, including warmups); night11 vs night12 canonical steps also matched **1,648/1,648**. Completion returned `active,id,name,nickname` in 103/103 rounds per arm.
- Each arm parsed 1,034/1,034 checker telemetry lines: 4 `Baseline` + 1,030 `FullRebuild`, `checked=2,068`, `skipped=0`, `entries=1,965`, `localReuseApplied=false`; normalized sequences matched 1,034/1,034 and the 1,030 edit-callback slots matched slot-by-slot.
- All four tscs/Go sessions exited cleanly with zero residual processes; post-exit and final checks were clean. The post-timing single GC snapshots showed 3,855,839 B / 26,564 objects (night11) and 3,589,757 B / 24,314 objects (night12), with standalone Checker/DiagnosticBag/SemanticProgramContext rows absent; they are not steady-state leak proofs.
- After both arms, postcheck, and finalcheck succeeded, a local result-collection script failed while writing the remote inventory because of a PowerShell dictionary-indexing error. The failure occurred after sampling and health checks; no runner restart or resampling occurred. The corrected read-only collection used the same completed result root and retained the failure.

## 2. editorBalance: ABBA BAAB eight-arm balance audit

### Attempt02 fixed sequence and per-arm measurements

Only `attempt02` is the formal eight-arm sampling dataset. It executed the pre-registered sequence **A → B → B → A → B → A → A → B** (`ABBABAAB` / `ABBA BAAB`), where A is night11 and B is night12. Each arm is an independent 100+3, single-PID, serial, `tscs-first` observation. Arms are reported separately; they are not pooled, and no cross-arm CI or significance test is claimed.

Raw per-arm TSCS P50/P95 milliseconds (nearest-rank; warmups excluded):

| Arm / variant / block-position | health | definition | hover | completion | edit.diagnostics | round.total |
| --- | --- | --- | --- | --- | --- | --- |
| arm01 A / ABBA-1 | 1.002/1.329 | 1.295/1.954 | 1.180/1.444 | 3.658/4.259 | 3.865/4.793 | 46.199/55.336 |
| arm02 B / ABBA-2 | 0.900/1.249 | 1.337/1.467 | 1.195/1.418 | 3.646/4.145 | 3.841/4.514 | 46.109/51.998 |
| arm03 B / ABBA-3 | 0.944/1.286 | 1.259/1.573 | 1.206/1.529 | 3.611/4.343 | 3.810/4.669 | 46.030/51.857 |
| arm04 A / ABBA-4 | 0.912/1.270 | 1.191/1.492 | 1.072/1.321 | 3.522/4.123 | 3.768/4.580 | 44.292/52.515 |
| arm05 B / BAAB-1 | 0.962/1.265 | 1.222/1.583 | 1.131/1.357 | 3.518/4.368 | 3.683/4.545 | 44.290/51.427 |
| arm06 A / BAAB-2 | 0.974/1.317 | 1.327/1.616 | 1.220/1.472 | 3.655/4.207 | 3.898/4.566 | 46.559/52.406 |
| arm07 A / BAAB-3 | 0.871/1.333 | 1.383/1.658 | 1.258/1.390 | 3.761/4.157 | 4.010/4.825 | 47.832/54.834 |
| arm08 B / BAAB-4 | 0.960/1.318 | 1.334/1.619 | 1.252/1.502 | 3.697/4.821 | 3.872/4.730 | 46.691/52.408 |

Counts per arm: health/definition/hover/completion/round = 100; edit.diagnostics = 900 (9 measured edit steps × 100 rounds). Independent recomputation matched all **80/80** arm/summary P50/P95 values.

Descriptive pair observations (ratio night12/night11, four adjacent pairs, never pooled): round.total P95 ratios were 0.9397, 0.9875, 0.9813, and 0.9558; edit.diagnostics P50 and P95 were lower in 3/4 pairs, and completion P50 was lower in 3/4 pairs. However round.total P50, health, definition, and hover directions were mixed, and Go control drift was material. Four Go health P50 ratios were 0.9959, 0.9315, 1.1086, and 0.9849; P95 ratios were 1.0919, 0.9347, 0.9437, and 0.9758 (Go health range 0.7618–0.8973 ms P50, 1.1073–1.2728 ms P95). This is a descriptive balance check, not evidence of a stable speed-up or regression.

### Stepwise agreement, attempts, and auxiliary-log coverage boundary

- All eight arms matched Go on 1,648/1,648 canonical steps each; all 28 arm pairs matched on **46,144/46,144** canonical projections; 824 completion rounds carried `active,id,name,nickname` with no missing/unexpected labels; fixture hashes matched 147/147 across arms.
- Each arm had 1,034/1,034 valid telemetry lines matching the reference sequence; 10 edit slots × 103 rounds matched 1,030/1,030. All 16 tscs/Go server sessions exited 0 and reclaimed resources; all five residual files reported 0; per-arm metrics matched summaries 80/80; budget limits (15,000 ms operation, 180,000 ms/arm, 3,600,000 ms total, 2,048/4,096 MiB process/job) were recorded and applied. Quiet CPU maxima were 11% before start, 7% after start, and 4% at final check. Total eight-arm runner time was 83,215.4 ms.
- **attempt01 is a retained zero-sample setup failure.** The trimmed first payload omitted the repository marker files `AGENTS.md` and `TypeScriptCS.slnx` needed by the frozen harness root discovery. Its stdout printed the planned-round banner, but the harness immediately raised `InvalidOperationException`, exited 2 after 495.681 ms, and the runner ended failed after 1,274.685 ms with residual 0. No harness artifact directory, server/session, warmup, or measured sample was created. attempt01 is retained separately and contributes **zero samples** to any statistic.
- **attempt02 is the only formal sampling launch.** Its 55-file / 54-pin payload preceded the run; 8/8 arm summaries, 8/8 stdout/stderr logs, 8/8 output directories, 8/8 Go baseline directories, and all 8 `result.arms` records with unique runIds remain intact.
- **Auxiliary runner-file overwrite boundary:** because the runner keyed some top-level auxiliary files only by repeated arm name `night11`/`night12`, later same-variant arms overwrote earlier `invocation-night11|night12.json` and `residual-before/after-night11|night12.json`. The final `invocation-night11.json` belongs to arm07 and `invocation-night12.json` to arm08; the four residual-before/after files are the last same-variant checks (arm07/arm08), not eight unique per-arm files. The unique-runId summaries/logs/result arms, all 16 per-server exit objects, and post-exit/final residual checks remain complete. The overwritten earlier auxiliary files were not recreated or fabricated.

## 3. lspUtf: stepwise agreement and the retained UTF-16 counterexample

### Fixed inputs and method

`lspUtf` has no separate prose report; this section summarizes its three retained raw summaries. All three runs pin HEAD `6aee05c56a95018427241aea73fb3682429f4c9f`, fixed Go `89d5d5b`, and `tscs-lsp.exe` SHA-256 `349A5421E955515DA0264CB1146872A365D8CB72E4DA6BBEBF37E38CE4AE79BE`. The 281-file / 3,553,556 B real Hono input tree is `8D51C5A5D5291D1DBF0911D09757D0D3CD729B56B632F1328B92E684BCD98747`; the final eligible two-module fixture tree is `A9447E2FD32CDBC9AFA1568E3B4274E2E53279C438D3DABFD107A3EA6A66A67D`.

Each trial launches one real long-lived stdio `tscs-lsp.exe --incremental-local` process plus independent fresh default `tscs-lsp.exe` cold processes per generation. It drives only UTF-16 range `didChange` updates, compares warm client-effective diagnostics against cold full compilation, and checks process cleanup, quiet tails, workspace immutability, and absence of `out/` or `.tsbuildinfo`. Go is pinned and hash-recorded but **not executed** for the cold baseline.

### Final r3 stepwise agreement

- **Hono path (4 generations):** warm/cold project diagnostic counts are identical at **53/53/54/53**; the requested `src/utils/color.ts` has 0/0/1/0 diagnostics. Generation 1 keeps the baseline diagnostic set unchanged; generation 2 adds exactly one `TS2322`; higher-version recovery removes exactly that diagnostic and returns the diagnostic set to the pristine baseline. Every generation has client-effective equality, and cold/warm published counts and paths agree (empty clear notifications are handled as empty).
- **Two-module path (3 generations):** warm/cold diagnostic counts are **0/1/0**. The export break adds exactly `src/main.ts|1:13-1:19|TS2322`; recovery removes it and returns clean. Telemetry shows eligible all-active `Baseline → FullRebuild → FullRebuild` with `activeComponents=1`, `fallbacks=none`, and `localReuseApplied=false`, covering the prepared-graph all-active path.
- **Stale update rejection:** after current version 3, a full-document version-2 `didChange` is ignored: zero server entries and zero diagnostic publishes occur, with one out-of-order log line; a subsequent completion still sees the current generation and publishes no diagnostics. All three completion probes return the required labels with UTF-16 text-edit range `27:130–27:142`.
- **Cleanliness:** generation workspaces remain unchanged, no forbidden outputs appear, quiet tails are stable, all 9 started process IDs are absent after exit, all Job active-process counts are 0, and every process exits 0 without forced cleanup.

### UTF-16 construction and the r1/r2/r3 counterexample trail

The Hono `color.ts` fixture preserves 29 CRLF sequences through all targets. Its three sequential `didChange` segments insert two non-BMP code points (`😀` U+1F600 and `𐐷` U+10437, four UTF-16 code units) and then perform two renames after those surrogates. Accordingly, the prefixes after the non-BMP insertion have UTF-16 length minus code-point length **+2**; completion positioning is line 27, character 136 (also +2), with a text-edit range `27:130–27:142`. Generation 2 replaces `!lspUtfMarker` with `"broken"` after both surrogate pairs (prefix 1,032 UTF-16 units vs 1,030 code points). The server returns one `TS2322` on the `lspUtfBroken` identifier span **`27:150–27:162`**, whose UTF-16 start exceeds its code-point start by 2.

The retained attempts expose both probe-design mistakes and the decisive UTF-16 expectation counterexample:

| Trial | Result | Retained failures and boundary |
| --- | --- | --- |
| `r1` | **816/828**, 12 failures | Initial Hono plan did not preserve the valid gen1/recovery contract (gen1 added a diagnostic; recovery returned to that non-pristine gen1 state), the two-module fixture was ineligible due unsupported compiler options (5 telemetry checks failed), and stale-completion assertions were misaligned (labels/range). |
| `r2` | **828/829**, 1 failure | Fixture and stepwise plan were corrected, but the probe expected the UTF-16 diagnostic span at the literal `27:174–27:182`. The server returned the identifier span `27:150–27:162`; that single expectation mismatch was the only failure. |
| `r3` | **829/829**, 0 failures | Probe expectation was corrected to the identifier span `lspUtfBroken` (`27:150–27:162`, UTF-16 minus code point = 2). No product change was made by `lspUtf`; this is a probe-expectation correction, not a product fix. |

The final pass therefore validates the tested UTF-16 range/diagnostic/completion behavior on this synthetic two-surrogate Hono path, with r1/r2 preserved as rejected expectations. It does not prove all Unicode edge cases, Go-oracle diagnostic parity, or performance; `lspUtf` runs no Go oracle comparison and makes no timing claim.

## 4. emitReal r04: real R12 Native AOT default CLI Watch safe-emit

### Authority, fixed inputs, and same-path comparison

`../n31-emitReal/artifacts/night/emitReal/runs/r04/` is the authoritative final run: **PASS**, `defectFound=false`, `VERIFY_PASS cases=9 issues=0`, `EMIT_REAL_PASS`. The repository and main tree were clean at fixed HEAD `6aee05c56a95018427241aea73fb3682429f4c9f`; the fixed Go tree was `89d5d5b2849a0db0957065889ca58536fa6d2e4a` with oracle `28FF1FEF...36E5`. The report explicitly records no product defect and therefore no product minimal repro.

- **Input:** real R6 `ts-essentials@9.4.2`, **75 files / 30,221 B** (73 `lib/**/*.ts` plus `package.json` and `tsconfig.json`). The independent pristine copy matches the source manifest row-for-row. The tracked R6 emit config and its copy/harness tsconfig all hash to `C2DF307AAFD72A8AC5B6F1A8417482F00D15AB05D4A1274C46C9C13EBB0F4354`; no initial `out` or `.tsbuildinfo` existed.
- **Command and same visible paths:** watch ran `tscs.exe --watch -p tsconfig.json`. A temporary drive mapping made the watch physical sandbox and every independent cold copy both visible as `Q:\project` with `Q:\project\out`; all outputs therefore exercised real source-map path behavior and stayed under separate physical copies. The project emits 146 `.js/.js.map` files.
- **Cold comparison:** each of the 9 mutation generations was rerun from a fresh copy with `tscs.exe -p tsconfig.json` under the same visible path. Every generation matched watch in exit code, diagnostics, output path set, and every byte; `verification/comparison.json` has `passed=true`, `cases=9`, `issues=[]`, and the tree digests below.

### Ten snapshots from nine mutation generations

Each row is a paired generation; `gen7` alone produces two Watch snapshots, giving 10 snapshot headers in total. All rows have 146 watch and 146 cold output files and `outputsIdenticalToSamePathCold=true`.

| Gen | Action | Watch snapshot(s) / emit counts | Locked unchanged | Output tree SHA-256 |
| ---: | --- | --- | ---: | --- |
| 0 | Initial | snapshot 1: `written:146,unchanged:0`, exit 0 | 0 | `DDA2C27CD15BF07B8EF1FA11C6EC89A274B1FF9E205410E8949EF08F27D65F2D` |
| 1 | Leaf edit `lib/functions/noop/index.ts` | snapshot 2: `written:2,unchanged:144`, exit 0 | 144 | `D2FB677398BC4B130478F7AB2214E78E7E8E5608FCBE9E6BF12E0571C7516569` |
| 2 | Restore pristine bytes | snapshot 3: `written:2,unchanged:144`, exit 0 | 144 | `DDA2C27CD15BF07B8EF1FA11C6EC89A274B1FF9E205410E8949EF08F27D65F2D` |
| 3 | Single same-volume atomic replace | snapshot 4: `written:2,unchanged:144`, exit 0 | 144 | `5165F852D459D0B555BA8A03A38E15151B5AFF28B65335247E94A14152BD371E` |
| 4 | Invalid syntax `const broken = ;` | snapshot 5: exit 2, 1 diagnostic, `written:2,unchanged:144` | 144 | `4BE0BACB3F614F51FD6F844A087309733F44CF372AA6E62303B210136C16ACC7` |
| 5 | Restore after invalid syntax | snapshot 6: `written:2,unchanged:144`, exit 0 | 144 | `DDA2C27CD15BF07B8EF1FA11C6EC89A274B1FF9E205410E8949EF08F27D65F2D` |
| 6 | Same-byte in-place rewrite | snapshot 7: `written:0,unchanged:146`, exit 0 | 146 | `DDA2C27CD15BF07B8EF1FA11C6EC89A274B1FF9E205410E8949EF08F27D65F2D` |
| 7 | Six rapid atomic replacements (18 ms apart) | snapshot 8: `written:2,unchanged:144`; snapshot 9: `written:0,unchanged:146`, exit 0 | 144 | `2B811096E6F1F154C808251CA1F792B95C34CDE6250B298E306D400F326814BC` |
| 8 | Final restore | snapshot 10: `written:2,unchanged:144`, exit 0 | 144 | `DDA2C27CD15BF07B8EF1FA11C6EC89A274B1FF9E205410E8949EF08F27D65F2D` |

### Stable tail event, unchanged-byte locks, and cleanup

- **Stable tail event:** the six `gen7` replacements all occurred inside the 150 ms debounce window. Watch emitted two clean snapshots: snapshot 8 wrote the 2 changed leaf outputs (`written:2,unchanged:144`), then a deferred source event produced snapshot 9 with `written:0,unchanged:146`. The final marker `emitreal-rapid-final` is present in emitted JS and matches the same-path cold tree. The 1.2 s quiet tail kept the snapshot count at 10. This exact two-snapshot tail appeared in retained calibration runs `r02`, `r03`, and final `r04`; it is a stable deferred-tail event, not change loss or a defect.
- **Unchanged-byte proof:** for leaf edit, restore, invalid recovery, burst, and final restore, the harness held `FileShare.Read` locks on the 144 unchanged outputs; for same-byte rewrite it locked all 146. During every lock interval, output lengths, SHA-256, NTFS file index, and last-write ticks stayed unchanged, all watch exits were 0 (or the expected exit 2 for invalid syntax), and no TS5033 occurred. `gen6` explicitly reported `written:0,unchanged:146` with no subsequent snapshot.
- **Invalid syntax:** only generation 4 reported `lib/functions/noop/index.ts(2,18): error TS1109: Expression expected.`, exit 2, and one diagnostic; it still matched cold output byte-for-byte and the next recovery generation returned to exit 0 and the initial tree digest.
- **Ctrl+C and final state:** the attached Ctrl+C exited 0, printed `=== watch stopped snapshots=10 ===`, left stderr at 0 bytes and 0 direct children, and retained the 10 snapshots after the quiet tail. The temporary drive mapping was removed; the final live sandbox has exactly 221 files (75 source + 146 outputs), no temp files, no `.tsbuildinfo`, and empty staging. Final `lib/functions/noop/index.ts` and `out` match the pristine/initial baseline.

### Calibration rounds and retained failures

- **Initial fixture setup failure:** the ignored `emitReal/summary.json` records a **FAIL** before the CLI started: PowerShell `Measure-Object -Property length` failed on an ordered dictionary while preparing provenance. The CLI was never launched; this record is retained and contributes no product result.
- **`r02`:** **FAIL** in the probe, not in the CLI. The product completed through the rapid atomic burst, but the old probe required exactly one snapshot for that burst and aborted when the legitimate delayed tail produced snapshot 8 (`written:2,unchanged:144`) plus snapshot 9 (`written:0,unchanged:146`). Raw `r02/outputs/watch-run/probe-result.json` is retained (SHA-256 `35F8499E484C1D38C0DA25BC945C5531161853EAD0902EBFB0B12A39CD48DF03`).
- **`r03` / `r03-verify`:** the corrected probe completed the full run and cold baselines, but the old verifier hit PowerShell empty/singleton-array `Count`, `gen6` allowed-change-set, and burst-header-variable errors. Raw `r03` is retained. `r03-verify/` re-ran the corrected verifier over the retained copy and logged `VERIFY_PASS cases=9 issues=0`; this isolates the verifier defect separately from product behavior.
- **`r04`:** the final authoritative full rerun used the same corrected runner/probe/verifier scripts; it is the only accepted Watch result, with 9 paired generations / 10 snapshots, identical cold outputs, clean Ctrl+C/model cleanup, and `VERIFY_PASS cases=9 issues=0`. Scripts are `Invoke-EmitReal.ps1` `CBC34F81619137423723AC2182BA6828B1536950FFF831616EBD0268365BA500`, `Verify-EmitReal.ps1` `7063A4B5D0202D6F84523B2E262CC07A681C76714D57AED1141B9DB8FE023E5B`, and `EmitRealProbe.cs` `C77BF95BA7B95A6AB47F3B791B53C6CC1BBA151E6308A0409923650103863FC7`.

The Watch boundary is Windows x64 Native AOT direct-process functional validation only: no performance claim, no full xUnit, no product build or source change, and no defect claim/minimal repro. The nine-generation input covers leaf edit, restore, atomic replace, invalid syntax/recovery, same-byte rewrite, six-replacement burst, and final restore, but not arbitrary project graphs or non-Windows filesystems.

## Evidence hashes and integrity

All key files below were rehashed read-only. Full manifests were replayed without modifying them:

- `editorPair`: **3,861/3,861** files matched, 0 missing/mismatched.
- `editorBalance`: **2,987/2,987** files matched, 0 missing/mismatched.
- `lspUtf`: **r1 1,509/1,509**, **r2 1,509/1,509**, **r3 1,509/1,509** matched.

| Evidence | SHA-256 |
| --- | --- |
| Shared oracle `tsgo.exe` | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` |
| editorPair `report.md` | `71AC76FA27826708358A3BAF11B3E22F98A9FD271117B259A604ECA022381A32` |
| editorPair preregistration / payload / raw results | `E70822AC1DDD02C0DB125931F26BEC2E6468E76B71E070C40056A9CCAC787F11` / `8CAA7A350EAE15E1A11BF379C20690AC3BACF38C4287D85A22DD0010CE0D4FF2` / `9CC56D0E037C2F361832C4CD741585AF4AA1E25E5D4C5C289986D164771F5997` |
| editorPair primary latency / noise boundary | `C0B302F4688FC821D80AA08BA49FD49A1A3B9A67AF95EC19F461C115F5354EB1` / `134173FF2120AACB8592384DB2D26B769BFADA52663C99FA4C735A59E1BB9352` |
| editorPair semantic / telemetry / residual audits | `8A96F87F2FF76B11B5C58C588205817A03145056F9EFCEFDDCFEE3185A8F9D46` / `E442DF9BA6378A7C71AA7313A9A26B58203E136BFFADBD0D2112E68E52D52E34` / `DCD19A0C4D7E2DFA69B058516A9801458340B7F8365C0F1B5BD4B0ABB93CC76E` |
| editorPair armNight11 / armNight12 summaries | `D6B32CF295D842B30D37D0A54C07B223D34BCFC070986D7A1ADD6B6C9A9B2DA7` / `767F369B9AA9946B00D2D606B20D3246374360FA3BAE4DF2E7E7142E3C957AC0` |
| editorBalance `report.md` | `496EFF23E3BBE973633A42BF4DD04EAF965BDA1F5005D4E059930096D4C381D6` |
| editorBalance attempt01 failed result | `812D334F018670506FAC225FCCE857BFFE9224C978B3F7CA91D9619FBC5EDC6D` |
| editorBalance attempt02 prereg / payload / raw results | `9FF43321F7FF460472021E7909C331D5167B707D827ED8244B732679B357EF33` / `9C25F4410946EC95435C646B57739060CDE0A0B8BDA71A0B7E3BA8646B7FC80B` / `533C8C6809035A4CA8D2BF57DA62FB0E822395B082BD9942534458C84AC549CF` |
| editorBalance per-arm / paired metrics | `E6C695E32D650B3824C17EC0F498E1F465FD1EBC5BF75619D3E03A27ABC6219E` / `187F3E974A22401181695E63471CD65FC09E4E8DFB7A5600510338037E8640CE` |
| editorBalance semantic / telemetry / residual / comparison | `2338510B6CB73A8DBE57CE81B6F8BFE685F9FD67B04442DD2EE67307EA328040` / `E0E84E57353B1D0E7A870DE6DACFCCCCFB98811BEA322E5F8DEEA4224108DD25` / `1BDF14DEF4947DA12E70C5075CA75D0D660253699D7E21BB2DE20F97BEB796E5` / `5AFEB1123DFAB20AC42A508AEA30A1FDEC0655DD653FE0BA4C3C3CE52DAF6992` |
| lspUtf r1 / r2 / r3 summaries | `7811BE7B05AD4C1D5C63782E2E20EB7D4E370428046037B348729C714D17466B` / `D1BC665872FFD254B96EE035F5D24EC1301592F762C21476F5B8B4A2831E2A8D` / `81F93EFEBA80D19D4C6810DECCEA4E1C732C1B072952D744EC9BA2CB1478A4A5` |
| lspUtf r1 / r2 / r3 Hono plans | `1E987BF18DC11C4B46D97320537E1CCAE03F8869FD2CB1B7B4E0B6214655E29D` / `17F08B7CD8745E4199B7E3A23BE0BE937CD84BC62FA7048809AFCAF7573F6BB7` / `67932EF13C59476B02ABB36F081EA8023C161E985661869F94FA6D85BDB74F1E` |
| lspUtf probe source / models / project | `620FC2291E4FCDB50757DEA8759F8D3B8A414026460E14E40C6DD5B9480BA6BB` / `F001DB566D13ABF62A469ED059ED913C27BB31C1F5B9021B876467C9E55D11D9` / `DA9CE0CC8B0CC4257DCE96D28A7757B3A09EF03AAE89952BDD6B5F23D685A608` |
| emitReal r04 `README.md` / `summary.json` / `final-audit.json` | `C78EAA9F58AEAA8328BD68CEC3BF82383F45A0B62FE5F76A876F752F57041A70` / `3917D3D2B9EE19FB2517075D50332F0F384BB0DFD3D3AAF3014C91F18B897466` / `5DC86F53DD38A8CD8D7813A997E7600E85D487A16B1F6371EDF3D9621A94A0D3` |
| emitReal r04 comparison / provenance / probe-result | `764EB594D3D2855313FFE89AB77A5D822F78399DEF597809E56F318E9A3639F6` / `4B4077CA0F3E72967F07077F9B14684EBBE67F8AFFF9DB31A1CF65A1AF31E357` / `FC9B6FCB34EA287F8A6CAF75FFBA00A294E4DC96C42C24FF1914EEBC575D82DF` |
| emitReal r04 stdout / stderr / cold summary | `F51A63B21A85AFA2F4B738B7A4C048DB6D8D3B6BCDC60B971C59120D8B9E4ECC` / `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855` / `741E373B7694D4E48E267182AEF47A68ADAE6913A63313DFC5A9277D7D4BC48B` |
| emitReal calibration summaries / verify log | root `502229A6A9EEEA8B0547B50CE0D653ADF68A03876A6308F836FB88AE66FBA5B5`; r02 `311A6CD4A13AF6AA4BB5FE169143178728DC0B0A501079A5E9F94661393A4C02`; r03 `B8ECBC0EBBC2E488DCEBEF440F5CB14842D749AF4C7F8AC015234A68CB9B700E`; r03-verify `9F272F8446C911A85ACDF26BC237EA9E6184FF3EAB61289A3A10563024F98545`; verify log `E3275FB69BFD6A177D955B088D60FD72468838BEE39ED71661014F63C48D31D1` |

## Remaining limits and disposition

- No speed conclusion is recorded. `editorPair` is one fixed-order two-arm run with visible non-target and Go-control drift; `editorBalance` is one fixed `ABBA BAAB` eight-arm descriptive repeat with only four adjacent pairs and no pooled CI or significance claim. Results are limited to the 5950X single host, default two-module CoreCLR LSP fixture, fixed Go, and the stated candidate binaries.
- Real checker skip/local reuse was not exercised in either editor experiment (`localReuseApplied=false`, `skipped=0`). AOT LSP, formal CLI, emit, other fixtures/hosts, and profiling are outside scope.
- `editorBalance` attempt01 contributes zero samples; only attempt02 is formal sampling. The overwritten variant-keyed auxiliary invocation/residual files are a documented evidence-coverage limit, even though unique-runId arm artifacts and 16 server-exit records are complete.
- `lspUtf` final r3 passes 829/829 on its probe-defined UTF-16 scenario, but r1 (816/828) and r2 (828/829) remain preserved and show that the literal-versus-identifier span expectation was itself a counterexample. The final probe expectation is corrected; no product fix is claimed, Go was not executed as an oracle, and no broader Unicode or performance conclusion follows.
- `emitReal r04` is a functional Windows x64 Native AOT default Watch verification only. Its stable tail event (snapshots 8+9 after six rapid replacements), unchanged-file locks, cold output parity, and clean Ctrl+C are not performance evidence; `r02`, `r03`, and the initial setup failure remain retained calibration records and are not counted as product failures.
- This workstream adds no source, test, old-evidence, or machine-identity change; it records only the verified evidence and limitations above.
