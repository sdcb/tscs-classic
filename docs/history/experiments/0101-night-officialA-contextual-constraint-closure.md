# Experiment 0101: night officialA contextual-constraint failure clustering and narrow fix

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted first-round candidate — retained provenance; superseded by offB repair Experiment 0102 and integrated as part of `70b739a`.** This is the night6 renumbering of read-only source officialA Experiment 0082. The final code retains the generic union-constraint aggregate fallback and generic JSX construct-signature contextual instancing, while the broad single-callable `FindContextualSignature` intersection branch was reverted by the offB review repair.
- Source provenance: `../n31-officialA/docs/history/experiments/0082-night-officialA-contextual-constraint-closure.md` and read-only source evidence under `../n31-officialA/artifacts/night/officialA/`; rejected JSX widening variant and Go fixtures remain preserved there.
- Night6 integration: offB final diff applied cleanly to current `Checker.cs`/`Checker.Helpers.cs` (preserving honoC/vueMore/hostD/joinedB changes); new `Official949ContextualTypingRegressionTests.cs` has 12 Facts. Target official949 cases `contextualTypingOfOptionalMembers` (heldout-v1) and `jsxCallbackWithDestructuring` (heldout-v4) are expected fail→pass; full verification is in Experiment 0107. Independent targeted offB/JSX cohort **16/16**, TRX `artifacts/night/night6/runs/targeted-offB/trx/offB-targeted.trx` SHA-256 `5E708C6BB2C2C80E34394C31447AF4C17B8D89D25EC1992DAB4FA3DED3CC6E6A`.
- Boundaries: source failed/rejected variants are preserved below; no formal performance or full-suite claim in the source round.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Worktree: `C:/Users/sdfly/tscs-workspaces/n31-officialA`, branch
  `night/n31-officialA`, starting HEAD `0f25abb`. Changes remain uncommitted.
- Read-only baseline:
  `C:/Users/sdfly/tscs-workspaces/n31-integrate/artifacts/night/gateA/runs/round-9e032c3-baseline`
  (original files and scripts were not modified).
- Fixed pins verified: Go
  `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence root: `artifacts/night/officialA/`, with separate
  `inputs/`, `baselines/`, `outputs/`, `logs/`, and `reports/`.
- No subagent, cross-thread message, goal, cleanup, deletion, push, release,
  version/deployment change, network access, full xUnit run, performance claim, or
  performance sample recording was performed.

## Failure clustering

- Official 949: **70 failures** = **65 oracle-vs-official-baseline discrepancies**
  (57 diagnostic, 8 emit/map; candidate matched the pinned Go oracle) + **5 real
  candidate diagnostic mismatches**:
  `contextualTypingOfOptionalMembers` (TS7006),
  `jsxCallbackWithDestructuring` (TS7031),
  `enumLiteralTypes2` (TS2345x2),
  `objectRest` (extra TS2339), and
  `arrayFromAsync` (TS2488).
- Frozen 105: **28 failures** = **21 candidate diagnostic mismatches**
  (3 overlapping an oracle-baseline discrepancy) + **7 oracle-baseline-only**
  discrepancies. Candidate-only clusters include the four-config
  `nodeModulesImportModeDeclarationEmit1` TS2305 excess (same root), decorator
  parser recovery, decorator contextual TS7006x42, control-flow TS18048x8,
  declaration-html errors, intrinsic JSX attribute diagnostic selection, and
  generic/conditional relation residuals.
- Full per-case grouping:
  `artifacts/night/officialA/reports/failure-clusters-v2.json` and
  `failure-clusters.md`.

The two selected official cases share one narrow gap: callbacks inside a generic
argument or JSX component lost their contextual parameter types when an open type
parameter had to fall back to its constraint/default during contextual checking.

## Accepted narrow change

- `src/TypeScriptCS.Core/Semantic/Checker.cs`
  - For aggregate object-literal arguments, open call type parameters inside a
    union context are substituted from their constraint fallback before direct
    contextual checking. This lets `string | T extends Bar` supply
    `Bar.bar(a: number)` to an object-literal method while preserving inference
    from the resulting literal type.
  - `FindContextualSignature` accepts a single callable constituent of an
    intersection when non-callable markers (such as an empty object) are also
    present; multiple callable constituents retain the prior behavior.
- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`
  - Generic JSX construct signatures now compute contextual instance and props
    types from the constrained mapping as well as the check mapping, matching the
    class-component props path; duplicate missing-props diagnostics are avoided.
  - JSX callback lookup uses a callback-only intersection-property helper that
    combines matching property types across intersected props without changing
    general JSX attribute lookup/widening.
- Provenance comments identify the corresponding pinned Go checker concepts:
  `getInferredType`, `getContextualType`,
  `getJsxPropsTypeFromClassType`, `getTypeOfPropertyOfContextualType`, and
  `getContextualCallSignature` / `getSignaturesOfType`.
- Added `tests/TypeScriptCS.Tests/Official949ContextualTypingRegressionTests.cs`
  with four Facts: positive callback contextual typing and negative member access
  checks for both the generic union object-method case and the generic JSX class
  children case.

## Rejected experiment

An earlier variant combined matching property types inside the general
`TryFindJsxProperty` intersection path. It fixed the two new positive cases but
changed existing JSX attribute widening/intersection behavior:
`JsxGenericContextWaveTests` failed 2 tests with TS2322
`Type 'number' is not assignable to type '100'`. The variant was rejected and
replaced by the callback-only `TryGetJsxContextualPropertyType` helper. The
failed evidence is preserved at
`artifacts/night/officialA/outputs/officialA-jsx-contextual-postfix.trx`
(361/363 pass; retained, not overwritten).

An initial non-module JSX input fixture also produced Go TS2669 for
`declare global`; a module-form fixture was added separately under
`inputs/go-cases/jsx-class-positive-valid` and
`jsx-class-negative-valid`, leaving the initial run as diagnostic provenance.

## Verification

- Offline restore from the local NuGet cache and single-node MSBuild
  `-m:1 -nr:false`: Release test and conformance builds completed 0 warnings /
  0 errors.
- New regression tests: pre-fix **0/4** (TRX
  `baselines/official949-contextual-prefix.trx`), post-fix **4/4** (TRX
  `outputs/official949-contextual-postfix.trx`).
- Existing JSX/contextual/MergedClass targeted cohort: **363/363** (TRX
  `outputs/officialA-jsx-contextual-postfix-v2.trx`).
- Go positive/negative fixtures: oracle and candidate matched exactly on 4/4
  cases (two exit 0 with empty output; two exit 2 with exact TS2339 messages),
  see `outputs/go-cases-valid/summary.json`.
- Affected official groups:
  - `heldout-v1`: 64 configurations, **49/3/12 -> 50/2/12**; only
    `contextualTypingOfOptionalMembers` changed fail->pass.
  - `heldout-v4`: 84 configurations, **57/6/21 -> 58/5/21**; only
    `jsxCallbackWithDestructuring` changed fail->pass.
  - Comparison reports:
    `reports/affected-official-groups-compare.json` and
    `reports/targeted-cases-compare.json`; combined 148 configurations have
    2 changed and 0 added/removed/regressed.
- Frozen 105 rerun: **61 pass / 28 fail / 16 skip**, full per-case projection
  **0 changed**; see `reports/blind105-compare.json`.
- `git diff --check` is clean. Full xUnit and the other eight official groups
  were not rerun.

## Remaining

Official 949 retains three candidate mismatches (enum-literal switch narrowing,
object-rest extra TS2339, arrayFromAsync TS2488), plus 65 oracle-baseline
discrepancies. Frozen 105 retains 21 candidate mismatches and 7 oracle-only
baseline discrepancies. If the eight unre-run official groups stay at baseline,
the official projection is 751 pass / 68 fail / 130 skip; this is a projection,
not a measured full-gate result. No formal performance claim is made.
