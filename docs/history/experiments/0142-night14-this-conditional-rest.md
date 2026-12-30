# Experiment 0142: night14 thisCond conditional rest `this` grammar environment

- Night14 migration: source thisCond initial candidate record renumbered from 0123; final follow-up is Experiment 0143 and integrated product commit `62965a6`; combined acceptance is Experiment 0146.
Date: 2026-12-31 (Asia/Shanghai), night 1231 / thisCond

- Status: **Accepted isolated candidate (uncommitted).** Starting HEAD is `aa447d1` in
  `n31-thisCond`; no integration, commit, push, release, version, deployment or performance
  claim is made.
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: the `this-in-conditional-variance` probe from `../n31-zodFix/artifacts/night/zodMini`
  and the conditional/nested-generic legal-position boundary. The rejected deferred-binding
  design from that sibling was not copied or introduced.

## Counterexample and root cause

The probe declares an interface method whose rest tuple type contains nested conditional types
and generic alias arguments that embed `this`. Fixed Go reports no diagnostics. Before the fix,
`tscs` reported TS2526 at `main.ts(15,32)` and `main.ts(16,32)`.

`CheckParametersGrammar` validates a rest parameter by calling
`ResolveTypeForGrammarCheck` and then `TypeRelations.IsAssignableTo(... AnyReadonlyArrayType)`.
The grammar environment was built from the interface/method type parameters only, so it had no
`this` binding. `ResolveTypeForGrammarCheck` suppressed eager diagnostics, but a generic or
`infer`-bearing conditional stayed lazy and captured that incomplete environment. The following
relation probe materialized `ConditionalType.GetDefaultConstraint()`, which resolved the branch's
`ThisTypeSyntax` after suppression had ended and reported TS2526 into the real diagnostic bag.

## Legal/illegal boundary

Fixed Go's `getThisType` / `getThisContainer` accepts `this` only when the nearest container is a
non-static member whose parent is a class or interface; a constructor container is accepted only
for nodes inside its body. The candidate therefore attaches a grammar-only polymorphic `this`
receiver for direct non-static class/interface members, and removes inherited bindings at nested
type-literal members, static members, constructor signatures, function declarations/expressions,
and object-literal methods. Instance constructor bodies retain the class receiver; class
expressions use a synthetic object receiver.

The fixed matrix in `artifacts/night/thisCond/outputs/verified/relation-matrix.json` records **73**
cases (**34** legal, **39** illegal). After the fix, the candidate emits TS2526 in **0/34** legal
cases. It retains TS2526 in **28/39** illegal cases; **11** illegal cases remain pre-existing
misses and **3** others retain partial positions (`59/73` exact position matches). In the primary
60-case matrix, **10** false-positive TS2526 positions were removed and **0** new positions were
added; the 13-case extension removed **6** false-positive positions and added **0**. Remaining
Go-only positions and the separate pre-existing TS2370 relation differences are unchanged and
listed in `outputs/verified/summary.json`.

## Rejected experiment

The first narrow prototype wrapped both rest resolution and its `IsAssignableTo` probe in
`DiagnosticBag.SuppressOnCurrentThread()`. It removed the legal false positives, but review
against Go showed that it suppresses every diagnostic from deferred materialization, including
TS2526 at illegal nested type-literal/static positions that the grammar probe is expected to
visit. An exploratory nested negative test exposed that the baseline candidate already misses
those positions (`I33`/`I39` remain in the matrix as pre-existing false negatives), so the
prototype was rejected rather than used to hide the boundary. That failed TRX is retained under
`outputs/tests/`; the accepted fix binds the receiver context and leaves the negative-position
diagnostics unchanged.

## Implementation and validation

- Source: `src/TypeScriptCS.Core/Semantic/Checker.Classes.cs` adds grammar receiver helper
  bindings, gates receiver construction on `ContainsThisTypeSyntax`, and applies them per
  interface/class member and constructor body. No
  `TypeResolver`/`DeferredTypes` change or delayed-binding wrapper was introduced.
- Tests: new `tests/TypeScriptCS.Tests/ThisConditionalRestRegressionTests.cs` covers the probe,
  interface/class/callback/call-signature/class-expression legal cases, six illegal standalone
  positions, and preserved TS2370 reporting. Final TRX scores: **3/3** new and **90/90** existing
  `this` classes/audit test; failed exploratory TRX files are retained. Release build: 0 warnings,
  0 errors.
- Probe: snapshot hashes match the canonical `n31-zodFix` input; Go and candidate both exit 0
  with 0 diagnostics.
- R6 four projects: candidate check and emit residuals are Vue **42**, Hono **53**,
  routing-controllers **0**, ts-essentials **0**; TS2526 count is 0 in all eight runs. Emitted
  artifacts are **922/922** byte-identical to fixed Go (**461 JS + 461 maps**), with 0 missing,
  extra or changed files.
- Final summary SHA-256: `BF3644F9EDC4C557C104A62774FD71C25C73438AB05413D43F2783C42AAF82B0`;
  relation matrix SHA-256: `CD574647C159C88965DC6FB4424B079DB361DBD7BACC06E4BF20CE11FB9898A5`;
  candidate `tscs.exe` SHA-256: `0D4E7D0212E65809CB42C0662C8597D7B4B1269B07643E421255AC11FC9E4FE1`;
  candidate `TypeScriptCS.Core.dll` SHA-256: `DE3EFB0ECE35487E04DA2DB1B53B6898B450AC5F49214536977C285248B8F3C2`.

## Remaining

Pre-existing illegal-position TS2526 misses, partial positions, and TS2370 relation differences
remain outside this narrow fix; no full xUnit suite, cleanup, sibling write, network access,
commit, push, release, version change, deployment change or formal performance claim was made.
