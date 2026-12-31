# Experiment 0152: day1231 blindB union-constrained intersection narrowing and legacy class decorator context

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted review-fix layer integrated with blindFix as one blindB item** — renumbered
  from the read-only `d31-blindFix` uncommitted record 0148. It passes the original review
  counterexamples; full combined evidence is Experiment 0154.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No version, tag,
  release, deployment, network, subagent, goal or cross-thread change.

## Confirmed review counterexamples and fixes

1. **Union-constrained generic intersection (confirmed):** for
   `f<T extends string | number>(x: string & T) { if (typeof x === "string") return x.length; }`,
   Go exited 0 with empty stdout while the pre-review candidate exited 2 with TS2339 on
   `never`. The fix in `Checker.Flow.cs` resolves typeof facts through the intersection base
   constraint and union facts: `GetBaseConstraintForTypeFacts` simplifies structurally changed
   intersections, `MatchesTypeofKind` ORs union facts, and impossible disjoint constraints
   narrow to `never` in both equality and negation paths.
2. **Legacy class decorator context (confirmed):** `@((target) => {}) class C {}` under
   `--target esnext --experimentalDecorators true --strict true` produced false TS7006.
   `CheckLegacyClassDecorators` now builds the legacy target type once and checks decorator
   expressions through `CheckDecoratorExpressionWithOuterFlow` with contextual
   `(target: typeof C) => void | typeof C`, matching pinned-Go
   `getLegacyDecoratorCallSignature` / `getContextualTypeForDecorator`.
3. **Parameter-only claim rejected after isolation:** `class C { constructor(@((target) => {})
   value: number) {} }` already matched Go before repair (exit 2 with only expected TS1239
   arity diagnostic, no TS7006). The apparent parameter TS7006 came from the enclosing legacy
   class decorator. The live constructor-parameter path already passes effective arguments
   through `CheckDecoratorApplication`; the unreferenced `CheckLegacyParameterDecorator` was
   left unchanged.

## Rejected/intermediate iterations retained

- The first new blindB TRX retained a hand-counted expected-line mismatch (3 pass / 1 fail,
  expected line 10 vs actual 11); after correcting only the expected position, the sibling
  TRX passed 4/4.
- Before repair, sibling counterexample evidence was 1/6 exact after the blindFix base; the raw
  before matrix and failing TRXs remain read-only under `artifacts/night/blindB/`. After repair,
  the sibling's 15-case smoke matrix passed 15/15 exact exit/stdout/stderr against Go.
- No dead-code change was made for the rejected parameter-only path; no weakened assertion was
  used.

## Integration verification in this tree

- The blindB review fixes are in the exact migrated `Checker.Flow.cs` and
  `Checker.Decorators.cs` hashes recorded in Experiment 0151, together with
  `BlindB1231RegressionTests.cs` (four positive/negative Facts for union-constrained
  intersections, disjoint negatives, legacy class/member/parameter decorators and preserved
  legacy diagnostics).
- Independent fixed-Go rerun of the six original review counterexamples using
  `artifacts/night/day2/inputs/blindB-probes/` and CRLF/lone-CR normalization: candidate
  **6/6 exact** to pinned Go; day1 `c0` baseline **0/6 exact**. Matrix SHA-256
  `3D8356726B540C85BA720932D1531F82092C34C4C66C869BC2FC2551B5B79DB4`.
- Targeted xUnit including `BlindFix1231RegressionTests`, `BlindB1231RegressionTests` and the
  adjacent flow/decorator/intersection cohorts passed **44/44**; TRX SHA-256
  `F47F8701BD61FD7C5420A6BE9D34F7BDA22D1C3BA062F68EAB7F0AA599905B26`.
- Offline single-node Release builds (`-m:1 -nr:false -p:UseSharedCompilation=false`) passed
  0 warnings / 0 errors. This tree's outputs are under
  `artifacts/night/day2/runs/t-blindB/`, separate from inputs and baseline.

## Remaining

The expected `mapped/numericEnumMappedType` exit-code mismatch remains (candidate TS2322 exit 2
vs Go exit 0). Official949/TypeNeg changes, if any, must be checked per case against fixed Go
and retained only when non-regressive; the combined gate records the final decision in
Experiment 0154. No formal performance claim is made.
