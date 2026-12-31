# Experiment 0232: night0101 p06-roll4 a4 patch-readiness audit and a3 shadow hold

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0231; it is assigned anchor Experiment 0232 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `p06-roll4`.
- Status: **Documentation-only a4 preparation; candidate scope complete, a4 not accepted.**
  `p06-roll4` remains at product HEAD `9d9aff5`; this round adds only this record and its
  index row. The read-only `p06-all4` worktree contains a frozen 13-file patch against
  `9d9aff5` covering the accepted retention, narrowing, guards, and router candidates.
  **The earlier a3 Vue shadow failure remains unresolved and is not a pass.** The all4
  evidence explicitly skips `VueSix` and `VueApiBreak` with reason `known a3 Vue shadow`;
  a4 acceptance therefore remains on hold pending shadow resolution and retest.
  No network, subagent, goal, cross-thread message, cleanup/deletion, old-evidence edit,
  commit, push, release, tag, deployment, configuration, version change, full xUnit run,
  or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Timeline baseline `30e7774`: 4,624 xUnit tests; blind105 **74/15/16** raw **81/89**;
  official949 **754/65/130** raw **819/819**; TypeNeg **49/60**; R6 Vue **33**, Hono
  **39**, routing-controllers **0**, ts-essentials **0**.

## Frozen a4 candidate delta

- Patch: `p06-all4/artifacts/night/all4/patch/p06-all4-from-9d9aff5.patch`, **127,760 B**,
  SHA-256 `7B9D791936C02E964B00B0928E032B9CF9E61FF66A7759A75161A5D447294C27`, **13**
  files (8 product, 5 test), with manifest-declared `replayFromBase=true`.
- Independent read-only recomputation matched **13/13** actual file sizes and SHA-256
  values in the frozen manifest, the patch byte count and SHA-256, and all 13 paths.
  No new tree was created to replay it.
- The base commit already carries set2, def2, map2, forin2, and ky2 with their tests;
  all4 leaves those intact and adds only the scoped candidates below. Manifest exclusions:
  `p06-neg`, `p06-realDiag`, the known a3 Vue shadow, guard1's broad bypass,
  joinCheck non-join2 product/tests, docs/history, and version changes.

| Candidate / feature | Coverage in `p06-all4` | Iterative / rejected history and boundary |
| --- | --- | --- |
| `p06-zRetain` + `p06-retainCombo` | Four product files: first-per-module library query-event dedupe, capacity-aware `TypeParameterEnvironment`, lazy substituter scratch with retained observable result caches, and ordered closure-free lazy-branch substitution. Adds `RetainComboRegressionTests` **4 Facts** (scratch/cache/cancellation, branch order, per-module replay, cross-module reuse). | Rejected dictionary-wrapper environment (+~5.7 MB retained), cache clearing, and hash-only keys. Same-source standard-R6 audit retained **33/39/0/0** and **922/922**; bounded Zod **9/9**. Heap/timing observations are descriptive only. |
| `p06-narrow` narrow2 + join2 tests | Final TS2349 provisional-list guard, property-spelling suggestions, UTF-8 byte-length candidate window/cutoff, and `\u00FE@` sentinel filter in product; `NarrowFromAnyTypePredicateRegressionTests` **7 Facts** (3 narrow2 + 4 join2 boundary/shadowing) and 3 Go-aligned TS2339→TS2551 assertions in `ContextualMembersWave4Tests`. | Rejected unconditional TS2349 reporting after cyclic-interface TypeNeg regressions; optional-`unknown` duplicate-TS2349 hypothesis did not reproduce. Initial joinCheck combined tree was HOLD on 3 stale TS2339 tests; join2 was test-only and fixed them. Residuals remain: pre-existing redundant union continuation line, missing namespace-forward TS2448/TS2454, and `super.prott` TS2339 omission. |
| `p06-guards` guard2 | Final strict callable-intersection predicate check in `Checker.Flow.cs`/`Checker.cs`; adds **7 Facts** in `TypePredicateCallableRetentionRegressionTests` (C4 V14/V20/V22 plus optional-target positive/negative strictness). | Guard1's broad intersection bypass was rejected after it skipped optional target properties and broke callable-intersection narrowing (`5/7`). Guard2 passed `7/7` and preserved C4. Pre-existing callable-union, construct-only-as-call, and call-only-as-construct boundaries remain outside scope. |
| `p06-router` router2 | Final self-constraint mapping and lexical `ClassExpressionSymbol` receiver/base walk in five product files; adds **7 Facts** in `RouterSelfConstraintProtectedAccessRegressionTests` including unrelated receivers, captured outer generics, and generic display names. | Router1 publishing the synthetic symbol as `GenericSymbol` was rejected after official949 TS2304 regression; all-anonymous naming was rejected after 3 related-test failures. Router2 keeps nullable inferred names and separate lexical identity. Out-of-scope residuals: `Base` vs `Base<T>` display, named class-expression annotation TS2304, and inherited protected lookup TS2339. |
| `p06-joinCheck` / prior base items | joinCheck documented the map2+narrow2+set2 combination and end-to-end parity; join2 supplied the three strict-spelling test corrections and four facts now in all4. set2, def2, map2, forin2, and ky2 remain in base `9d9aff5`. | The direct frozen blind run succeeded after the clean-tree wrapper rejected the dirty worktree; both runs were preserved. Initial strict R6 equality was expected false only because of intended diagnostic removals. No test was weakened. |
| `p06-hostApi` | No product or test file is added by all4. Independent a3 host audit validated all four `4248ff5` `localReuseApplied=true` expectations with **5/5** targeted facts and 30 cold pairs (60 invocations, 0 skips, LF-normalized parity 30/30; raw 20/30 due CRLF/LF). | Rejected buffered-pipe `watch-r1` harness preserved; accepted `watch-r2` real CLI/LSP sessions match. Re-export fallback (`FullRebuild`, applied=false) and `LoadedLibraryClosureChanged` are valid fail-closed boundaries. No R6/full-suite rerun; no performance claim. |
| `p06-zRecord` (zBench + zBench2) | Documentation-only independent audits; **no a4 patch content**. Verified raw evidence integrity (zBench 359/359 archive entries, zBench2 358/358; 66/66 invocations each); zBench's failed launch attempt remains preserved. | zBench compares baseline vs commit `ea42004` descriptively; zBench2 records the uncommitted zRetain diagnostic AOT. Both declare `formalClaim=false`; neither is combined acceptance, shadow evidence, or a performance claim. |

## Recorded all4 verification snapshot

- AOT metadata: exit 0, **20,010,496 B**, SHA-256
  `302082861581A7F94F2D4020BB0E73514D74AF651B296A05F9E305EA48072019`,
  `Version 0.5.0`. Targeted TRX: **46/46 passed**, 0 failed, 0 skipped
  (`ContextualMembersWave4Tests` 21, narrow 7, retainCombo 4, router 7, guards 7).
- Blind105: **76 pass / 13 fail / 16 skip** (105 total; outcome remains residual
  `fail`), non-skip raw stdout exact **83/89**, 0 missing/one-sided fields. Exactly two
  targeted fail→pass changes vs baseline: `narrowfromanywithtypepredicate-01b9c2b1` and
  `stringmappingoverpatternliterals-02a172cf`. TypeNeg: **49/60** Go-exact, **60/60**
  reference-identical, +0/−0 diagnostics.
- R6 check and emit both completed without timeout/memory failure: Vue **23**, Hono
  **31**, routing-controllers **0**, ts-essentials **0**. Direct-Go emit audit:
  **922/922** byte-identical (**461** JS + **461** maps), 0 missing/extra/changed, 0
  regressions. Vue/Hono remain known residual diagnostics, not clean passes.
- Extended all4 evidence: Hono six-generation passed (cold/warm diagnostics and callbacks,
  loaded-library order, local reuse); observer suites passed **6/345/3,477** and
  **7/351/3,544** with 0 failures and `formalPerformanceClaim=false`; bounded AOT Zod
  **9/9** exit and LF-normalized stdout match, inputs unchanged, 0 timeout/OOM, raw stdout
  **0/9** only from CRLF/LF. Peak-memory values are diagnostic only.
- **Not established by all4:** `VueSix` and `VueApiBreak` were skipped because of the
  known a3 Vue shadow failure; official949 and full xUnit were not rerun in this all4
  evidence set. Do not cite the base official949 totals as an all4 rerun or describe a3
  shadow as passing.

## Evidence map and remaining work

- Read-only all4 evidence: `p06-all4/artifacts/night/all4/patch/manifest.json` and patch;
  `audits/blind105-strict.json`, `audits/r6-artifacts-direct-go-scopePatchD-g1.json`,
  `audits/r6-check-emit-vs-scopePatchD-g1.json`, `audits/extended-summary.json`;
  `runs/g1/{tests/targeted/targeted.trx,type-neg/summary.json,r6-check-default,r6-emit-default}`.
- Candidate records: `p06-zRetain` 0217, `p06-retainCombo` 0218, `p06-narrow` 0212–0213,
  `p06-joinCheck` 0217–0218, `p06-guards` 0217–0218, `p06-router` 0217–0218,
  `p06-hostApi` 0232, and `p06-zRecord` 0232–0233 (sibling-local numbers).
- Remaining before a4 can be called accepted: resolve and retest the failed a3 Vue shadow
  path; rerun the authorized a4 correctness gate; retain the documented conformance,
  callable-intersection, class-expression, and spelling residuals without weakening tests.
