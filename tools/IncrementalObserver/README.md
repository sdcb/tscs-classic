# tscs incremental diagnostics observer

`tscs-incremental-observer` is a standalone, reusable post-edit diagnostics observation and
differential tool. It exercises the real `ProjectSnapshot` and internal `SyntaxReuseSession`
through the single `InternalsVisibleTo` entry in `TypeScriptCS.Core.csproj`; it does not change
compiler behavior.

## What each generation measures

- The warm side creates one `SyntaxReuseSession`, captures the initial diagnostics-only snapshot,
  and derives each edited snapshot with `UpdateForDiagnostics` using a cumulative `FileOverlay`.
- The cold side creates a brand-new `ProjectSnapshot.CreateForDiagnosticsAsync` for the same
  project and overlay on every generation, without a syntax cache.
- Diagnostics are compared as an exact multiset of file path, relative path, byte span, 0-based
  and 1-based start/end positions, severity, TypeScript code and complete message. Per-generation
  diffs also show diagnostics added or removed relative to the previous cold baseline.
- Warm observations include `SyntaxReuseSession` cache totals and per-generation hits/misses,
  cache entry count, generation number, per-file syntax/source reference reuse and stable object
  identity ids. Unchanged source bytes must reuse syntax; changed bytes must not.
- Every generation records wall time, process CPU delta, allocated bytes, managed heap, working
  set, private memory and GC collection deltas before/after capture. A forced-GC checkpoint is
  recorded after disposal. These are single-pass observation numbers for correctness work, not a
  quiet-host performance sample.
- `ProjectSnapshot` generation isolation is checked: cold snapshots stay at generation `0` and
  the warm snapshot advances one generation per edit.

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

## Semantic incremental extension point

`IIncrementalWarmDriver` is the replacement seam for a future syntax + semantic incremental
engine. The default `SyntaxReuseWarmDriver` owns `SyntaxReuseSession` and reports syntax reuse
only. A future driver can implement the same create/update contract, keep the fresh
`ProjectSnapshot` cold baseline, and populate `SemanticIncrementalObservation` (reused modules,
declarations, types, symbols, invalidated modules, optional elapsed time and details). The
diagnostic diff, schema, sequence generator, evidence layout and assertions stay unchanged.
The emitted `driver.semanticIncremental` block explicitly records that semantic reuse is disabled
for `SyntaxReuseSession`.

## Commands

```powershell
dotnet build tools/IncrementalObserver/TypeScriptCS.IncrementalObserver.csproj -c Release -m:1 -nr:false

# Small initial correctness pass
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  validate --out-root artifacts/day/bench1/smoke --long-steps 14 --seed 20261230

# Full built-in suite with a 56-edit reproducible long sequence
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  scenario-suite --out-root artifacts/day/bench1 --long-steps 56 --seed 20261230

# Any real fixture plus a supplied sequence
dotnet tools/IncrementalObserver/bin/Release/net11.0/tscs-incremental-observer.dll `
  observe --project tools/IncrementalObserver/Fixtures/DailyProject `
  --sequence tools/IncrementalObserver/Fixtures/DailyProject/sequences/smoke.json `
  --out-root artifacts/day/bench1/observe-fixture
```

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
only when every exact diagnostic parity and reuse assertion passes.
