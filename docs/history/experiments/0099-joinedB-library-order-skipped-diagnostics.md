# Experiment 0099: joinedB library-order guard for skipped diagnostics

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5

- Status: **Accepted; integrated as part of `a43da6f`.** This is the night5 renumbering of read-only source stressA Experiment 0084. `IncrementalSemanticSession` compares the reconstructed full library sequence with the previous `LoadedLibraryFiles` using `StringSequenceEqual`; any change (shrink, growth or same-set reorder) while skipped modules still carry bundled-library queries falls back as `LoadedLibraryClosureChanged`, while no-query library shrink remains admissible.
- Source provenance: read-only `../n31-stressA/docs/history/experiments/0084-joinedB-library-order-skipped-diagnostics.md` and `../n31-stressA/artifacts/night/joinedB/`; source cross-reference to Experiment 0083 updated to this tree's Experiment 0098. The test file `SemanticIncrementalJoinedBRegressionTests.cs` is byte-identical to source; the nine prior StressA probes remain unchanged.
- Independent night5 verification: targeted joinedB cohort **88/88** including `PinnedLocalReuse_LibraryOrderChangeWithSkippedQueries_FailsClosedThenRecovers`; independent library-order observe **2 generations, 20/20 assertions**, fallback `LoadedLibraryClosureChanged`, checked 6 / skipped 0, cold/warm diagnostics and full library order equal, real checker callbacks cold/warm both 20 (project 4 + bundled 16); Map-shrink observe **3 generations, 30/30 assertions**, decisions Baseline+Incremental×2, skipped 4 / checked 11, 0 fallbacks, cold/warm exact, callbacks consistent. Independent evidence under `artifacts/night/night5/joinedC/observations/{library-order,library-shrink}/`; combined real Hono/Vue acceptance and 320-step suites also passed. Combined gate recorded in Experiment 0100.
- Boundaries retained from source record below; no formal performance claim.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai; night1231 joinedB)

- Worktree / branch: `n31-stressA` on `night/n31-stressA`, starting from the combined
  incD + leafB candidate recorded in [Experiment 0083](0098-joinedA-incD-leafB-combination.md)
  on `9e032c3e547948f8b0c65ef8a324b553076e8e4c`.
- Fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/joinedB/`. Prior `artifacts/night/joinedA/`,
  `artifacts/night/stressA/`, and Experiment 0083 remain read-only historical records.
- No network, subagent, cross-thread message, goal, cleanup, old-evidence rewrite, commit,
  push, release, version, deployment, project-name special case, full xUnit, or performance
  claim.

## Independent-review reproduction

The review's order-change counterexample was recreated from scratch under
`artifacts/night/joinedB/inputs/synthetic/library-order-change/work` with the pinned policy
(`target: es2022`, `moduleResolution: bundler`, `skipLibCheck: true`, `types: ["node"]`, empty
`@types/node/index.d.ts`):

```ts
// baseline src/a.ts
export type A = IteratorYieldResult<number>;

// src/z.ts, unchanged
export const bad: ReadonlyMap<string, number> = {};
```

The one-step sequence replaces `src/a.ts` with `export type A = number;`. On the pre-fix
candidate (`observations/pre-fix-order-change/`), the observer reported **19/20 FAIL**:

- Generation 1 stayed `Incremental`, `localReuseApplied=true`, checked 1 project module /
  skipped 2, loaded libraries 8, no fallback.
- Cold `src/z.ts` reported TS2740 with property order
  `forEach, get, has, size, and 4 more`.
- Warm reused `src/z.ts` reported TS2740 with stale order
  `[Symbol.iterator], entries, keys, values, and 4 more`.
- Both had the same library set (8) and same diagnostic code/span, so the shrink-only guard
  accepted the generation; the cached skipped diagnostic depended on the first-load order of
  merged bundled-library interfaces.

Pre-fix summary SHA-256: `BBCA5F87476BFB71727491A10E1052388F3CB183FB5B3BC4D10D98990D962140`.

## Minimal fix and recovery guard

`IncrementalSemanticSession` now compares the reconstructed full library **sequence** with
`previous.Result.LoadedLibraryFiles` using `StringSequenceEqual`, not only set inclusion. If the
sequence changed (shrink, growth, or same-set reorder) while any skipped module still has
non-empty prior `ModuleLibraryQueries`, the generation fails closed with
`LoadedLibraryClosureChanged` and detail:

`current loaded-library sequence changed while skipped modules still query bundled libraries`

This is a general guard. It preserves the intended acceptance of a genuine shrink to zero
when every skipped module has no bundled-library queries (the Map-shrink regression), while
protecting any skipped module whose cached diagnostics can depend on library merge order.

Regression Fact added in `tests/SemanticIncrementalJoinedBRegressionTests.cs`:
`PinnedLocalReuse_LibraryOrderChangeWithSkippedQueries_FailsClosedThenRecovers`. It asserts the
baseline stale-order diagnostic, the order-change fallback and refreshed cold message, exact
cold parity, then a subsequent edit recovering `localReuseApplied=true` with checked 1 /
skipped 2 and exact cold parity. The file does not alter the nine prior StressA probes, whose
SHA-256 remains `DC358D043D4DF012BEE55770645EAA6F09B19E57A5E0B0189447DFFC473E1340`.

Final `IncrementalSemanticSession.cs` SHA-256:
`55B60469463E03B66C3626F80829DCFDA369C1CD4C298F6FF580B4D52D1260FA`; regression test file
SHA-256: `D51F0B47C50924F15C2694AB62CAF6522D1255182F18A03B303A1B0853FA5955`.

## Verification

All builds and tests were offline, directed, single-node (`-m:1 -nr:false` or `--no-build`).

- Release build: **0 warnings / 0 errors**.
- New regression Fact: **1/1** passed; TRX
  `artifacts/night/joinedB/observations/regression-tests/joinedB-order-regression.trx` SHA-256
  `2D07F5364A27F30DB39E3A29AF2378E49368E63748C0CF0A9653654C44540CA1`.
- Combined targeted cohort (candidate cohort + prior nine StressA probes + new joinedB Fact):
  **88/88** passed; TRX
  `artifacts/night/joinedB/observations/targeted-all/joinedB-targeted-all.trx` SHA-256
  `9D38900F2905DE71C0B9FAF9F53D1661216B2602DDDFF2E52584C213ABFDB247`.
- Post-fix observer (`observations/post-fix-order-change/`): **20/20** passed, generation 1
  `FullRebuild / LoadedLibraryClosureChanged`, checked 3 / skipped 0, warm/cold both report the
  refreshed `forEach, get, has, size` order; summary SHA-256
  `4BCD8E1707BD33FC51FCDEB3DE0A05CC8ED776C069F685067374AEE84B880F60`.

### Prior matrix rechecked after the guard change

| Scenario | Result | Key evidence |
| --- | --- | --- |
| Map shrink (`semantic-local`) | **30/30** | loaded `8→8→0`, active bundled `8→0→0`, 0 fallbacks (summary `ABED0F1C…772A0A`) |
| incB augmentation without explicit import | **20/20** | `Incremental`, checked 3 / skipped 1, TS2666 preserved (summary `27EE605F…FE401E`) |
| incC nested ambient re-export leaf edit | **20/20** | `Incremental`, checked 2 / skipped 2, diagnostics 0/0 (summary `479394D0…DC217`) |
| incC nested ambient re-export type change | **20/20** | `FullRebuild/GlobalScope`, checked 4 / skipped 0, TS2322 cold/warm (summary `A508A1D6…81AD`) |
| incD ambient + augmentation combo | **20/20** | `FullRebuild/GlobalScope`, checked 6 / skipped 0, TS2322 cold/warm (summary `EE9CCB1D…7C51E`) |
| incD combo + cycle + residual local reuse | **20/20** | `Incremental`, local reuse true, checked 4 / skipped 4, diagnostics 0/0 (summary `D5E5DB1B…E3E69`) |
| Real Hono 6-generation local reuse | **60/60** | checked `266→21→1→1→156→156`, active bundled `47→42→31→11→47→47`, loaded 47 each, 0 fallbacks (summary `64A17761…5962A1`) |
| Default syntax observer | **7/37/369** | summary `FC14A5F1…33487` |
| Semantic 320-step suite | **6/345/3,477** | skipped 1,015 / checked 2,814 / fallback 170; summary `B9C9FD2B…15B494` |
| Semantic-local 320-step suite | **7/351/3,544** | skipped 2,626 / checked 1,898 / fallback 102; summary `1A142F39…2F9C91` |

The prior joinedA evidence (including Vue two-generation fallback coverage and Hono
pinned/recovery six-generation run) remains untouched under `artifacts/night/joinedA/`.

## Remaining boundaries

- Any reconstructed library-sequence change while skipped modules still carry bundled-library
  queries now forces a full rebuild; this is intentionally conservative for order-only changes
  whose final diagnostics might be identical.
- Hono keeps its 60 pre-existing residual diagnostics and cyclic 156-module component; Vue
  remains at `SessionIneligible / unresolved-or-dynamic-edge`; no new incremental-skip claim.
- Diagnostics-only sessions do not model runtime side effects; no full xUnit, AOT, LSP/Watch
  host gate, or formal performance claim was performed. All old evidence and earlier
  experiment records remain preserved.
