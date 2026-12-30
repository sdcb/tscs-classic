# tscs incremental diagnostics observer

`tscs-incremental-observer` is a standalone, reusable post-edit diagnostics observation and
differential tool. It exercises the real `ProjectSnapshot` plus either the bench1 default
`SyntaxReuseSession`, the explicit inc2 `SemanticIncrementalSession`, or its explicit
experimental local-reuse driver through the single
`InternalsVisibleTo` entry in `TypeScriptCS.Core.csproj`; it does not change compiler behavior.

## What each generation measures

- The warm side uses one session for the whole sequence: the bench1 default creates one
  `SyntaxReuseSession`, while `--driver semantic` creates one `SemanticIncrementalSession`.
  Each edit is a cumulative `FileOverlay` applied to the previous snapshot.
- The cold side creates a brand-new `ProjectSnapshot.CreateForDiagnosticsAsync` for the same
  project and overlay on every generation, without a syntax cache.
- Diagnostics are compared as an exact multiset of file path, relative path, byte span, 0-based
  and 1-based start/end positions, severity, TypeScript code and complete message. Per-generation
  diffs also show diagnostics added or removed relative to the previous cold baseline.
- Every cold and semantic-warm generation installs a real `CompilationCheckpoint.SemanticCheckEntry`
  observer and records `checkerEntryCount` / `checkerEntriesObserved`. These are actual checker
  entry callbacks (including compiler-invoked bundled-library checks), never a file-count estimate.
  Counts are split into `projectCheckerEntryCount` (default/unclassified checkers) and
  `bundledLibraryCheckerEntryCount` (only the explicit `BundledLibraryLoader` check scope), with
  `checkerEntryCount = project + bundledLibrary`. Candidate incremental guards compare only the
  project count to the selected project files and also require exact total accounting, so unknown
  or unclassified extra checkers still fail closed. Invariants also compare warm/cold snapshot
  file lengths and content hashes for identical inputs.
- Warm observations include `SyntaxReuseSession` cache totals and per-generation hits/misses,
  cache entry count, generation number, per-file syntax/source reference reuse and stable object
  identity ids. Unchanged source bytes must reuse syntax; changed bytes must not.
- Every generation records wall time, process CPU delta, allocated bytes, managed heap, working
  set, private memory and GC collection deltas before/after capture. A forced-GC checkpoint is
  recorded after disposal. These are single-pass observation numbers for correctness work, not a
  quiet-host performance sample.
- `ProjectSnapshot` generation isolation is checked: cold snapshots stay at generation `0` and
  the warm snapshot advances one generation per edit.
- Output paths must contain only explicit relative segments. `.`, `..`, rooted/drive/colon
  paths, empty segments and escapes outside the fixture are rejected before any snapshot work.

## Coverage and inputs

`scenario-suite` copies the checked-in real fixture at `Fixtures/DailyProject` into each
scenario's `inputs/<scenario>/workspace` and applies overlays for:

- `local-edit`: body-only edits with downstream syntax reuse;
- `api-edit`: an exported interface change that diagnoses an unchanged consumer, then recovers;
- `dependency-chain`: a leaf type propagates through a three-module chain;
- `cycle`: mutually importing interfaces change an unchanged consumer;
- `add-delete-modify`: modify, delete an imported file, re-add, add and delete another file;
- `error-recovery`: parse error, semantic error, clean recovery;
- `long-sequence`: a deterministic seeded xorshift32 sequence over a 14-step pattern mixing all
  of the above. The normalized edit sequence is written verbatim under `inputs/`.

`observe` accepts any real project directory or `tsconfig.json` plus a JSON sequence with
`write`/`delete` operations. That is the entry point for repository or user fixtures without
changing the tool.

`semantic-suite` uses the checked-in real fixture at `Fixtures/SemanticDailyProject` and covers:

- `semantic-public-api`: an exported interface change diagnoses an unchanged consumer while
  unrelated acyclic components are genuinely skipped;
- `semantic-cycle`: a cyclic weak component is checked as a unit while unrelated components skip;
- `semantic-error-recovery`: parse failures force full fallback, then semantic errors/fixes keep
  real component skipping after recovery;
- `semantic-add-delete`: added/deleted files and a deleted/readded import record planner fallback
  reasons and recovery;
- `semantic-global-third-party`: added/removed `declare global` and `.d.ts` surfaces fail closed,
  then incremental skipping resumes;
- `semantic-long-sequence`: a deterministic seeded 20-step pattern repeated over at least 300
  edits (default 320 edits / 321 generations), with parse and semantic recovery inside each
  20-step repetition.

`semantic-local-suite` uses `Fixtures/LocalReuseDailyProject` plus focused cycle and expando
fixtures. It exercises the explicit experimental local-reuse driver on stable primitive exports,
non-stable inferred APIs, external dependencies, error recovery, object expando fallback,
re-export chains, dynamically introduced/removed cycles, global/third-party fallback and a
seeded 320-edit/321-generation cold differential. Each local generation records the actual
project and bundled-library checker entry counts, skipped flags, `localReuseApplied`, and
session/planner fallback reasons.

## Semantic incremental extension point

`IIncrementalWarmDriver` is the reusable seam. `SyntaxReuseWarmDriver` remains the default and
reports syntax reuse only. `SemanticIncrementalWarmDriver` is explicitly selected with
`--driver semantic` or `semantic-suite`; `--driver semantic-local` and `semantic-local-suite`
enable `SemanticIncrementalSession(enableExperimentalLocalReuse: true)` explicitly. The default
driver, default semantic driver and default product paths remain unchanged. The wrapper uses the real `SemanticIncrementalSession`, does not
construct a fake `CompilationResult`/`SemanticModel`, and keeps the cold baseline outside the
warm counters.

Each warm semantic generation reports the actual session decision (`Baseline`, `NoChanges`,
`Incremental`, `FullRebuild`), parsed/checked/skipped counts, real
`SemanticCheckEntryCount` split into `ProjectSemanticCheckEntryCount` and
`BundledLibrarySemanticCheckEntryCount` (with `SemanticCheckEntriesObserved`), active/skipped/cyclic
component counts, session-level `FallbackReasons`, planner-level `PlanFallbackReasons`, and fallback
detail.
Fallback causes are additionally split into a stable `(reason, code, subject)` tuple: for example
`SessionIneligible / type-directives` or `GraphCaptureUnsupported / explicit-declaration-files`.
Per-generation JSON keeps the exact detail (including active checkpoint counts on shape mismatch),
and report/summary aggregates `semanticFallbackCauses` without parsing prose.
Per-file identities carry `WasChecked`/`WasReused`; skipped files must have unchanged content and
identical syntax references. Declarations, types and symbols reused across generations remain
zero because inc2 reuses only detached immutable diagnostics. Aggregates in `report.json` and
`summary.md` report real skipped checks, checked files, checker entries, decision counts and
fallback reasons/causes plus observed cold and warm checker totals. `CycleDetected` in plan
reasons is a conservative cycle boundary carried in
incremental plans; actual full fallback generations are counted separately in
`semanticFallbackGenerations` / `fallbackReasons`.

## Commands

```powershell
dotnet build tools/IncrementalObserver/TypeScriptCS.IncrementalObserver.csproj -c Release -m:1 -nr:false

# Small initial bench1 default correctness pass (SyntaxReuseSession)
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  validate --out-root artifacts/day/bench2/bench1-default-smoke --long-steps 14 --seed 20261230

# Bench1 default suite with a 56-edit reproducible long sequence
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  scenario-suite --out-root artifacts/day/bench2/bench1-suite --long-steps 56 --seed 20261230

# Explicit semantic incremental suite with 320 edit steps (321 generations)
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  semantic-suite --out-root artifacts/day/bench2/final --long-steps 320 --seed 20261230

# Explicit experimental local-reuse suite with 320 edit steps (321 generations)
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  semantic-local-suite --out-root artifacts/day/deep2/semantic-local-320 --long-steps 320 --seed 20261230

# Any real fixture plus a supplied sequence with the explicit semantic driver
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  observe --driver semantic --project tools/IncrementalObserver/Fixtures/SemanticDailyProject `
  --sequence tools/IncrementalObserver/Fixtures/SemanticDailyProject/sequences/semantic-smoke.json `
  --out-root artifacts/day/bench2/semantic-observe
```

Without `--driver`, `scenario-suite`, `validate` and `observe` retain the bench1
`SyntaxReuseSession` default and their existing scenarios/assertions. `--driver` accepts
`syntax` (default), `semantic`, or `semantic-local`.

The tool uses `DiagnosticsOnly` snapshots and never emits files. It performs no networking and
rejects a non-empty `--out-root`, preserving earlier evidence.

## Evidence layout

```text
<out-root>/
  inputs/      copied workspaces, normalized sequence JSON, initial file digests, manifest
  baselines/   cold fresh-ProjectSnapshot observations per scenario
  outputs/     warm observations, per-generation diffs, scenario summaries, report.json, summary.md
```

Inputs, cold baselines and warm product output never share a directory. Check exit status `0`
only when every exact diagnostic parity, reuse, semantic-counter and path-guard assertion passes.
