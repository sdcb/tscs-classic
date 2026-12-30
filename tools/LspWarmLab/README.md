# Long-lived single-process LSP warm-lab differential

`tools/LspWarmLab` is a standalone stdio client and differential harness for sustained
editing sessions against the real `tscs-lsp` process and the pinned Go
`tsgo --lsp --stdio` oracle. It is a new entry beside `tools/LspScenarios`: it links the
existing JSON-RPC/Job Object infrastructure as source files, but does not modify
`tools/LspScenarios`, `tools/LspScenarios/run-formal.ps1`, or any product source.

Each server is started once, initialized once, exercised for all configured rounds in the
same server process, health-checked every round, and shut down once. The two server sessions
run serially in one harness invocation. Existing evidence is never overwritten; existing run
IDs receive a numeric suffix.

## Journey coverage

The fixture contains two workspace folders, `project-a` and `project-b`, each with its own
`tsconfig.json`. Four files are opened once and remain open for every round, so every edit is
an unsaved in-memory overlay and no workspace writes are performed.

Every round performs this serialized sequence:

- **Project A**: mutate `src/model.ts` (add a required `nickname` member and rename the
  `formatAccount` parameter to `separator`); observe cross-file `TS2741` in `main.ts` and a
  clean `model.ts`; resolve a definition to the unsaved `model.ts` declaration; fix `main.ts`
  and observe clean diagnostics; query `textDocument/signatureHelp` for the unsaved
  dependency signature; probe member `textDocument/completion` at `account.` and verify
  `active`, `id`, `name`, and `nickname`; restore the probe, model, and main overlays while
  observing the dependency `TS2353` transition and final clean state.
- **Project B**: switch to a second TypeScript project, mutate `catalog.ts` (required
  `currency` plus parameter rename `tag`), observe cross-file `TS2741`, fix `app.ts`, query
  the unsaved dependent signature, restore `catalog.ts` and observe `TS2353`, then restore
  `app.ts` to clean.
- **Switch back / health**: return to Project A, check that the root server PID is still alive,
  confirm the same PID and a non-empty active Job process tree (Windows accounts the root
  console process plus its console host), and perform a health hover query on the restored
  dependency. Each round records `activeProjectSequence = ["project-a",
  "project-b", "project-a"]`.

The journey covers both tscs completion and signatureHelp, unsaved incremental overlays,
cross-project switching, dependency propagation in both directions, health checks, and clean
round boundaries.

## Protocol negotiation and stale-diagnostic guard

The client negotiates each server's real protocol:

- Fixed Go advertises `textDocumentSyncKind = 2` (incremental) and `diagnosticProvider`; the
  harness sends minimal UTF-16 range changes and observes authoritative diagnostics through
  fresh `textDocument/diagnostic` pull reports.
- Default `tscs-lsp` advertises `textDocumentSyncKind = 1` (full) and no `diagnosticProvider`;
  the harness follows that capability and observes `textDocument/publishDiagnostics` pushes.
- `--incremental` (alias `--tscs-incremental`) forwards `--incremental` to the tscs-lsp
  process. Current `tscs-lsp` then advertises `textDocumentSyncKind = 2` (range sync) with
  classic semantic-diagnostics reuse and push diagnostics; the harness sends minimal UTF-16
  range edits automatically.
- `--incremental-local` (alias `--tscs-incremental-local`) forwards the explicit experimental
  local-reuse flag to tscs-lsp and is mutually exclusive with `--incremental` (invalid
  combinations exit 2 before creating evidence). Current `tscs-lsp` also advertises
  `textDocumentSyncKind = 2` with push diagnostics; local reuse changes which modules
  diagnostics compile, while range sync changes the edit transport.

Stale diagnostic correlation is guarded in both transport modes:

- Document versions are monotonic for the lifetime of the long-lived process and are never
  reset between rounds.
- A push is accepted only when its notification sequence is strictly after the dispatch
  barrier, its URI matches, and its document version equals the current open version.
  Versionless pushes and old versions are rejected. After each trigger, the harness waits for
  a fresh push batch covering every open document in that project, so a delayed push from an
  earlier compile cannot satisfy a later dependency wait.
- A pull report must be a fresh `full` report with an `items` array. `unchanged` reports,
  missing items, and RPC errors fail the step; no `previousResultId` is sent.

## Canonical comparison and push/pull differences

Critical canonical comparison checks:

- diagnostics by relative path, severity, code, and exact UTF-16 range;
- definition location by relative path and exact range;
- completion by exact expected label set, edit text, cursor insertion placement (explicit empty
  range at the cursor and LSP default word insertion at this cursor normalize together), and
  member semantics (`Field` 5 and `Property` 10 both normalize to `member`);
- signatureHelp by function name, ordered parameter names, parameter count, active signature,
  and effective active parameter (including top-level fallback).

Presentation differences are recorded as informational instead of being hidden or treated as
critical mismatches:

- diagnostic message text and `source`;
- hover text;
- completion item kind/text-edit/label-details presentation (pinned Go omits an explicit textEdit
  at this probe and uses kind 5 for interface members; tscs emits an empty textEdit and kind
  10);
- signature display layout (`=>`/`:` return type style, typed versus bare parameter labels,
  per-signature active-parameter override);
- full-sync/push (default tscs) or range-sync/push (either tscs incremental mode) versus
  range-sync/pull (fixed Go) transport and their observed counters.

`summary.json` records the observed transport modes, edit sync modes, diagnostic push/pull
counters, and explicit transport difference strings. Go may still emit occasional push
notifications; its authoritative observation mode remains pull whenever `diagnosticProvider`
is advertised.

## Cold start, first round, subsequent rounds, and warmups

- `coldStart` contains process spawn and `initialize` + `initialized` timing separately.
- `first` contains measured operations from process round 1 only (`processRound = 1`).
- `subsequent` contains measured operations from process rounds 2 and later.
- `final` contains shutdown timing.
- `measuredAll` merges measured first, subsequent, and final operations.
- `--warmup-rounds N` marks process rounds 1..N unmeasured. When `N >= 1`, the measured
  `first` phase is empty and every measured round is classified as `subsequent`, reflecting
  that the process already completed its first warmup round.

Percentiles use nearest-rank on sorted measured samples (`ceil(p * count) - 1`) and are emitted
per server, phase, and operation. With small functional runs P95/P99 simply equal the maximum;
only a dedicated 100-round run provides a meaningful tail observation.

## Memory drift and GC

- Every round samples working set, private bytes, peak working set, CPU time, thread count,
  and handle count from the external OS process.
- `memoryDrift` reports first-measured-to-last-measured start/end/min/max/delta/percent and
  endpoint slope per round for working set and private bytes, plus CPU/threads/handles,
  peak working set, cold-to-last deltas, and the full round sample series.
- For tscs, after all timed operations (before shutdown) the harness optionally runs
  `dotnet-gcdump collect` and `dotnet-gcdump report` when available. `gcProbe` records whether
  the tool was available, collection/report timing, dump bytes, GC heap bytes/objects, and the
  report path. This is a post-timing GC heap snapshot; managed GC collection-event counters
  are not collected because `dotnet-counters` is not required. Go is not a .NET target and is
  recorded as `applicable = false`. Tool absence or failure is recorded without failing the
  protocol run. Use `--no-gc-probe` to disable it.

## Build before a run

Build only as preparation; never build, test, or profile concurrently with formal samples.
Both commands are offline single-node builds with shared build servers disabled:

```powershell
dotnet build tools/Lsp/TypeScriptCS.Lsp.csproj -c Release --nologo -m:1 -nr:false `
  -p:UseSharedCompilation=false -p:RestoreIgnoreFailedSources=true
dotnet build tools/LspWarmLab/TypeScriptCS.LspWarmLab.csproj -c Release --nologo -m:1 -nr:false `
  -p:UseSharedCompilation=false -p:RestoreIgnoreFailedSources=true
```

## Functional small-sample checks

These are functional checks, not performance sampling.

```powershell
.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe --self-test

.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe `
  --rounds 3 --warmup-rounds 1 --incremental --server-order go-first `
  --run-id warmlab-functional-check

.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe `
  --rounds 3 --warmup-rounds 1 --incremental-local --server-order go-first `
  --run-id warmlab-incremental-local-check
```

For a measured first phase use `--warmup-rounds 0` (the default):

```powershell
.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe `
  --rounds 2 --warmup-rounds 0 --run-id warmlab-first-subsequent-check
```

The artifact root must stay under `artifacts/day` (the default remains
`artifacts/day/warmLab`); paths outside that safe root or using `..`/absolute escapes are
rejected with exit code 2. Int7 evidence uses `--artifact-root artifacts\day\int7\warmLab`
to keep inputs, outputs and Go baselines separated. Pin mismatch or invalid options also exit
2. A protocol/differential failure writes evidence and returns 1; a complete pass returns 0.

## Dedicated-machine 100-round run

Use a quiet, dedicated Windows host. Stop editors, language servers, compilers, builds, tests,
profilers, and other workloads; connect power and disable sleep; do not run commands
concurrently with the harness. The wrapper verifies the pins and checks for active `tscs-lsp` /
`tsgo` processes before launching the already-built executable. It never builds, tests, cleans,
downloads, or uses the network.

```powershell
$runId = 'warmlab-formal-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
.\tools\LspWarmLab\run-formal.ps1 `
  -RunId $runId `
  -Rounds 100 `
  -WarmupRounds 0 `
  -Tsgo ..\tscs\artifacts\tools\tsgo.exe `
  -GoTree ..\typescript-go
```

`-WarmupRounds 0` gives exactly 100 measured process rounds per server (1 first, 99
subsequent). Pass `-WarmupRounds 1` for 100 measured subsequent rounds after one unmeasured
initial round (101 process rounds total). Add `-TscsIncremental` to forward `--incremental`, or
`-TscsIncrementalLocal` for the explicit experimental local-reuse mode (mutually exclusive);
add `-NoGcProbe` to skip `dotnet-gcdump`. Use
`-ServerOrder go-first` to reverse the serial server order across separate runs.

Equivalent direct invocation (with `--quiet`):

```powershell
.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe `
  --tscs-lsp .\tools\Lsp\bin\Release\net11.0\tscs-lsp.exe `
  --tsgo ..\tscs\artifacts\tools\tsgo.exe `
  --go-tree ..\typescript-go `
  --artifact-root artifacts\day\warmLab `
  --run-id $runId --rounds 100 --warmup-rounds 0 --timeout-ms 15000 `
  --server-order tscs-first --quiet
```

## Evidence layout

Inputs, product outputs, and Go baselines remain under separate paths:

```text
artifacts/day/warmLab/
  inputs/<runId>/
    fixture/                              exact baseline fixture template
    fixture-manifest.json
    tscs/workspace/                       isolated tscs input copy (never edited on disk)
    tscs/workspace-manifest.json
    go/workspace/                         isolated Go input copy (never edited on disk)
    go/workspace-manifest.json
  outputs/<runId>/
    run-manifest.json                     pins, host, configuration, separated layout
    summary.json                          aggregate verdict, timings, drift, GC, transport
    timeout-guard/                        hanging-child timeout/reclamation self-check
    tscs/session.json                     full tscs cold start, opens, rounds, samples, GC
    tscs/session.protocol.jsonl           raw JSON-RPC frames, c2s and s2c
    tscs/session.stderr.log
    tscs/rounds/<roundId>.json            per-round tscs evidence
    tscs/gc/                              optional post-timing gcdump + heapstat
    differential/<roundId>.json           canonical + critical/informational differences
    differential/session.json             cold-start/open/transport session differences
  baselines/<runId>/
    go/session.json                       pinned Go session evidence
    go/session.protocol.jsonl
    go/session.stderr.log
    go/rounds/<roundId>.json              per-round Go baseline evidence
```

Key `summary.json` fields:

- `pass`, `configuration`, `pins`, `environment`, `artifacts`, `timeoutGuardSelfCheck`;
- `processReuse.{tscs,go}`: single start, PID, health checks, same-process flag, graceful exit;
- `servers.{tscs,go}.timing.{coldStart,first,subsequent,final,measuredAll}`: per-operation
  count/min/P50/P95/P99/max/mean and `sampleCounts`;
- `servers.{tscs,go}.memoryDrift`: cold, first/last measured round, deltas, slope, peak, series;
- `servers.{tscs,go}.gcProbe`: applicable/available/succeeded, heap bytes/objects, paths;
- `servers.{tscs,go}.counters` and top-level `transport`: negotiated sync kind, diagnostic
  mode, push/pull counters, observed edit sync modes, and explicit difference strings;
- `totals`, `differential`, and `rounds`: measured/warmup pass counts, critical and
  informational counts, and evidence paths.

Formal-run boundaries: this tool does not make a performance claim from the functional smoke
runs, does not run a 100-round formal sample on the development host, and does not alter the
validated default command or verdict of `tools/LspScenarios/run-formal.ps1`. The Windows Job
Object removal path is locally exercised; the Linux `/proc` fallback remains unexercised.
