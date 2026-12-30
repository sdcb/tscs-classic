# Experiment 0130: night12 reportLate — adjacent warm rerun, bounded long-lived memory, and real Hono API/CLI/process evidence

Date: 2026-12-31 (Asia/Shanghai), night 1231 / reportLate

- Night12 migration: source reportLate evidence rollup renumbered from 0122 to 0130; cited sibling evidence remains read-only; no product or test change; combined acceptance is Experiment 0134.
- Status: **Docs-only evidence rollup. PASS for every cited evidence stream.** No product source, tracked test, version, deployment configuration, or existing experiment/evidence file was changed; the only repository edits are this document and the requested index entry.
- Provenance: fixed Go checkout `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe`, 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Base and edits: clean `night/n31-reportLate` at `dd1150cceb09bc1b493d6a9d9a1cffaaab901513`. This task added only this document and its `docs/history/index.md` entry. It ran no build, test, profiling, network access, full xUnit, commit, push, release, version/deployment edit, cleanup/deletion, subagent, cross-thread message, or goal.
- Numbering: the source report used `0122` to avoid the concurrent `0121` already present in its shared Git object graph; night12 migrated it as Experiment 0130 without copying the conflicting number. No other branch or worktree was modified.
- Evidence sources were read only from `C:/Users/sdfly/tscs-workspaces/n31-warmBefore/artifacts/night/warmBefore/`, `n31-warmAfter/artifacts/night/warmAfter/`, `n31-memPost/artifacts/night/memPost/`, `n31-watchReal/artifacts/night/watchReal/`, `n31-r6Fuzz/artifacts/night/r6Fuzz/`, and — only after it finished — `n31-lspReal/artifacts/night/lspReal/`. Key files were rehashed read-only for this rollup; each source retains its own full manifest and retained-failure record.

## Host identity and descriptive boundary

The shared benchmark host is labelled **computer name `3800X`** in the `warmBefore`/`warmAfter` prechecks and run manifests (`zhoujie@192.168.1.4`). This label is not a Ryzen 7 3800X CPU model. The hardware naming correction already recorded in [Experiment 0116](0116-night8-evidence-rollup-hono-pairing.md) identifies the actual CPU as **AMD Ryzen 9 5950X 16-Core Processor, 16 cores / 32 logical processors**. The `warmAfter` run manifest corroborates a 32-logical-processor host (`AMD64 Family 25 Model 33 Stepping 0`, `Microsoft Windows 10.0.26100` x64, `.NET 11.0.0`, China Standard Time). All statements below about the `3800X` host therefore refer to this host name, whose actual CPU is the Ryzen 9 5950X.

Every number here is a **single-host descriptive observation**. The warm comparison is one formal `100+3` run per side, not repeated, randomized, confidence-bounded, or threshold-gated; the memory stream is a 320-round diagnostic probe on one two-module fixture; the Hono API, CLI, and LSP streams are functional checks on separate fixed commits. None supports a cross-host, cross-CPU, all-trajectory, or release-wide causal claim. In particular, the same-round Go working-set drift (+11.5987% before and +12.3251% after on the `warmAfter` run) shows why small resource deltas cannot be treated as precise causal effects.

## Independent evidence snapshots

| Stream | Read-only sibling evidence | Fixed source snapshot | Executable / build identity | Result |
| --- | --- | --- | --- | --- |
| Adjacent baseline | `../n31-warmBefore/artifacts/night/warmBefore/` | HEAD `91a8efb302fcbc225a5a1c489632d73047d66b7e`; last product source `1479a1324c15fed4552090b414030b52cfc8d085` | Release `tscs-lsp`, Core DLL `F8ADC56F0C69F36B05ED38C6D54DA65B0BCF281AD6B88859DA50BED7923BE55C` | 100+3 PASS |
| Adjacent candidate | `../n31-warmAfter/artifacts/night/warmAfter/` | HEAD `dd1150cceb09bc1b493d6a9d9a1cffaaab901513`; code pin `1dc4dfaec2148e9cb64913efd55a38adb1d72c05` | Release `tscs-lsp` `5C37CBCE89B3F3AD230E7EC2BBB803E26338C34980DF7BCB8C5CDCC87D69C4FA`; Core DLL `0F7B089B9B66299B77F901E67A4BC2DD6150906CE7002E1D45B2F45DCD94F938` | 100+3 PASS |
| Long-lived memory | `../n31-memPost/artifacts/night/memPost/` | HEAD `dd1150cceb09bc1b493d6a9d9a1cffaaab901513` | Rebuilt Release `tscs-lsp.dll` `6F7BE6F2F417CF790442C6253B45E1461FB380219E4E21956785554A36593EE7`; Core DLL `FC8DF936E7D6257A1F98C08A832F81ACC8662656FDD4FB836D1D7A0F1B659A6F` | Both 320+3 arms PASS |
| Real Hono API | `../n31-r6Fuzz/artifacts/night/r6Fuzz/` | `518420fd4973c126dca95be672d9edc11216fbfa` | `semantic-local` acceptance probe, single-node Release build | v3 17/17 PASS; v1/v2 retained |
| Real Hono CLI Watch | `../n31-watchReal/artifacts/night/watchReal/` | `c70ed73bcf3fff333f75234ebb4d9b0b931c2d2a` | Windows x64 Native AOT `tscs.exe` `5A1962481336FBC5817671411626E7436CF78FE30052D34F9ECE9ABFE291CF8F`, 19,583,488 B | 4 generations PASS |
| Real Hono stdio LSP | `../n31-lspReal/artifacts/night/lspReal/` | `91a8efb302fcbc225a5a1c489632d73047d66b7e` | Release `tscs-lsp.exe` `1BB8528BEA0A81882B1A105776C78DBA439DDE35A5AD9AC67BDE39835D84F312`; DLL `0B18313D09421EAB59BA60F7BDAEAFE8DCC64916618629CC0EF30EEC867DD6A7` | verified 712/712 PASS |

The API, CLI, and LSP checks are independent functional evidence at different commits and on different execution surfaces; they do not compose into a single all-surfaces night9 gate. The memory probe and warm rerun do use the final night9 source pin, each with its own fresh build.

## Adjacent WarmLab comparison (`warmBefore` → `warmAfter`)

Both runs used the default two-module WarmLab scenario, 3 warmups + 100 measured rounds, one persistent PID per server, `--incremental-local`, `tscs-first`, 15,000 ms timeout, quiet serial execution, and the same 21-file fixture (21/21 SHA-256 identical). Both reported `syncKind=2` incremental sync, tscs push vs Go pull, 2,066 diagnostic pushes/requests, 0 critical differences, 929 informational presentation/transport differences, 0 timeouts/server errors, and 103/103 health checks. PIDs were 9440/10016 (tscs/Go) and 1932/14664 respectively. All 1,034 checker telemetry lines parsed; `checked=2,068`, `skipped=0`, `entries=1,965`, and `localReuseApplied=false` in all 1,034 lines, with identical Baseline/FullRebuild and fallback counts in both runs. The warm fixture therefore did not exercise a real checker skip; the latency change cannot be attributed to skip/fallback counts.

Latencies are nearest-rank milliseconds; deltas are `warmAfter` vs `warmBefore`.

| Operation (n) | warmBefore tscs P50 / P95 / P99 | warmAfter tscs P50 / P95 / P99 | Delta P50 / P95 / P99 | warmAfter Go P50 | tscs/Go P50 before → after |
| --- | --- | --- | --- | ---: | --- |
| `round.total` (100) | 45.7701 / 54.6633 / 58.3839 | **43.3747 / 48.7389 / 55.8496** | −5.23% / −10.84% / −4.34% | 18.3029 | 2.4888× → 2.3698× |
| `edit.diagnostics` (900) | 3.5883 / 4.5339 / 5.6531 | 3.6568 / 4.3289 / 5.2666 | +1.91% / −4.52% / −6.84% | 1.3022 | 2.7604× → 2.8082× |
| `edit.changeWrite` (1,000) | 0.0470 / 0.0729 / 0.0842 | 0.0452 / 0.0686 / 0.0840 | −3.83% / −5.90% / −0.24% | 0.0188 | 2.5000× → 2.4043× |
| `diagnostics.observe` (1,800) | 3.4689 / 4.3813 / 5.2384 | 3.5422 / 4.1857 / 5.0205 | +2.11% / −4.46% / −4.16% | 1.1783 | 2.9482× → 3.0062× |
| `health.process` (100) | 0.9601 / 1.3151 / 1.4858 | 0.8444 / 1.1982 / 1.3543 | −12.05% / −8.89% / −8.85% | 0.7512 | 1.2858× → 1.1241× |
| `query.definition` (100) | 1.1597 / 1.5230 / 2.1951 | 1.1857 / 1.4382 / 1.5898 | +2.24% / −5.57% / −27.58% | 0.4246 | 2.6043× → 2.7925× |
| `query.completion` (100) | 6.2456 / 7.0528 / 7.6629 | **3.3868 / 3.7300 / 3.9316** | **−45.77% / −47.11% / −48.69%** | 0.8966 | **6.7776× → 3.7774×** |
| `query.signatureHelp` (200) | 1.0770 / 1.4069 / 1.9235 | 1.1217 / 1.3892 / 1.7598 | +4.15% / −1.26% / −8.51% | 0.4938 | 2.2115× → 2.2716× |
| `query.hover` (100) | 1.0762 / 1.4180 / 1.7908 | 1.1055 / 1.5011 / 2.2890 | +2.72% / +5.86% / +27.82% | 0.5240 | 2.1052× → 2.1097× |

The completion distribution moved down by roughly half in this single adjacent run, and `round.total` P50/P95/P99 also improved. Other operations were mixed: diagnostics P50 rose while its tail fell, and hover P99 rose +27.82%. The result is evidence of a real descriptive adjacent change, not a universal query speedup or a formal performance claim.

Resource and post-timing GC observations were also close:

| tscs resource | warmBefore | warmAfter | Change |
| --- | ---: | ---: | ---: |
| After-init WS / private (MiB) | 28.6445 / 7.8047 | 28.6211 / 7.5938 | −0.08% / −2.70% |
| First → last measured WS (MiB) | 86.8008 → 89.8008 | 86.9570 → 89.4414 | endpoint drift +2.8570% (was +3.4562%) |
| First → last measured private (MiB) | 46.0625 → 43.8281 | 46.2305 → 43.6562 | endpoint drift −5.5682% (was −4.8507%) |
| Measured peak WS (MiB) | 94.4570 | 94.0430 | −0.44% |
| Threads / handles | 14 → 14 / 252 → 253 | 14 → 14 / 253 → 253 | stable |
| CPU after timing (ms) | 5,765.625 | 5,750.000 | −0.27% |
| Post-timing GC heap bytes / objects | 3,752,243 / 24,735 | 3,706,553 / 24,359 | −45,690 B / −376 objects |
| `.gcdump` bytes | 741,877 | 735,631 | −6,246 B |
| `ClassSymbolsBySource` / `OptionalPropertyUndefinedCacheSlot` CWT containers | 268 / 268 | 253 / 253 | −15 each |

Neither tscs GC snapshot listed standalone Checker, DiagnosticBag, or SemanticProgramContext rows, and active session object counts stayed constant. Single post-timing snapshots are consistent with bounded state but do not prove steady-state leak absence by themselves.

## Long-lived memory boundedness (`memPost`)

Two real `tscs-lsp.exe --incremental-local` arms ran 320 measured + 3 warmup rounds in one persistent PID each: syntax error followed immediately by completion (PID 4592) and a diagnostics-only control (PID 33708). Each round applied two UTF-16 range `didChange` edits (`account.name;` → `account.;` TS1003, then restore): 646 edits, 2 `didOpen`, 0 `didClose`. The completion arm sent 323 completions, each immediately after its `didChange` (0 violations) and before waiting for diagnostics; the control sent 0 completions. Both passed 648/648 strict 17-field telemetry checks, 323/323 health checks, 0 critical differentials, 325 informational differences, 0 server errors/timeouts, and single-process reuse/graceful exit.

Each arm took four consecutive forced-GC `dotnet-gcdump collect/report` passes at eight checkpoints plus one built-in final probe (66 live heapstats total). Pass-1 application CWT shells peaked at 400 and pass-2 at 200 while weak-table dependencies drained; at every pass 3/4 and final probe all four application CWT types were 0, while the 10 framework weak-table shells remained constant. Across all 66 live heapstats, `SemanticProgramContext`, `Checker`, `DiagnosticBag`, `ProjectAnalysis`, `SemanticQueryIndex`, `SemanticQueryRecorder`, `SemanticQueryFact`, and `SemanticQueryMemberCompletion` had maximum count 0. `ProjectSession=1`, `ProjectSnapshot=1`, and `SemanticIncrementalGeneration=1` stayed constant; `SourceFileSyntax=2`, `SourceText=2`, and `SemanticDiagnosticCacheEntry=2` matched the two-file fixture.

Steady-state pass-4 heap (bytes) did not grow monotonically:

| Measured round | Completion pass 4 | Diagnostics-only pass 4 |
| ---: | ---: | ---: |
| 0 | 2,764,330 | 2,227,082 |
| 50 | 2,820,526 | 2,317,694 |
| 100 | 2,869,798 | 2,318,090 |
| 200 | 2,869,838 | 2,318,130 |
| 300 | 2,542,982 | 2,318,130 |
| 320 | **2,542,982** | **2,040,474** |

From measured round 100 to 320 the completion arm changed −326,816 B / −22 objects and the diagnostics arm −277,616 B / −20 objects. The completion arm's final steady heap was 2,542,982 B / 15,154 objects; the control was 2,040,474 B / 12,862 objects. At round 320 each pass-4 result exactly matched its subsequent built-in final probe. The final completion-minus-control difference was +502,508 B / +2,292 objects, but old-generation Checker, ProjectAnalysis, SemanticQueryIndex, and application CWT counts were all 0; the largest named deltas were `DiagnosticMessageTemplate[]` +51,144 B and `Int32[]` +49,152 B. That is consistent with a bounded one-time completion-path working set on this fixture, not per-round retention, over the tested 320 rounds.

Boundary: this proves bounded behavior only for this two-module syntax-error/completion journey and 320 rounds. `dotnet-gcdump report` is a type table rather than a full object graph; the +0.50 MB completion working-set composition has only leading type attribution, no root-path attribution, and the probe does not cover emit, other fixtures, longer sessions, or festB's type-fest recursion path.

## Real Hono multi-generation results

### API-level semantic acceptance (`r6Fuzz`)

At fixed commit `518420fd4973c126dca95be672d9edc11216fbfa`, the `semantic-local` probe replayed a 16-step / 17-generation cumulative sequence over a read-only real Hono project (161-file input aggregate SHA-256 `B6618CAD2AED34264EFDEC1E489D69104EBC0AF50A78E6CC1815480BD01348DB`, unchanged before/after; sequence SHA-256 `6805A77E25CEDA24EC80264242A24AC2FF51C3F4C8AE7561502E86ED90C6F2DD`). Each generation compared a warm `SemanticIncrementalSession` with a fresh cold `ProjectSnapshot` for normalized diagnostic content/order, the complete `LoadedLibraryFiles` array order, and actual checker callbacks against session counters. Final v3 passed **17/17** with 0 acceptance differences, 0 generation errors, and 4/4 cancellation checks.

The sequence genuinely exercised two independent real source leaves and cumulative local reuse: generations 1/2/3/16 checked/skipped `19/247`, `2/264`, `19/247`, `2/267`, with warm actual callbacks `19/42/61`, `2/29/31`, `19/42/61`, `2/29/31` vs cold `157/47/204` or `159/47/206`; session stats and actual callbacks matched every time. It also covered:

- new `.d.ts`/shared/reexport files (generations 4–7) force FullRebuild with diagnostics 53 → 55 → 53; a reexport rename break/repair (generations 8–9) stays active Incremental without local reuse with diagnostics 53 → 54 → 53;
- a real `reference lib="webworker.importscripts"` closure with 47 → 48 → 47 libraries, the added library at cold/warm index 46, and callbacks `159/47/206 → 159/48/207 → 159/47/206`;
- source `reference types="node"` making the session ineligible (`GraphCaptureUnsupported`), then `SessionIneligible` recovery to eligible;
- a real syntax error changing diagnostics 53 → 6 → 53 and libraries 47 → 11 → 47, then another active local-reuse generation on recovery.

Four cancellations succeeded at semantic checkpoints 3/3/5/3: mid-update throws `OperationCanceledException`, the prior generation diagnostics/library sequence remains intact, syntax cache does not leak, a pre-cancelled token runs 0 callbacks, and retry passes full cold/warm acceptance. Two retained rounds are part of the evidence: v1 failed input calibration because LF edits did not match CRLF source; v2 passed the probe but failed the coverage audit because its edits did not exercise local reuse or query the added library. Final v3 fixes coverage without hiding those failures.

Boundary: diagnostics-only in-process API acceptance, no emit, CLI Watch, LSP transport, full xUnit, or timing claim; Hono's pre-existing 53 diagnostics remain and source directives/global changes still take conservative fallbacks by design.

### Real CLI Watch process (`watchReal`)

At `c70ed73bcf3fff333f75234ebb4d9b0b931c2d2a`, the Windows x64 Native AOT `tscs.exe` (`5A196248...CF8F`, 19,583,488 B) ran `--watch --noEmit --incremental-local -p tsconfig.json` over an independent 281-file / 3,553,556 B real Hono copy. Four snapshots each matched a fresh default cold CLI run by full diagnostic block and by ordered file/line/column/severity/code/message comparison:

| Snapshot | Edit | Decision; checked / skipped / entries | Local reuse | Watch / cold diagnostics |
| ---: | --- | --- | --- | ---: |
| 1 | Initial | Baseline; 266 / 0 / 204 | false | 53 / 53 |
| 2 | Stable export body | Incremental; 1 / 265 / 12 | true | 53 / 53 |
| 3 | Export API `boolean → string` | Incremental; 156 / 110 / 203 | false | 54 / 54 |
| 4 | Restore `string → boolean` | Incremental; 156 / 110 / 203 | false | 53 / 53 |

All four generations reported `fallbacks=none` and `planFallbacks=CycleDetected:2`. Snapshot 3 added exactly `src/middleware/logger/index.ts(78,46): error TS2345: Argument of type 'string' is not assignable to parameter of type 'boolean'.`; snapshot 4 restored the exact initial 53-diagnostic set. The workspace kept exactly 281 file paths at every stage, never created `out/`, `.tsbuildinfo`, or TS5096, and stayed quiescent after recovery. A real attached-console Ctrl+C probe attached, signaled, and exited with code 2 — matching the last snapshot's diagnostic exit — printed `=== watch stopped snapshots=4 ===`, and left stderr empty. Restored logical text matches pristine; raw bytes differ only because the joinedC restore payload uses LF while pristine `color.ts` uses CRLF.

Retained attempts were not erased: input provenance preparation initially hit a PowerShell `Measure-Object length` error after copying; the first cold baseline stopped on a raw-byte expectation at restore; and a decorative cold-result boolean was miswritten and independently checked. The accepted `cold-final` set passed, while old attempts remain unchanged.

Boundary: Windows x64 AOT functional process test only, at `c70ed73` rather than night9; no performance claim, and Hono's 53 residual diagnostics are not cleared by this test.

### Real stdio LSP process (`lspReal`)

At `91a8efb302fcbc225a5a1c489632d73047d66b7e`, one long-lived real `tscs-lsp.exe --incremental-local` process (PID 27608) and four independent fresh default `tscs-lsp.exe` cold processes (PIDs 12484/37200/2780/27692) ran over byte-identical 281-file / 3,553,556 B Hono copies (canonical tree SHA-256 `8D51C5A5D5291D1DBF0911D09757D0D3CD729B56B632F1328B92E684BCD98747`, also matching `watchReal`). Warm traffic used real UTF-16 range `textDocument/didChange` edits, never whole-document replacement: generation 1 `27:2–27:19` (17 UTF-16 units), generation 2 `12:13–30:13` (446), generation 3 `12:13–30:15` (450) on `src/utils/color.ts`. Final verified acceptance was **712/712 checks** with an empty failure list.

Project diagnostics were 53/53/54/53 and matched cold client-effective state in every generation; the edited `color.ts` itself stayed 0/0/0/0. Warm publish documents were 33/33/34/34 (32/32/33/32 with diagnostics). On recovery, warm published one extra document — an empty clearing notification for `src/middleware/logger/index.ts` containing the removed TS2345 — while cold omitted that now-empty document (33 documents); comparing client-effective state (omitted = empty) yielded 0 effective differences. The 4 telemetry lines matched all 17 reference fields: `Baseline,Incremental×3`; checked/skipped/entries `266/0/204`, `1/265/12`, `156/110/203`, `156/110/203`; `localReuseApplied=false,true,false,false`; `planFallbacks=CycleDetected:2`, `fallbacks=none`, `recovery=None`. All five processes exited 0, Windows Job active-process counts were 0, PIDs were absent, all disk workspaces were unchanged with no `out/` or `.tsbuildinfo`, no quiet-tail traffic appeared, and the overlay returned to pristine `color.ts` SHA-256 `12355641C8BFBA4A65FDCBD1B6EB8B7F316C1702C7C160766D2A7D3320592A76`.

Calibration and rejection rounds are preserved: a 20:48:12 precheck fatal (`CF89B586...6A83`) wrongly expected all five reference steps to target `color.ts`; an early unsummarized run mishandled cold generation count; `final/summary.json` (`E29B488D...6B70`) passed 711/712 but falsely treated Hono's pre-existing other TS2345 as recovery residue; `accepted/summary.json` (`2D8A291A...0B0B`) scored 710/712 solely because prior summaries had been written at the repository root and made the tree dirty. Those summary files were moved byte-identically under ignored evidence roots, the worktree was restored clean, and the new `verified/summary.json` passed 712/712.

Boundary: Windows x64 CoreCLR functional/protocol checks over four generations, no latency claim. Cold baselines are independent default `tscs-lsp` full compiles, not Go diagnostics; fixed Go is pinned and hash-verified but not executed for this baseline. `color.ts` is ASCII (882 UTF-16 code units), so surrogate pairs are not stressed. Hono's initial 53 diagnostics remain.

## Key evidence hashes

Every digest below was recomputed read-only from the cited evidence root; the stream reports contain larger per-file manifests.

| Evidence | SHA-256 |
| --- | --- |
| Shared oracle `tsgo.exe` | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` |
| warmBefore `report.md` | `AF0C4BEA3DB822EE8A2106F92B613E458B86E2A5ADEF211D03F9612A47A0E79F` |
| warmBefore results zip (2,811,748 B) | `34C8D7A81C60F8FC5F44353558E747E2C4DE9A049A780374902BBAE34CADE9FC` |
| warmBefore raw `summary.json` (221,609 B) | `5D78E1393B429DA66EC9614437CD3CEAAA2B3997F873CCFE3DCB0A0FFB11AF04` |
| warmAfter `report.md` | `2AD608D89DEFCBAE8F990BD93DB266D1B2956E0D5F54331782C17BBEC2DF095A` |
| warmAfter results zip (2,806,152 B) | `1BCE9D578D204DC2397BDF38659451B4763F73B09DA8BE112E14EFCA7804EDBF` |
| warmAfter raw `summary.json` (218,631 B) | `07AE98A6FC6E86444DAD394A6CD8CFB78604E9792E770A7BC7F541C1E5A29D44` |
| warmAfter `comparison-warmbefore-go.json` | `45C0BEBC6E481C4B299E41202870489D2DE0A5747C101E3D1A7AFD69BDF91049` |
| warmAfter `warmafter-metrics.json` | `D1A56B00EC08E3FDF7A217059BD1F2D5AD4D5F1F9EA742313DF8A4875C8D0568` |
| memPost `report.md` | `3B5E231707408C5D472E3A27B8EC4234642F58902F9F0C256CB8979E24BD2390` |
| memPost completion `summary.json` | `0359165B2D9754EFF3ED42F32A6CC9F35A598B513C6ECFF28755F00EF801DA25` |
| memPost diagnostics `summary.json` | `2F33F3DE508566437FA871BEB6A763473FC4098337AD51CEF9485FD2DFB2F0FB` |
| memPost `analysis.json` | `0DDF35F33F582FE43ACB25411BBF5A08740076430FE2F25CAA012E0FA326C921` |
| memPost `protocol-checks.json` | `F5814F526D3C4A2521A651407816D1DF8E6F5BD29754356B57816BAB1F2934CC` |
| memPost round-0323 pass-4 heapstats | `DE721F118DC9349F86774D0DF65642257837419BE2A6F7ED8A0F7967C23FFA29` / `6E75C7B41ACE0D725FF22A023FDD959D2A4EEBDA9745F79E7701591379E7016C` |
| watchReal `README.md` | `75BDEE3D846F95407840B73EFFA91C1FE7C4FD8D475367B42BD5626875524FDC` |
| watchReal `summary.json` | `F9F17BBE84B8629D39F69E31A896E71B0D2DA0739B922F31226988A4171F21F5` |
| watchReal `comparison.json` | `8A12C5E355CD0C935891F5F71BFFEEAED2F6E57C65B273FDD34DD3F78E342A49` |
| watchReal `final-audit.json` | `6F5610DFCCDD24905286A81BA55C5415A408FAB92C3C7901EFBBAEFCE6655D06` |
| watchReal AOT `tscs.exe` | `5A1962481336FBC5817671411626E7436CF78FE30052D34F9ECE9ABFE291CF8F` |
| r6Fuzz `REPORT.md` | `731E9EC1614F5EED35B27C727ED28BC4F472D1D30410869BCB7DE89D57C2A8AB` |
| r6Fuzz v3 `summary.md` / `summary.json` | `2949C463CA349184D0F392652AD4D1BE2CF096566F3FDB9BB07E1E485B9E90DD` / `CC43240EE468D6826532DF92E7EB2364281BC08F4B1DB16857817FC3A6953AF3` |
| r6Fuzz v3 `outputs/hono/report.json` | `DEB9905ED3F253F80B2CFE9B05288F117BDE166D5028AD0F239EF65BDC8385C4` |
| r6Fuzz sequence JSON | `6805A77E25CEDA24EC80264242A24AC2FF51C3F4C8AE7561502E86ED90C6F2DD` |
| lspReal `README.md` | `145AD10499B9409D4E6F6558CF851582A50A8715E802870719277CDA9DBD5878` |
| lspReal `verified/summary.json` | `ED3CC0D28B5AE1E6B521FF022E5E7A3C0389D20FF72F4F35654E7F945188C154` |
| lspReal `verified/baselines/comparison.json` | `069CD5B6F7C7D54676365F7D896AEB94B5039B029049F38EA7A796F15431E246` |
| lspReal warm `telemetry.json` / `process.json` | `4B0CFA6DAF13836FDA9454046786C6D8F0993EFE3AA4E8C1802210B6BD382731` / `8E774C82077DAF9EB7ABD6F06D135170E31EDBF4A914B7A4C9C07CED36AE415A` |
| lspReal retained `final` / `accepted` / precheck fatal | `E29B488D94E51D3CE9C9C330F63DAFCE2149B8C59AE908A9A23FD528894E6B70` / `2D8A291ABAE1ADF4DB73789BA1C6176F4AF57789A0E47CC47134F0F40076DB0B` / `CF89B586368E56DA05A355B2B609716A2EA969CE2F5A2368155215208F4A6A83` |

## Remaining limits and disposition

- Single-host descriptive evidence only: computer name `3800X`, actual CPU AMD Ryzen 9 5950X 16-Core Processor (16C/32T). Do not generalize these numbers to a Ryzen 7 3800X, another host, another runtime, or a release claim.
- The warm rerun shows a large completion improvement, modest mixed changes elsewhere, and a hover P99 increase. One formal 100+3 run has no confidence interval, repetition, randomization, or performance threshold; local reuse remained unexercised in that two-module fixture.
- The memory probe supports bounded state over 320 rounds on its two-module completion/diagnostics pair, with four GC passes required to reach convergence. It is not a complete root-path graph proof, a longer-session guarantee, or coverage of festB/type-fest memory behavior.
- Real Hono API, CLI, and LSP results are independent functional checks at `518420f`, `c70ed73`, and `91a8efb` respectively; only the memory probe and warm rerun use final night9 `dd1150c`/code pin `1dc4dfa`. Their combined existence is not an all-surfaces night9 regression gate. All three retain Hono's 53 baseline diagnostics.
- Retained failed or superseded rounds remain visible in source evidence (r6Fuzz v1/v2, watchReal cold/provenance corrections, lspReal 711/712, 710/712, and precheck fatal, warmBefore derived-table corrections, warmAfter payload amendment). None was edited or removed by this rollup.
- This workstream newly emits no runtime evidence, performance claim, product fix, or test result: it wrote only this historical record and the index entry.
