# Experiment 0125: static plan-rank library merging prototype

- Night11 migration: source libStudy experiment renumbered as Experiment 0125; source evidence remains read-only under `../n31-libStudy/artifacts/night/{libStudy,libProto,libB,libC}/`; fresh night11 libC evidence is under `artifacts/night/night11/libC/`; combined acceptance is Experiment 0128.

Date: 2026-12-31 (Asia/Shanghai), night 1231 / libProto

- Status: **Accepted prototype — targeted verification PASS; eligibility and closure guards unchanged.**
  Introduces canonical static-plan ordering for semantic library merges and a bounded
  constrained-array/tuple overload-order correction so source-file order cannot change
  `ReadonlyMap` merge order or the selected `Promise.all` return type. No eligibility, preload,
  `LoadedLibraryFiles`, or fallback-condition change was made.
- Base: clean source HEAD `4cb98847206a8ec6112f151749fd00f9a6fe9e70` plus the preserved
  Experiment 0124 diagnostic documentation from the preceding libStudy round. Experiment 0124
  evidence under `artifacts/night/libStudy/` and read-only `../n31-vueInc` Experiments 0086/0087
  remain untouched.
- Fixed oracle: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/libProto/` with `inputs/` fixtures,
  `probes/` diagnostic harnesses, `observations/baselines/before/` pre-change outputs,
  `observations/outputs/{after-rank,prototype}/` staged outputs, `observations/oracle/`,
  `observations/observer/`, `observations/tests/`, and separated real-project
  `observations/real/{baselines,outputs}/`.
- Constraints observed: no network, subagent, cross-thread message, goal, cleanup/deletion of
  old evidence, commit, push, release, version/deployment change, project special case, full
  xUnit, or performance claim. Builds used offline single-node MSBuild (`-m:1 -nr:false`).

## Prototype changes

### Static plan-rank library view

`BundledLibraryLoader` now derives a rank for every bundled library from the immutable
`BundledLibraryCatalog.LibraryPlan.EnabledFiles` sequence and caches the plan-ordered loaded
library view, invalidating it whenever a library file is actually loaded. All semantic merge
loops now use that view instead of `_loaded.Values` insertion order:

- `GetNamespaceScope` namespace merging;
- `TryGetType` non-interface fallback;
- `TryGetValue` first-value and namespace-value merging;
- `MergeLoadedInterfaces` declaration merge, member ordering, and overload ordering.

The cache is a read-only snapshot so nested library loads during value resolution keep the
existing snapshot semantics. Unknown files (outside the plan) use a deterministic filename
fallback after ranked files. `_loadedFileNames` and `LoadedFileNames` remain the real physical
load order; `LoadedLibraryFiles` is not reordered, synthesized, or preloaded.

### Bounded overload-order correction

`TypeResolver.OrderMergedOverloads` keeps every merged overload. For the merged family that
contains both an array/tuple-constrained generic signature and an unconstrained generic
signature whose parameter is `Iterable<...>`, it places the array/tuple-constrained signature
first while preserving relative order within each group. The existing `Iterable<T> | ArrayLike<T>`
ordering used by `Array.from` is unchanged. This is a bounded equivalent of the pinned Go
`resolveCall` subtype-before-assignability candidate pass for the `PromiseConstructor`
`all`/`race`/`allSettled`/`any` family: an array/tuple argument must choose the tuple-preserving
overload regardless of lazy library declaration order, while a non-array iterable such as
`Uint8Array` still reaches the `Iterable` overload.

### Regression tests

- Added `BundledLibraryPlanOrderRegressionTests` (2 Facts):
  `PlanRank_ReadonlyMapMessageIsIndependentOfSourceFileOrder` and
  `PlanRank_PromiseAllKeepsTupleAndIterableOverloads` (the latter uses both a tuple assignment
  and `Uint8Array` to prove neither overload was dropped).
- Updated `SemanticIncrementalJoinedBRegressionTests` only where its baseline expected the old
  lazy-order message `[Symbol.iterator], entries, keys, values`. The canonical baseline now
  asserts the pinned Go message `forEach, get, has, size` and asserts baseline/cold message
  equality; the `LoadedLibraryClosureChanged` fallback and recovery assertions are unchanged.
  The pre-fix 87/88 run and failure are retained in
  `observations/tests/incremental-targeted.trx`.

## Probe results

| Case | Before prototype | After prototype | Pinned Go |
| --- | --- | --- | --- |
| `source-order-merge` (baseline `a: IteratorYieldResult`, `z: ReadonlyMap bad`; candidate swaps files) | Baseline TS2740 says `[Symbol.iterator], entries, keys, values...`; candidate says `forEach, get, has, size...`; actual load order differs. | Both TS2740 messages say `forEach, get, has, size...`; actual loaded order remains `iterable,collection` vs `collection,iterable`. | Both say `forEach, get, has, size...` (exit 2). |
| Direct `ReadonlyMap` loader order (`iterable,collection` vs `collection,iterable`) | Requested order controls merged member order (`[Symbol.iterator]...` vs `forEach...`). | Both requested orders merge in plan order: `forEach,get,has,size,[Symbol.iterator],entries,keys,values`. | Plan-order message `forEach...`. |
| `Promise.all` clean assignment, `lib` `[es2015.promise, es2015.iterable, es5]` / reversed / default plan | Promise-first 0; iterable-first and default TS2322 `Promise<(string \| number)[]>` vs `Promise<[number, string]>`. | All three **0 diagnostics**; direct loader `all` retains both overloads and orders tuple return before `Promise<Awaited<T>[]>`. | All three exit 0. |
| `promise-all-iterable` (`Promise.all(new Uint8Array(...))`) | Not previously covered by assignment probe. | 0 diagnostics; iterable overload still selected when tuple constraint cannot apply. | Exit 0. |
| Exploratory `promise-all-default` with `.then(([n, s]) => ...)` | 3 TS2322 errors (includes the tuple assignment failure). | 2 TS2322 errors remain on `n`/`s`; assignment error is gone. | Exit 0. |

The two remaining `exploratory-promise-all-then` errors are a pre-existing mapped-tuple/thenable
inference gap (it was already 2 errors even in the pre-change promise-first project), not a new
regression; it is retained as a boundary rather than hidden.

## Behavioral verification

All builds were offline single-node and reported 0 warnings / 0 errors.

- Default observer `validate --long-steps 14`: **7 scenarios / 37 generations / 369/369
  assertions PASS**, summary SHA-256 `121E7027…CC1F982A`.
- Semantic 320-step observer (`semantic-suite --long-steps 320`): **6 / 345 / 3,477/3,477
  PASS**, skipped 1,015, checked 2,814, fallbacks 170 (exact baseline counts), summary
  `C00A77BD…6479DCE7`.
- Semantic-local 320-step observer (`semantic-local-suite --long-steps 320`): **7 / 351 /
  3,544/3,544 PASS**, skipped 2,626, checked 1,898, fallbacks 102 (exact baseline counts),
  summary `D1456B91…E1957800`.
- Rejected short observer run `semantic-suite --long-steps 56`: **836/837 assertions** passed;
  the only failure was the tool's category-coverage assertion (the 56-step seed did not cover
  every scenario category); all diagnostic cold/warm parity checks passed, and the standard
  320-step run above passed. Evidence retained with summary
  `F7C77F59…1EA83892`.

Targeted xUnit runs (Release, `-m:1 -nr:false`, `--no-build` after build):

- Bundled library / bundle / checker / module classes: **63/63 PASS** (`library-checker-targeted.trx`,
  SHA-256 `4766335F…56856FA5`).
- Overload / symbol-merge / relation classes: **92/92 PASS** (`overload-merge-targeted.trx`,
  `77F0E410…E5B1F91B`).
- Incremental/local-reuse/stress/session/plan + two new Facts: **90/90 PASS**
  (`incremental-plan-order-final.trx`, `1C2F12EC…BE84E18F`).

## Real-project default behavior

The default CLI (`src/TypeScriptCS.Cli/bin/Release/net11.0/tscs.dll -p ... --noEmit`) and the
fixed Go oracle were run against the read-only r6 inputs:

- Vue: `C:/Users/sdfly/source/repos/tscs/artifacts/real-projects/runs/20261225-r6/check/5c79f6d61f1e44599ad36da6d81f4ade/vue/work`
  (r5b immutable commit `66fe123e…`): Go exit 0/no output; tscs exit 2 with **42 diagnostics**.
- Hono: `C:/Users/sdfly/tscs-workspaces/n31-incA/artifacts/night/incA/inputs/hono-r6/work`
  (r5b immutable commit `10314ab3…`): Go exit 0/no output; tscs exit 2 with **53 diagnostics**.
- Normalized diagnostic lines (path prefixes removed, continuations included) are **exactly
  line-for-line and multiset identical** to the read-only r5b baseline candidate outputs:
  Vue old/new 59 lines (`sameOrder=true`, `sameMultiset=true`, missing 0, added 0), Hono
  old/new 100 lines (`sameOrder=true`, `sameMultiset=true`, missing 0, added 0).

This confirms the default full-compile behavior has no new drift on the real projects and that
eligibility/Vue skip conditions were not relaxed.

## Evidence hashes

- Before/after/oracle summary `observations/prototype-summary.json`:
  `C45AC2BD3B3C252F7E7842D7B18741A2B049A857926699EBA3C81587F6B3EF8F`.
- Oracle manifest `observations/oracle/manifest.json`: `41C56539…0F17561B`.
- Real-project manifest `observations/real/manifest.json`: `A49BD7DA…FA567657`;
  normalized comparison `observations/real/comparison.json`: `CC9404BD…11843962`.
- Key prototype outputs: source-order baseline `D4C55B75…56E5E044`, candidate
  `37D48C36…CBC464C9`; Promise iterable-first `9C01BF88…F38F2507`; loader ReadonlyMap
  `0DBDC9E5…FABE965F`; loader Promise `EB5D6941…7850B2AC`.
- Complete provenance list: `observations/libProto-manifest.json` (572 files, SHA-256
  `777AC452…279ADD99`).

## Remaining boundaries

- Plan rank follows the configured static `LibraryPlan.EnabledFiles`; a deliberate `lib`
  configuration change can still define a different plan rank, while source-file order can no
  longer change semantic merge order. This matches the configured program order; no
  cross-configuration caching claim is made.
- The overload correction is intentionally bounded to the merged array/tuple-constrained vs
  `Iterable` family. The full Go two-pass subtype/assignability candidate relation and the
  pre-existing mapped-tuple `.then` destructuring gap remain future work.
- `LoadedLibraryFiles` and eligibility/fallback logic were intentionally not changed. The
  existing sequence guard can still conservatively reject an order-only raw-load change even
  after canonical merging; Experiment 0124's query trace certificate and real Vue skip
  relaxation remain deferred.
- No full xUnit, AOT, LSP/Watch host gate, or formal performance claim was run; old evidence
  and sibling worktrees remain untouched.
