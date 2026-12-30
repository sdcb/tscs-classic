# Experiment 0068: memProbe warmBase long-lived LSP memory retention attribution

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-memprobe-1230` on `day/memprobe-1230`, starting and
  product-source HEAD `bc8bc58`.
- Pins verified read-only: `../typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `../tscs/artifacts/tools/tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **Diagnostic complete — confirmed true managed-root retention; no product
  change, no formal performance claim**.
- Historical provenance: preserved as this tree's Experiment 0068 from the read-only
  `../tscs-day-memprobe-1230` diagnostic record. Its product base (`bc8bc58`) and evidence
  paths under the diagnostic sibling's ignored `artifacts/day/memProbe/` are historical and
  were neither copied nor modified by int10.

## Finding

The 100-round `warmBase` growth is not solely GC high-water/working-set behavior. The local
independent 100+3 same-PID WarmLab run was functionally **PASS**; six post-GC checkpoints
(`dotnet-gcdump` after GC) increased live GC heap from **6.978 MiB / 74,672 objects** after
warmup to **53.019 MiB / 712,619 objects** after 100 measured rounds, while
`SemanticProgramContext` rose from 79 to **1,034** and `Checker`/`DiagnosticBag`/`SourceModule`
rose from 158 to **2,068** each. Active state stayed bounded: 2 `ProjectSession`, 2
`SemanticIncrementalGeneration`, 4 `SemanticDiagnosticCacheEntry`, 4 `ProjectSnapshot`,
1 `ProjectAnalysis`, 1 `SemanticQueryIndex`, and 1 bundled-library plan.

Root cause: `SemanticProgramContext` stores per-program caches in `ConditionalWeakTable`s
keyed by syntax nodes (`_declarationTypeResolvers`: `TypeSyntax -> TypeResolver`;
`_declaringClassByMember`: `SyntaxNode -> ClassSymbol`). `SourceSyntaxCache` reuses syntax
objects across generations. A cached syntax key is still alive, while the value reaches its
`Checker` and then `Checker._programContext` (the table owner), forming a self-sustaining
dependent-handle cycle that pins every prior compilation graph and its diagnostics.

The net9 diagnostic full Heap dump `gcroot` showed the chain from the active
`SemanticIncrementalGeneration` through cached `SourceFileSyntax`/`TypeReferenceSyntax`
(a `ConditionalWeakTable` edge) to `TypeResolver -> Checker -> SourceModule -> ModuleBinder`
and recursively through prior `Checker`/`ModuleLinkContext` graphs to the retained target
`Checker`. `dotnet-dump` 9 cannot read net11/CLR-10 dumps; the net9 diagnostic project links
the same source with only three `string` char-overload compatibility extensions.

Minimal .NET 11 counterexample under `artifacts/day/memProbe/tools/CwtCycle/` prints:
`plain-value: valueAlive=False, ownerAlive=False`; `value-to-owner: valueAlive=True,
ownerAlive=True`; `compiler-shape-100: alive=100/100`.

## Boundary checks

- `retire1`/`retire2` (read-only sibling contract, not merged into this HEAD) cover final-close
  session retirement and watched-file reopen races; WarmLab performs no `didClose` and both
  project sessions stay active, so `retire2` does not cover this active-session retention.
- No separate diagnostic history accumulates: old `DiagnosticBag`s are pinned inside old
  compilation graphs; the current detached diagnostic cache has only four entries.
- Query leases do not accumulate (`ProjectAnalysisLease` is absent, one current analysis
  remains); disposed query-analysis graphs can be pinned by the same weak-table cycle.
- Project/library caches are bounded (`SourceSyntaxCache` keeps latest paths;
  `BundledLibraryCatalog` max plans 64, observed 1 plan/57 library files).

## Verification and evidence

- Standalone ignored evidence root: `artifacts/day/memProbe/` (inputs/baselines/outputs
  separated; primary report `artifacts/day/memProbe/report.md`).
- Primary run `memprobe-100p3-v2`: WarmLab PASS, PID 33068, `summary.json` SHA-256
  `DE4C2851D00F1B409108A7C211C2A116CB2F3A6CDADA4C34DF2E0386CAE38661`; checkpoints and GC
  heapstats under `artifacts/day/memProbe/outputs/instrumentation/memprobe-100p3-v2/`.
- net9 diagnostic run `memprobe-net9-r30`: WarmLab PASS, full Heap dump and `gcroot` under
  `artifacts/day/memProbe/outputs/instrumentation/memprobe-net9-r30/`.
- Offline Release builds were single-node (`-m:1 -nr:false`); targeted WarmLab runs only,
  no full xUnit, no network, no subagent, no commit/push/release/version/deployment change.

## Suggested follow-up (not implemented)

Replace the cross-generation-syntax-keyed weak tables whose values reach the program owner
with per-program reference-key dictionaries (or non-owning values / detached facts), and add
a forced-GC multi-edit LSP regression that asserts retained checker/context counts do not grow
with edit history. Re-run a quiet serialized WarmLab 100+3 only after the fix before making
any performance claim.
