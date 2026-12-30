# Experiment 0126: night1231 libB review counterexample verification and safe plan-order fixes

- Night11 migration: source libStudy experiment renumbered as Experiment 0126; source evidence remains read-only under `../n31-libStudy/artifacts/night/{libStudy,libProto,libB,libC}/`; fresh night11 libC evidence is under `artifacts/night/night11/libC/`; combined acceptance is Experiment 0128.

Date: 2026-12-31 (Asia/Shanghai), night 1231 / libB

- Status: **Accepted corrected prototype — targeted tests, complete observer smoke and real-project
  default comparison PASS.** The review's plan-rank finding was confirmed and fixed with the exact
  pinned-Go global lib priority; its exact overload example did not reproduce against Go, while a
  separate middle-slot counterexample did confirm a new regression. Global declaration-group reversal
  was tested and rejected; the final overload change is a local slot-preserving rule plus Go-ordered
  top-level call/construct signature groups.
- Base: HEAD `4cb98847206a8ec6112f151749fd00f9a6fe9e70` plus preserved Experiments 0124/0125.
  Experiments 0124/0125 and their `artifacts/night/{libStudy,libProto}/` evidence remain untouched.
- Fixed oracle: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/libB/` with `inputs/`, `probes/`,
  `observations/baselines/{pre-prototype,review-before}/`, staged outputs, oracle manifests,
  observer-final smoke outputs, targeted TRX files, and real-project baselines/outputs.
- Constraints observed: no network, subagent, cross-thread message, goal, cleanup/deletion or rewrite
  of prior evidence, commit, push, release, version/deployment change, project special case, full
  xUnit, or performance claim. Builds were offline single-node (`-m:1 -nr:false`).

## Independent review verification

### 1. Plan rank was not Go's lib order — confirmed and fixed

Pre-prototype `4cb9884` used lazy insertion order; libProto used reference-closure BFS
`LibraryPlan.EnabledFiles` order. Pinned Go uses `tsoptions.Libs` global key priority in
`internal/compiler/fileloader.go getDefaultLibFilePriority/sortLibs`, so default `es2022`
puts `lib.es5.d.ts` first and `lib.es2022.regexp.d.ts` late.

`regexp-plan-rank` (target es2022, `a.ts: Uppercase<string>`, `z.ts: RegExp = {}`):

- pre-prototype: `exec, test, source, global, and 14 more` (same as Go);
- libProto BFS rank: `hasIndices, exec, test, source, and 14 more` (new regression);
- final: `exec, test, source, global, and 14 more` (Go-exact).

`BundledLibraryLoader` now embeds the exact 107-key `tsoptions.Libs` order with provenance and
maps `lib.d.ts`/`lib.es6.d.ts` to priority 0, known basename keys to `index + 1`, and unknown or
`.full.d.ts` files to `Libs.Length + 2`, matching `getDefaultLibFilePriority`. Semantic merge
loops still use a cached snapshot invalidated on real loads; `_loadedFileNames`/`LoadedFileNames`
and `LoadedLibraryFiles` remain actual physical load order.

The product priority order was compared with `tsgo --listFilesOnly` across seven default/explicit
configurations using `compare_plan_order.py`: **7/7 exact sequences**:

| Configuration | Go libs | Merge-order libs | Exact |
| --- | ---: | ---: | --- |
| default es2017 | 30 | 30 | yes |
| default es2020 | 51 | 51 | yes |
| default es2022 | 63 | 63 | yes |
| default esnext | 93 | 93 | yes |
| explicit mixed `lib` | 16 | 16 | yes |
| explicit iterable-first | 6 | 6 | yes |
| explicit promise-first | 6 | 6 | yes |

### 2. Exact review overload counterexample — oracle claim disproved by measurement

For the review source (`Iterable<T>` overload declared first, `readonly unknown[]` overload
second, call `f.f([1])` assigned to `"iterable"`):

- pre-prototype tscs: exit 0 (selected `"iterable"`);
- libProto: TS2322 `"array"` not assignable to `"iterable"`;
- pinned Go: **TS2322 `"array"` not assignable to `"iterable"`**;
- final tscs: TS2322 `"array"` not assignable to `"iterable"`.

Thus this exact review example is not a new regression: Go selects the later interface declaration's
`"array"` overload, and libProto already matched it. The review's premise that Go preserves the
earlier name-root iterable group here is incorrect. Go's `reorderCandidates` preserves order for
same-parent overloads (top-level functions), but inserts each later interface declaration parent group
before earlier groups (observed in the permutation and call/construct fixtures).

The broad libProto rule still had a real conceptual defect, confirmed independently by a new
counterexample. In `overload-middle-duplicate2`, declarations are
`unknown -> Iterable -> array -> unknown` and the call assigns to `"same"`:

- pre-prototype: exit 0; Go: exit 0;
- libProto broad array promotion: TS2322 `"array"` not assignable to `"same"` (new regression);
- final local slot rule: exit 0 (regression fixed).

The six-order `overload-permutation-matrix` also showed libProto moved array signatures to the
front even when unrelated declarations occupied earlier slots. Final selected types are
`[unknown, array, array, array, array, array]`, versus pre-prototype
`[unknown, array, array, iterable, iterable, array]` and Go
`[array, iterable, unknown, array, array, iterable]`: positions 4/5 now match Go, positions
1/2/3/6 remain the same pre-existing mismatch and no previously Go-matching position regressed.

## Rejected global declaration-group reversal

A trial prepended every newly merged interface declaration group for named method overloads (matching
Go `reorderCandidates`'s parent-group reversal globally). It was rejected:

- first run broke within-declaration method order because `AddOrMergeMemberProperty` resolves
  signatures one by one inside a single declaration; `ReduceOverloadSelectionRegressionTests`
  fell to **89/92** (3 failures). Preserving within-declaration order restored the cohort, but:
- real Hono default output changed three auxiliary lines in residual false positives
  (`String.match` `{[Symbol.match]...}` to `string | RegExp` and `Set` constructor
  `readonly unknown[]` to `Iterable<string, any, any>`); the rejected comparison is retained at
  `observations/real/comparison.json` (missing 3 / added 3);
- even replacing named-method global reversal with the local slot rule still left the one-line
  `SetConstructor` drift, retained at `observations/real-final/comparison.json` (missing 1 /
  added 1).

The final solution keeps only the proven local changes:

1. **Named method overloads:** preserve source/declaration-group order; promote array/tuple-constrained
   signatures only within positions already occupied by array-constrained or `Iterable`-parameter
   signatures. Unrelated overloads stay at their exact original positions, and every overload is kept.
   This preserves `Promise.all` while fixing the middle-slot regression.
2. **Top-level call/construct signatures:** when interface declarations merge, prepend the later
   declaration's call/construct group, matching Go `reorderCandidates`. This fixes
   `signature-group-order` (pre/final tscs `unknown/unknown` → final `array/array` = Go) and
   restores Hono's old `SetConstructor` failure candidate order. Within one declaration, signature
   order is unchanged.

## Final verification

All builds were offline single-node and reported **0 warnings / 0 errors**.

Probe/counterexample final results vs pinned Go:

| Case | Pre-prototype tscs | libProto tscs | Final tscs | Pinned Go |
| --- | --- | --- | --- | --- |
| `regexp-plan-rank` | `exec, test, source, global` | `hasIndices, exec, test, source` | `exec, test, source, global` | same |
| `overload-user-order` | 0 diagnostics (iterable) | TS2322 array | TS2322 array | TS2322 array |
| `overload-middle-duplicate2` | 0 diagnostics | TS2322 array | 0 diagnostics | exit 0 |
| `signature-group-order` (construct/call) | unknown / unknown | unknown / unknown | array / array | diagnostics show array / array |
| `source-order-merge` | messages differ by source order | both `forEach...` | both `forEach...` | both `forEach...` |
| `promise-all` iterable/promise-first | TS2322 / 0 | 0 / 0 | 0 / 0 | exit 0 / exit 0 |

Named-method pre-existing mismatch retained and documented: `overload-permutation-matrix`
positions 1/2/3/6 above, and `overload-function-order` interface-`C` selects first vs Go's
second (top-level functions `first` and `iterable` match Go). A full Go two-pass
subtype/assignability resolver was not implemented in this bounded fix.

Targeted xUnit (Release, `--no-build`, single-node):

- library/bundle/checker/module cohort: **63/63 PASS**
  (`libB-library-checker-final.trx`, `50855E39…E216A6A0`);
- overload/symbol-merge/relation cohort: **92/92 PASS**
  (`libB-overload-merge-final.trx`, `C2E0BA1E…471A1C18`); rejected trial retained at
  `libB-overload-merge-targeted.trx` (**89/92**, `7E92C24E…6E451584`);
- incremental/local/stress/session/plan + five new Facts: **93/93 PASS**
  (`libB-incremental-plan-order-final.trx`, `1DC2AE2F…BAD67BD4`).

Complete observer smoke on final code:

- default `validate --long-steps 14`: **7 / 37 / 369/369 PASS** (`312DE677…68396204`);
- `semantic-suite --long-steps 320`: **6 / 345 / 3,477/3,477 PASS**, skipped 1,015, checked
  2,814, fallbacks 170 (`88F55358…7EA697D4`);
- `semantic-local-suite --long-steps 320`: **7 / 351 / 3,544/3,544 PASS**, skipped 2,626,
  checked 1,898, fallbacks 102 (`196E4E3B…45012FC6`).

Real-project default CLI against read-only r6 inputs:

- Vue: Go exit 0 / 0 diagnostics; tscs exit 2 / 42 diagnostics; normalized 59 lines byte-identical to
  r5b baseline (`sameOrder=true`, `sameMultiset=true`, missing 0, added 0);
- Hono: Go exit 0 / 0 diagnostics; tscs exit 2 / 53 diagnostics; normalized 100 lines byte-identical
  to r5b baseline (`sameOrder=true`, `sameMultiset=true`, missing 0, added 0);
- both normalized old/new SHA-256 match: Vue `B14BC541…31B9497D`, Hono `A823EAA9…87A27571`.
  No eligibility, preload, `LoadedLibraryFiles`, or Vue skip condition was changed.

## Evidence hashes

- Summary `observations/libB-summary.json`: `9621B1EB…37A9C206`.
- Oracle manifests: `observations/oracle/manifest.json` `FD768408…E34AC83E`;
  `observations/oracle-extra/manifest.json` `47E0CE07…72FEC569`.
- Plan-order matrix `observations/plan-order-final/matrix.json`: `AB91A4AE…F62033E8`.
- Real project final manifest/comparison: `A791F2B1…3E1421BA` / `21E984B8…0CDDE271`;
  rejected drift comparisons `453CB289…18C3D5C7` (3-line group reversal) and
  `60A3AD2A…F078ECE5` (1-line pre-construct-order).
- Complete provenance: `observations/libB-manifest.json` (954 files, `6E0237D5…C836EA8E`).

## Remaining boundaries

- Plan rank now follows Go's exact global `tsoptions.Libs` priority for the tested default and
  explicit configurations. A full Go `reorderCandidates`/subtype/assignability overload engine is
  still deferred; the final named-method rule is deliberately local to collection-family slots and
  leaves the documented pre-existing interface-order mismatches untouched.
- The residual Vue 42 / Hono 53 false positives and Go exit-0 results are unchanged from the frozen
  r5b baseline; no new diagnostic count, code, position, or message drift remains in the final real
  comparison.
- Eligibility, sequence guard, old-library preload prohibition, and real Vue source-skip deferral are
  unchanged. No full xUnit, AOT, LSP/Watch host gate, or formal performance claim was run; old
  evidence and sibling worktrees remain untouched.
