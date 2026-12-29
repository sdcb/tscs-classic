# Experiment 0044: Iterative diagnostic file-order DFS integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `4d34fc7935e3889505e6ff046e5167c8c4fa7a68`
  (Experiment 0043 documentation; product `decea646d3fe1c14f8ca73069c8cb28a87fbfdf9`).
- Candidate source/test commit:
  `afcd73d2a1e9f00ac59af06850c321c3430e5a10`
  (`fix: build diagnostic file order iteratively for deep module chains`).
- Status: **ACCEPTED**. No new regression relative to adjacent `dawn1`
  (`decea64`) or `night2` (`3c65a48`); all frozen gate outputs are
  unchanged. No push, release, remote access or performance claim.

## Scope and exact migration

The read-only sibling `../tscs-wt-diag-stack-20261230` (HEAD `decea64`,
which is the parent of this branch's starting docs commit) had exactly two
working-tree items:

1. `src/TypeScriptCS.Core/Semantic/ModuleBinder.cs` (+68 / −25): made
   `ModuleLinkContext.BuildDiagnosticFileOrder` `internal` for direct test
   coverage and replaced the recursive post-order DFS with an explicit heap
   `Stack<DiagnosticVisitFrame>` traversal.
2. Untracked `tests/TypeScriptCS.Tests/DiagnosticFileOrderStackTests.cs`
   (5,591 B, 4 Facts).

Both files were authored into this worktree with `apply_patch`; their
SHA-256 hashes match the sibling copies byte-for-byte:

- `ModuleBinder.cs`:
  `7A73C881E49ECC3DFF34B4845959BAA992DECB9D64AED873A69B4207140DC0DB`
- `DiagnosticFileOrderStackTests.cs`:
  `6205E4D3AECD42D4788F620ADA7D733CB19F80409B23DB966774A2F46BD40E8A`

No other source or test file changed. The sibling tree, pinned Go checkout
(`../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`) and
oracle `../tscs/artifacts/tools/tsgo.exe`
(`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`)
were read-only; old evidence and tracked test expectations were untouched.

## Independent DFS, 50,000-chain and cross-platform review

The iterative rewrite was reviewed before integration for exact equivalence
with the original post-order recursion:

- Callers call `visited.Add(root)` before entering `VisitDiagnosticModule`,
  matching the recursive entry check; null/empty dependency lists append the
  root directly (zero loop iterations).
- Frames hold `(module, nextDependencyIndex)`; a resolved unvisited dependency
  is marked visited before descent. A leaf dependency is appended immediately
  and the parent loop continues; a non-leaf dependency pushes
  `(module, dependencyIndex + 1)` followed by `(dependency, 0)`, so the child
  subtree finishes before the parent resumes.
- Missing, duplicate and already-visited edges are skipped in both forms;
  cycles/self-loops terminate and each reachable module is emitted once in the
  same post-order. Root lookup order (`DiagnosticRootFiles` raw lookup then
  `PathUtilities.GetFullPath`, unresolved skipped, duplicates deduplicated by
  `visited`) and the `_orderedModuleList` fallback are unchanged. The shared
  stack is drained after every root call. Complexity is O(V + E).

An independent Node differential model compared the two algorithms on 6,000
randomized graphs (cycles, self-loops, missing/duplicate edges, null/empty
dependency lists, duplicate/unresolved roots, case-sensitive/insensitive maps)
with **0 mismatches**; the fixed 6-module graph was `d, b, e, c, a, f` in both.

The new test file uses only virtual paths built with
`Path.Combine(Path.GetTempPath(), ...)` and in-memory `SourceText.FromString`;
it performs no disk/temp-directory I/O, locking or cleanup, so it is
cross-platform safe. The platform-comparer Fact branches on
`OperatingSystem.IsWindows()`, matching `ModuleLinkContext`'s own comparer
(independent of host file-system case sensitivity). The 50,000-node chain and
closing cycle exercise the continuation-frame path at every depth; frames sit
on the managed heap (~0.8 MB at peak for 50,000 frames) rather than the native
call stack. The live C# Fact passed in **256 ms**
(`00:00:00.2560084` TRX duration). Full review:
`artifacts/plan-b/dawn2/review/dfs-and-memory-review.md`.

## Verification

All local gates ran single-node (`-m:1 -nr:false`,
`UseSharedCompilation=false`, build servers disabled); full serial xUnit ran
once on clean candidate `afcd73d`. Evidence is under
`artifacts/plan-b/dawn2/`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 53.31 s displayed (53,706.3 ms) | `build/solution/` |
| Targeted xUnit: new diagnostic stack tests | **4/4** passed (50,000-chain Fact 256 ms) | `test-results/targeted-diagnostic-order-stack/` |
| Targeted xUnit: optional/property/setter | **28/28** passed | `test-results/optional-property-iter1/` |
| Targeted xUnit: `ProjectLoader` + `ProjectSnapshot` | **111/111** passed | `test-results/targeted-project-loader-snapshot/` |
| Targeted xUnit: spread/accessor/heritage | **103/103** passed | `test-results/targeted-spread-heritage/` |
| Targeted xUnit: semantic program/context + new tests | **18/18** passed | `test-results/targeted-semantic-context/` |
| Single full serial xUnit | **3,913 / 3,913 passed, 0 failed, 0 skipped**, 172,818.5 ms; TRX SHA-256 `524349A3C5414F746DEF89478E84479754414D70A14637B9851CB31B6F3E613B` | `test-results/full-serial/full.trx` |
| Native AOT | exit 0, 42,378.7 ms; `tscs.exe` 17,438,208 B, SHA-256 `F701DADFB2C7306DB9FF241410121E1D8EB81D54D0BE33484EE52F8A9908B66B`, `Version 0.4.0` | `build/aot/`, `publish/win-x64-aot-dawn2/` |
| Direct matrix (6 tools × 9 cases) | dawn2 matches Go on 8/9; legacy `file-order` identical old TS2304; dawn2 matches dawn1 on **9/9** normalized outputs | `probes/matrix/manifest.json`, `probes/matrix/comparison.json` |
| Emit check (6 tools × 3 cases) | dawn2 JS/`.d.ts` hash maps identical to dawn1 and `3c65a48` in **3/3**; JS matches Go for `emit-global`/`inheritance-emit`; existing declaration/spread gaps unchanged | `probes/emit-check/manifest.json`, `probes/emit-check/comparison.json` |
| Frozen 105 | **60 pass / 29 fail / 16 skip**, 35.9 s, clean repo, inputs unchanged, env denied 0; vs dawn1 **0 changed (105/105 identical)**; vs night2 **0 changed** | `blind-13x6/`, `comparisons/blind-vs-*.json` |
| Official 949 | **748 pass / 71 fail / 130 skip**; 10/10 suites exit 0, `infraOk=true`, `inputsUnchanged=true`, suite elapsed sum 180.6 s; vs dawn1 **0 changed across 949**; vs night2 **0 changed** | `official949/`, `comparisons/official949-*-vs-*.json` |
| r6 default (90 s) | **Vue timed out** at 90,033.8 ms (exit 1, 0 diagnostics, preserved); Hono **78** (6,400.4 ms), routing-controllers **0/pass**, ts-essentials **0/pass**; binary unchanged, env denied 0 | `r6-check-default/`, `comparisons/r6-raw-default-vs-*.json` |
| r6 Vue 240 s extension | completed 83,639.7 ms compiler time (92,481.5 ms worker), exit 2, **123 diagnostics**, no timeout; `-TimeoutSeconds 240 -Filter vue` | `r6-check-vue-240s/` |
| r6 four-project effective view | `r6-effective-240s` (240 s Vue + default other three) vs dawn1 and night2: **0 added / 0 removed**, byte-identical stdout all four, inputs identical; counts **123 / 78 / 0 / 0** | `r6-effective-240s/`, `comparisons/r6-vs-*.json` |

### Direct matrix details

All cases exit 2; normalized dawn2 diagnostics are identical to dawn1 on all
nine cases (Go-exact except the pre-existing legacy global-`.ts` gap):

| Case | Go / dawn1 / dawn2 |
| --- | --- |
| `inheritance` | `{ p: number; q: string; m: boolean; }` |
| `file-order-dts` | `{ b: number; a: string; }` |
| `file-order-module` | `{ a: string; b: number; }` |
| `file-order` (legacy global `.ts`) | TS2304 `Cannot find name 'A'` identical to dawn1/`3c65a48` (Go: TS2741) |
| `file-order-dependency-alias` | `{ zeta: string; app: number; }` |
| `file-order-transitive-dependency` | `{ leaf: string; middle: number; entry: boolean; }` |
| `file-order-glob-explicit` | `{ zed: string; alpha: string; mike: number; }` |
| `file-order-glob-only` | `{ local: boolean; mike: number; zed: string; }` |
| `file-order-reference-path` | `{ a: string; b: number; }` |

### Emit details

- `emit-global`: dawn2 and dawn1 both emit `b.js` `BEF9F60C…B6A0` (same as
  Go) and `b.d.ts` `22C78D06…42F6` (Go `0DA586C6…B1D4`; existing gap).
- `inheritance-emit`: dawn2 and dawn1 both emit `index.js`
  `1438FBAE…97F2` (same as Go) and `index.d.ts` `D6E50E29…8374` (Go
  `D4C87A6F…5571`; existing gap).
- `emit-order`: all emitted hashes identical to dawn1/`3c65a48`
  (`a.d.ts=58F11B4C…`, `a.js=D43AA81F…`, `b.d.ts=93C43E72…`,
  `b.js=689464A0…`, exit 0); pre-existing spread emit differences from Go
  unchanged.

### r6 Vue timeout handling

The raw default 90 s run retained Vue's timeout result
(`candidateTimedOut=true, elapsedMs=90033.803, exit=1, diagnostics=0`). A
separate conditional extension (`-TimeoutSeconds 240 -Filter vue`) completed
with 123 diagnostics, exit 2, no timeout, identical stdout to dawn1/night2.
The `r6-effective-240s` directory only composes the completed 240 s Vue
output with the other three default projects for the four-project
comparison; raw `r6-check-default` and `r6-check-vue-240s` remain intact.
`compare-r6.ps1` in this round's ignored scripts was corrected to read
nested `parameters.timeoutWasExplicit` and record elapsed times.

## Comparison against dawn1 and night2

- **Frozen 105**: 60 pass / 29 fail / 16 skip; 105/105 identical to dawn1 and
  night2 (0 changed, 0 status, 0 oracle); silent counts stay 1/4 and env
  denied 0.
- **Official 949**: 748 pass / 71 fail / 130 skip; all ten suites have 0
  changed, 0 status and 0 oracle changes against both dawn1 and night2;
  `infraOk=true`, inputs unchanged.
- **r6**: raw default comparison shows only the Vue 90 s timeout (0 added,
  other three byte-identical); the effective 240 s view has 0 added / 0
  removed and byte-identical stdout for Vue 123, Hono 78,
  routing-controllers 0/pass, ts-essentials 0/pass against both references.

## Retained tooling details and reusable scripts

- The Release solution build rebuilt the ignored local conformance runner
  from pinned `A31959A0…8A5F` to `1B31C52A…4D90`. The pinned runner was
  restored read-only from
  `../tscs/tools/Conformance/bin/Release/net11.0/tscs-conformance.exe` before
  the frozen gates and logged in `logs/frozen-runner-restore.txt`.
- The dawn2 `scripts/` copies were adapted from `dawn1` with round-relative
  output guards and pins, and parameterized by `-RoundRoot`, candidate and
  adjacent-reference label/path/hash. Matrix/emit scripts emit
  `comparison.json` against Go, legacy `3c65a48`, reference `dawn1` and
  current `dawn2`.
- `scripts/run-round-gates.ps1` is a parameterized serial orchestrator
  (`Build,Targeted,FullXunit,Aot,Probes,Blind,Official949,R6,Compare` or
  `All`, `-DryRun` validated) and `scripts/USAGE.md` records copy-paste
  commands for the next round. All remain under this round's ignored
  artifacts, outside the commit.
- No candidate patch was rejected and no HOLD condition arose.

## Boundaries

This change alters only traversal mechanism and test visibility; semantic and
emission behavior is unchanged. Existing boundaries remain: legacy global
`.ts` TS2304 (`file-order`), direct/optional/union spread display gaps,
merged interface setter-first read type `p undefined` vs Go `number`,
declaration emit of expanded spreads `{}`, frozen 105 29 fail / 16 skip,
official 949 71 fail / 130 skip, r6 Vue 123 / Hono 78 vs oracle 0. No old
evidence, oracle, sibling tree, tracked test expectation, version or
deployment config was modified; nothing was pushed or released and no
performance claim is made.

## Evidence map

- Full independent report, scripts, logs and evidence:
  `artifacts/plan-b/dawn2/README.md`, `artifacts/plan-b/dawn2/scripts/`.
- Independent DFS/memory review and differential results:
  `artifacts/plan-b/dawn2/review/dfs-and-memory-review.md`,
  `artifacts/plan-b/dawn2/review/dfs-equivalence-check.mjs`,
  `artifacts/plan-b/dawn2/review/dfs-equivalence-results.json`.
- Starting state, tool/source hashes, port patch and candidate commit:
  `artifacts/plan-b/dawn2/starting-state/`.
- Build and AOT: `artifacts/plan-b/dawn2/build/{solution,aot}/`,
  `artifacts/plan-b/dawn2/publish/win-x64-aot-dawn2/`.
- Targeted and full xUnit: `artifacts/plan-b/dawn2/test-results/`.
- Direct probes: `artifacts/plan-b/dawn2/inputs/`,
  `artifacts/plan-b/dawn2/probes/{matrix,emit-check}/`.
- Frozen 105: `artifacts/plan-b/dawn2/blind-13x6/`.
- Official 949: `artifacts/plan-b/dawn2/official949/`.
- r6: `artifacts/plan-b/dawn2/{r6-check-default,r6-check-vue-240s,r6-effective-240s}/`.
- Comparisons: `artifacts/plan-b/dawn2/comparisons/`.
- Frozen runner restore log: `artifacts/plan-b/dawn2/logs/frozen-runner-restore.txt`.
