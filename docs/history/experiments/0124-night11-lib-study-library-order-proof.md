# Experiment 0124: library-load-order proof counterexamples and canonical-merge path

- Night11 migration: source libStudy experiment renumbered as Experiment 0124; source evidence remains read-only under `../n31-libStudy/artifacts/night/{libStudy,libProto,libB,libC}/`; fresh night11 libC evidence is under `artifacts/night/night11/libC/`; combined acceptance is Experiment 0128.

Date: 2026-12-31 (Asia/Shanghai), night 1231 / libStudy

- Status: **Diagnostic design — HOLD on product implementation.** No tracked compiler, test,
  host/tool, or deployment source was changed; only ignored probe inputs/scripts/outputs under
  `artifacts/night/libStudy/` were added. The current `4cb9884` fail-closed guard remains in
  place; the recommended forward path is canonical plan-order symbol merging plus a
  current-generation query trace certificate.
- Worktree: `n31-libStudy` on `night/n31-libStudy`, starting source HEAD
  `4cb98847206a8ec6112f151749fd00f9a6fe9e70` (Experiment 0100); this record and its index row
  are the only tracked documentation additions.
- Read-only inputs used: `../n31-vueInc` Experiments 0086 (`vueIncB`) and 0087 (`vueLeaf`),
  plus the accepted joinedB record in this worktree's Experiment 0099 and leafB provenance in
  `../n31-leafA` Experiment 0081. No sibling or old evidence path was written.
- Fixed oracle: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (rechecked).
- Independent ignored evidence root: `artifacts/night/libStudy/` with fixture inputs under
  `inputs/`, diagnostic-only probe code under `probes/`, cold/candidate/active/oracle outputs
  under `observations/probes/{baselines,outputs,active,oracle}/`, and current-Core semantic-local
  observer runs under `observations/observer/`. Separate input/output/baseline paths were kept.
- Constraints observed: no network, subagent, cross-thread message, goal, cleanup/deletion,
  old-evidence rewrite, commit, push, release, version/deployment change, project special case,
  full xUnit, or performance claim. Builds were offline single-node (`-m:1 -nr:false`).

## Why the Vue source-skip gate is still closed

`4cb9884` currently proves full-program library stability by comparing
`StringSequenceEqual(fullLoadedLibraries, previous.Result.LoadedLibraryFiles)` while skipped
modules still carry `ModuleLibraryQueries` (`IncrementalSemanticSession.cs:924`), and rejects
`binding-phase loaded-library closure changed` when the active subset's initial library list
differs (`IncrementalSemanticSession.cs:1442`). This is sound but coarse:

- `vueIncB` (Experiment 0086) reached real Vue incremental generations for `makeMap.ts`
  (124 checked / 135 skipped, exact cold/warm 45 diagnostics) while `cssVars.ts` and
  `featureFlags.ts` body edits still fell back at `LoadedLibraryClosureChanged`.
- `vueLeaf` (Experiment 0087) added module-attributed binding queries and required the active
  loaded sequence to be an order-preserving subsequence of the reconstructed full sequence.
  Real Vue falsified that condition: active 13 libraries began
  `lib.dom.d.ts, lib.es5.d.ts, ...`, while full 36 began
  `lib.es5.d.ts, lib.es2015.core.d.ts, lib.es2015.symbol.wellknown.d.ts, lib.dom.d.ts, ...`;
  `lib.dom` at full index 3 precedes `lib.es5` at full index 0. `featureFlags` similarly failed
  at active 34 / full 36. No real Vue source skip was delivered.

The real invariant cannot be "the active list happens to be a subsequence". It must be:
**every library query that contributed to a cached skipped-module diagnostic has the same
semantic merge input as in the current full program.** In current `BundledLibraryLoader`, that
input is not merely a set: `MergeLoadedInterfaces` (line 1338), `TryGetType` fallback (1194),
`TryGetValue` (1234), and `GetNamespaceScope` (1155) all enumerate `_loaded.Values` in insertion
order. Inserted interface declarations append properties in that order, and merged method
overloads preserve declaration order. Reordering the same library set can therefore change
symbol merge order, overload order, and diagnostic message order.

There is also a measurement trap in the current attribution: `LibraryQueryObservation`'s
`CandidateFiles` is filtered from `_plan.DeclarationIndex` (`BundledLibraryLoader.cs:244`), so it
is in **static plan order**, not actual merge order. In our `message-order-full` probe, baseline
and candidate both record `type:ReadonlyMap` candidate files as
`lib.es2015.collection.d.ts, lib.es2015.iterable.d.ts`, yet baseline actually merged
iterable-first (`[Symbol.iterator], entries, keys, values, ...`) and candidate merged
collection-first (`forEach, get, has, size, ...`). A per-query guard using only today's
`CandidateFiles` would therefore be unsound until merge order is canonicalized.

## Independent probe setup

`artifacts/night/libStudy/probes/LibraryOrderProbe` is an ignored diagnostic console project (assembly name
`tscs-incremental-observer` only to access Core internals); it is not product code. It records
raw full/subset compilations: module order, diagnostics, `InitialLoadedLibraryFiles`,
`LoadedLibraryFiles`, per-module query observations, query-loaded files, library dependencies,
and semantic/library callback counts. `loader-order` directly invokes the private library-file
loader only to inspect merge sensitivity under two requested orders. Full output is retained in
JSON under `observations/probes/`.

Offline single-node Release build of Core + IncrementalObserver + the probe: **0 warnings / 0
errors**. Current-Core observer runs used `--driver semantic-local`; all four completed with
**20/20 assertions** but recorded `FullRebuild`, `skippedFiles=0`, and one
`LoadedLibraryClosureChanged` fallback on generation 1. This is expected fail-closed behavior,
not a regression.

The independent oracle runner `probes/run_oracle.ps1` wrote command exits/stdout separately to
`observations/probes/oracle/`; its manifest records the verified Go commit and oracle SHA-256.

## Minimal counterexample matrix

All fixtures are tiny TypeScript projects under `artifacts/night/libStudy/inputs/sources/`; the
default compiler options mirror joinedB (`strict`, `noEmit`, `target: es2022`, `module: es2020`,
`moduleResolution: bundler`, `skipLibCheck`, plus an empty `@types/node` stub where needed).

| Probe | Minimal change | Observed tscs result | What it proves |
| --- | --- | --- | --- |
| `callback-order-isolated` | Baseline `a.ts: Map` then `z.ts: IteratorYieldResult`; candidate `a.ts` queries `IteratorYieldResult` then `Map`. | Same set `{collection, iterable, symbol.wellknown}`; load order `collection,iterable,...` → `iterable,collection,...`; skipped `z.ts` still only queries `IteratorYieldResult` (contributors `{iterable}`); 0 diagnostics both; project/library semantic-check callbacks 2/3 unchanged, while low-level `BundledLibraryLoad` pulses were 471 vs 472. Current guard: **FullRebuild fallback**. | Safe order/callback change exists and the whole-sequence guard false-falls back. With insertion-order merging kept, a **merge-view** proof accepts; with canonical plan-order merge, plan contributor sets match and it is plainly safe. |
| `callback-order-full` | Baseline `a.ts: IteratorYieldResult`, `z.ts: ReadonlyMap`; candidate `a.ts: number`. | Same 2-library set `[iterable, collection]` → `[collection, iterable]`; 0 diagnostics both; project/library check callbacks 2/2 unchanged, low-level load pulses 466 vs 462. Skipped `z.ts`'s `ReadonlyMap` merge order changes even though no diagnostic displays it. | Zero diagnostic delta is not sufficient evidence: the merged symbol layout changed. Current guard rejects; canonicalization makes the skipped query plan-order invariant. Callback counts/order alone are not a semantic fingerprint. |
| `message-order-full` | Same prefix swap with `z.ts: const bad: ReadonlyMap<string, number> = {}`. | Same 8-library set, first two swapped. Baseline TS2740 says `[Symbol.iterator], entries, keys, values, and 4 more`; candidate says `forEach, get, has, size, and 4 more`. Go oracle says `forEach, get, has, size, and 4 more` for **both** projects. | Message order is observable; lazy load order even differs from the oracle's fixed program order. |
| `symbol-merge-liborder` | Identical source `const p: Promise<[number, string]> = Promise.all([1, "x"])`; `lib` order `[es2015.promise, es2015.iterable, es5]` vs `[es2015.iterable, es2015.promise, es5]`. | Same 4-library set. Promise-first: **0 diagnostics**. Iterable-first: TS2322 `Promise<(string \| number)[]>` vs `Promise<[number, string]>`. Go oracle exits 0 for both. Direct `loader-order` shows `PromiseConstructor.all` return-signature order flips and `ReadonlyMap` property order flips. | Load/merge order can change actual symbol/overload semantics, not only message text. The current tscs overload order is also oracle-divergent in the iterable-first configuration. |
| `preload-stale-order` | Gen0 `a.ts: IteratorYieldResult`; gen1 `a.ts: number`; gen2 `z.ts: ReadonlyMap` mismatch. Compare fresh gen2 with an extra first-module preload of gen0's library. | Gen0 loaded **1** lib (`iterable`); fresh gen1 loaded **0** (legitimate 1→0 shrink); fresh gen2 loaded 8 starting `collection,iterable` with `forEach...`; simulated old preload gen2 started `iterable,collection` with `[Symbol.iterator]...`. Go oracle reports `forEach...` for both gen2 inputs. | Old-library preload makes the old equality tautological, hides closure shrink, and leaks stale order into later diagnostics. |
| `subsequence-nonempty` | Baseline `a.ts: IteratorYieldResult`; candidate `a.ts: AggregateError`; `z.ts` unchanged `ReadonlyMap` mismatch. Active subset compiles only `a.ts`. | Active loaded `[lib.es2021.promise]`, a strict **order-preserving subsequence** of candidate full `[lib.es2021.promise, collection, iterable, es5, ...]`. Yet skipped `z.ts`'s cached message is `[Symbol.iterator]...` while candidate full/oracle say `forEach...`. Current guard falls back; a naive subsequence rule would pass. | A subsequence check over active loads does not prove skipped-query effects changed safely (and the empty active sequence is always a subsequence). |

Supporting evidence hashes:

- Proof checker report `observations/probes/proof-report.json`: `08404BEB…0C51C72D`.
- Oracle manifest `observations/probes/oracle/manifest.json`: `C9C5AAD2…8CCDFC0F`.
- Semantic-local observer summaries (all 20/20 assertions, 1 fallback, 0 semantic skips):
  `callback-order-isolated` `1DDC48BB…84912619`, `callback-order-full`
  `7865AB16…E1E68523`, `message-order-full` `BC588D0B…566D5118`, `subsequence-nonempty`
  `121B6072…459DC740`.
- Key raw probe outputs: loader `ReadonlyMap` iterable-first
  `D8701A57…3F479E98`; promise-first loader `8EB28F3B…0DF2B843`; symbol-merge promise-first
  `1F8AB2CB…85251E88`; iterable-first `A86C0CFB…EF07A62D`; preload gen1 shrink
  `95FC8C6E…8BCDC7D7`; gen2 fresh `222FB4E7…E0724E7A`; gen2 preload-sim
  `4DC3FBC3…0641CD91`; subsequence full `80B5C378…7E5BD0A0`; active `647A342A…81984795`.
- Complete root provenance list (175 files; probe `bin/`/`obj/` excluded):
  `observations/libStudy-manifest.json` SHA-256 `07BB48C1…4A3194C9`.

Rejected/negative exploratory probes were retained rather than overwritten: explicit
`lib: ["es2022"]` kept the same `[iterable, collection]` order so `message-order` and
`callback-order` did not swap; `symbol-merge-string` (`String.replace`) produced no diagnostic
difference because merged overloads preserved all signatures. They are not used to establish
the findings above.

## Recommended proof algorithm: CanonicalMerge + query trace certificate

The maintainable solution is to remove insertion order from the semantic definition of a
loaded-library query, rather than building a more intricate exact-order/permutation proof.

### 1. Canonical static rank

For a fixed project input, assign every bundled library a rank equal to its position in the
static `BundledLibraryCatalog.LibraryPlan.EnabledFiles` sequence (configured `lib` roots plus
their reference closure). This sequence is immutable for a session, already deterministic, and
is the closest match to the oracle's fixed program file order in the probes above. Define:

```
CanonicalView(loadedSet, query=(kind,name)) =
    loaded libraries that declare `name` in `kind`, in static plan-rank order
```

Replace every insertion-order semantic traversal of `_loaded.Values` with `CanonicalView`:

- `MergeLoadedInterfaces` (base declaration tie-break, declaration order, member/overload order);
- `TryGetType` non-interface fallback;
- `TryGetValue` first non-namespace value and namespace-value merge;
- `GetNamespaceScope` merge;
- any cache rebuilt when a newly loaded file invalidates merged symbols.

Keep program declarations in their fixed program order (libraries before/program declarations
according to the desired precedence). The plan rank is a property of the configured project,
so two projects with different explicit `lib` orders may still have different configured ranks;
what disappears is any dependence on **which source module happened to ask first**.

Canonical ordering alone is not enough for oracle correctness. `symbol-merge-liborder` shows
`PromiseConstructor.all` overload ordering must also match oracle behavior (tuple/readonly-array
overload before the generic `Iterable` overload, or best-overload selection instead of
first-match). Add a direct loader test asserting canonical call-signature order and an end-to-end
test that `iterable-first` matches the pinned Go exit/output on `Promise.all`.

### 2. Query invariance and certificate

For a canonical loader, `EnsureCandidatesLoaded(name)` loads the complete static candidate list
for `name`; `CanonicalView` sorts the contributors by static rank. Hence each query result is a
pure function (for the fixed plan and program declarations):

```
Result(kind, name) = F(planDigest, programDeclarationDigest, kind, name, recursive queries)
```

It does not depend on callback order, which skipped module loaded a library first, or the active
subset's earlier library list. Recursive resolution induces on child queries (each child also
loads its complete static candidate list and canonicalizes).

Record per module, for binding and checking phases:

- ordered/observed library query keys (`type:X`, `value:X`, `namespace:X`), including nested
  queries triggered while resolving a library file;
- static plan digest/rank table and program-global/ambient declaration digest;
- content versions and diagnostic fingerprints already carried by the session.

For an incremental active subset `A` with unchanged skipped set `R`:

1. Existing graph, reverse-dependency, pinned-global/augmentation, content-version, and
   diagnostic-cache guards must pass.
2. Compile `A` with the canonical loader. Its active-module results equal what a full
   canonical compile would produce for those modules because `F` is independent of which
   skipped modules loaded libraries before them (subject to existing source-symbol dependency
   guards).
3. For each skipped module, its cached diagnostic was produced under the same canonical plan,
   and its source/program-global closure is unchanged; its query results therefore remain
   identical. For a fail-closed transition check, compare saved and replayed query fingerprints
   (`F`) or merged-symbol fingerprints; require equality, not equality of the raw
   `LoadedLibraryFiles` sequence.
4. Reconstruct/report the current full library closure in plan-rank order for telemetry and
   future sessions. Never inject the previous generation's library list into the current
   loader. If a canonicality/fingerprint assertion fails, return
   `LoadedLibraryClosureChanged` and full-rebuild.

When canonicalization first ships, existing diagnostic caches must be rebuilt once (or carry a
cache/version marker) because canonical messages intentionally move from lazy order
`[Symbol.iterator]...` to oracle-aligned plan order `forEach...`.

### Bridge if canonicalization is deferred

Keep today's fail-closed sequence guard unchanged, but do not replace it with a
`CandidateFiles`-only check or a subsequence check. A short-lived bridge could record, per
query event, the actual contributor files in `_loaded.Values` insertion order plus a structural
merged-symbol fingerprint, and compare those fingerprints for skipped/active events. That can
admit `callback-order-isolated` safely, but it remains more fragile than canonicalization and
still false-falls back on Vue body edits whose only differences are callback/load order.

## Explicitly unsafe shortcuts

- **Old-library preload is unsafe.** Preloading the previous full `LoadedLibraryFiles` list
  makes `active.LoadedLibraryFiles == previous.LoadedLibraryFiles` tautological. It masked the
  legitimate 1→0 closure shrink in `preload-stale-order` gen1 and caused gen2's stale
  iterable-first merge to emit a diagnostic message different from the fresh compile and
  oracle. Even after canonicalizing merge order, stale libraries change the loaded set and the
  closure reported to future generations; only the current generation's statically derived
  candidate closure is legitimate.
- **Simple subsequence release is unsafe.** It says nothing about the semantic state seen by
  skipped modules. `subsequence-nonempty` has a nonempty active sequence
  `[es2021.promise]` that is a valid subsequence of the current full sequence, yet skipped
  `ReadonlyMap` changes from iterable-first to collection-first and its cached TS2740 message
  becomes stale. An empty active sequence is trivially a subsequence in `message-order-full`.

## Short, testable forward path

1. **Add the merge-order invariant helper and tests first (no skip release yet).** Build a
   `CanonicalLibraryView` over `LibraryPlan.EnabledFiles`; replace the four semantic
   `_loaded.Values` loops. Failing cases to retain as tests: `loader-readonly-iterable-first`
   should match plan-order `forEach, get, has, size...` and the Go oracle; `loader-promise-
   promise-first` and `loader-promise-iterable-first` should expose the overload-order delta.
2. **Align overload selection with pinned Go.** Failing case:
   `symbol-merge-liborder/iterable-first` currently gives TS2322 on `Promise.all`, while the
   oracle gives exit 0 in both lib orders. Fix ordering/selection or verifier choice, then make
   canonical plan ordering irrelevant to the final type.
3. **Replace whole-sequence skipping proof behind a trace certificate.** Add binding+check
   per-module query-key/fingerprint capture, retain the existing coarse guard as the default
   until the certificate matches cold compiles for the Vue cohort, then switch semantics to
   `F`-invariance. Add the six fixtures above as short regression tests; `callback-order-
   isolated` must become a 1-active/unchanged-skipped incremental acceptance after canonical
   merge, while `message-order-full`, `symbol-merge-liborder`, `preload-stale-order`, and
   `subsequence-nonempty` must match Go and cold full output.
4. **Then revisit real Vue.** Re-run the `vueIncB` 6-generation sequence (especially
   `cssVars.ts`/`featureFlags.ts` body edits) and the `vueLeaf` binding attribution with the
   canonical loader. The certificate should permit those source skips only when every active
   and skipped query fingerprint is invariant; otherwise keep the normal fail-closed rebuild.

## Remaining boundaries

- This experiment wrote no product code and delivered no Vue source-skip claim. The current
  `4cb9884` code still conservatively full-rebuilds all four semantic-local probe sequences.
- The direct `loader-order` command invokes a private method via reflection; it is diagnostic
  evidence for merge sensitivity, not an API proposal. The `lib`-order probe changes project
  configuration between two independent compiles, not lazy order inside one incremental session.
- The invariance argument applies to the immutable bundled library plan and diagnostics-only
  sessions; runtime side effects, source-level global/augmentation dependencies, and non-library
  incremental invalidation remain governed by the existing graph/snapshot guards. Any future
  lazy library path that omits a static candidate or mutates a shared checker cache must keep
  its own fingerprint/fallback.
- No full xUnit, AOT, LSP/Watch host gate, or formal performance claim was run; old evidence and
  sibling worktree changes remain untouched.
