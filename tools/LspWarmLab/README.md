# Long-lived single-process LSP warm-lab differential

`tools/LspWarmLab` is a standalone stdio client and differential harness for sustained
editing sessions against the real `tscs-lsp` process and the pinned Go
`tsgo --lsp --stdio` oracle. It is a new entry beside `tools/LspScenarios`: it links the
existing JSON-RPC/Job Object infrastructure as source files, but does not modify
`tools/LspScenarios`, `tools/LspScenarios/run-formal.ps1`, or any product source.

The default `two-module` scenario and its commands are unchanged. Two additional scenarios,
`connected` and `components`, are selected explicitly with `--scenario`; they require
`--incremental-local` and validate actual local-reuse checker skips, API invalidation,
parse-error fallback/recovery, UTF-16 range edits, and per-generation cold controls.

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

## Explicit local-reuse scenarios

`--scenario two-module` is the default and runs the original two-project journey above.
`--scenario connected` and `--scenario components` are opt-in functional scenarios; both
reject invocations without `--incremental-local` before creating evidence.

- **`connected`**: one project contains the connected chain `value.ts -> consumer.ts ->
  entry.ts` plus two isolated modules. Each round executes eight edits: a safe leaf edit
  (`checked=1`, `skipped=4`, `localReuseApplied=true`), a stable-export implementation edit
  (`1/4`, applied), an API invalidation (`checked=3`, `skipped=2`, applied=`false`, `TS2322`
  in `consumer.ts`), API restore (`3/2`, applied=`false`), a parse error (`FullRebuild`,
  `eligible=false`, `checked=5`, `skipped=0`, `fallbacks=GraphCaptureUnsupported:1`), parser
  recovery (`FullRebuild`, `eligible=true`, `5/0`, `fallbacks=SessionIneligible:1`), a safe
  leaf edit that resumes local reuse (`1/4`, applied=`true`), and the restoring leaf edit
  (`1/4`, applied=`true`).
- **`components`**: one project contains two disconnected two-module components,
  `alpha/value.ts -> alpha/leaf.ts` and `beta/value.ts -> beta/leaf.ts`. Each round executes
  ten edits covering safe leaf edits in each component (`1/3`, applied=`true`), alpha API
  invalidation (`2/2`, applied=`false`, alpha `TS2322`), a beta leaf edit while alpha keeps
  its diagnostic (`1/3`, applied=`true`), alpha restore (`2/2`, applied=`false`), alpha
  parse-error fallback and recovery (`4/0`), resumed alpha local reuse, and restoration of
  both components.

The edited leaf line in both fixtures contains an astral emoji before the changed token.
The harness requires the server to advertise UTF-16 position encoding and
`textDocumentSyncKind=2`, sends real minimal `textDocument/didChange` UTF-16 ranges, and
records the prefix code-unit/scalar counts in `details.utf16RangeCheck`. Both warm sessions
run on one long-lived PID per server. Every warm tscs edit also starts a fresh default-mode
`tscs-lsp` cold-control process, opens all unsaved overlays in that process, collects
authoritative diagnostics, and compares both the signature canonical (path, severity, code,
and range) and the complete diagnostic-field canonical (all emitted fields, including
`message`, `source`, `tags`, `relatedInformation`, `codeDescription`, and `data`) with the
warm local-reuse generation before gracefully shutting the cold process down. The fixed Go
warm session is still compared through the normal round differential, whose presentation
differences remain informational.

The tscs `session.stderr.log` incremental lines are parsed and validated for every baseline
open and edit. All 17 emitted fields must be present and match the expected generation:
decision, eligibility, modules, parsed, checked, skipped, entries, observed, local-reuse
enablement/application, active/skipped/cyclic component counts, fallback and plan-fallback
reasons, recovery mode, and detail. Conservation guards additionally require
`modules == parsed`, `checked + skipped == modules`, `cyclic <= activeComponents`,
skipped-file/skipped-component agreement, `observed=true`, and a valid applied-local-reuse
shape. Missing, duplicate, malformed, mutated, or unexpected incremental lines fail the run.
`summary.json` exposes the machine-readable result under `scenarioValidation` and
`servers.tscs.scenarioReport`; each open/edit step in `session.json` and
`rounds/<roundId>.json` also carries `details.localReuseTelemetry`,
`details.localReuseValidation`, and `details.coldControl`. Raw evidence remains at the
recorded protocol, stderr, and cold-control paths. Cold controls and warmup rounds are
functional validation and are not included in the per-step timing samples.

`--self-test` includes positive and negative regressions for the review counterexamples:
incomplete/zeroed telemetry fields, broken `checked + skipped` conservation, a signature-only
cold comparison that hides `message`/`source` differences, extra-field (`tags`) mismatches,
and exact full-field matches. `--self-test-report <path>` writes the same JSON under an
allowed artifact root without overwriting an existing report.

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
- `--scenario connected|components` requires `--incremental-local` and requires
  `textDocumentSyncKind = 2` and UTF-16 position encoding from both servers. The default
  command without `--scenario` keeps the original `two-module` journey and capability
  handling.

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

.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe --self-test `
  --self-test-report artifacts\night\liveB\selftest.json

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

For the default two-module commands, the artifact root stays under `artifacts/day` (the
default remains `artifacts/day/warmLab`). The explicit night evidence root
`artifacts/night/liveA`, `artifacts/night/liveB`, `artifacts/night/night1`,
`artifacts/night/night2`, and `artifacts/night/night3` are also allowed; paths outside those roots, or using `..`/absolute escapes, are rejected with exit code 2. For a night run
use, for example, `--artifact-root artifacts\night\liveB\warmLab` so inputs, outputs, Go
baselines, and cold controls remain separated. Pin mismatch or invalid options also exit 2. A
protocol/differential/scenario failure writes evidence and returns 1; a complete pass returns
0.

Additional functional checks for the explicit scenarios:

```powershell
.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe `
  --rounds 1 --warmup-rounds 0 --incremental-local --scenario connected `
  --no-gc-probe --run-id warmlab-connected-check

.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe `
  --rounds 1 --warmup-rounds 0 --incremental-local --scenario components `
  --no-gc-probe --run-id warmlab-components-check
```

The existing timeout guard runs on every invocation. Per-operation timeouts also cover the
cold-control initialize/observe/shutdown path; any timeout or exception force-stops the
owned process tree and records `clientTimeouts`, `forcedTreeCleanup`, `resourceReclaimed`, and
`residualDescendantPids` in the evidence. A deliberately short timeout (for example
`--timeout-ms 100`) must return non-zero promptly without residual `tscs-lsp`/`tsgo`
processes; it is a failure-path check, not a normal workload.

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
optionally add `-Scenario connected` or `-Scenario components` (requires
`-TscsIncrementalLocal`), and add `-NoGcProbe` to skip `dotnet-gcdump`. Use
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
    tscs/cold/<roundId>/<step>/           fresh default-mode cold-control process evidence:
                                          result.json, protocol, stderr, canonical, exit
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
- `scenarioValidation` and `servers.tscs.scenarioReport` (explicit scenarios): parsed
  telemetry records, baseline-open and per-edit expectations/checks, raw stderr path, and
  cold-control signature/full canonical diagnostics, `signatureCanonicalEqual` /
  `fullCanonicalEqual` flags, process IDs, paths, durations, and exit records;
- `totals`, `differential`, and `rounds`: measured/warmup pass counts, critical and
  informational counts, and evidence paths.

Formal-run boundaries: this tool does not make a performance claim from the functional smoke
runs, does not run a 100-round formal sample on the development host, and does not alter the
validated default command or verdict of `tools/LspScenarios/run-formal.ps1`. The default
`two-module` WarmLab command remains the baseline; the expanded scenarios are targeted
functional verification of skip, invalidation, fallback/recovery, UTF-16 editing, cold parity,
telemetry, and timeout cleanup only. The Windows Job Object removal path is locally exercised;
the Linux `/proc` fallback remains unexercised.
