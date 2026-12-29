# Experiment 0045: Optional-property relation view cache integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `86c0f148d6b00c7274049a04e68f4c3475cab42a`
  (Experiment 0044 documentation; product `afcd73d`).
- Candidate source/test commit:
  `f82cd8a24d3d0fa2a49fee49eb46f766220edc65`
  (`fix: integrate optional-property relation view cache`).
- Documentation commit: `f39565cffb26d8a83da50d2903670016c0beaabe`.
- Final whitespace-only follow-up: `6a6555bd99cda5f605283c8a6b8036ab04821218`
  (`style: trim trailing blank line in cache regression test`); it removes
  one empty line at EOF from the new test file without changing compiled or
  test behavior. All gates below ran on clean candidate `f82cd8a`.
- Status: **ACCEPTED**. No new regression relative to adjacent `dawn2`
  (`86c0f14`) or `night2` (`3c65a48`); all frozen gate outputs are
  unchanged. No push, release, remote access or performance claim.

## Scope and exact migration

The read-only sibling `../tscs-wt-perf-vue-check-20261229` (HEAD
`295b722` plus uncommitted `cache1` work) contained exactly three items
to integrate:

1. `src/TypeScriptCS.Core/Semantic/SemanticProgramContext.cs`: per-program
   weak relation cache. The integrated version uses the same
   `ConditionalWeakTable<TsType, OptionalPropertyUndefinedCacheSlot>` and
   entry validation, with one concurrency hardening change described below.
2. `src/TypeScriptCS.Core/Semantic/TsType.cs`: `UnionType.GetUnionRank`
   made `internal`, `AddOptionalPropertyUndefinedForRelation`, cache entry
   snapshot/invalidation logic, and five relation-only call replacements in
   `IsObjectAssignableTo`, `TryResolveMappedPropertyType`, and
   `IsIntersectionAssignableToObject`.
3. Untracked `tests/TypeScriptCS.Tests/OptionalPropertyUndefinedCacheRegressionTests.cs`:
   19 `cache1` Facts plus one new lock-free lazy-display regression Fact
   (20 total).

Current HEAD's Experiments 0043/0044 semantics (including
`_programFileIndices` and `FirstDeclaration`) were preserved. Only these
three files changed relative to `86c0f14`: 951 insertions and 6 deletions.
`git diff --check` is clean. Tracked test expectations were not weakened.

Integrated source hashes:

- `SemanticProgramContext.cs`: `E45082CECA5BE1DDEAB3265A8B124B2765092C59E0BE8D703EF7268B15D28182`
- `TsType.cs`: `66327FD33117C3063A112D661750CEF7DA7F05BB668B158985E5684F72FDEE20`
- `OptionalPropertyUndefinedCacheRegressionTests.cs`: `ABF9C872085A2625564EB050D3A3CA9B980F66F8226A7F07793070FC160E72D6`
  (before the final newline-only trim; final hash is recorded under
  `artifacts/plan-b/dawn3/starting-state/source-hashes-final.json`).

## Relation-only boundary and invalidation review

The temporary optional-property view remains confined to the three
relation methods above. Checker, `TypeResolver`, `DeferredTypes`, and
indexed-access paths that build declared or read property types still call
the original `AddOptionalPropertyUndefined`; the cached view is not exposed
to type resolution. On cache miss, the original
`AddOptionalPropertyUndefined` still runs, preserving fresh-literal
clearing, deduplication, anonymous-object display order, already-present
`undefined`, and strict/exact option behavior.

`Matches` validates the direct input alias and `DistinctKey` strategy and,
for unnamed unions, each non-immutable member's direct alias, reference-key
strategy, aliased-union rank (`UnionType.GetUnionRank`), and observable
display state when indirect alias/lazy display changes can affect order or
deduplication. Immutable primitive/literal/enum/opaque/no-constraint type
parameter members are skipped.

## Lock review and atomic-slot hardening

`cache1` originally called `cached.Matches(type)` inside
`lock (slot.Gate)`. That is a concrete lock problem: `Matches` can read
`member.DisplayName`, which for an anonymous `ObjectType` can resolve
lazy properties (`ObjectType.DisplayName` -> `Properties` ->
`_propertyResolver`), which can re-enter relation caching on another key.
Holding slot A's monitor while resolving a callback that can lock slot B is
a lock-order inversion across threads; C# `Monitor` reentrancy only covers
same-thread recursion.

The integrated slot is lock-free: hits use `Volatile.Read`, publication
uses `Interlocked.CompareExchange`, and concurrent losers validate and reuse
the winning entry. Neither `Matches` nor cache-entry creation runs under a
cache lock. `LazyDisplayResolutionDuringMatchesDoesNotHoldCacheLock`
exercises a provisional lazy object resolver that starts a concurrent cache
call for the same key during `Matches`; the lock-free implementation returns
the same cached result without deadlock. Full review:
`artifacts/plan-b/dawn3/review/cache1-integration-review.md`.

## Rejected neighbouring experiment: lit1

The read-only sibling evidence
`../tscs-wt-lit-cache-20261230/artifacts/plan-b/lit1/REPORT.md` (baseline
`4d34fc7`; report SHA-256 `ADA37E9C…169A`, source patch
`E9EF4F19…C66E`) was reviewed and **not** integrated. Its documented
limitations are:

- It only caches unnamed unions whose members are all immutable
  `PrimitiveType`/`LiteralType` and whose member count is at least 16, using
  two fields on every `UnionType` instance.
- The r6 Vue hotspot `PluginConfig` contains tuple/object members (for
  example `["decorators", DecoratorsPluginOptions]`) alongside 60 string
  literals, so the full union never qualifies and still takes the original
  construction path.
- Its observed r6 Vue effect was small and host-load dependent and did not
  reproduce `cache1`'s broader effect. Adding it alongside `cache1` would
  be a second unverified optimization, and it cannot replace the mixed/alias
  invalidation design needed by `cache1`.

The lit1 report, source patch and baseline tree were read-only and remain
unmodified.

## Verification

All gates ran serially with `-m:1 -nr:false`,
`UseSharedCompilation=false`, build servers disabled, and the pinned
oracle (`../tscs/artifacts/tools/tsgo.exe` SHA-256
`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`) and
Go checkout (`../typescript-go` HEAD
`89d5d5b2849a0db0957065889ca58536fa6d2e4a`, clean). Evidence is under
`artifacts/plan-b/dawn3/`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 48,331.1 ms | `build/solution/` |
| Targeted xUnit: diagnostic order stack | **4/4** passed | `test-results/targeted-diagnostic-order-stack/` |
| Targeted xUnit: optional/property/setter | **28/28** passed | `test-results/optional-property-iter1/` |
| Targeted xUnit: `ProjectLoader` + `ProjectSnapshot` | **111/111** passed | `test-results/targeted-project-loader-snapshot/` |
| Targeted xUnit: spread/accessor/heritage | **103/103** passed | `test-results/targeted-spread-heritage/` |
| Targeted xUnit: semantic program/context | **18/18** passed | `test-results/targeted-semantic-context/` |
| Targeted xUnit: cache/union/optional cohort | **87/87** passed (20 new cache Facts included) | `test-results/targeted-cache-regression/` |
| Single full serial xUnit | **3,933 / 3,933 passed, 0 failed, 0 skipped**, 213,888.9 ms; TRX SHA-256 `B08A1ACE456B6D23E7EE6284283B8EFECA92E65051B158B5CDB46FC750CE055F` | `test-results/full-serial/full.trx` |
| Native AOT | exit 0, 24,320.9 ms; `tscs.exe` 17,449,472 B, SHA-256 `681BD0E1D60A454BE5746DBA13B4A012A68F065A483A79D865B9E54B36352C6E`, `Version 0.4.0` | `build/aot/`, `publish/win-x64-aot-dawn3/` |
| Direct matrix (9 cases) | dawn3 matches Go **8/9** (unchanged legacy `file-order` TS2304); matches dawn2 **9/9** | `probes/matrix/comparison.json` |
| Emit check (3 cases) | dawn3 emitted JS/`.d.ts` hash maps identical to dawn2 in **3/3**; existing Go declaration/spread gaps unchanged | `probes/emit-check/comparison.json` |
| Reduced alias counterexamples (6 cases, 4,000-member unions) | **6/6** exit/stdout/stderr/diagnostic-equivalent to dawn2 (both exit 0, 0 diagnostics); all inputs unchanged; manifest SHA-256 `0E62CF84B5D887F7900AF1297265AAF6DFFEB07A175EAF3E3883B41AB5CCEAA2` | `probes/alias-repro/comparison.json` |
| Frozen 105 | **60 pass / 29 fail / 16 skip**, inputs unchanged, clean repo; vs dawn2 and night2 **0 changed (105/105 identical)**; 0 candidate/oracle/status changes; manifest `E382683F…1ADB`, lock `D71DA89D…53CC`, runner `A31959A0…8A5F` | `blind-13x6/`, `comparisons/blind-vs-*.json` |
| Official 949 | **748 pass / 71 fail / 130 skip**; 10/10 suites exit 0, `infraOk=true`, `inputsUnchanged=true`, suite elapsed sum 180.5 s; vs dawn2 and night2 **0 changed across all 949**; curated gate pass with 0 regressions/new skips/integrity failures | `official949/`, `comparisons/official949-*-vs-*.json` |
| r6 default check (90 s) | candidate completed all four without timeout: Vue **123** (exit 2, 27.10 s), Hono **78** (exit 2, 7.23 s), routing-controllers **0/pass**, ts-essentials **0/pass**; binary unchanged, env denied 0 | `r6-check-default/` |
| r6 check vs dawn2 | effective dawn2 baseline (`dawn2/r6-effective-240s`, existing raw default Vue timeout + 240 s extension) vs dawn3: **0 added / 0 removed**, byte-identical stdout all four, inputs identical; counts 123/78/0/0 | `comparisons/r6-vs-dawn2.json`, `comparisons/r6-vs-night2-3c65a48.json` |
| r6 default emit (90 s) | candidate completed all four without timeout: Vue **123** (248 files, 66 existing oracle changes, 26.95 s), Hono **78** (314 files, 28 existing changes, 6.98 s), routing-controllers **0** (214 files, 0 changes), ts-essentials **0** (146 files, 0 changes); binary unchanged, env denied 0 | `r6-emit-default/` |
| r6 baseline emit (dawn2) | default 90 s Vue timeout retained (exit 1, 0 diagnostics, 90.04 s, `baseline/r6-emit-default`); conditional 240 s extension completed Vue 123 (83.80 s, 248 files, `baseline/r6-emit-vue-240s`); effective view composed in `baseline/r6-emit-effective-240s` | `baseline/` |
| r6 four-project check+emit equivalence | all four projects check and emit outputs equivalent to dawn2: 0 missing/extra diagnostics, equal candidate/oracle stdout/stderr hashes, equal artifact lists, disk artifact hashes verified, 314/214/146/248 files identical, 0 added/removed | `comparisons/r6-check-emit-vs-dawn2-v2.json`, `comparisons/r6-emit-vs-dawn2.json` |

No second full-round run was performed. The initial `r6-check-emit-vs-dawn2.json`
is preserved; the v2 file is the authoritative strict comparison after
correcting a PowerShell empty-array count in the summary script (raw
`results.json` and disk artifacts were already 0 changed for
routing-controllers/ts-essentials).

## Boundaries and retained gaps

- Existing r6 correctness gaps remain unchanged relative to dawn2: Vue +123
  diagnostics and 66 changed emit files vs oracle; Hono +78 diagnostics and
  28 changed emit files; routing-controllers and ts-essentials 0/0 on both
  check and emit.
- Retained frozen boundaries: 105 `29 fail / 16 skip`, official 949
  `71 fail / 130 skip`, legacy global-`.ts` TS2304 (`file-order`), and
  existing spread display/declaration-emit gaps.
- Formal performance testing is scheduled independently by the dispatcher.
  All observed elapsed values recorded in this round are diagnostic metadata
  only and support no performance claim.
- No old evidence, oracle, sibling source tree, tracked test expectation,
  version or deployment configuration was modified; nothing was pushed,
  released or deployed.

## Evidence map

- Independent report and review:
  `artifacts/plan-b/dawn3/README.md`,
  `artifacts/plan-b/dawn3/review/cache1-integration-review.md`.
- Pins, starting state, candidate commit and recoverable patch:
  `artifacts/plan-b/dawn3/starting-state/`.
- Reusable parameterized scripts and usage:
  `artifacts/plan-b/dawn3/scripts/`.
- Build and AOT:
  `artifacts/plan-b/dawn3/build/{solution,aot}/`,
  `artifacts/plan-b/dawn3/publish/win-x64-aot-dawn3/`.
- Targeted and full xUnit:
  `artifacts/plan-b/dawn3/test-results/`.
- Probes and alias counterexamples:
  `artifacts/plan-b/dawn3/probes/{matrix,emit-check,alias-repro}/`,
  `artifacts/plan-b/dawn3/inputs/alias-repro-{source,pin.json,work}/`.
- Frozen 105 and official 949:
  `artifacts/plan-b/dawn3/blind-13x6/`,
  `artifacts/plan-b/dawn3/official949/`.
- r6 raw/effective and baseline emit:
  `artifacts/plan-b/dawn3/{r6-check-default,r6-emit-default}/`,
  `artifacts/plan-b/dawn3/baseline/`.
- Comparisons:
  `artifacts/plan-b/dawn3/comparisons/`.
