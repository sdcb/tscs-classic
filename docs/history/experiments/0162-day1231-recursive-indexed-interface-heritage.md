# Experiment 0162: day1231 recursive indexed interface heritage TS2430 fix

Date: 2026-12-31 (Asia/Shanghai), day1231 / zRelD

- Status: **Accepted narrow compiler fix.** Starting worktree was clean at `24110ea`.
  The fix is limited to interface heritage member resolution in
  `src/TypeScriptCS.Core/Semantic/TypeResolver.cs` plus two focused regression tests in
  `tests/TypeScriptCS.Tests/InterfaceHeritageAssignabilityWaveTests.cs`.
- Provenance: pinned typescript-go checkout at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle executable SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  The new comments cite `internal/checker/checker.go` `resolveObjectTypeMembers` at that
  pinned revision. No large Zod invocation was run; the sibling Zod output was read only to
  extract the two recursive-heritage `TS2430` locations.
- Scope: the read-only sibling `zodJoin` output reports `TS2430` at original
  `classic/schemas.ts(2030,18)` for `ZodJSONSchemaInternals` and `(2034,18)` for
  `ZodJSONSchema`. The new 37-line input at
  `artifacts/night/zRelD/inputs/min-v4/repro.ts` distills that pattern without Zod's larger
  dependency graph.

## Root cause and fix

While an interface member table is being resolved recursively, a heritage clause can be an
indexed access such as `_ZodJSONSchema["_zod"]`. Its materialization can temporarily remain
an `IntersectionAwareIndexedAccess` because the referenced recursive interface is still
resolving. The previous interface path silently skipped that unresolved base and cached the
derived interface with only its own members. The later assignability check therefore saw
inherited `def` as missing and emitted false `TS2430` diagnostics.

`ResolveInterfaceMembers` now tracks provisional heritage in two cases: a base object whose
property table is `ProvisionalTypeList`, and a heritage base that is still a `DeferredType`
after `MaterializeHeritageBase`. In either case it returns
`ResolvedObjectMembers.Provisional` so `ObjectType` does not cache the partial member table;
the next lookup after the recursive resolution unwinds recomputes the complete table. This
does not relax property assignability or `TS2430` reporting.

Rejected intermediate experiments:

- A direct recursive tuple element produced Go `TS2589` and was rejected as a distorted
  reproducer; generic `ZodArray`/`ZodRecord`-like wrappers were required.
- A wrapper that did not propagate a conditional `output` inference did not reproduce the
  failure and was rejected.
- Replacing the faithful conditional `T extends { _zod: { output: any } }` with
  `T extends SomeType` changed inference to `never[]`; that simplification was rejected.
- Propagating only `ProvisionalTypeList` in `AddObjectHeritage` left both `TS2430
  diagnostics unchanged because the actual blocked heritage was still a deferred indexed
  access. The deferred-heritage propagation was added and both checks are retained.
- No attempt was made to suppress `TS2430` or accept a missing inherited member. The
  incompatible-output negative case remains diagnostic-equivalent to Go after newline
  normalization.

## Focused Go/C# differential

`artifacts/night/zRelD/runs/focused-diff.json` (SHA-256
`236AA9AF81BAA584D5130D75857882BF2E4510EA832E10559E27AFF9A4DC9976`) contains the
serial Go, baseline-C#, and fixed-C# runs. Inputs, Go/baseline outputs, and fixed candidate
outputs are stored under separate `inputs/`, `baseline/`, and `outputs/` paths.

- `inputs/min-v4/repro.ts` (SHA-256
  `E6154859E0220DF463028D271D15FE348F9FC05275942195A7ACC10D03910AF0`): Go exit `0`;
  baseline C# exit `2` with two `TS2430` diagnostics at reduced lines `(33,11)` and
  `(37,11)`; fixed C# exit `0` and empty stdout.
- `inputs/negatives/bad-output.ts`: changing the derived `output` to `number` makes Go and
  both C# binaries exit `2` with the same two `TS2430` diagnostics, including the exact
  `number` vs `string | number[]` mismatch chains. This guards against turning a real
  heritage error into a false acceptance.
- Six focused cases (`repro`, `positive-simple`, `bad-output`, `bad-nonrecursive`,
  `bad-generic-alias`, `bad-primitive-alias`) match Go diagnostics and exit codes after
  newline normalization: **6/6** for the fixed candidate. Raw stdout differs only in C#'s
  CRLF versus Go's LF on non-empty diagnostic output; no raw-exact claim is made for those
  cases.
- Exploratory cases `bad-zod` and `bad-missing-key` remain outside the focused exact set.
  `bad-zod` is still rejected with `TS2430` (Go additionally emits a constraint `TS2344`),
  and `bad-missing-key` retains a pre-existing diagnostic code/position difference
  (`TS2339` vs `TS2312`). Neither masks an erroneous assignment acceptance.

## Targeted tests, R6, and artifacts

- Offline serial Release build, `-m:1 -nr:false`: **0 warnings / 0 errors**.
- Targeted xUnit cohort (new recursive heritage positive/negative tests plus existing
  interface/circular/mapped heritage classes): **60/60 passed**; TRX
  `artifacts/night/zRelD/runs/xunit/targeted.trx`, SHA-256
  `D0CC61327D73A3D800D6F1C481AA27E9355EE5DF36679B3C1F53DFA904C4FBBB`. No full xUnit run.
- R6 check candidate diagnostics: Vue **42**, Hono **45**, routing-controllers **0**,
  ts-essentials **0**; oracle diagnostics are `0` for all four.
- R6 emit produced **922/922** files (**461** JS + **461** maps): Vue 248, Hono 314,
  routing-controllers 214, ts-essentials 146. Audit
  `artifacts/night/zRelD/runs/r6-audit.json` (SHA-256
  `A4751F07521CE34229235B6E28C8499739558305BAFF6F539CF7B4BDDBBACFE0`) reports
  `directGoByteExact=true` and `zeroChangedVsNight14=true`.
- Final fixed binary: `TypeScriptCS.Core.dll` SHA-256
  `05C3913C70FC623EF3A96BDDBE75037B6BE4FABEB0FE79D75EF636329B17F54E`; fixed `tscs.dll`
  SHA-256 `AC54F78EC328948622E8E196684D1DDE021CE42A8FD8F4C7D6B3E1C8E1DC34A9`.
  Archival baseline `tscs.dll` SHA-256
  `C7A40D9D0EF136A16A6AD099021D76CB4523577584D7654505835FAE37319287`.

## Remaining

The two targeted ZodJSONSchema false positives are removed by the reduced reproducer and
the fix is regression-guarded against incompatible recursive overrides. No full Zod project
was run in this task, so end-to-end Zod diagnostic parity is not claimed. No performance
claim is made. No network, sub-agent, thread message, goal, push, release, version/tag,
deployment, or cleanup action was performed.
