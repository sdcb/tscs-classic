# Experiment 0046: this2 implicit-this traversal and receiver scope integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `6dbf308` (Experiment 0045 documentation; product
  `f82cd8a`).
- Migration source: read-only sibling
  `../tscs-wt-noimplicitthis-20261229` (branch
  `feat/noimplicitthis-20261229`, HEAD `aca9547`) with its reviewed
  uncommitted this2 source and tests: 16 tracked source/test files plus two
  new files (`Checker.ImplicitThisTraversal.cs` and
  `NoImplicitThisOptionRegressionTests.cs`). The sibling's conflicting
  history documents were not copied.
- Candidate commits: `69ce5a6` (initial this2 migration),
  `aab2164` (contextual-property generic-argument this fix),
  `9fa8f0c` (cached unresolved-inference traversal; final product HEAD).
- Status: **ACCEPTED**. No new regression relative to adjacent `dawn3`
  (`6dbf308`) after the two integration fixes below; all final evidence is
  under `artifacts/plan-b/dawn4/final/`. No push, release, network, remote
  access or performance claim.

## Scope and exact migration

The migration carries the sibling this1/this2 receiver work onto mainline
`6dbf308` without dropping mainline semantics:

- CLI/config/session option `noImplicitThis` (strict fallback, overrides,
  snapshot cloning, `TestCompiler` support and new Facts).
- Stack-based binder `NodeFlagsContainsThis` traversal in
  `Checker.ImplicitThisTraversal.cs`; Go-style context-sensitivity
  predicates and arrow parameter-initializer receiver policy.
- `FunctionType.ContextualThisType`, contextual signature this propagation,
  polymorphic receiver binding, callable-owner and assignment-fallback
  receivers, and the this2 matrix behavior.
- Mainline preserved: `BindJsxPropertyThis` WriteType handling,
  `LookupConstituentPropertyForUnionOrIntersection` WriteType binding,
  `GetResolvedPropertyReadType` optional-property reads,
  `TryGetExactOptionalPropertyWriteType`, and
  `CheckArgumentsWithContext`'s `contextualReturnFromBindingPattern`
  parameter and all call sites.

Resolved overlaps:

1. `Checker.Helpers.BindJsxPropertyThis`: binds both `property.Type` and
   `property.WriteType` with `BindContextualPropertyThis` and preserves
   the both-reference return condition and WriteType copy.
2. `Checker.ResolveObjectIndexAccessWithFallback`: combines
   `BindContextualPropertyThis(property.Type, objectType)` with mainline
   `TypeRelations.AddOptionalPropertyUndefined(..., property.IsOptional)`.
3. `TestCompiler.cs`: retains both mainline `strictNullChecks` and sibling
   `noImplicitThis` parameters, forwarding, and config serialization.
4. The mainline WriteType paths in
   `LookupConstituentPropertyForUnionOrIntersection` and
   `TryGetExactOptionalPropertyWriteType` also use
   `BindContextualPropertyThis` so read/write binding stays consistent.
5. Experiment 0045 cache integration hardening: sibling `DistinctKey`
   includes `FunctionType.ContextualThisType.DisplayName`, so
   `UnionMemberCacheSnapshot` now tracks that display name and invalidates
   on alias mutation. Added one cache Fact
   (`ContextualThisAliasMutationInvalidatesCachedUnnamedUnionView`;
   cache suite now 21 Facts).

## Integration fixes discovered by the full gates

1. **Generic type-argument this regression (fixed in `aab2164`).**
   The initial candidate `69ce5a6` failed
   `RestoreBaselineWave0916Tests.ClassTypeArgumentsUseDeclarationOrderForContextualInference`
   (3,962/3,963 full xUnit; TS2322 + TS2741 on
   `new ZodEffects({ schema: this })`). In `ZodEffectsDef<this>.schema`,
   `schema` is declared as `T`; its outer `this` arrived through the
   generic type argument, and the new object-literal contextual property
   binding rebound it to the whole context object `ZodEffectsDef<this>`.
   `ContextualPropertyDeclarationUsesOwnThis` now permits that binding only
   when the property declaration is synthetic or its signature type syntax
   contains `ThisTypeSyntax`, preserving own-this callable properties while
   leaving type-argument-origin `this` unchanged. The reduced probe matches
   fixed Go and dawn3 (exit 0, empty output); the sibling final candidate
   reproduces the failure (exit 2). Evidence:
   `artifacts/plan-b/dawn4/final/probes/zod-contextual-property/`.
2. **Vue check performance regression (fixed in `9fa8f0c`).**
   After the correctness fix, `r6 check` Vue timed out at the retained 90 s
   default and still timed out at the 240 s extension, while adjacent dawn3
   AOT completed Vue check in 25.34 s on the same host. A managed CPU profile
   showed 15 s of a 20 s sample in the uncached LINQ recursion of
   `ContainsUnresolvedTypeParameter(..., ignorePolymorphicThis: true)` called
   by `ContainsUnresolvedInferenceTypeParameter` on large contextual types
   in Vue. The query now reuses mainline's cached traversal framework with a
   separate `TsType.ContainsUnresolvedInferenceTypeParameterCache` and
   `ContainsUnresolvedTypeParameterSearch.IgnorePolymorphicThis`: it skips
   only `ThisTypeIdentity` at the leaf, includes `ContextualThisType` on
   functions and call signatures for this mode, and keeps the provisional,
   dynamic-member and deferred `CannotCache` guards. Managed Vue check then
   completed in 19.46 s with the same 123 diagnostics; final AOT Vue check
   completed in 28.28 s without timeout. Timing values are diagnostic only.

## Verification (final round `artifacts/plan-b/dawn4/final/`)

All gates ran serially on final product HEAD `9fa8f0c` with
`-m:1 -nr:false`, `UseSharedCompilation=false`, build servers disabled,
pinned oracle `../tscs/artifacts/tools/tsgo.exe` SHA-256
`28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and
Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean. The pinned
conformance runner was restored after builds (SHA-256 `A31959A0…8A5F`;
`final/logs/frozen-runner-restore.txt`).

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 46,976.6 ms | `final/build/solution/` |
| Targeted xUnit cohorts | cache **88/88**, diagnostic-order stack **4/4**, project loader/snapshot **111/111**, spread/heritage **103/103**, semantic context **18/18** (324/324 total) | `final/test-results/targeted-*/` |
| Single full serial xUnit | **3,963 / 3,963 passed, 0 failed, 0 skipped**, 210,304.7 ms; TRX SHA-256 `E1A788EB62141F5BC5959E999B9E8BCA43AB96829A52818A914A79C81310CB53`; +30 Facts vs dawn3, 0 removed (28 NoImplicitThis, 1 CLI noImplicitThis, 1 cache invalidation) | `final/test-results/full-serial/` |
| Native AOT | exit 0, 26,350.7 ms; 17,487,872 bytes; SHA-256 `B96CA89A30DEF614654D344A0675BDEB81EBD82FBEEDB39F345394A6B704963F`; `Version 0.4.0` | `final/build/aot/`, `final/publish/win-x64-aot-final/` |
| Diagnostic/emit matrix | matrix matches dawn3 **9/9** (Go-exact 8/9, unchanged legacy `file-order` TS2304); emit check matches dawn3 **3/3** | `final/probes/{matrix,emit-check}/` |
| Alias counterexamples | 6/6 output-equivalent to dawn3, inputs unchanged, `allEquivalent=true` | `final/probes/alias-repro/` |
| this2 matrix (25 cases) | **25/25 byte-identical to sibling final candidate**; Go-exact 13/25 (16 probes 8, edge 2/5, edge2 1/2, edge3 2/2), code/position 16/25, 0 regressions vs dawn3 or pre-fix when they matched Go | `final/probes/this2-matrix/`, `final/probes/this2-vs-sibling/` |
| Zod contextual-property probe | fixed Go, dawn3 and final candidate exit 0 / empty stdout; sibling final reproduces exit 2 with TS2322/TS2741 | `final/probes/zod-contextual-property/` |
| Frozen 105 | **60 pass / 29 fail / 16 skip**; vs dawn3 and night2 **105/105 identical** (0 changed/status/candidate/oracle); inputs unchanged, clean tree; results SHA-256 `2830967C2ABEF43FDDFA2F2E11C8DE11FC18B9708CCDE358C72EB4A63969ED13` | `final/blind-13x6/`, `final/comparisons/blind-vs-*.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites exit 0; vs dawn3: only curated `check/tsx-component-type-errors` fail→pass (**+1 improvement**, 948 unchanged, 0 oracle changes, 0 regressions); curated gate pass with 0 candidate regressions/new skips/missing/integrity failures | `final/official949/`, `final/comparisons/official949-*-vs-dawn3.json` |
| r6 default check | all four completed without timeout: Vue **123** (28.28 s), Hono **76** (6.42 s), routing-controllers **0/pass** (0.55 s), ts-essentials **0/pass** (0.14 s); anchors clean, binary unchanged, env denied 0 | `final/r6-check-default/` |
| r6 default emit | all four completed without timeout: Vue **123** (248 files, 26.12 s), Hono **76** (314 files, 15.74 s), routing-controllers **0** (214 files, 0.81 s), ts-essentials **0** (146 files, 0.23 s); anchors clean | `final/r6-emit-default/` |
| r6 strict v2 comparison | `r6-check-emit-vs-dawn3-v2.json`: anchors clean, projects completed, disk verification and emit disk artifacts true for all four; `allFourProjectsCheckAndEmitEquivalent=false` because Hono/Vue outputs genuinely changed and the script's capped 25-entry extra list shifted `components.ts(206)` into false added entries | `final/comparisons/r6-check-emit-vs-dawn3-v2.json` |
| r6 full-stdout comparison | `noNewRegressions=true`: 0 added diagnostics, 0 missing artifacts, emit artifacts byte-identical; Hono check/emit 78→76 (2 removed TS7006, 1 same-position TS2352 display improved from `=> any` to real return union); Vue 123→123 (1 same-position TS2352 display compressed `Record<string, Component<...>>` to `Record<string, Component>`); routing/ts-essentials identical | `final/comparisons/r6-check-emit-vs-dawn3-v3-full.json` |

The strict v2 report is preserved as required; its capped-list added entries are
not actual new diagnostics. `compare-r6-full-diagnostics.ps1` parses every
diagnostic block from full `candidate.stdout.txt` and supplies the
authoritative no-added verification above.

## Retained attempts and evidence

Failed and intermediate evidence was preserved without deletion:

- `dawn4/test-results/full-serial/`: first full xUnit on `69ce5a6` —
  3,963 total / 3,962 passed / 1 failed
  (`ClassTypeArgumentsUseDeclarationOrderForContextualInference`; TRX SHA-256
  `62E0263B07BEDACD0B17CC016C7E6C60FAC661CE18695388F4ADF64719BCCCD2`).
- `dawn4/test-results/full-serial-rerun/`: 3,963/3,963 pass after the Zod fix
  (`aab2164`) and before the Vue performance fix.
- `dawn4/r6-check-default/` and `dawn4/r6-check-vue-240s/`: pre-performance-fix
  r6 evidence (Vue timed out at 90.05 s and again at 240.03 s; Hono 76).
- `dawn4/{publish,probes,blind-13x6,official949}/`: pre-performance-fix AOT
  and gate outputs preserved; the accepted final outputs are under `final/`.
- `dawn4/starting-state/`: starting status, sibling diff/hashes, source hashes,
  tool pins, candidate commits, and recoverable patches
  (`candidate-vs-start-final.patch` SHA-256
  `83B8A1C76F951D25E9CB079A2DCC09C33DA70F0A4FD10849FB9A056EF6B4FAE5`).

## Boundaries and unresolved items

- Retained sibling this2 boundaries: class computed-name TS2465/TS1166 and
  class-heritage this checker gaps, `this` type-only annotation boundary, and
  the eight non-exact this2 probes' display/position differences. The 25-probe
  matrix matches the sibling final candidate 25/25 with zero regressions.
- Retained frozen boundaries: 105 `29 fail / 16 skip`; official 949
  `70 fail / 130 skip`; legacy global-ts `file-order` TS2304; existing spread
  display/declaration-emit gaps; r6 Vue 123 / Hono 76 diagnostics versus the
  diagnostic-free Go oracle. Hono improved by two diagnostics and one TS2352
  display; Vue kept its 123 diagnostics with one TS2352 display compression.
- The strict v2 r6 equivalence boolean remains false by design for improved or
  display-changed output; the full-stdout v3 report verifies no added
  diagnostics and identical emit files.
- Formal performance testing is independent of this round; all observed elapsed
  values are diagnostic metadata only and support no performance claim.
- No old evidence, oracle, sibling source tree, tracked test expectation,
  version, or deployment configuration was modified; nothing was pushed,
  released, or deployed.

## Evidence map

- Final round root, scripts, pins, and source diffs:
  `artifacts/plan-b/dawn4/final/`, `artifacts/plan-b/dawn4/scripts/`,
  `artifacts/plan-b/dawn4/starting-state/`.
- Build, targeted, full xUnit, AOT:
  `artifacts/plan-b/dawn4/final/{build,test-results,publish}/`.
- Probes and counterexamples:
  `artifacts/plan-b/dawn4/final/probes/{matrix,emit-check,alias-repro,this2-matrix,this2-vs-sibling,zod-contextual-property}/`.
- Blind 105, Official 949, r6 raw/effective evidence and comparisons:
  `artifacts/plan-b/dawn4/final/{blind-13x6,official949,r6-check-default,r6-emit-default,comparisons}/`.
- Retained failed/intermediate evidence:
  `artifacts/plan-b/dawn4/{test-results,r6-check-default,r6-check-vue-240s,publish,probes,blind-13x6,official949,timing-probes}/`.
