# Developer guide: CLI, Watch, LSP, and incremental experiments

`tsc#` (tscs) targets `net11.0` with SDK `11.0.101` pinned in `global.json`. This guide covers
the Classic line in `sdcb/tscs-classic`. Classic is the original implementation; the new
`sdcb/tscs` is an independent project restarted from `typescript-go`. Executables, archives and
package IDs keep the original `tscs` / `Sdcb.TypeScriptCS.*`
names. The `v0.7.0` `tscs` executable includes compile/check/emit plus one narrow in-process
project watch mode
(`-w/--watch`) and the explicit experimental `--watch --noEmit --incremental-local`
diagnostics-only switch. Standalone Watch extra modes, LSP, incremental observation and Go
differential harnesses are independent source-built experimental hosts under `tools/`; `tscs-lsp`
in particular is source-built only and is not packaged or released as `tscs` or an AOT asset.
These hosts make no broad editor-parity or performance claim.

## Support status

| Surface | Project | Target | Packaging and support |
| --- | --- | --- | --- |
| Official `tscs` CLI | `src/TypeScriptCS.Cli` | `net11.0`; Native AOT releases | `v0.7.0` includes compile/check/emit, narrow in-process project `-w/--watch` and experimental `--watch --noEmit --incremental-local` semantic-local diagnostics; no `--incremental`/build, `.tsbuildinfo` or LSP mode. |
| `tscs-watch` | `tools/Watch` | `net11.0` | Source-built standalone experimental host; its shared assembly backs `v0.7.0`'s `tscs --watch` in-process, but the standalone extra modes are not exposed as `tscs` commands or options. |
| `tscs-lsp` | `tools/Lsp` | `net11.0` | Standalone experimental stdio server; source-built only, not packaged or released as `tscs` or an AOT asset. |
| `tscs-incremental-observer` | `tools/IncrementalObserver` | `net11.0` | Standalone experimental diagnostics observer; never emits. |
| `tscs-lsp-scenarios` | `tools/LspScenarios` | `net11.0` | Standalone real-process editing-journey differential harness. |
| `tscs-lsp-warmlab` | `tools/LspWarmLab` | `net11.0` | Standalone long-lived multi-round LSP differential harness. |

## Build locally

Run these commands from the repository root. The example restores from the local Windows SDK
package folder, so it does not contact a remote NuGet source; substitute another local folder if
needed. Each build uses one MSBuild node and disables node reuse and shared compilation:

```powershell
$offlineFeed = 'C:\Program Files (x86)\Microsoft SDKs\NuGetPackages'
$projects = @(
  'src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj',
  'tools/Watch/TypeScriptCS.Watch.csproj',
  'tools/Lsp/TypeScriptCS.Lsp.csproj',
  'tools/IncrementalObserver/TypeScriptCS.IncrementalObserver.csproj',
  'tools/LspScenarios/TypeScriptCS.LspScenarios.csproj',
  'tools/LspWarmLab/TypeScriptCS.LspWarmLab.csproj'
)
foreach ($project in $projects) {
  dotnet restore $project --source $offlineFeed --disable-parallel --disable-build-servers --nologo
  dotnet build $project -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false
}
```

## Copyable local demo

Create an ignored demo project under `artifacts/` and compile it once:

```powershell
$demo = 'artifacts/local-demo'
New-Item -ItemType Directory -Force "$demo/src" | Out-Null

@'
{
  "compilerOptions": {
    "strict": true,
    "target": "es2022",
    "module": "commonjs",
    "rootDir": "src",
    "outDir": "dist",
    "types": []
  },
  "include": ["src/**/*.ts"]
}
'@ | Set-Content -LiteralPath "$demo/tsconfig.json" -Encoding utf8

@'
export interface User {
  name: string;
  age: number;
}

export function add(left: number, right: number): number {
  return left + right;
}
'@ | Set-Content -LiteralPath "$demo/src/model.ts" -Encoding utf8

@'
import { add, User } from "./model";

const user: User = { name: "Ada", age: 36 };
export const total: number = add(1, 2);
'@ | Set-Content -LiteralPath "$demo/src/main.ts" -Encoding utf8

.\src\TypeScriptCS.Cli\bin\Release\net11.0\tscs.exe --help
.\src\TypeScriptCS.Cli\bin\Release\net11.0\tscs.exe -p $demo --noEmit
.\src\TypeScriptCS.Cli\bin\Release\net11.0\tscs.exe -p $demo
```

The last command emits JavaScript under `artifacts/local-demo/dist`. Change `add(1, 2)` in
`$demo/src/main.ts` to `add(1, "2")` and rerun with `--noEmit` to see a nonzero diagnostic exit;
restore `add(1, 2)` to return to zero.

The `v0.7.0` CLI accepts `-w/--watch` for one tsconfig project. Its
default contract has no `--incremental`, `--lsp`, `--build` or `.tsbuildinfo` mode; those flags
are rejected as unknown compiler options (TS5023). An experimental switch,
`--incremental-local`, is accepted only together with `--watch --noEmit` for diagnostics-only
semantic-local reuse; it is not `tsc --incremental` and never writes emit or `.tsbuildinfo`.

## CLI project watch (`v0.7.0`)

The `v0.7.0` `tscs --watch` runs the shared Watch host in-process, so the AOT executable
has no runtime dependency on a `dotnet` child process. It accepts one tsconfig project and loads
compiler options only from that file:

```powershell
$cliExe = '.\src\TypeScriptCS.Cli\bin\Release\net11.0\tscs.exe'

# Safe emit until Ctrl+C: unchanged artifact bytes are never rewritten
& $cliExe --watch -p $demo

# Diagnostics only
& $cliExe --watch -p $demo --noEmit

# Experimental semantic-local diagnostics (exact combination only)
& $cliExe --watch --noEmit --incremental-local -p $demo

# Invalid off-mode switch (TS5023, exit 1) and rejected Watch override (TS6370, exit 1)
& $cliExe --incremental-local --version
& $cliExe --watch --strict -p $demo
```

- Compiler option overrides on the command line (for example `--strict` or `--outDir`),
  `--noEmit false|null`, and source-file mode are rejected with TS6370 before compilation;
  put those options in `tsconfig.json`.
- Emit is enabled by default like the normal CLI. Only changed artifact bytes are written;
  unchanged files keep their timestamps and stale/removed outputs are retained. `--noEmit`
  selects diagnostics-only snapshots.
- Experimental `--incremental-local` is accepted only when both `--watch` and explicit
  `--noEmit` are true (flag order is irrelevant). Any command containing `--incremental-local`
  without both conditions fails with `error TS5023: Unknown compiler option
  '--incremental-local'.` before project/source/composite or `--version`/`--help` early exits.
  It uses `SemanticIncrementalSession` plus the
  fail-closed local-reuse planner in-process, prints `incremental:decision=...` and
  `localReuse=experimental-enabled,localReuseApplied=...`, never emits, and conservatively falls
  back to full diagnostics for ineligible projects and graph/config/parse/recovery changes.
  It remains experimental and is not tsc incremental-build compatibility.
- Ctrl+C cancels through the Watch host's cooperative cancellation path and returns the last
  published snapshot's exit code. Runtime errors use exit code 1.
- Default Watch mode and the experimental semantic-local switch write no `.tsbuildinfo` or other
  persistent build state, keep `--incremental` unsupported, and retain the single-project
  boundary.

## Watch tool

`tscs-watch` is a source-built developer host, not `tsc --watch` compatibility. Its default mode
publishes full project diagnostics while reusing parsed syntax:

```powershell
$watchExe = '.\tools\Watch\bin\Release\net11.0\tscs-watch.exe'

# One-shot full diagnostics (no emit)
& $watchExe $demo --events 0

# One-shot safe emit: writes only artifacts whose bytes changed
& $watchExe $demo --emit --events 0
& $watchExe $demo --emit --events 0   # second run reports written:0, unchanged:2

# Opt-in semantic diagnostics modes
& $watchExe $demo --incremental --events 0
& $watchExe $demo --incremental-local --events 0

# Run until one change-triggered rebuild completes
& $watchExe $demo --incremental-local --events 1 --debounce-ms 50 --idle-exit-ms 10000
```

For a manual edit journey, start the last command with `add(1, "2")` in `src/main.ts`, then change
it to `add(1, 2)`. A representative transcript is:

```text
=== snapshot 1 reason=initial exit=2 diagnostics=1 ===
=== snapshot 2 reason=change exit=0 diagnostics=0 ===
=== watch stopped snapshots=2 ===
```

Watch modes and limits:

- Default mode is diagnostics-only and uses `SyntaxReuseSession` plus `ProjectSnapshot`; checking
  remains broad.
- `--emit` uses the same syntax-reuse snapshot path and writes only artifacts whose bytes differ
  from disk. Unchanged files are not rewritten; stale or deleted outputs are retained. It cannot
  be combined with `--incremental` or `--incremental-local` (exit 2 before output mutation).
- `--incremental` is diagnostics-only and uses `SemanticIncrementalSession`. It skips unchanged
  closed acyclic components and falls back to full diagnostics for ineligible projects, parse
  errors and recovery boundaries.
- `--incremental-local` enables the same semantic session plus the experimental local-reuse
  planner. It is diagnostics-only, mutually exclusive with `--incremental` and `--emit`, and
  prints `localReuse=experimental-enabled,localReuseApplied=true|false` in incremental headers.
- `--events 0` exits after the initial snapshot; `--events N` exits after `N` change-triggered
  rebuilds; `--idle-exit-ms 0` disables idle exit. File changes are coalesced after a debounce,
  and watcher overflow or error requests a full rebuild.
- It has no persistent build state, output deletion or published release artifact. The verified
  local host in this tree is Windows; Linux and macOS host behavior is outside this guide's
  verified scope.

## LSP tool

`tscs-lsp` is a source-built-only developer tool for `net11.0`, not a packaged/released `tscs`
command or AOT asset. It speaks LSP JSON-RPC over stdin/stdout. Use it from an editor or client;
it has no interactive terminal UI. Diagnostics and telemetry go to stderr. Launch one of:

```powershell
.\tools\Lsp\bin\Release\net11.0\tscs-lsp.exe                    # default Full sync + syntax reuse
.\tools\Lsp\bin\Release\net11.0\tscs-lsp.exe --incremental      # range sync + classic semantic reuse
.\tools\Lsp\bin\Release\net11.0\tscs-lsp.exe --incremental-local # range sync + experimental local reuse
```

`--incremental` and `--incremental-local` are mutually exclusive (exit 2). This repository does
not ship a VS Code extension. Adapt this generic stdio client configuration to your editor's
schema (replace the path and omit or change the optional flag):

```json
{
  "command": "dotnet",
  "args": [
    "C:/path/to/tscs/tools/Lsp/bin/Release/net11.0/tscs-lsp.dll",
    "--incremental-local"
  ]
}
```

### Manual editing example

Open the demo project (`artifacts/local-demo`) containing `src/model.ts` and `src/main.ts`:

- Type `user.na` in `src/main.ts` and request completion; the result contains `name` with a
  UTF-16 replacement range.
- Put the cursor inside `add(1, 2)` and request signature help; the result exposes
  `add(left: number, right: number)` and the active parameter.
- In default mode, send each edit as a complete document in `textDocument/didChange`.
- With `--incremental` or `--incremental-local`, the server advertises
  `textDocumentSync: 2` and applies validated UTF-16 range changes sequentially; a content change
  without `range` still replaces the whole document.
- Diagnostics arrive through `textDocument/publishDiagnostics`; the server advertises no pull
  diagnostic provider.

Run the focused protocol checks:

```powershell
pwsh -NoProfile -File .\tools\Lsp\test-lsp-smoke.ps1 -Configuration Release -NoBuild -ServerDll .\tools\Lsp\bin\Release\net11.0\tscs-lsp.dll
pwsh -NoProfile -File .\tools\Lsp\test-lsp-completion.ps1 -ServerDll .\tools\Lsp\bin\Release\net11.0\tscs-lsp.dll
pwsh -NoProfile -File .\tools\Lsp\test-lsp-signature-help.ps1 -ServerDll .\tools\Lsp\bin\Release\net11.0\tscs-lsp.dll
pwsh -NoProfile -File .\tools\Lsp\test-lsp-document-symbol.ps1 -ServerDll .\tools\Lsp\bin\Release\net11.0\tscs-lsp.dll
```

The completion and signature-help scripts also accept `-ReportPath <file>`. The smoke script
accepts `-LifecycleOnly` and does not expose `-ReportPath`.

LSP capabilities and boundaries:

- Default capabilities are Full text sync (`textDocumentSync: 1`), UTF-16 positions, hover,
  definition, type definition, references, rename, completion (`.` trigger,
  `resolveProvider: false`), signature help, document symbols (`documentSymbolProvider`, with
  hierarchical output when the client advertises support) and workspace folders. `--incremental`
  or `--incremental-local` switches `textDocumentSync` to `2` and activates watched-file refresh,
  registering watched files dynamically when the client advertises support.
  Range validation is UTF-16 based and sequential across multiple changes in one notification;
  malformed or out-of-order changes are logged and ignored without advancing the version.
- Both incremental flags switch diagnostics to `SemanticIncrementalSession`; the local flag also
  enables the experimental local-reuse planner. Neither enables file emit or a persistent
  incremental build cache. The default mode ignores `workspace/didChangeWatchedFiles`.
- Diagnostics are push-only; there is no `textDocument/diagnostic` pull provider, formatting, code
  actions, semantic tokens, inlay hints, document highlights, folding ranges, completion resolve,
  workspace symbols or other unlisted language-service feature. Unsupported requests return
  JSON-RPC `-32601`.
- Hover is plaintext. Completion is bounded to supported lexical scopes, members, properties and
  parameters with query-only syntax recovery. Signature help covers basic `CallExpression` forms
  only; constructor, type-parameter, JSDoc, JSX and full Go overload ordering remain deferred.
- A client `$/cancelRequest` for an in-flight query returns JSON-RPC `-32800` (`Request
  cancelled`) when that request is still current. Edits, document closes and `shutdown` supersede
  in-flight queries so stale results are not published. Compilation cancellation is cooperative
  across module-graph, parse, bind, bundled-library, checker and analysis checkpoints; newer edits
  or shutdown cancel older work, but interruption occurs at a checkpoint rather than by
  preempting arbitrary code.
- Closing the last open document requests a disk refresh and cleared diagnostics for that path,
  retires the project session and disposes its in-memory state; reopening creates a fresh session.
  `shutdown` cancels pending queries and sessions and suppresses late responses; `exit` returns 0
  after shutdown and 1 otherwise.

## What "incremental" means here

| Mechanism | Entry points | Scope and storage | Main limits |
| --- | --- | --- | --- |
| Official CLI | `tscs` | `v0.7.0` includes compile/check/emit plus narrow in-process project `-w/--watch` with safe emit; single-shot without `--watch`. | No `--incremental`, `--build`, `.tsbuildinfo`, source-file watch or LSP; watch takes compiler options only from tsconfig.json. The experimental `--watch --noEmit --incremental-local` combination is diagnostics-only and fail-closed. |
| Experimental CLI watch semantic-local reuse | `tscs --watch --noEmit --incremental-local` | Same in-memory `SemanticIncrementalSession` plus local-reuse planner over one project | Explicit exact-three-option gate (order-insensitive); diagnostics only; no emit, no `.tsbuildinfo`, no persistent cache; experimental, not tsc `--incremental`. |
| Syntax reuse | Watch default/`--emit`, LSP default, observer default | In-memory parsed syntax; Watch `--emit` writes changed artifact bytes | Checking remains broad; no persistent cache or stale-output deletion. |
| Classic semantic diagnostics reuse | Watch/LSP `--incremental`, observer `--driver semantic` or `semantic-suite` | In-memory detached diagnostics for unchanged closed acyclic components | Diagnostics only; narrow eligibility; fallback to full diagnostics. LSP also switches to range text sync. |
| Experimental local semantic reuse | CLI `--watch --noEmit --incremental-local`, Watch/LSP `--incremental-local`, observer `--driver semantic-local` or `semantic-local-suite` | Same session plus selective checking of one changed acyclic module with safe imports/stable exports | Explicitly experimental and fail-closed; diagnostics only; no binder/checker/symbol reuse. LSP also switches to range text sync. |

Classic semantic reuse is deliberately fail-closed. Ordinary projects reject global surfaces,
declarations, `/// <reference>` directives, type directives, unresolved or dynamic edges, JSON,
JS/JSX input, automatic JSX runtime, emit-coupled options, config diagnostics and parse errors.
The explicit exception is a session admitted at baseline with a finite, non-wildcard compiler
`types` list, no explicit `typeRoots`, and `skipLibCheck`: its resolved declaration closure is
pinned, always compiled as active support, and permitted to reuse detached diagnostics only
while every closure path, directive, reference library, ambient/global module and guarded
project dependency stays stationary. Pinned ambient re-exports and source augmenters reachable
from the pinned surface keep their project components active; any closure/config/type-root/
parse/ambient/augmentation/loaded-library change falls back to a full rebuild. Changed or
dependent components and cyclic weak components are checked as a unit; unchanged components
reuse detached immutable diagnostics only. No binder, checker, symbol or semantic model is
reused across generations.

`--incremental-local` starts from the same eligibility rules and then admits only one directly
changed module in an acyclic external-module component. A changed leaf consumer can be checked
locally; a changed producer with dependents must keep a declared, self-contained primitive or
literal export surface with stable signatures. Named value and type-only imports are supported;
cycles, multiple direct changes, inferred or unsafe exports, default/namespace/deferred imports,
import attributes, import-equals, import types, expando/global/third-party surfaces and on-demand
checker entries fall back conservatively. A fresh selective compilation still runs, and any
unselected diagnostic mutation, project checker-entry mismatch, or unaccounted checker callback
triggers `LocalReuseGuardFailed` fallback. Bundled-library check callbacks are observed and
classified separately from project entries and remain part of exact total accounting.
Loaded-library reuse uses current-generation per-module/query attribution to reconstruct the
full program's library sequence; a dropped library while skipped modules still query bundled
libraries falls back as `LoadedLibraryClosureChanged` instead of forcing a previous list. Any
change to that reconstructed sequence—including same-set first-load reordering—also falls back
when skipped modules still carry bundled-library queries, because merged-interface declaration
order can change cached skipped diagnostics; no-query library shrink remains admissible.

These sessions provide no public persistent cache and no semantic incremental emit path. In
Watch, `--emit` uses syntax reuse, not semantic reuse; in LSP, all modes are diagnostics-only.

### Observed limits on real projects

The 2026-12-30 real-project observations (the original and classified reruns, preserved in the
[verification history](history/index.md)) show why these modes are not a speed claim:

- Historically, Hono, the Vue subset and routing-controllers were ineligible at baseline and on
  every update because `types: ["node"]` hit the `type-directives` boundary; the classified
  Hono run measured cold/warm totals 612 (471 project + 141 bundled-library) and checked/skipped
  798/0 with two `SessionIneligible/type-directives` fallbacks. Experiment 0098 now admits
  Hono's fixed explicit type closure at clean session baseline: real-project sequences record
  incremental generations with 156 active project files and 110 reused files (109 declarations
  compiled as active support plus one independent source module skipped), while pinned
  declaration/parse changes still force full rebuilds. The local-reuse Hono sequence further
  records 21/1/1 checked files with active bundled entries 42/31/11 and exact reconstructed
  loaded-library closure 47; the 156-module Hono source component remains cyclic, so this is
  functional skip evidence rather than a speed claim. Vue remains conservatively ineligible at
  `unresolved-or-dynamic-edge`; routing-controllers remains at its prior boundary.
- Full `ts-essentials` still checks its 73-module connected component as one unit. The
  classified run recorded cold/warm totals 400 (365 project + 35 bundled-library),
  checked/skipped **366/0**, and two explicit-declaration boundary fallbacks. Extra bundled-library
  callbacks are now accounted separately rather than being misclassified as project files, so the
  older apparent `SemanticCheckEntryMismatch` attribution no longer applies and the result still
  provides no reusable skip on the full project.
- A separately derived `ts-essentials-lib-min` subset measured cold 23 total / 20 project /
  3 bundled and warm 18 / 15 / 3 entries, with checked/skipped 15/5 and two
  `LoadedLibraryClosureChanged` fallbacks. It verifies the classified library-closure boundary
  but does not represent the full project.
- Conditions that still force conservative full rebuilds are visible as stable
  `(reason, code, subject)` causes such as `GraphCaptureUnsupported`,
  `SessionIneligible`, `LoadedLibraryClosureChanged` and `LocalReuseGuardFailed`. The
  real-stdio LSP run at `472914c` (preserved in the [verification history](history/index.md))
  recorded 12 generations with
  `observed=true`, exact cold parity 302/302, and real `localReuseApplied=true` on generations
  1, 2, 3, 6 and 9 (1 project entry, 5 skipped files); a parse error at generation 7 caused
  `GraphCaptureUnsupported`, recovery at generation 8 caused `SessionIneligible`, and local
  reuse resumed at generation 9. This is functional checker-skip evidence, not a speed result.

The post-memory-fix same-machine report (preserved in the
[verification history](history/index.md)) reduced 100+3 post-GC live heap from 56,663,155 B /
732,034 objects to 3,210,847 B / 19,612 objects, but its two-module fixture still reported
`localReuseApplied=false` and `skipped=0` for all 1,034 checker telemetry lines. Memory
boundedness and real checker skips therefore come from different fixtures; neither observation is
a latency claim.

Common real projects can therefore fall back completely even when an incremental flag is enabled.
Use the observer and differential tools to verify the actual decision and fallback reason for a
given project; do not infer a speedup from an opt-in flag.

## Observe incremental paths

`tscs-incremental-observer` runs each warm generation against a fresh cold `ProjectSnapshot` and
compares diagnostics as an exact multiset. It never emits. Each run requires a fresh
`--out-root` and separates `inputs/`, `baselines/` and `outputs/`:

Observer JSON requires real checkpoint observation (`observed=true`), reports total/project/
bundled-library checker entry counts separately, and aggregates fallback causes as stable
`(reason, code, subject)` tuples.

```powershell
$observer = '.\tools\IncrementalObserver\bin\Release\net11.0\tscs-incremental-observer.exe'

# Default syntax-reuse suite
& $observer validate --out-root artifacts\day\observer\syntax-smoke --long-steps 14 --seed 20261230

# Classic semantic diagnostics suite (default 320 edits / 321 generations)
& $observer semantic-suite --out-root artifacts\day\observer\semantic-suite --long-steps 320 --seed 20261230

# Experimental semantic-local reuse suite (default 320 edits / 321 generations)
& $observer semantic-local-suite --out-root artifacts\day\observer\semantic-local-suite --long-steps 320 --seed 20261230

# A real project plus a JSON edit sequence, with an explicit driver
& $observer observe --driver semantic `
  --project tools\IncrementalObserver\Fixtures\SemanticDailyProject `
  --sequence tools\IncrementalObserver\Fixtures\SemanticDailyProject\sequences\semantic-smoke.json `
  --out-root artifacts\day\observer\semantic-observe
```

`--driver` accepts `syntax` (default), `semantic` or `semantic-local`; use `semantic-local` with
your own project and sequence to exercise the experimental local planner. The semantic-local
suite's long sequence must cover its full 20-step pattern; the checked-in default is 320 steps.
An existing non-empty output root is refused so earlier evidence is preserved. Timings and memory
in these reports are single-pass observations, not quiet-host performance samples. See the
[observer README](../tools/IncrementalObserver/README.md) for the sequence format, scenario list
and report fields.

## Long-lived LSP warm lab

`tscs-lsp-warmlab` keeps one `tscs-lsp` process and one pinned Go `tsgo --lsp --stdio` process alive
for repeated editing rounds, switching between two workspace folders and checking diagnostics,
completion and signature help. The two server processes run serially. Build preparation is
complete before a run; never build, test or profile concurrently with formal sampling.

Functional checks (not performance samples):

```powershell
$warmLab = '.\tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe'
& $warmLab --self-test

& $warmLab --rounds 3 --warmup-rounds 1 --incremental --server-order go-first `
  --artifact-root artifacts\day\warmLab --run-id warmlab-incremental-check --no-gc-probe

& $warmLab --rounds 3 --warmup-rounds 1 --incremental-local --server-order go-first `
  --artifact-root artifacts\day\warmLab --run-id warmlab-incremental-local-check --no-gc-probe
```

The harness pins the `typescript-go` oracle at
`89d5d5b2849a0db0957065889ca58536fa6d2e4a` and the fixed Go oracle executable at SHA-256
`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. It negotiates each server's
advertised transport: default `tscs-lsp` is Full (`1`) with push diagnostics; either tscs
incremental flag uses range sync (`2`) with push diagnostics; fixed Go uses range sync (`2`)
with pull diagnostics. Transport and presentation differences are recorded as informational.

The artifact root must stay under `artifacts/day` (the default is `artifacts/day/warmLab`), and
inputs, tscs outputs and Go baselines remain in separate trees. Existing run IDs receive a
numeric suffix. `summary.json` records the tscs, Go oracle and differential verdicts separately;
preserve a failed run and retry under a new run ID if the pinned Go process exits nonzero during
shutdown. For a dedicated quiet-host formal run, first build the LSP and WarmLab projects, stop
other workloads, then use:

```powershell
$runId = 'warmlab-formal-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
.\tools\LspWarmLab\run-formal.ps1 -RunId $runId -Rounds 100 -WarmupRounds 0 -Tsgo ..\tscs\artifacts\tools\tsgo.exe -GoTree ..\typescript-go
```

Add `-TscsIncremental` or `-TscsIncrementalLocal` (mutually exclusive) to forward the
corresponding mode; add `-NoGcProbe` to skip `dotnet-gcdump`. See the
[WarmLab README](../tools/LspWarmLab/README.md) for evidence layout and summary fields. Small
functional runs make no performance claim.

## Differential LSP journeys

`tscs-lsp-scenarios` starts `tscs-lsp` and pinned Go `tsgo --lsp --stdio` serially against separate
workspace copies and compares diagnostics and queries. It covers local and cross-file edits,
rapid changes, close/reopen, query cancellation (`$/cancelRequest` expecting `-32800`), capability
negotiation and process-tree reclamation. A small functional check:

```powershell
.\tools\LspScenarios\bin\Release\net11.0\tscs-lsp-scenarios.exe `
  --artifact-root artifacts\day\lsp-scenarios --run-id local-check `
  --iterations 1 --warmup 0 `
  --tscs-lsp .\tools\Lsp\bin\Release\net11.0\tscs-lsp.exe `
  --tsgo ..\tscs\artifacts\tools\tsgo.exe --go-tree ..\typescript-go --quiet
```

One iteration is a functional check only. A formal 100-iteration observation belongs on a quiet
dedicated host using `tools/LspScenarios/run-formal.ps1`; see the
[LSP scenarios README](../tools/LspScenarios/README.md) for the formal command, evidence layout and
process-tree boundaries. No small-run timing is a performance claim.

## Further reading

- [Contributing guide](../CONTRIBUTING.md) and [engineering rules](../AGENTS.md)
- [Incremental observer README](../tools/IncrementalObserver/README.md)
- [WarmLab README](../tools/LspWarmLab/README.md) and
  [LSP scenarios README](../tools/LspScenarios/README.md)
- [Experiment 0062: Watch/LSP incremental integration](history/experiments/0062-hostpack-watch-lsp-incremental-integration.md)
- [Experiment 0065: long-lived LSP warm lab](history/experiments/0065-warmlab-long-lived-lsp-differential.md)
- [Experiment 0066: local semantic reuse and host integration](history/experiments/0066-deephost-local-semantic-reuse-watch-lsp-integration.md)
- [Experiment 0067: LSP range sync, cancellation and session retirement](history/experiments/0067-session2-range-sync-cancellation-session-retirement.md)
- [Experiment 0091: official CLI in-process Watch minimal loop](history/experiments/0091-cli-inprocess-watch-minimal-loop.md)
- [Experiment 0092: CLI Watch review counterexamples and fixes](history/experiments/0092-cli-watch-review-fixes.md)
- [Experiment 0093: CLI Watch checkers, identity manifests and packaging exploration](history/experiments/0093-cli-watch-checkers-identity-package-review.md)
- [Experiment 0094: shared minimal Watch engine split](history/experiments/0094-shared-minimal-watch-engine-split.md)
- [Experiment 0095: shared Watch Core and CLI integration gate](history/experiments/0095-night4-vuemore-hostd-combined-integration.md)
- [Experiment 0098: explicit type-closure admission and Hono runs](history/experiments/0098-joinedA-incD-leafB-combination.md)
- [Experiment 0099: library-order guard](history/experiments/0099-joinedB-library-order-skipped-diagnostics.md)
- [Experiment 0113: Watch root revalidation](history/experiments/0113-night8-watch-root-revalidation.md)
- [Experiment 0114: Watch owned-output overlap](history/experiments/0114-night8-watch-owned-output-overlap.md)
- [Experiment 0115: CLI Watch semantic-local diagnostics switch](history/experiments/0115-night8-cli-watch-noemit-incremental-local.md)
- [Experiment 0117: Watch integration gate](history/experiments/0117-night8-race-hostincb-combined-integration.md)
- Accepted combined gates: [0120](history/experiments/0120-night9-compjoin-festb-combined-integration.md), [0122](history/experiments/0122-night10-speedb-combined-integration.md), [0128](history/experiments/0128-night11-declc-libc-combined-integration.md) and [0134](history/experiments/0134-night12-latency3-combined-integration.md)
- Real-project incremental boundary: [Experiment 0131](history/experiments/0131-night12-vue-next-libc-source-skip-hold.md)
