# Experiment 0085: completion query recovery skips impossible empty-name prototype lookup

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night3

- Status: **Accepted superseded first-round candidate retained for provenance; final compC was integrated into n31-integrate as `03d3f7f`.** This record is the night3 renumbering of source compA Experiment 0079. The source record below remains intact, including its historical uncommitted status; the unconditional empty-name fast path it describes was later rejected by review and superseded by Experiments 0086 and 0087.
- Source provenance: read-only `../n31-compA/docs/history/experiments/0079-completion-query-recovery-empty-member-prototype.md` and read-only source evidence under `../n31-compA/artifacts/night/compA/`. Those files were not modified.
- Night3 integration: `03d3f7f` (`Checker.cs`, `TypeResolver.cs`, `ProjectAnalysisCoreQueryTests.cs`) implements the final conditional fast path and decoded line-continuation guard from 0086/0087; the 0079 attribution and rejected first patch remain valuable failure history.
- Independent night3 verification: offline single-node Release build 0 warnings / 0 errors; `ProjectAnalysisCoreQueryTests` **27/27** TRX `artifacts/night/night3/runs/targeted-compC/core-query-27/core-query.trx` SHA-256 `718A55E493F025D7E71990F25F04693231D1047AA801AF682A10E15CBB6600A9`; `LspIncrementalDiagnosticsTests` **9/9** TRX `artifacts/night/night3/runs/targeted-compC/lsp-incremental/lsp-incremental.trx` SHA-256 `87EB56529E68D6CC143FD0645FBA0649229BE4E8018AD1D244462BC862CCBECF`; WarmLab/default functional checks **6/6 PASS** (self-test **26/26**) report `artifacts/night/night3/runs/targeted-compC/warmlab-check-summary.json` SHA-256 `7D8EEF2C7480EE429C9B359A8F0A9C1D9FA1AFEE1262E6D06C5C5416BB577E0B`.
- Boundaries: development-host probe timings are causal attribution only; no formal performance claim. Combined full correctness gate is recorded in Experiment 0089.

## Retained source record (read-only provenance)

Date: 2026-12-30 (Asia/Shanghai)

- Worktree: `n31-compA` on branch `night/n31-compA`, starting clean at `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
  Pinned behavioral oracle: `../typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean) and read-only main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, 29,468,672 B.
- Status: **accepted local optimization candidate; uncommitted working-tree change.** No push,
  release, version, deployment, network, full xUnit or formal performance claim. Development-host
  probe numbers below are causal attribution aids only; they are not formal timings.
- Scope: follow-up to Experiment 0075's rejected syntax-only `queryCost` experiment. This change
  keeps the existing fresh per-analysis/per-generation checker model and does not share syntax,
  binder, symbols, types, checkers, diagnostic bags or `ProjectAnalysis` instances across snapshots.

## Attribution probe

The probe reproduced the WarmLab Project A completion snapshot (`account.;`) in
`artifacts/night/compA/inputs/fixtures/warmlab-project-a`, with a clean `account.name;` control in
`...-clean`, using the public `ProjectSnapshot` / `ProjectAnalysis` / `CompletionAsync` API from
`artifacts/night/compA/inputs/QueryCostProbe`. Baseline and candidate were built from the same tree
except for the one-line production change, and run serially (3 warmup + 30 measured analyses).

| Diagnostic observation | Baseline | Candidate | Notes |
| --- | ---: | ---: | --- |
| Syntax-error completion `ProjectAnalysis.CreateAsync` P50 | 8.5255 ms | 1.2353 ms | Final candidate, dev-host observation only; -7.2902 ms (~85.5%) |
| Same-analysis completion query body P50 | 0.0306 ms | 0.0395 ms | Sub-0.1 ms in both; dev noise, no speed claim |
| Clean `account.name;` analysis control P50 | 1.1155 ms | 1.4509 ms | Separate serial control run; development-host variance/JIT boundary, not attributed to the patch |
| Completion labels / diagnostics | `active,id,name`; `{1003:1}` | `active,id,name`; `{1003:1}` | Identical functional result |

Temporary stopwatch instrumentation (removed before the final diff; raw logs retained) decomposed
the baseline rebuild:

- In the measured steady-state analysis, `main.ts` `CheckTopLevelStatements` took about 7.2-7.4
  ms; statement index 8 (`account.;`) alone took about 7.16-7.37 ms. The other main statements
  totaled roughly 0.1 ms and the imported `model.ts` recovery totaled roughly 0.2 ms.
- Inside that statement, `CheckPropertyAccessWithBase` -> `ResolvePropertyAccess` accounted for
  about 7.7-9.8 ms. At the next level, `TryGetPropertyType` with empty `propertyName` spent about
  7.1 ms; with additional temporary instrumentation the `ObjectType` branch attributed almost all
  of it to `TryGetObjectPrototypePropertyType`, while own property lookup, function-like fallback,
  index-signature lookup and `ReportMissingProperty` were each sub-millisecond. Instrumentation
  overhead widened the second run's absolute numbers but left the branch attribution unambiguous.
- Parser recovery represents the missing member name as `PropertyAccessExpressionSyntax.Name.Value == ""`.
  After the empty name misses own `Account` properties, `TryGetObjectPrototypePropertyType` reaches
  `_libraries.TryGetType("Object")` -> `TryGetInstantiatedInterfaceProperty`, forcing lazy resolution
  of bundled `Object` interface members to search for a property that cannot exist. The resulting
  semantic diagnostic is in turn discarded by `PopulateQueryIndexForSyntaxErrorModules`' diagnostic
  truncation. This is the dominant cost, rather than parsing or `SemanticQueryIndex.QueryCompletion`.

## Minimal change

In `Checker.ResolvePropertyAccess`, pass a new optional `skipEmptyNamePrototypeLookup` flag into
`TryGetPropertyType` only when `_allowQueryIndexRecoveryCheck && propertyName.Length == 0`. In the
`ObjectType` branch that flag skips only the function-like and Object-prototype fallbacks. Own
properties and explicit index signatures follow the unchanged original path; normal semantic
checking, valid element access (`obj[""]`), cross-snapshot state and generation ownership are unchanged.

## Targeted verification

- Offline single-node Release builds (`-m:1 -nr:false`, shared compilation disabled): test project
  0 warnings / 0 errors; final WarmLab build 0 warnings / 0 errors.
- `ProjectAnalysisCoreQueryTests`: **23/23** passed, TRX
  `artifacts/night/compA/outputs/trx/core-query-targeted-r2.trx` (SHA-256
  `BBC26E275A49DF9D880F82EDDFEE5BE50238A8B4B1FA6A430418B8D2492C52D6`). Adds two Facts:
  one checks empty-member recovery completeness for object and array receivers, and one checks old
  lease isolation after generation change, cancellation followed by recovery, concurrent completion
  serialization, and exact parity with an adjacent fresh cold snapshot.
- Real stdio LSP incremental/local-reuse targeted tests: **4/4** passed, TRX
  `artifacts/night/compA/outputs/trx/lsp-incremental-targeted-r2.trx` (SHA-256
  `35FDC876E0C158FC24D662762A5BAFB579FE26501C28B4C5EAD21FA16F224882`), including cold diagnostic
  parity, completion/close/cancel/error-recovery and in-flight rename cancellation.
- `tools/Lsp/test-lsp-completion.ps1`: **23/23 checks PASS**
  (`artifacts/night/compA/outputs/lsp-completion-report-r2.json`), including overlay version
  coherence, concurrent completions, cancellation while waiting for a snapshot, post-cancellation
  recovery, close/reopen and clean shutdown.
- WarmLab self-test: **11/11 PASS** (`artifacts/night/compA/outputs/warmlab-selftest-r2.json`).
- WarmLab functional differential against fixed Go (`--rounds 3 --warmup-rounds 1 --server-order go-first`):

| Run | Mode | Result | Rounds / process | Differential |
| --- | --- | --- | --- | --- |
| `warmlab-inc-3p1-go-first-r2` | `--incremental` | **PASS** | one PID per server, 4/4 health checks, 3/3 measured + 1 warmup | 0 critical, 38 informational, 0 server errors/timeouts |
| `warmlab-local-3p1-go-first-r2` | `--incremental-local` | **PASS** | one PID per server, 4/4 health checks, 3/3 measured + 1 warmup | 0 critical, 38 informational, 0 server errors/timeouts |

Both runs negotiated range sync (`syncKind=2`), sent 40 `didChange` notifications per client, and
passed every WarmLab completion-probe differential, including `active`, `id`, `name`, `nickname`.
WarmLab inputs, outputs and Go baselines are separated under
`artifacts/night/compA/{inputs,outputs,baselines}`. To keep evidence under `artifacts/night/compA`
and pass explicit pinned paths from this worktree, `tools/LspWarmLab/Program.cs` was temporarily
adjusted for its allowed artifact root and lazy default path lookup during these two runs, then
reverted; the final worktree has no `LspWarmLab` source diff and the final self-test passed.

## Evidence and hashes

All independent evidence is under `artifacts/night/compA/` (`inputs/` probe/fixtures and WarmLab
workspaces, `outputs/` probe JSON/logs, TRX, LSP reports, WarmLab product output/differential,
`baselines/` fixed Go WarmLab baselines); no old evidence was modified.

| Evidence | SHA-256 |
| --- | --- |
| `outputs/probe-syntax-baseline.json` | `EB357ECAAC1299B53348D2273D48E7E9730A20ABF4587E01D7594E756BB772A5` |
| `outputs/probe-syntax-candidate-final.json` | `17E901F68E9A67291AA117D10384535E4F7F6AA058CA5494F4339CA575297D73` |
| `outputs/probe-clean-candidate-final.json` | `CD559940C15275F31297EE0CB7AEEECB5D0E93BEE781788B582FE7DAB34C5525` |
| `outputs/probe-fallback-baseline.log` | `2CC0AF4C955E828383BC05842699873C5749EF18BD820181994111A1BAF23632` |
| `outputs/trx/core-query-targeted-r2.trx` | `BBC26E275A49DF9D880F82EDDFEE5BE50238A8B4B1FA6A430418B8D2492C52D6` |
| `outputs/trx/lsp-incremental-targeted-r2.trx` | `35FDC876E0C158FC24D662762A5BAFB579FE26501C28B4C5EAD21FA16F224882` |
| `outputs/lsp-completion-report-r2.json` | `FB46BE783A8176B4EAF6888366421DBA9FAB33F6FB0A22F03E70FDBB2B28268F` |
| `outputs/warmlab-selftest-r2.json` | `C9DC11944B581A57BD177E04E2B7B3B902B3969EE483FBBA1088608C0C3DBF32` |
| `outputs/warmlab-inc-3p1-go-first-r2/summary.json` | `4051B64EB4E9A8D7F6983324E2F8F8E4962F6F43FFA535A39EF172023F5C640C` |
| `outputs/warmlab-local-3p1-go-first-r2/summary.json` | `7AB6D5716A10CD67F40871C099580FB5DEE26B7CEA7FEFF72743A0E05D48F3D1` |

## Boundaries and remaining work

The attribution is scoped to the WarmLab Project A two-module syntax-recovery fixture and the
development host; no formal paired timing, confidence interval or general performance claim is made.
No full xUnit gate was run. The change is intentionally limited to the dominant empty-name
Object/Function prototype lookup for `Account`; other receiver kinds may still resolve their lazy
global interfaces on empty names, although the new object/array completeness test confirms current
query correctness. Integration should rerun the normal full correctness gate on a quiet dedicated
host before any release or performance conclusion.
