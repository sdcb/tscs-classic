# LSP real editing journey differential

`tools/LspScenarios` is a standalone stdio client and differential harness for the real
`tscs-lsp` process and the pinned Go `tsgo --lsp --stdio` oracle. It has no project reference
to `tools/Lsp` or `src/TypeScriptCS.Core`, does not modify either tree, and uses no network or
third-party packages.

Each iteration starts one server at a time, sends an actual editing journey, shuts it down,
observes process exit and process-tree reclamation, and then starts the other server against a
separate identical workspace copy. Server execution is serial and alternates `tscs-first` /
`go-first` order to reduce order bias. Nothing is built, tested, profiled, or cleaned by the
harness during a run.

## Journey coverage

Every iteration covers:

- `initialize` / `initialized` and capability validation (`utf-16`, sync kind, query providers).
- opening two files and clean diagnostics on both;
- a localized edit and error (`TS2322`), then a local fix;
- a cross-file exported interface change (`TS2741`) propagated into the consumer, then repair;
- hover, definition, type definition, references, and rename queries with exact range checks;
- twelve consecutive rapid `didChange` edits without intermediate waits, final diagnostics and a
  post-burst definition query;
- a close with overlay-to-disk re-evaluation, reopen, and a post-reopen definition query;
- a large in-memory references query cancelled with `$/cancelRequest`, expecting LSP `-32800`,
  followed by restoration of the clean document;
- graceful shutdown, zero exit code, and post-exit process-tree reclamation;
- an independent hang-server timeout self-check before measured iterations.

The client negotiates with each server's real protocol:

- The default `tscs-lsp` launch used by this harness advertises Full sync (kind 1) and receives
  whole-document changes. (`tscs-lsp` switches to range sync kind 2 only when launched with an
  opt-in incremental diagnostics flag; WarmLab exercises those modes.)
- Incremental servers (fixed Go, sync kind 2) receive minimal UTF-16 range replacements.
- Servers without `diagnosticProvider` (default `tscs-lsp`) are observed through
  `textDocument/publishDiagnostics`.
- Servers advertising `diagnosticProvider` (fixed Go) are observed through
  `textDocument/diagnostic` pull requests.

Those transport differences and diagnostic-message presentation are recorded as informational
differences. Canonical file paths, ranges, codes, severities, and query results are compared
strictly as critical differences.

## Pinned oracle

The harness refuses to run unless both pins match exactly:

- Go checkout `../typescript-go`: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
- Sibling binary `../tscs/artifacts/tools/tsgo.exe`:
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`
  (`29,468,672` bytes)

It launches the Go binary as `--lsp --stdio`. The `tscs-lsp` executable (or `.dll`) is not
version-pinned by the harness; its path, byte size, and SHA-256 are recorded in each run summary.

## Build before sampling

Use one MSBuild node and disable node reuse. Building is a preparation step; do not build, test,
or profile while formal samples are running.

```powershell
dotnet build tools/Lsp/TypeScriptCS.Lsp.csproj -c Release --nologo -m:1 -nr:false -p:UseSharedCompilation=false
dotnet build tools/LspScenarios/TypeScriptCS.LspScenarios.csproj -c Release --nologo -m:1 -nr:false -p:UseSharedCompilation=false
```

Small local functional check (not a formal timing run):

```powershell
.\tools\LspScenarios\bin\Release\net11.0\tscs-lsp-scenarios.exe `
  --iterations 5 --warmup 1 --run-id local-check
```

## Isolated dedicated-machine formal run

Use a quiet, dedicated Windows host for formal 100-round observation. Confirm that no editor,
language server, compiler, build, test, profiler, or other workload is running; connect power and
disable sleep; do not run any commands concurrently with the harness. The Windows Job Object
path is the locally verified process-tree guard. Linux has a `/proc` descendant plus
`Process.Kill(entireProcessTree: true)` fallback, but it was not formally exercised on this host.

```powershell
$runId = 'editlab-formal-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
.\tools\LspScenarios\run-formal.ps1 `
  -RunId $runId `
  -Iterations 100 `
  -Warmup 3 `
  -Tsgo ..\tscs\artifacts\tools\tsgo.exe `
  -GoTree ..\typescript-go
```

The wrapper only checks pin/process preconditions and invokes the already-built harness. It does
not build, test, clean, install, download, or contact the network. Equivalent direct invocation:

```powershell
.\tools\LspScenarios\bin\Release\net11.0\tscs-lsp-scenarios.exe `
  --tscs-lsp .\tools\Lsp\bin\Release\net11.0\tscs-lsp.exe `
  --tsgo ..\tscs\artifacts\tools\tsgo.exe `
  --go-tree ..\typescript-go `
  --iterations 100 --warmup 3 --timeout-ms 15000 `
  --cancel-filler-lines 15000 --cancel-delay-ms 5 --rapid-chars 12 `
  --run-id $runId --quiet
```

Use `--quiet` on the formal host so per-iteration console output does not add client-side noise.
Run IDs are never overwritten: a collision adds a numeric suffix. Existing evidence is never
cleaned or edited by the tool.

## Evidence layout

Inputs, product outputs, and Go baselines are kept under separate trees:

```text
artifacts/day/editLab/
  inputs/<runId>/
    fixture/                                  exact fixture template
    fixture-manifest.json                     relative path, bytes, SHA-256
    iterations/<iterationId>/tscs/workspace/   isolated tscs input copy
    iterations/<iterationId>/go/workspace/     isolated Go input copy
  outputs/<runId>/
    run-manifest.json                         pins, host, configuration, layout
    timeout-guard.json/.protocol.jsonl/.stderr.log
    tscs/<iterationId>.json                   all steps, raw responses, checks, metrics
    tscs/<iterationId>.protocol.jsonl         raw JSON-RPC frames, c2s and s2c
    tscs/<iterationId>.stderr.log
    differential/<iterationId>.json           canonical + critical/informational diffs
    summary.json                              aggregate summary
  baselines/<runId>/
    go/<iterationId>.json                     fixed-Go oracle journey
    go/<iterationId>.protocol.jsonl
    go/<iterationId>.stderr.log
```

`warmup-NNNN` evidence uses the same paths and is excluded from measured percentiles and totals.

## Summary fields

`outputs/<runId>/summary.json` contains:

- `totals`: measured/warmup completion and pass counts, timeouts, server error responses, and
  critical/informational difference counts;
- `servers.tscs` and `servers.go`:
  - message/request/notification/query/cancel/diagnostic-pull/push counters;
  - latency statistics (`count`, `minMs`, `p50Ms`, `p95Ms`, `p99Ms`, `maxMs`, `meanMs`) for
    initialize, each query, each diagnostic phase, cancellation, shutdown, per-method requests,
    and total journey duration;
  - sampled process CPU, peak working set, working set before shutdown, exit/reclamation status,
    forced-cleanup count, and maximum active job process count;
- `timeoutGuardSelfCheck`: proof that a non-responding stdio child timed out and its process tree
  was reclaimed;
- `iterations`: per-iteration pass flags, durations, PIDs, and evidence paths.

Percentiles use nearest-rank on the sorted measured samples: index
`ceil(percentile * count) - 1`. With only a few local samples, P95/P99 simply equal the maximum;
treat those runs as functional verification only. A 100-iteration run is required for the formal
tail observation.

For every normal shutdown the harness requires: `shutdown` response `result: null`, zero exit
code within the timeout, no forced tree cleanup, no residual job processes, and no Linux tracked
descendants. On timeout it kills the tree and records a failed step with the cleanup evidence.
