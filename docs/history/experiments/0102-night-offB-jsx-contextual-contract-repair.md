# Experiment 0102: night offB review-counterexample validation and JSX contextual contract repair

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted final offB candidate; integrated as `70b739a`.** This is the night6 renumbering of read-only source officialA Experiment 0083. It retains the Experiment 0101 union-constraint aggregate fallback, reverts the overly broad intersection-signature branch, and aligns JSX contextual property/signature lookup with pinned-Go `getTypeOfPropertyOfContextualTypeEx`, `getContextualCallSignature` and `getIntersectedSignatures`.
- Source provenance: `../n31-officialA/docs/history/experiments/0083-night-offB-jsx-contextual-contract-repair.md` and read-only source evidence under `../n31-officialA/artifacts/night/offB/` (including rejected intermediate 369/371 and HOLD counterexamples).
- Night6 integration: final 12-Fact `Official949ContextualTypingRegressionTests.cs` and final `Checker.cs`/`Checker.Helpers.cs` hunks applied exactly on top of current shared Checker; independent offB/JSX cohort **16/16** TRX `artifacts/night/night6/runs/targeted-offB/trx/offB-targeted.trx` SHA-256 `5E708C6BB2C2C80E34394C31447AF4C17B8D89D25EC1992DAB4FA3DED3CC6E6A`. Combined official949 five-case audit and full gate are recorded in Experiment 0107.
- Boundaries: source Go contract matrix and rejected intermediate remain provenance; no official baseline was modified.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Worktree: `C:/Users/sdfly/tscs-workspaces/n31-officialA`, branch
  `night/n31-officialA`, starting uncommitted candidate on HEAD `0f25abb`.
  Experiment 0082 is retained unchanged as the pre-review record.
- Fixed pins rechecked: Go
  `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/offB/` with separate
  `inputs/`, `baselines/`, `outputs/`, `logs/`, and `reports/`.
  `artifacts/night/officialA/` was not modified.
- No subagent, cross-thread message, goal, cleanup, deletion, old-evidence edit,
  push, release, version/deployment change, network access, full xUnit run,
  performance claim, or performance sample recording was performed.

## HOLD counterexamples confirmed by execution

The read-only gateA AOT binary (`9e032c3`) was used as the starting-behavior
binary; `git diff 9e032c3..0f25abb` is empty for `Checker.cs` and
`Checker.Helpers.cs`.

1. `review-explicit-index-pos`:
   - oracle exit 0; gateA AOT exit 0; previous uncommitted candidate TS7006.
   - `review-explicit-index-neg` oracle/gateA emitted exact
     `Type 'string' is not assignable to type '"a"'`; previous candidate emitted
     only TS7006.
   - Reversed `WithIndex & Explicit` was oracle exit 0, gateA exit 2, previous
     candidate TS7006.
2. `review-children-pos`: oracle exit 0; gateA AOT and previous candidate TS7031.
   `review-children-neg`: oracle TS2339 on `number`; gateA/previous candidate
   only TS7031.
3. `review-test-nonmodule-old`: oracle emitted TS2669 for `declare global` in a
   non-module; previous candidate exited 0. The regression test sources now export
   `RouteProps` / `MyComponent`, and module-form oracle fixtures match exactly.

Raw evidence: `artifacts/night/offB/baselines/pre-fix/`, `pre-fix-matrix/`,
`pre-fix-matrix2/`, and `artifacts/night/offB/reports/review-counterexamples-v2.json`.

## Contract-aligned repair

- `Checker.Helpers.cs`
  - `TryGetJsxContextualPropertyType` now follows pinned Go
    `getTypeOfPropertyOfContextualTypeEx`: intersection lookup combines concrete
    properties from object constituents; once any concrete property exists, all
    index signatures are ignored regardless of order. Index signatures participate
    only when no concrete property exists. An `any` constituent becomes
    `unknown`, matching `appendContextualPropertyTypeConstituent`.
  - Union members recurse through the same rule; a non-object union constituent
    inside an intersection is retained only as an index-style fallback when no
    explicit property exists, preserving `Options<State, Actions>["actions"]`.
  - Both direct JSX attributes and `GetJsxChildContextType` use the same helper.
    JSX callback signatures use the existing parameter-aware
    `FindContextualFunctionType` path (Go `getContextualCallSignature` /
    `getIntersectedSignatures`), so multiple callable intersection members are
    combined instead of dropped.
  - Generic JSX construct-signature contextual instancing from Experiment 0082 is
    retained.
- `Checker.cs`
  - Experiment 0082's union-constraint aggregate fallback is retained (official
    `contextualTypingOfOptionalMembers` benefit).
  - The broad single-callable `FindContextualSignature` intersection branch is
    reverted; the JSX path now uses the existing arity-filtered/combined signature
    path.
- Tests: `Official949ContextualTypingRegressionTests` expanded from 4 to 12 Facts
  and existing class-component JSX fixtures now use module exports. New Facts
  cover explicit-property/index priority (both orders), two explicit callbacks,
  union-of-intersections, `any` property, attribute and element-children positive
  and negative bodies.

## Rejected intermediate attempt

The first implementation skipped non-object intersection constituents, which
removed the union fallback for `Options<State, Actions>["actions"]` and caused
two existing `JsxGenericContextWaveTests` to regress to TS7006 (TRX
`artifacts/night/offB/outputs/jsx-contextual-final.trx`: 369/371). It was
rejected and replaced with a fallback list used only when no concrete property
exists.

## Verification

- Offline single-node Release builds (`-m:1 -nr:false`): 0 warnings / 0 errors.
  Final `TypeScriptCS.Core.dll` SHA-256
  `7BDAA441908A680B6DAC2992CEE73A087531EA1F22FD7F4D063CD3AC38477FE1`.
- New regression class **12/12** (TRX `outputs/regression-try2.trx`).
- Original targeted JSX/Contextual/MergedClass cohort **371/371** (TRX
  `outputs/jsx-contextual-try2.trx`).
- Full semantic smoke `SemanticBundleAndSmokeTests` **5/5** (TRX
  `outputs/semantic-smoke.trx`); conformance self-check **36/36 PASS**.
- Contract matrix: **14/14** valid fixtures match oracle exit code and normalized
  output exactly; the known old non-module fixture intentionally reproduces Go
  TS2669. Summary `outputs/review-matrix-final-v2/summary.json`.
- `heldout-v1`: **50/2/12**, only `contextualTypingOfOptionalMembers`
  fail->pass vs gateA baseline.
- `heldout-v4`: **58/5/21**, only `jsxCallbackWithDestructuring`
  fail->pass vs gateA baseline.
- Full normalized projection comparison across both groups (status, reasons,
  checks, exits, diagnostics and artifacts) changes only those two target cases:
  `reports/official-groups-full-projection-compare.json`.
- Frozen 105: **61 pass / 28 fail / 16 skip**, full per-case projection
  **0 changed**.
- `git diff --check` clean. Full xUnit and the other eight official groups were
  not rerun.

## Remaining

Official 949 retains three candidate mismatches (enum-literal switch, object-rest
extra TS2339, arrayFromAsync TS2488) and 65 oracle-baseline discrepancies. Frozen
105 retains 21 candidate mismatches and 7 oracle-only discrepancies. If the eight
unre-run groups remain at baseline, official projection is 751/68/130; this is a
projection, not a measured full-gate result.
