# Experiment 0106: offAsync / asyncB Array.fromAsync and for-await protocol alignment

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted final asyncB candidate; integrated as `906c41d`.** This is the night6 renumbering of read-only source offAsync Experiment 0085, whose retained second section records the asyncB review follow-up. `CheckForOfStatement` separates `for await` from synchronous `for-of`, implements pinned-Go async iteration resolution (AsyncIterable/AsyncIteratorObject/AsyncIterableIterator/AsyncGenerator, custom `[Symbol.asyncIterator]()`, awaited yields and TS2504 noniterable), keeps synchronous `for-of` TS2488, and honors empty tuples plus async-first intersections. The initial broad name/intersection bugs and failed pre-fix TRX remain preserved.
- Source provenance: `../n31-offAsync/docs/history/experiments/0085-night-offasync-array-from-async.md` and read-only evidence under `../n31-offAsync/artifacts/night/{offAsync,asyncB}/`; not modified.
- Night6 integration: exact final `Checker.cs` diff and new 7-Fact `AsyncIterableForAwaitRegressionTests.cs` applied cleanly on current tree. Independent asyncB cohort **7/7**, TRX `artifacts/night/night6/runs/targeted-asyncB/trx/asyncB-targeted.trx` SHA-256 `B4AC425B8F1AF2DBB7374DC4E904A70268CD2971755B30CA16EF30688D79EEC8`; target `arrayfromasync-03334874` fail→pass and full combined official949 audit are in Experiment 0107.
- Boundaries: other nine official groups and frozen105 were source-targeted only; full night6 gate covers all gates and records exact deltas.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Worktree: `C:/Users/sdfly/tscs-workspaces/n31-offAsync`, branch
  `night/n31-offAsync`, starting HEAD `d1deb05` (source base `98c90a1`). Changes remain
  uncommitted.
- Fixed pins verified: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence root: `artifacts/night/offAsync/`, with separate `inputs/`, `baselines/`,
  `outputs/`, `reports/`, and `scripts/`. Read-only baselines remain at the absolute
  paths recorded in `baselines/pins.json`.
- No subagent, cross-thread message, goal, cleanup, deletion of prior evidence, push,
  release, version/deployment change, network access, full xUnit run, performance
  sample, or performance claim was performed.

## Failure root cause

The official 949 case `heldout8/esm-modules/arrayfromasync-03334874`
(`tests/cases/compiler/arrayFromAsync.ts`) had baseline candidate exit 2 with one TS2488
at line 22 (`for await (const v of asyncGen(4))`) while the pinned Go oracle was clean.
`Array.fromAsync` itself already type-checked; the failing statement used an
`AsyncGenerator`, which provides only `[Symbol.asyncIterator]()`. The previous
`CheckForOfStatement` always queried the synchronous iterable helper, so it rejected a
valid async iterable, did not await `for await` element types (for example
`Iterable<Promise<number>>`), and used TS2488 instead of Go's TS2504 for noniterables.

## Accepted narrow change

- `src/TypeScriptCS.Core/Semantic/Checker.cs`
  - Separates the `for await` path from synchronous `for-of` in `CheckForOfStatement`.
  - Adds provenance-marked helpers translated from pinned Go
    `checkRightHandSideOfForOf`, `getIteratedTypeOrElementType`,
    `getIterationTypesOfIterableWorker`, `getIterationTypesOfIterableFast/Slow`, and
    `getAsyncFromSyncIterationTypes`.
  - Resolves bundled `AsyncIterable`/`AsyncIteratorObject`/`AsyncIterableIterator`/
    `AsyncGenerator`, custom non-optional `[Symbol.asyncIterator]()` objects (including
    `Promise<IteratorResult<T>>`), then the synchronous protocol fallback; yielded values
    are passed through the checker's existing awaited-type unwrapping.
  - Reports TS2504 for a noniterable `for await` operand. Synchronous `for-of` keeps
    TS2488 and still rejects async-only objects such as `AsyncGenerator`.
- `tests/TypeScriptCS.Tests/AsyncIterableForAwaitRegressionTests.cs`
  - Adds five Facts for AsyncGenerator/AsyncIterable/custom async iteration, awaited
    sync/async values, the official `Array.fromAsync` shape, TS2504 negatives, and the
    synchronous `for-of` boundary.

## Retained intermediate failure

The first implementation passed 7/8 targeted tests. The negative
`AsyncIterator<number>` case was incorrectly accepted because the fallback reused the
old broad name match (`name.Contains("Iterator")`) even though the object had no
`[Symbol.asyncIterator]` or `[Symbol.iterator]` protocol property. The fallback was
narrowed to an actual non-optional `[Symbol.iterator]()` or a bundled sync iterable
interface. The failed TRX is retained as
`outputs/targeted-xunit/async-for-await.trx` (SHA-256
`334594D71CE047DECF44E5A0BDEA376E032C96D2AD0EECF6AF4B9AB735EAA398`).

## Verification

- Offline restore from the local SDK package folder and single-node Release build
  (`-m:1 -nr:false`, shared compilation/build servers disabled): 0 warnings / 0 errors.
- Targeted regression and iterable tests: **8/8** (`async-for-await-r2.trx`); broader
  for-await/for-of/generator/flow cohort: **44/44**
  (`async-iterable-flow-cohort.trx`).
- Go positive/negative/minimal probes: **6/6 exact stdout, stderr, and exit code**, see
  `outputs/go-cases/summary.json`. This includes exact `Array.fromAsync` inferred-type
  diagnostics (TS2322 for three negative assignments), clean async generator/custom
  iterable positives, TS2504 negatives, and synchronous `for-of` TS2488.
- Official target case through the conformance runner: **1/1 PASS** (Go 0 diagnostics /
  candidate 0 diagnostics / exit 0), see `outputs/target-case/`.
- Exact official `heldout-v9` group rerun: **90 pass / 1 fail / 14 skip** across 105
  configurations, versus `89 / 2 / 14` at `98c90a1`. The only changed case is
  `arrayfromasync-03334874` (fail→pass, candidate exit 2→0, TS2488 removed); 0 added,
  0 removed, 0 oracle changes, and the remaining failure is the pre-existing
  oracle-vs-official-baseline discrepancy. Report:
  `reports/official949-heldout-v9-vs-current-head.json`.
- Frozen 105 rerun: **61 pass / 28 fail / 16 skip**; all 105 case projections are
  identical to `98c90a1` (0 changed). Report:
  `reports/blind105-vs-current-head.json`.
- Real-project R6 check protocol on Vue, Hono, routing-controllers, and ts-essentials:
  candidates report **45 / 59 / 0 / 0** diagnostics (Go oracle **0 / 0 / 0 / 0**) and
  stdout is byte-identical to the accepted `98c90a1` baseline for all four projects:
  0 added, 0 removed, 0 changed. Report:
  `reports/real-projects-vs-current-head-v2.json`.
- `git diff --check` is clean. Full xUnit and the other nine official 949 suites were
  not rerun.

## Evidence hashes

- `reports/official949-heldout-v9-vs-current-head.json`:
  `54234D44E9853FE75CBFFBC76B87EAFF7BE8B793BE09B1F87AA01F611ED1F3CC`
- `reports/blind105-vs-current-head.json`:
  `0BDC3C76200FFB15EE6103923486D3BDABD7768728C1516290EB77398F19C278`
- `reports/real-projects-vs-current-head-v2.json`:
  `31DD6DD98B89482D5E929F4783EB805E75D7D27E1CA5DA059CCCF1C3E7E13D2C`
- `outputs/go-cases/summary.json`:
  `BB0EC9A965C760BB165AA228352C3C3BB2AAF2A88BB677BEFE9D96AD94F9B539`
- `outputs/targeted-xunit/async-for-await-r2.trx`:
  `33CAD0D7EF96E898B9AE8A89967FAAB01CA367D71DA106F71BFE1B328156B1F9`
- `outputs/targeted-xunit/async-iterable-flow-cohort.trx`:
  `762AF04BBA297F5FE0C89E9E0036EE4FA4BFB0D8D331BDBE5D5479F0D7FE832C`

## Remaining

The measured `heldout-v9` group removes one candidate mismatch; if the other nine
official 949 suites stay at `98c90a1`, the official-949 projection is **750 pass / 69
fail / 130 skip**, but those suites were not rerun. Four pre-existing candidate
mismatches remain in this branch (two JSX contextual cases owned by officialA,
enum-literal narrowing, and object-rest TS2339); 65 oracle-vs-official-baseline
discrepancies remain. Frozen 105 retains all 21 candidate mismatches and 7 oracle-only
discrepancies. No performance claim is made.

## asyncB review follow-up

The offAsync evidence above is preserved read-only. A follow-up independent review
identified two remaining `for await` protocol regressions on the uncommitted candidate;
new inputs, baselines, outputs, and comparisons are isolated under
`artifacts/night/asyncB/`.

### Confirmed counterexamples before the follow-up fix

- `empty-tuple-for-await`: `declare const empty: readonly [];` followed by
  `for await (const item of empty)`. Pinned Go is clean and the pre-change candidate
  accepted any tuple; the offAsync candidate reported TS2504 because it only handled
  non-empty tuples.
- `intersection-async-priority`: `Iterable<S> & AsyncIterable<A>` under `for await`.
  Pinned Go selects the async protocol member (`A`); the offAsync candidate combined
  both constituents into `S & A`, causing TS2322 for `new A()`.
- Both were reproduced against the pinned Go oracle and the offAsync candidate in
  `baselines/reviewer-prefix/summary.json` (1/3 exact, 2 failing); the synchronous
  `for-of` intersection control remained exact. The two regression Facts added before
  the fix consequently failed: **5/7** in `baselines/asyncB-prefix.trx`.

### Follow-up fix

- `src/TypeScriptCS.Core/Semantic/Checker.cs`
  - Non-empty and empty tuples now both reuse `GetForOfTupleElementType`, so an empty
    tuple is iterable and yields `never`.
  - Intersection resolution in `for await` first runs an async-only protocol pass across
    the intersection constituents and only falls back to a sync-only pass when no async
    constituent matches. Strings, arrays, and tuples participate only in the sync pass;
    sync `for-of` continues to use its original `TryGetIterableElementType` path.
  - Provenance comments continue to identify pinned Go
    `getIterationTypesOfIterableWorker` property-table/async-first semantics.
- `tests/TypeScriptCS.Tests/AsyncIterableForAwaitRegressionTests.cs` now has seven Facts,
  adding the exact empty-tuple regression and the `Iterable<S> & AsyncIterable<A>`
  async-priority regression with a synchronous `for-of` control.

### Follow-up verification

- Offline single-node Release build (`-m:1 -nr:false`): 0 warnings / 0 errors.
- Regressions: **5/7 → 7/7** (`outputs/targeted-xunit/async-for-await-r2.trx`); original
  iterable/flow cohort including both new Facts: **46/46**
  (`outputs/targeted-xunit/async-iterable-flow-cohort.trx`).
- Go protocol probes: reviewer cases plus built-in sync-collection/async-priority
  boundaries **4/4 exact** (`outputs/reviewer-postfix-v2/summary.json`); original six Go
  positive/negative probes **6/6 exact** (`outputs/original-probes/summary.json`);
  optional/rest tuple control **1/1 exact** (`outputs/protocol-probes/summary.json`).
- Official target case **1/1 PASS**; `heldout-v9` remains **90 pass / 1 fail / 14 skip**.
  Against current-head `98c90a1` it has exactly the target fail→pass; against offAsync it
  has **0 changed** (`reports/official949-heldout-v9-vs-*.json`).
- Frozen 105 remains **61 / 28 / 16**, with **105/105 identical** and 0 changed against
  both current-head and offAsync (`reports/blind105-vs-*.json`).
- Four-project R6 check remains Vue **45** / Hono **59** / routing **0** /
  ts-essentials **0**; all candidate stdout is byte-identical to both accepted
  current-head baseline and offAsync (`outputs/real-projects/summary.json`,
  `reports/real-projects-vs-offasync.json`).
- Complete Host smokes: LSP full stdio overlay/diagnostics/cancellation smoke and Watch
  lifecycle/config/regression smoke both exited 0 with success markers
  (`outputs/smokes/summary.json`).

### Follow-up evidence hashes (under `artifacts/night/asyncB/`)

- `baselines/reviewer-prefix/summary.json`:
  `FA9EFC92081064350D98406813FB3ED753C9CB728574EB1D947D476E5D1B37A4`
- `baselines/asyncB-prefix.trx`:
  `C266EC747F5A8135D621A2B475ADD0A8F102F042C285C54DE43D0D29DD921062`
- `outputs/targeted-xunit/async-for-await-r2.trx`:
  `FEC69DA7E3E1A25EC119EF7CF4F98BA5F0A0BA72A6C011CC631A56E7AF605385`
- `outputs/targeted-xunit/async-iterable-flow-cohort.trx`:
  `6BF355794B801179911AC732CCFAE97094AEA5EDC5755A7A1D851FF9300B0635`
- `outputs/reviewer-postfix-v2/summary.json`:
  `28E5B9964F28B737BD0C6DB3AC9EBA0793B84A4805FE1AD4D2C6539F753BA519`
- `outputs/smokes/summary.json`:
  `E30ADBBE8569067265DCB10C6BFF5C803739A1DD8AB198943C412CA547B8A3F2`
- Full report and all other hashes: `artifacts/night/asyncB/reports/summary.md` and
  `artifacts/night/asyncB/baselines/pins.json`.

The remaining boundaries are unchanged: other nine official groups were not rerun,
frozen 105 residuals remain, and the two JSX, enum-literal, and object-rest candidate
mismatches remain outside this task.
