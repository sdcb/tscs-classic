# Experiment 0275: day0101 h1Final argument-constraint risk matrix and permanent guard

> Integration provenance (2027-01-01): migrated from the `j03-hono` uncommitted final series; originally Experiment 0253 on that branch, renumbered to 0275. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), tscs 元旦冲刺 / `j03-hono` h1Final.
- Status: **Accepted verification-only closure with one permanent guard Fact; no compiler source
  change** on base `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`. The reviewed argument-constraint
  counterexample was tested three ways and did not reproduce a new Go-valid regression. Existing
  0272-0274 compiler changes and all prior records are preserved.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence is under `artifacts/jan/h1Final/`: `probes/` contains standalone and 25-file matrix
  inputs, `evidence-prefix/` and `matrix-prefix/` contain pre-fix exploratory captures,
  `evidence-final/` and `matrix-final/` contain final candidate outputs/TRX, and
  `variant-matrix.md` lists every variant and classification.

## Three-way reproduction of the review case

- **Exact review snippet:** fixed Go, frozen 0.6.0 baseline, and current h1222 candidate all exit 2
  with the same unrelated diagnostic:
  `input.ts(2,30) TS2322: Type 'K' is not assignable to type 'string | number | symbol'.`
  `Project<T, K>` declared an unconstrained mapped key, so the snippet is not a Go-valid
  writable-index example.
- **Corrected valid form `K extends PropertyKey`:** the same `get<U, V extends keyof U>()`
  instantiation is writable with 0 diagnostics on fixed Go, frozen baseline, and candidate for
  string index, number index, property source, and readonly-array source.
- **Ordering and aliases:** swapped `Project<K, T>` / `get<V, U>`, generic alias chain,
  `V extends Keys<U>`, and alias-plus-order variants are also diagnostic-free on all three
  targets.
- **Controls:** explicit mapped `readonly` reports TS2542 on all three; direct `keyof Source`
  readonly index reports TS2542 on Go and candidate while baseline misses it; `-readonly` and
  non-keyof `[P in string]: Source[P]` are writable on all three.

## Final 25-variant risk matrix

`artifacts/jan/h1Final/matrix-final/comparison.json` classifies the full one-project matrix:

- **all-match:** 16 variants.
- **candidate-improvement vs frozen baseline:** 2 variants
  (15 direct `keyof` readonly index, 18 all-readonly intersection).
- **existing baseline gap or unrelated old difference:** 7 variants:
  06/07 declared `K extends keyof T` index readonly still missed by baseline and candidate;
  13 generic alias `KeysG<T> = keyof T` retains the 0272 old gap;
  14 has the same TS2741 code with an old type-display difference;
  20/21/23 retain old alias-display or TS2536 indexing differences that are identical in
  baseline and candidate.
- **new regression where baseline matches Go and candidate does not:** **0**.

The matrix explicitly covers exact-constraint validity, string/number index keys, swapped
parameter ordering, alias chains, aliased `keyof` constraints, source display names,
property vs index forms, readonly arrays, explicit `readonly`/`-readonly`, direct/non-keyof
`T[P]` projections, intersection modifier conflicts, and 0272-0274 retained boundaries.

## Permanent guard test

A fifth Fact, `ArgumentKeyOfConstraintDoesNotSupplyModifierSourceWithoutDeclaredKeyOf`, was
added to `tests/TypeScriptCS.Tests/MappedTypeConcreteKeyOfModifierRegressionTests.cs`. It locks
in the corrected reviewer path (string/number index, alias chain, swapped order, property source)
remaining writable while asserting the fixed-Go TS2741 for the required property omission.
No compiler implementation file was changed because no new Go mismatch was demonstrated.

## Rejected expansions

- **Changing `TypeResolver` to remove the non-direct constraint branch:** rejected; the valid
  reviewer variants already match Go and baseline in all tested axes, and the exact snippet is
  invalid in all three targets.
- **Fixing declared `K extends keyof T`, `KeysG<T>`, TS2536, or alias display-name differences:**
  rejected as pre-existing baseline boundaries outside this review's confirmed new-regression
  scope; they are recorded in the matrix rather than folded into a broad refactor.

## Verification and bindings

- Offline single-node build:
  `dotnet build tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false`
  succeeded with 0 warnings and 0 errors.
- Permanent regression class: **5/5** passed. Targeted mapped subset
  (`FullyQualifiedName~Mapped` plus `OptionalPropertyReadAndPresenceRegressionTests`):
  **186/186** passed, 0 skipped.
- Final TRX files and console captures are under
  `artifacts/jan/h1Final/evidence-final/trx/` (`regression-class.trx`, `mapped-subset.trx`).
- Standalone final probes under `artifacts/jan/h1Final/evidence-final/` confirm exact-review
  TS2322 parity, declared-constraint old gap, `-readonly` parity, and the combined permanent
  boundary probe matching Go exactly.
- Final frozen Hono check: exit 2, diagnostics **31 -> 30**, exactly one removed diagnostic
  (`secure-headers.ts(95,7) TS2740`), zero added; raw stdout/stderr and summary are under
  `artifacts/jan/h1Final/evidence-final/hono-check/`.
- Final binding manifest `artifacts/jan/h1Final/evidence-final/binding-hashes.json` records
  SHA-256 for fixed Go, frozen 0.6.0 AOT, final candidate CLI/Core/Tests DLLs, compiler/test
  source files, all matrix inputs and scripts, final raw outputs, and both TRX files.

## Retained limitations

- Only targeted xUnit and targeted built-CLI checks were run. No full suite, full gate, AOT,
  or performance claim was made; the worktree remains uncommitted.
- Hono retains 30 other frozen diagnostics. The old mapped-modifier gaps listed above and the
  0272 generic-alias boundary remain unchanged and out of scope for this correction.
