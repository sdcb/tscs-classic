# Experiment 0043: Night-order diagnostic file index and inherited FirstDeclaration integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `01c54f7f1f2c33182ecd02b9a28640f6e98cda56`
  (Experiment 0042 documentation; product base
  `3c65a485da2fe3f2687c9d7b25d46cfc6e4f1d46`).
- Candidate source/test commit: `decea646d3fe1c14f8ca73069c8cb28a87fbfdf9`
  (`fix: order spread diagnostics by inherited declaration and program file index`).
- Status: **ACCEPTED**. No new regression relative to `3c65a48` or `0fb1fd4`;
  frozen 105, official 949 and r6 four-project outputs are unchanged from
  `3c65a48`, and the full serial xUnit count increases only by the nine new
  Facts. No performance claim, push, or release.

## Scope and narrowing of the nightOrder P2 fixes

The read-only reference was the uncommitted change in
`../tscs-wt-spread-order-20261229` and its
`artifacts/plan-b/nightOrder/summary.md`. Two P2 regressions introduced by
`3c65a48` were reproduced against pinned Go `89d5d5b`:

1. Interface/class inheritance copied a setter-first property with
   `Declaration` (the getter) but dropped `FirstDeclaration` (the earliest
   setter), turning Go's `{ p; q; m }` into `{ q; p; m }`.
2. Cross-file merged-spread ordering compared declaration source paths by
   ordinal path instead of the declaration source file's index in the
   program, turning Go's explicit `files: ["b.ts", "a.d.ts"]` order
   `{ b; a }` into `{ a; b }`.

The sibling candidate removed both `Order(StringComparer.Ordinal)` calls from
`ProjectLoader`. That preserves config literal order for `file-order-dts`, but
it also changes the default `SourceFiles` order (and therefore old tests, glob
handling and emission-facing project order) and makes `file-order-module`
wrong: for `files: ["b.ts", "a.ts"]` where `b.ts` imports `a.ts`, Go's file
collector appends dependency `a.ts` before importer `b.ts` (`{ a; b }`), while
the sibling's root-first order yields `{ b; a }`.

This integration therefore kept `ProjectLoader.SourceFiles` sorted exactly as
before and added a diagnostic-only file-ordering pipeline:

- `CompilerProject.DiagnosticRootFiles` records the Go root task order
  (literal `files` in config order, then wildcard matches, then explicit type
  directive files). `ProjectLoader` still emits its historical sorted
  `SourceFiles`; all old loader/glob/snapshot assertions are untouched.
- `SourceModule.DiagnosticDependencies` records resolved dependencies in the
  existing graph-processing order (triple-slash reference paths, static
  imports/exports, type-only/dynamic references, plus late `EnsureGraphModule`
  and triple-slash type-reference edges).
- `ModuleLinkContext.BindModules` builds a per-program post-order DFS file
  index following pinned `internal/compiler/filesparser.go collectFiles`
  (root order and dependency-before-importer), including bundled libraries
  before program files. It stores the immutable `SourceText -> index` table in
  that program's `SemanticProgramContext`.
- `SpreadPropertyCollector` compares declarations through the active program
  context's index; standalone contexts retain the previous ordinal-path
  fallback.
- `SnapshotProjectCloner` preserves `DiagnosticRootFiles`, so snapshot
  compilation and replay produce the same diagnostic order as one-shot
  project compilation.
- `TypeResolver` propagates `FirstDeclaration ?? Declaration` through the
  interface/class inheritance copy, merge and combined base/own member paths,
  keeping accessor `Declaration` semantics; pinned Go provenance is recorded
  in the source comments.

All changes were authored in this worktree with `apply_patch`; no sibling tree,
oracle checkout, old evidence, or tracked test expectation was modified.

## Verification

All local gates ran single-node with node reuse disabled; the full serial
xUnit run occurred once. Evidence is under `artifacts/plan-b/dawn1/`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 6.272 s (incremental after the targeted build) | `build/solution/` |
| Targeted xUnit (optional/property/setter) | **28/28** (19 old Facts + 9 new Facts) | `test-results/optional-property-iter1/` |
| Targeted xUnit (`ProjectLoader` + `ProjectSnapshot`) | **111/111** | `test-results/targeted-project-loader-snapshot/` |
| Targeted xUnit (spread/accessor/heritage cohort) | **103/103** | `test-results/targeted-spread-heritage/` |
| Single full serial xUnit | **3,909 / 3,909 passed, 0 failed, 0 skipped**, 204.404 s; TRX SHA-256 `F36611314C42237FC4BE6609AF7C0CCAC43F77A8567CE684FFAF8BCC09049D1C` | `test-results/full-serial/full.trx` |
| Native AOT | exit 0, 32.160 s; `tscs.exe` 17,434,624 B, SHA-256 `58977534738BA03B25BEA2102984D9DFFACFBD9FA00526322A72A5E5314010FB`, `Version 0.4.0` | `build/aot/`, `publish/win-x64-aot-dawn1/` |
| Direct matrix (Go / `0fb1fd4` / `4b00ba4` / `3c65a48` / dawn1) | 9 cases; dawn1 matches Go exactly on inheritance, explicit `.d.ts` files, module dependency-first, dependency alias, transitive dependency, reference path, explicit+glob and glob-only; `file-order` remains byte-identical to `3c65a48`'s old TS2304 | `probes/matrix/manifest.json`, `probes/matrix/comparison.json` |
| Emit check (five tools) | 3 cases; dawn1 emitted JS and `.d.ts` hashes are identical to `3c65a48` in all cases; JS matches Go for `emit-global` and `inheritance-emit`; existing declaration-emit ``{}`` gaps unchanged | `probes/emit-check/manifest.json` |
| Frozen 105 (`blind-13x6`) | **60 pass / 29 fail / 16 skip**; clean repo, inputs unchanged, environment denied 0; vs `3c65a48` **0 changed (105/105 identical)**, 0 oracle changes; vs `0fb1fd4` 3 changed (same as night2), 1 status, 0 oracle | `blind-13x6/`, `comparisons/blind-vs-night2-3c65a48.json`, `comparisons/blind-vs-0fb1fd4.json` |
| Official 949 | **748 pass / 71 fail / 130 skip**; 10/10 suites exit 0, `infraOk=true`, `inputsUnchanged=true`; vs `3c65a48` **0 changed across all 949**, 0 oracle changes; vs `0fb1fd4` 1 improvement (`heldout-v9` fail→pass), 0 oracle changes | `official949/`, `comparisons/official949-*-vs-night2-3c65a48.json`, `comparisons/official949-*-vs-0fb1fd4.json` |
| r6 default (90 s) | Vue **123** in 82.87 s (no timeout), Hono **78**, routing-controllers **0/pass**, ts-essentials **0/pass**; all outputs byte-identical to `3c65a48`, 0 added diagnostics, inputs identical, binary unchanged | `r6-check-default/`, `comparisons/r6-vs-night2-3c65a48.json`, `comparisons/r6-vs-0fb1fd4.json` |
| r6 Vue 240 s extension | Not required: default Vue completed under 90 s and did not time out | `r6-check-default/anchor-summary.json` |

### Direct matrix details

All matrix instances exit 2 except `emit-order` (exit 0). The normalized
dawn1 diagnostics (relative to `<case>`) are Go-identical except the documented
legacy global-`.ts` gap:

| Case | Go | `3c65a48` | dawn1 |
| --- | --- | --- | --- |
| `inheritance` | `{ p: number; q: string; m: boolean; }` | `{ q: string; p: number; m: boolean; }` | Go-exact |
| `file-order-dts` | `{ b: number; a: string; }` | `{ a: string; b: number; }` | Go-exact |
| `file-order-module` | `{ a: string; b: number; }` | Go-exact | Go-exact (preserved) |
| `file-order-dependency-alias` | `{ zeta: string; app: number; }` | `{ app: number; zeta: string; }` | Go-exact |
| `file-order-transitive-dependency` | `{ leaf: string; middle: number; entry: boolean; }` | `{ entry: boolean; middle: number; leaf: string; }` | Go-exact |
| `file-order-glob-explicit` | `{ zed: string; alpha: string; mike: number; }` | `{ alpha: string; mike: number; zed: string; }` | Go-exact |
| `file-order-glob-only` | `{ local: boolean; mike: number; zed: string; }` | Go-exact | Go-exact |
| `file-order-reference-path` | `{ a: string; b: number; }` | Go-exact | Go-exact |
| `file-order` (legacy global `.ts`) | TS2741 `{ b: number; a: string; }` | `b.ts(4,25) TS2304 Cannot find name 'A'.` | identical to `3c65a48`; single TS2304, not expanded |

The old `file-order` TS2304 is an existing tscs cross-file global-script
resolution gap (also present in `0fb1fd4`/`4b00ba4`/`3c65a48`); this change
does not widen it. Explicit `files`, wildcard/glob roots, `.d.ts` files,
transitive imports and reference paths are all covered by the new Facts and by
the independent matrix.

### Emit details

`emit-global`: dawn1 and `3c65a48` both emit `b.js`
`BEF9F60C6E820B87AD77AA0967127B6881D77A259AC1133E617D1B58C972B6A0`
(same as Go) and `b.d.ts`
`22C78D0614E95EBCEBB10F4EC5E88BCE3D1FDAC4C54711555CA7FFB195B942F6`
(Go expands the spread to `0DA586C6…B1D4`; the existing declaration-emit
``{}`` gap is unchanged).

`inheritance-emit`: dawn1 and `3c65a48` both emit `index.js`
`1438FBAE41FC8ADC6D1E8C9ED56E6F1BECC3682E0C5C525CE43F8E0137AF97F2`
(same as Go) and `index.d.ts`
`D6E50E29E96AB1AE49804ECCBC8FEE61800BB942D6661A3CA28FCC51F14F9837`
(Go `D4C87A6F…5571`; existing gap unchanged).

`emit-order`: all emitted files are hash-identical to `3c65a48`
(`a.d.ts=58F11B4C…`, `a.js=D43AA81F…`, `b.d.ts=93C43E72…`,
`b.js=689464A0…`, exit 0); its pre-existing JS/declaration spread-emit
differences from Go are unchanged.

## Comparison against `3c65a48` and frozen `0fb1fd4`

- Against adjacent accepted `3c65a48`: matrix fixes seven diagnostic cases to
  Go-exact while preserving `file-order-module`, glob-only, reference-path and
  the old TS2304 exactly; emitted JS/declaration hashes are identical; frozen
  105 is 105/105 identical; official 949 is 949/949 identical across all ten
  suites; r6 four projects are stdout byte-identical with 0 added diagnostics.
- Against frozen `0fb1fd4`: frozen 105 keeps the same 3 safe1 changes (1
  status, 0 oracle changes); official 949 keeps the single heldout-v9
  fail→pass (1 change, 0 oracle changes); r6 has 0 added diagnostics
  (Hono 81→78, routing-controllers 14→0; Vue 123 and ts-essentials 0
  unchanged).

## Retained attempts and tooling details

- **Rejected sibling-wide loader change:** removing `ProjectLoader` ordering
  was not adopted because it changed `file-order-module` from Go-exact
  `{ a; b }` to `{ b; a }`, changed glob/default `SourceFiles` ordering, and
  required changing three old assertions. The narrow diagnostic index above
  passes the required Go comparisons without those changes.
- **AOT wrapper attempt 1:** the first wrapper emitted a malformed batch
  command with a line break inside the quoted `call` path and exited before
  `dotnet publish`; its logs and command are retained at
  `build/aot-attempt1/`. After fixing the wrapper
  quoting, final AOT publish exited 0 (`build/aot/`). The AOT metadata was
  captured before the candidate commit and records starting HEAD `01c54f7`;
  all source hashes are identical before and after commit.
- **Frozen 105 attempt 1:** `eng/conformance.ps1` correctly rejected the dirty
  worktree before any case ran; the invocation is retained at
  `blind-13x6-attempt1-dirty/`. Candidate commit `decea64` was then created
  locally (permitted for the integration branch), and the clean-tree final run
  completed with `repo.clean=true`.
- **Matrix/emit script dry runs:** managed dry runs `probes/matrix-managed*`
  and `probes/emit-managed/` exposed path-normalization and property-name
  typos in the evidence scripts; they are retained and are not final gate
  evidence. Final scripts are under `scripts/`.
- **Frozen conformance runner:** the Release solution build rebuilt the
  ignored local runner; the read-only main-tree runner was restored to the
  pinned `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`
  and logged at `logs/frozen-runner-restore.txt`.

## Boundaries and remaining gaps

- Cross-file global `.ts` script resolution still reports the existing
  TS2304 (`file-order` probe); Go resolves `A` and reports TS2741 instead.
  This change keeps the diagnostic set identical to `3c65a48` and does not
  attempt the broader global-script lookup fix.
- Existing 0042 boundaries remain: direct `{ a: number } & number[]` spread
  still yields `{}`; optional/union display retains array-member/type-parameter
  display differences; merged interface setter-first read type remains
  `p: undefined` versus Go `p: number`; declaration emit of expanded spreads
  still differs from Go (`{}` versus expanded properties).
- Frozen 105 retains 29 fail / 16 skip; official 949 retains 71 fail / 130
  skip; r6 retains Vue 123 and Hono 78 diagnostics versus oracle 0.
- No old evidence, oracle, sibling worktree, tracked test expectation, version
  or deployment configuration was modified; nothing was pushed or released.

## Evidence map

- Full independent report, scripts, logs and evidence map:
  `artifacts/plan-b/dawn1/README.md`, `artifacts/plan-b/dawn1/scripts/`.
- Starting state, candidate patch, source hashes and commit:
  `artifacts/plan-b/dawn1/starting-state/`.
- Build and AOT: `artifacts/plan-b/dawn1/build/{solution,aot}/`,
  `artifacts/plan-b/dawn1/publish/win-x64-aot-dawn1/`.
- Targeted and full xUnit: `artifacts/plan-b/dawn1/test-results/{optional-property-iter1,targeted-project-loader-snapshot,targeted-spread-heritage,full-serial}/`.
- Direct probes: `artifacts/plan-b/dawn1/inputs/`,
  `artifacts/plan-b/dawn1/probes/matrix/`,
  `artifacts/plan-b/dawn1/probes/emit-check/`.
- Frozen 105: `artifacts/plan-b/dawn1/blind-13x6/`,
  `artifacts/plan-b/dawn1/comparisons/blind-vs-*.json`.
- Official 949: `artifacts/plan-b/dawn1/official949/`,
  `artifacts/plan-b/dawn1/comparisons/official949-*.json`.
- r6: `artifacts/plan-b/dawn1/r6-check-default/`,
  `artifacts/plan-b/dawn1/comparisons/r6-vs-*.json`.
- Retained rejected/tooling attempts:
  `artifacts/plan-b/dawn1/build/aot-attempt1/`,
  `artifacts/plan-b/dawn1/blind-13x6-attempt1-dirty/`,
  `artifacts/plan-b/dawn1/probes/matrix-managed*/`,
  `artifacts/plan-b/dawn1/probes/emit-managed/`.
