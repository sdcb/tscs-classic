# Experiment 0127: night1231 libC conservative review fixes

- Night11 migration: source libStudy experiment renumbered as Experiment 0127; source evidence remains read-only under `../n31-libStudy/artifacts/night/{libStudy,libProto,libB,libC}/`; fresh night11 libC evidence is under `artifacts/night/night11/libC/`; combined acceptance is Experiment 0128.

Date: 2026-12-31 (Asia/Shanghai), night 1231 / libC

- Status: **Accepted conservative correction — targeted tests, complete observer smoke and real-project
  default comparison PASS.** Both review regressions were reproduced and fixed by narrowing the new
  overload ordering to bundled-library merges only. User same-declaration methods and user
  call/construct interfaces now preserve their original source order; the earlier libB extensions to
  all user declarations are rejected and retained as evidence.
- Base: HEAD `4cb98847206a8ec6112f151749fd00f9a6fe9e70` plus uncommitted Experiments 0124–0126.
  All prior `artifacts/night/{libStudy,libProto,libB}/` evidence remains untouched.
- Fixed oracle: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/libC/` with `inputs/`, `probes/`,
  `observations/baselines/{pre-prototype,review-before}/`, `observations/outputs/final/`,
  oracle/plan/real/test/observer-final outputs. Builds were offline single-node
  (`-m:1 -nr:false`); no network, subagent, cross-thread message, goal, cleanup, old-evidence rewrite,
  commit, push, release, version/deployment change, full xUnit, or performance claim.

## Review counterexamples confirmed and fixed

### 1. Same-declaration ordinary named method was reordered

`same-decl-method-order` declares `Iterable<number>` then array-constrained overloads in one
interface and assigns `f.f([1])` to `"iterable"`:

- pre-prototype HEAD: 0 diagnostics;
- pinned Go: exit 0 (same parent declaration keeps order);
- libB before fix: TS2322 `"array"` not assignable to `"iterable"`;
- libC final: 0 diagnostics.

Root cause: `AddOrMergeMemberProperty` inside `ResolveMembers` resolves duplicate signatures in
one declaration and calls `OrderMergedOverloads`, so the libB collection promotion also affected
ordinary user methods. `OrderMergedOverloads` now takes
`promoteLibraryCollectionSlots = false`; only `Symbols.MergeObjectMembers` passes
`preferLibraryTypes`, and only bundled-library cross-declaration merges can promote collection
slots. Same-declaration methods and user cross-declaration interfaces keep original order.

### 2. User call/construct group reversal broke `Box<any>` subtype selection

`call-construct-group-any` declares `Box<any>` first and `Box<string>` second for both call and
construct signatures:

- pre-prototype HEAD and pinned Go: exit 0, selects `"first"`;
- libB before fix: two TS2322 `"second"` not assignable to `"first"` (call and construct);
- libC final: 0 diagnostics.

Go `resolveCall` first scans with `subtypeRelation`; `any` is not a subtype of `string` there, so
`Box<any>` skips `Box<string>` and reaches `Box<any>`. LibB copied Go's declaration-group reversal
without implementing the subtype-first pass. Final `MergeObjectMembers` therefore applies
later-group-first call/construct ordering **only when `preferLibraryTypes` is true**; user
call/construct declarations preserve source order. Bundled library top-level signatures (for
example `SetConstructor`) keep the Go-aligned library group order that preserves Hono's baseline.

## Retained benefits and scope

- `BundledLibraryLoader` keeps the exact Go `tsoptions.Libs` 107-key priority; libC rerun matches
  Go `listFilesOnly` exactly for **7/7** configurations: default es2017 (30), es2020 (51),
  es2022 (63), esnext (93), explicit-mixed (16), explicit-iterable-first (6),
  explicit-promise-first (6). Cache invalidation remains on actual library load;
  `LoadedLibraryFiles` is still physical load order, with no preload or eligibility change.
- `RegExp` remains Go-aligned `exec, test, source, global...`.
- `ReadonlyMap` source-order baseline/candidate both remain `forEach, get, has, size...` = Go.
- `Promise.all` iterable-first and promise-first remain 0 diagnostics = Go, with both tuple and
  `Iterable` overloads retained; the promotion is now explicitly limited to bundled-library
  cross-declaration merges.
- User cross-declaration `Iterable`/array overloads return to original HEAD order. The libB
  claim/extension that moved these user declarations is now recorded as rejected; the residual
  Go mismatch there is pre-existing and not expanded.

## Verification

Final probe results versus Go:

| Case | Pre-prototype | libB before fix | libC final | Pinned Go |
| --- | --- | --- | --- | --- |
| `same-decl-method-order` | 0 diagnostics | TS2322 array | 0 diagnostics | exit 0 |
| `call-construct-group-any` | 0 diagnostics | 2× TS2322 second | 0 diagnostics | exit 0 |
| `regexp-plan-rank` | `exec, test, source, global` | same | same | same |
| `source-order-merge` | messages differ by source order | both `forEach...` | both `forEach...` | both `forEach...` |
| `promise-all` iterable/promise-first | TS2322 / 0 | 0 / 0 | 0 / 0 | exit 0 / exit 0 |

All final builds were offline single-node with **0 warnings / 0 errors**.

- Targeted xUnit: library/bundle/checker/module **63/63 PASS**
  (`libC-library-checker.trx`, `2256F567…B86E6D8C`); overload/symbol/relation **92/92 PASS**
  (`libC-overload-merge.trx`, `D52468F0…C2C4F6A9`); incremental/local/stress/session/plan + five
  Facts **93/93 PASS** (`libC-incremental-plan-order.trx`, `53497CA5…DAA7C7E5`). Regression tests
  now cover the two review cases, `ReadonlyMap` source-order invariance, `Promise.all` library
  overload retention, and Go-priority `RegExp` ordering.
- Complete observer smoke: default `validate` **7 / 37 / 369/369 PASS**
  (`6FF2C8B3…3AA46B24`); semantic 320 **6 / 345 / 3,477/3,477 PASS**
  (skip 1,015 / check 2,814 / fallback 170; `6C3AFB92…C70D6DF6`); semantic-local 320
  **7 / 351 / 3,544/3,544 PASS** (skip 2,626 / check 1,898 / fallback 102;
  `3AD9E4AD…D05C2D11`).
- Real Vue/Hono default CLI: Go exit 0 / 0 diagnostics; tscs exit 2 with 42 / 53 diagnostics.
  Normalized output is line-for-line and multiset identical to read-only r5b baseline:
  Vue 59 lines, Hono 100 lines, missing 0 / added 0; old/new SHA-256 equal
  (`B14BC541…31B9497D`, `A823EAA9…87A27571`).

## Evidence hashes

- Summary `observations/libC-summary.json`: `7C999489…16030DC4`.
- Oracle `observations/oracle/manifest.json`: `66A90DC1…F1F1B4BC`.
- Plan-order matrix `observations/plan-order-final/matrix.json`: `C7881E0B…0C824BDF`.
- Real project manifest/comparison: `30BA20E1…4D8F21CC` / `21E984B8…0CDDE271`.
- Complete provenance: `observations/libC-manifest.json` (462 files, `109E93F7…A893E878`).

## Remaining boundaries

- The conservative local rule intentionally does not match Go's complete cross-declaration
  subtype/assignability selection for user overloads; those mismatches existed at HEAD and are
  recorded rather than expanded to user declarations.
- Eligibility, sequence guard, no-preload invariant, `LoadedLibraryFiles`, and deferred Vue source
  skip are unchanged. No full xUnit, AOT, LSP/Watch host gate, or performance claim was run;
  old evidence and sibling worktrees remain untouched.
