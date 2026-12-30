# Experiment 0129: night12 latency3 binding/JSON-RPC diagnosis and all-active prepared-graph candidate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / latency3

- Night12 migration: **Accepted product candidate — integrated as `599fb55`; combined acceptance is Experiment 0134.** Source latency3 record renumbered from 0121 to 0129; source evidence remains read-only under `../n31-latency3/artifacts/night/latency3/`; fresh night12 targeted/probe evidence is under `artifacts/night/night12/` with inputs, baselines and outputs separated.
- Historical source status: **Uncommitted narrow candidate with independent deterministic evidence; targeted gates PASS; no performance claim.** Starting worktree was clean at mainline `dd1150c` (`night/n31-latency3`). No commit, push, release, version/deployment change, network access, subagent, cross-thread message, goal, cleanup/deletion or old-evidence rewrite occurred.
- Provenance: pinned Go `C:/Users/sdfly/source/repos/typescript-go` verified read-only at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` verified read-only. Sibling trees `n31-warmAfter` and `n31-compJoin` were read-only; `n31-warmAfter` was clean at `dd1150c`, and `n31-compJoin` retained the pre-integration working-tree changes already represented by `6da1d32`.
- Starting measurements were taken from the retained read-only `../n31-warmAfter/artifacts/night/warmAfter/report.md` single 3800X run: completion P50 **3.3868 ms**, `edit.diagnostics` P50 **3.6568 ms**, `diagnostics.observe` P50 **3.5422 ms**. All 1,030 edits reported `FullRebuild`, `checked=2`, `skipped=0`, `localReuseApplied=false`. These are starting observations only; none were repeated on the shared host and no new performance claim is made.

## Diagnosis

An independent in-process two-project LSP probe was authored under `artifacts/night/latency3/inputs/LatencyStageProbe/` and uses the copied warmAfter two-module fixture with real JSON-RPC framing, in-process pipes, `incrementalDiagnostics: true`, and `--incremental-local` semantics. Inputs, baselines, generated outputs and TRX files are separated under `artifacts/night/latency3/{inputs,baselines,outputs}/`.

Final pre-change baseline `baselines/baseline-dd1150c-v4.json` (20 observations) established deterministic checkpoint counts:

| Path | `ModuleGraph` | `ModuleBind` | `BundledLibraryLoad` | `SemanticCheckEntry` | `TopLevelStatements` |
| --- | ---: | ---: | ---: | ---: | ---: |
| Normal valid edit (8 steps, each) | **16** | 28 | 10 | 2 | **0** |
| Syntax-error completion merged with diagnostics | 8 | 28 | 10 | 3 | 2 |
| Post-edit definition / signature query | 8 | 28 | 10 | 2 | 2 |
| Repeated completion on same snapshot | 0 | 0 | 0 | 0 | 0 |
| Rejected/ignored `didChange` + repeated completion | 0 | 0 | 0 | 0 | 0 |

Interpretation:

- In the two-module fixture, both modules form one weak component (`activeComponents=1`, `skippedComponents=0`). The semantic session therefore cannot skip a component: every edit and every post-edit query still creates fresh binder/checker state. The normal edit path additionally builds `ModuleGraph` twice: once for the graph-only incremental capture/planner and once inside `Compiler.CompileProject` for the all-active component.
- compJoin already removed the duplicate graph from the syntax-error query-recovery path (`8/28/10/3/2`). This path still rebuilds the binder/checker and its common cost is not avoided by prepared-graph reuse.
- Raw JSON-RPC transport is small in the local diagnostic reproduction: repeated completion has zero checkpoints and took 0.17 ms; ignored-change+repeat took 0.35 ms; invalid-range+repeat took 0.22 ms. Median client send was 0.014 ms and client JSON parse 0.011 ms. These are single-run diagnostic observations, not formal timing samples.
- Baseline normal-edit local diagnostic medians (8 steps) were: total 3.9362 ms; before first checkpoint minus client send **2.3842 ms**; first graph span 0.0880 ms; capture-to-active-plan gap 0.6374 ms; second graph span 0.0357 ms; binder span 0.1142 ms; checker span 0.2608 ms; post-last-checkpoint tail 0.2767 ms. The first-checkpoint interval includes worker wake/scheduling, project/config load, snapshot file capture and parse preparation before `ModuleGraph` emits its first checkpoint. Thus neither binder alone nor raw JSON-RPC dominates this local wall-clock split; the common semantic floor is fresh bind/check per component, while the redundant graph rebuild is the deterministic narrow waste.

## Candidate

`src/TypeScriptCS.Core/Session/IncrementalSemanticSession.cs` now reuses the same-generation unbound captured graph when all of these hold:

- `localReuse is null`;
- `graphCapture.CapturedGraph` exists;
- `compilationPaths` equals every snapshot module path; and
- every `snapshotProject.SourceFiles` entry is in `compilationPaths`.

The all-active branch calls `Compiler.CompileProjectFromPreparedGraph` with the fresh snapshot project clone and ignores query capture, matching the existing normal diagnostics compile contract. The binder, checkers, diagnostics, loaded-library attribution, semantic checkpoint accounting and snapshot ownership are still created fresh. Only `ModuleGraph.Build` is removed. All parse-error/query-capture, selective local reuse, fallback, cancellation and ownership paths remain unchanged. Provenance is recorded in source as extension of compJoin prepared-graph reuse (Experiment 0118) to the equivalent all-active incremental plan.

`tests/TypeScriptCS.Tests/SemanticIncrementalSessionTests.cs` adds `Update_AllActiveComponent_ReusesCapturedGraphAndKeepsBindCheckCancellationAndOldSnapshotSafe`, covering the prepared-graph count equality against a cold compile, cold diagnostic parity, old baseline snapshot compilation after update, cancellation at `ModuleBind`, observer failure recovery, and old snapshot usability after session disposal.

## Verification

- Independent candidate reproduction `outputs/candidate.json` vs `baselines/baseline-dd1150c-v4.json`: `outputs/probe-comparison-v2.json` **169/169 checks PASS**. Across the eight normal edits, `ModuleGraph` **128→64** (−64), while `ModuleBind` **224→224**, `BundledLibraryLoad` **80→80**, `SemanticCheckEntry` **16→16**, `TopLevelStatements` **0→0** on all eight normal edits; the only `TopLevelStatements=2` observation is `a.edit.completion-probe+merged-query` (syntax-error completion merged with diagnostics), which remains **2→2**; every diagnostic/definition/signature/completion outcome, incremental stat, transport byte count and checkpoint event order modulo the removed second graph group is exact. The parse-error merged completion and repeated-completion paths are unchanged.
- Candidate repeat `outputs/candidate-repeat.json` vs `outputs/candidate.json`: `outputs/candidate-repeat-comparison-v2.json` **165/165 checks PASS** after excluding only cold-open transport read-ahead attribution; checkpoints, outcomes, stats and event order are exact.
- Targeted Release xUnit (no full xUnit run): new Fact **1/1** (`outputs/trx/all-active-new.trx`); incremental/project-analysis core and lifecycle cohort **129/129** (`outputs/trx/core-incremental-lifecycle.trx`); LSP/host/snapshot/Watch cohort **86/86** (`outputs/trx/lsp-host-snapshot-watch.trx`); joinedB/stress/syntax cohort **33/33** (`outputs/trx/joinedb-stress-syntax.trx`): **249/249 total**.
- Offline single-node builds used `-m:1 -nr:false -p:UseSharedCompilation=false`; Release Core/LSP/probe and test project built with 0 warnings / 0 errors. The local probe covered two-project cold opens and warm edit/query cycles; no shared-host formal sampling was performed.

## Rejected iterations and retained failures

- `baselines/baseline-dd1150c.json` was retained: the outer checkpoint observer did not see active-compile checkpoints because the inner compilation scope replaced the observer; counts were incomplete and this file was not overwritten.
- `baselines/baseline-dd1150c-v2.json` was retained: attaching the observer directly to `ProjectSession` restored complete counts, but the first probe did not fully warm the parse-error/query path, leaving a misleading 46 ms first-query diagnostic observation.
- The first attempted invalid-range probe used line 999, which `TextDocumentChangeApplier` clamps to end-of-file and therefore accepted; the probe run failed before writing JSON and was corrected to a reversed range (rejected without changing document version).
- `baselines/baseline-dd1150c-v3.json` added a full warmup cycle; `baselines/baseline-dd1150c-v4.json` added client send/parse instrumentation and is the final baseline.
- `outputs/probe-comparison.json` was retained as a rejected verifier run: PowerShell case-insensitive variable shadowing produced a false pass with no count checks. `scripts/compare-probe.ps1` was fixed and `outputs/probe-comparison-v2.json` is authoritative.
- `outputs/candidate-repeat-comparison.json` was retained as a rejected repeat check: its only mismatch was cold-open server-read byte attribution (573 vs 647) caused by pipe read-ahead crossing the `initialized` boundary; `outputs/candidate-repeat-comparison-v2.json` explicitly ignores only cold-open transport attribution and verifies all deterministic fields.
- WarmLab `--self-test-report` under `artifacts/night/latency3/` was rejected by the tool's path guard (only older artifact roots are allowed); no WarmLab run or evidence was claimed, and no guard was modified.

## Evidence

- Probe source: `artifacts/night/latency3/inputs/LatencyStageProbe/{Program.cs,LatencyStageProbe.csproj}`; fixture: `artifacts/night/latency3/inputs/fixture/`.
- Baseline: `artifacts/night/latency3/baselines/baseline-dd1150c.json` (rejected incomplete observer), `-v2.json` (unwarmed), `-v3.json`, final `-v4.json`.
- Candidate/evidence: `artifacts/night/latency3/outputs/{candidate.json,candidate-repeat.json,diagnosis-summary.json,probe-comparison.json,probe-comparison-v2.json,candidate-repeat-comparison.json,candidate-repeat-comparison-v2.json}` and `outputs/trx/*.trx`.
- Selected evidence manifest: `artifacts/night/latency3/SHA256SUMS.txt` (25 files, excluding probe build `bin`/`obj`).
- SHA-256: final Core source `9350B6052ECA096A6EC5B4531FD21C9F093E51BC1CF830952832A399FD87E440`; test source `78DB6433C2AE58396DD633CAED2FF64ED814B5D9F5D6BBC18C027BBDB66A1B26`; baseline-v4 `D48E1C31C48490581F7B62E92C7818CBADF7A72CE65D633312375B8889DE4D83`; candidate `55814955C2D784E14EB9BB2D0B13B29B3B9DD2B42D41081A0F87E01BEA2E6365`; diagnosis summary `D1210D9E34B09CDB9216CAD19C5CB0C6D3579717EF74AA24208328C314D15D18`; probe comparison-v2 `91CDDF1B22D2B55E277EF26D1BAD40859274C101576C7FE4F7EFB2874295A7AF`; candidate repeat comparison-v2 `DFE233DDED60E9474E81D0CF8DA8F5558E667C26E7A12BCBE61F991DAA1C89C0`; TRX hashes `C201C1E1…C94366`, `FA7F07D8…9D9DCD`, `E0DB6E04…097983`, `075AFB0F…696E4`.

## latReview ACCEPT correction and night12 verification

- **latReview ACCEPT finding verified and corrected.** Re-reading `../n31-latency3/artifacts/night/latency3/baselines/baseline-dd1150c-v4.json` shows that all eight ordinary edit steps (`a.edit.model-cross-error`, `a.edit.main-fix`, `a.edit.model-restored`, `a.edit.main-clean`, `b.edit.catalog-cross-error`, `b.edit.app-fix`, `b.edit.catalog-restored`, `b.edit.app-clean`) have **0** `TopLevelStatements` checkpoints. `TopLevelStatements=2` occurs only in `a.edit.completion-probe+merged-query` (the syntax-error completion/merged-query observation, which also has `SemanticCheckEntry=3`). The earlier table and index attribution of 2 to ordinary edits was wrong; the table above and the night12 index record are corrected from the evidence, without modifying the sibling evidence.
- Fresh night12 deterministic probe `artifacts/night/night12/latency3/outputs/candidate.json` (SHA-256 `96665CB2F6790641C2FFC9F04346E2692569600929B4E9F3365A64189508DDD3`) against same-path fresh baseline `artifacts/night/night12/baselines/latency3/baseline-night11-core-fresh.json` (SHA-256 `854360960C89954E6A4C8E4AAC197451A828FD8EEC2A819BC695156D257557C3`): comparison `artifacts/night/night12/latency3/outputs/probe-comparison-night12.json` (SHA-256 `26762B9264017A0557D6E8836F0DD5F43826E824537EAD1A746F51CEB535458F`) **169/169 checks PASS**. Across eight normal edits: `ModuleGraph` **128→64** (−64), `ModuleBind` **224→224**, `BundledLibraryLoad` **80→80**, `SemanticCheckEntry` **16→16**, `TopLevelStatements` **0→0**; the merged completion observation remains **2→2**. All outcome/stats/checkpoint-order checks pass. The first comparison `outputs/probe-comparison-v2.json` compared the relocated fixture against the old sibling-path baseline and was retained as a calibration failure for path-sensitive transport/URI fields; it is not a product regression.
- Fresh targeted xUnit: new Fact **1/1** TRX `artifacts/night/night12/runs/targeted-latency3/trx/latency3-new-fact.trx` SHA-256 `816A12F6CE03F19E40AFBDEA6C4E0CCE883DC3F196F4BF3F5B00164DA6DA9AC3`; semantic-related cohort `SemanticIncrementalSessionTests` + JoinedB + BundledLibraryPlanOrder **43/43** TRX SHA-256 `8FC8AE3B84E74C4C79BFA1EB3744F0B34C6DAC9E5D3D2B2E3B0D4459941ADE2A`. Release single-node build 0 warnings / 0 errors. Night12 preserved declC's `PathUtilities.IsDeclarationFileName` boundary in the integrated source; the sibling source hash `9350B605…FD87E440` above remains historical provenance, while the integrated source/test hashes are recorded in Experiment 0134.

## Remaining

The binder/checker rebuild common to both the edit and completion paths remains for a single weak component; prepared-graph reuse only removes a duplicate graph build and makes no wall-clock guarantee. Broader pre-checkpoint snapshot/project-load scheduling and cross-generation semantic reuse are left for future work. No full xUnit, AOT publish, formal performance run, commit, push, release, version/deployment change or cleanup was performed.

- The combined night12 full gate, actual Hono six-generation run, 320-step default/local observers, AOT and adjacent audit are recorded in Experiment 0134.
