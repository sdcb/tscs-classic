# Experiment 0302: day0101 derived-classtransitivity3 method return inference

> Integration provenance (2027-01-01): migrated from `j03-sem` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0302. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted targeted implementation.** No commit, AOT publish, full xUnit, full
  conformance, or performance run; no performance claim.
- Worktree: `holiday/j03-sem`.
- Target: eliminate the remaining blind105 raw/strict mismatch in
  `blind13x6/classes/derivedclasstransitivity3-037ebabe` by fixing general method-member
  return inference rather than special-casing the case.

## Pinned-Go probe matrix

Read-only oracle inputs and the isolated candidate mirror live under ignored
`artifacts/jan/derived/oracle/input/` and `artifacts/jan/derived/work/input/`. They were
compiled against pinned typescript-go `89d5d5b` and the rebuilt C# CLI with
`strict`, `noErrorTruncation`, `skipDefaultLibCheck`, `target=es2022`.

- `derived-positive-negative.ts`: `C<T> -> D<T>` and `D<T> -> E<T>` assignments are accepted;
  only `C<string> = E<string>` errors. The error prints both nested method signatures with
  `=> void`; positive assignments stay silent.
- `empty-throw.ts`: class empty, bare-return-only, and throw-only methods infer `void`;
  mixed value/bare and implicit fallthrough add `undefined`; a branch plus throw infers the
  widened primitive (`number`); nested `if`/`try`/`finally` and loop returns are aggregated.
- `flow-edge.ts` and `flow-more.ts`: single literal returns widen (`number`), multi-path
  fresh-literal unions remain literal (`"x" | 1`), nested functions are excluded from the
  enclosing inference, `undefined` returns stay `undefined`, and switch/loop/try-catch
  reachability decides whether `| undefined` is added. In particular, Go keeps a normal
  catch edge for `try { return 1; } catch {}`, yielding `1 | undefined`.
- `async.ts`: async empty/bare/throw-only methods infer `Promise<void>`; value branches infer
  `Promise<"x" | 1>` rather than a widened `Promise<string>`.
- `generator.ts`: empty/throw-only generators infer
  `Generator<never, void, unknown>`; yield-only infers `Generator<number, void, unknown>`;
  yield plus return infers `Generator<number, string, unknown>`; async generators wrap as
  `AsyncGenerator<...>`.
- `abstract-signatures.ts`: abstract, interface, and declared body-less method signatures
  keep implicit `any`, emit TS7010 under strict mode, and preserve annotated returns.
- `object-method.ts`: object-literal methods differ from class methods at an unreachable end:
  empty -> `() => void`, throw-only -> `() => never`, async throw-only ->
  `() => Promise<never>`, generator throw-only -> `() => Generator<never, never, unknown>`.
- `overloads.ts`: explicit string/number overloads retain their declared returns; a mismatched
  call still reports TS2322, while the implementation-only method infers
  `(value: string | number) => string | number`.

## Accepted implementation

- `src/TypeScriptCS.Core/Semantic/TypeResolver.cs`
  - Reworked `InferSimpleMethodReturnType` around the pinned Go
    `getReturnTypeFromBody` / `checkAndAggregateReturnExpressionTypes` / yield aggregation
    shape: enumerate nested returns, reuse simple local/guard environments, account for
    reachable fallthrough, apply strict-null undefined injection, preserve fresh literal
    unions while widening single units, and wrap async/generator results.
  - Added structural statement-completion helpers for blocks, if/else, loops/break, switch,
    try/catch/finally, labeled/with statements; these preserve the control-flow distinctions
    exercised by the oracle matrix.
  - Added generator yield aggregation over the existing binder-child traversal, skipping
    nested functions/classes/types; added fresh literal and `undefined` expression handling.
  - Preserved the conservative unresolved-return fallback instead of forcing `void` when a
    return expression cannot be inferred simply.
- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`
  - Object-literal method checking now wraps inferred generator returns with
    `Generator`/`AsyncGenerator`, matching Go's object-method boundary.
- `src/TypeScriptCS.Core/Semantic/Checker.ImplicitThisTraversal.cs`
  - Exposed the existing syntax-only `PushBinderChildren` walker internally so method yield
    collection reuses one AST traversal definition.
- `tests/TypeScriptCS.Tests/DerivedMethodReturnInferenceTests.cs`
  - Adds six focused xUnit tests covering class/control-flow, async/generator,
    abstract/object-literal, overloads, derived class positive/negative assignments, and
    switch/loop/try-catch reachability.

## Verification

- Offline single-node Release builds with `-m:1 -nr:false` and isolated artifacts under
  ignored `artifacts/jan/derived/build/`: Core/Cli and full test-project compilation
  succeeded with **0 warnings / 0 errors**.
- Rebuilt CLI on the frozen `derivedclasstransitivity3-037ebabe` materialized candidate
  input: exit **2**, stdout **379 bytes**, ordinal equality with the frozen rc6 oracle
  stdout **true**. The message now prints `=> void` for both methods and retains the original
  parameter incompatibility chain.
- Targeted xUnit filter covering the new regression class plus existing method-return,
  generator, async, overload, control-flow, bivariance, and class-flow regression classes:
  **57/57 passed**, 0 skipped. The new regression class alone is **6/6**.
- All accepted probe files matched pinned-Go messages; the only deferred display probe is
  `overload-display-rejected.ts` noted below.

## Rejected or deferred experiments

- **Empty-body-only `Any -> Void` special case (rejected):** it would fix the single blind
  case but leave bare/throw-only, implicit fallthrough, async literal unions, and all
  generator and nested-control-flow methods wrong relative to Go.
- **Changing every `inferred == null` result to `void` (rejected):** non-empty bodies whose
  returns are not representable by the simple expression pass must stay conservative; the
  accepted path instead distinguishes reachable fallthrough, body presence, and unresolved
  expressions.
- **Syntactic may-throw gate on try/catch reachability (rejected):** oracle treats
  `try { return 1; } catch {}` as having a normal catch edge and infers `1 | undefined`.
  Replaced the approximation with normal completion of the catch block.
- **Synthetic overload-holder display change (deferred):** the probe
  `oracle/input/overload-display-rejected.ts` still shows C# `Type 'pick'` versus Go
  `{ (value: string): string; (value: number): number; }`. Changing shared overload-holder
  rendering is a separate diagnostic-display task; explicit overload resolution and
  implementation-only inference are verified unchanged here.

## Limits

- No AOT, full xUnit, full blind/official/TypeNeg/Vue/Hono rerun, commit, release, or
  performance sample was performed under this task's constraints.
- The structural reachability pass mirrors the tested Go return-inference boundaries but is
  intentionally local to provisional method signatures; it is not a replacement for the
  full Checker flow engine. Any future flow-engine change should cross-check these cases
  against pinned Go.
