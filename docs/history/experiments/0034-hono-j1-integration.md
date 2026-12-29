# Experiment 0034: Hono J1 contextual inference integration (HOLD)

Date: 2026-12-29 (Asia/Shanghai)

- Integration branch: `integration/plan-b-20261229` in
  `tscs-wt-plan-b-integration-20261229`; starting commit
  `c7983813380b198353d3e21df401c418ec213906` (the separate Experiment 0033
  HOLD documentation commit on top of accepted `aca9547`; product source
  remains identical to Experiment 0032's `aca9547`).
- Candidate source: `../tscs-wt-hono-j1a-20261229`, branch
  `fix/hono-j1a-literal-widening-20261229`, HEAD
  `d2828b66a02c7c96e7ae539e1e1c6f83dca297df`. Its uncommitted
  `Checker.cs` / `TypeResolver.cs` (537 changed lines: 476 insertions,
  84 deletions) and untracked
  `ContextualReturnAnyProvisionalWideningRegressionTests.cs` (889 lines,
  SHA-256 `2083C0338867EC850BF96C27B8FF7937338AA7D33EF5BE715873C04F52361288`)
  were ported with `apply_patch`.
- Preserved integration commits: `6849226` (contextual `any` object-literal
  `this`), `aae63e8` (import-type second arguments), `aca9547` (delete4).
  The normalized source diff payload matches the sibling patch exactly
  (560 payload lines); the port does not overwrite those later changes.
- Status: **BLOCKED / HOLD — no integration commit**. The J1 port and this
  0034 record remain uncommitted. The only commit made this round is the
  separate 0033 HOLD documentation commit `c798381`.

## Verification that passed

- Release builds: candidate solution 0 warnings / 0 errors (54.45 s); integrate2
  baseline built from archived `aca9547` source 0 warnings / 0 errors
  (37.55 s). Candidate Core SHA-256 `380E8F77…D15E5`; integrate2 baseline Core
  `8FF16755…3A39B`; pinned Go `../tscs/artifacts/tools/tsgo.exe`
  `28FF1FEF…936E5`; sibling J1order candidate Core `4655378B…A57DA`.
- Targeted tests: new contextual regression 15/15; J1 related expanded
  24-class set 325/325; J1 contextual 11-class set 62/62; contextual `this` +
  JSX 21/21; 13-class `this` cohort 69/69. (The 0033-rejected `60d5cd0` test
  was withdrawn, so the last two counts are one lower than integrate3's
  22/70.)
- j1order 26 main probes: candidate Go-exact 26/26 and identical to the prior
  J1order candidate 26/26; frozen/integrate2 Go-exact 21/26. Five cases changed
  versus integrate2, all from non-exact to Go-exact; 0 regressions.
- j1next 26 original probes: candidate Go-exact 26/26 and identical to the prior
  J1next candidate 26/26; frozen/integrate2 Go-exact 14/26. Twelve cases changed
  versus integrate2, all toward Go; 0 regressions.
- j1narrow 18 old-boundary probes: candidate Go-exact 15/18 and identical to the
  prior candidate 18/18. The three non-exact cases remain the existing
  `nested-identity-invalid`, `nested-identity-valid`, and
  `top-level-no-any` differences; 8 improvements over integrate2, 0
  regressions.
- 6 old-difference probes: candidate Go-exact 0/6 and identical to the prior
  candidate 6/6; 5/6 match integrate2 and the remaining
  `interleave-factory-generic-identity-literal` is the previously recorded
  literal-display difference, not a new issue.
- Contextual `this` / JSX / Vue 32-case matrix: candidate equals integrate2 on
  all 32/32 cases (0 changed, 0 regressed), including Vue contextual-`any`
  cases 29–32. The 0033 property-assignment receiver boundaries (parenthesized
  and element-access RHS, default parameters, `strict: false`,
  `noImplicitThis`) remain unchanged. The pre-`6849226` j1a frozen binary
  differs on the legacy `?? previousThis` cases (21/32 Go-exact vs 14/32 for
  integrate2/candidate); integrate2 is the relevant integration baseline.
- Real Hono check: oracle exit 0 with 0 diagnostics; integrate2 baseline exit 2
  with 81 diagnostics; candidate exit 2 with 78 diagnostics. Relative to both
  the frozen j1a binary and integrate2, candidate removes 3 and adds 0. Candidate
  stdout (normalized SHA-256 `77B676C4…78B4E`) is byte-identical to the prior
  J1next and J1order candidate output; the input tree digest
  `5A56FFCBE90D3ED5B4A198500D6DEED96A3BB0826467FF1EF1F3E0C9C20781FC` and
  tsconfig SHA-256 `763E640B…066BB5` are unchanged before/after. Hono as a
  whole remains fail (78 extra diagnostics vs oracle 0), separate from the
  81→78 local improvement.
- Frozen 105 blind differential against the main-tree `artifacts/plan-b/baseline`
  anchor (manifest `E382683F…D1ADB`, selection lock `D71DA89D…853CC`,
  frozen results `4043626840…E11CDD`): candidate stdout/stderr/exit is identical
  to integrate2 on **105/105** configurations (0 changed, 0 regressed) and
  oracle output/exit is unchanged 105/105. Against frozen `0fb1fd4`, candidate
  keeps 60 pass / 29 fail / 16 skip and preserves the two existing fixes
  (`parseimportattributeserror-0822cedd`, `privatenamesnodelete-031e5224`)
  with 0 regressions.

## Blocking regression from the single full serial xUnit run

One complete serial xUnit run was executed with single-node, no-reuse settings
(`-m:1`, `MSBUILDDISABLENODEREUSE=1`, `UseSharedCompilation=false`,
`--disable-build-servers`, `eng/xunit.serial.runsettings`, `--no-build`).
It produced **3,846 total / 3,846 executed / 3,845 passed / 1 failed /
0 skipped** (outcome Fail, 3.4137 min). The failed TRX is retained under
`artifacts/plan-b/integrate4/test-results/full-serial/full-serial.trx`.

The failure is `NestedGenericInferenceWaveTests.WrongNestedMetadataShapeStillFailsItsConstraint`
(`tests/TypeScriptCS.Tests/NestedGenericInferenceWaveTests.cs:196`):

- Expected diagnostics: `[2345]`
- Actual diagnostics: `[2322]`

Direct CLI reproduction of the same source/config
(`artifacts/plan-b/integrate4/inputs/regression-nested-metadata/`):

- Go oracle: exit 2, `src/index.ts(22,26): error TS2345` (argument not
  assignable to `Map<Function, Map<string, { target: Function; propertyName:
  string; }[]>>`).
- integrate2 baseline (archived `aca9547`): exit 2,
  `src/index.ts(22,26): error TS2345` (`TransformMetadata[]`).
- Candidate: exit 2,
  `src/index.ts(22,5): error TS2322: Type 'IncompleteMetadata[]' is not
  assignable to type 'TransformMetadata[]'.`
- Sibling J1order original candidate binary (Core `4655378B…A57DA`): identical
  `TS2322(22,5)`, proving the regression is inherent to the J1 candidate and
  not caused by this integration's later `this`/`import2`/`delete4` commits.

Integrate2's retained full-serial TRX (3,831/3,831) records this test as
`Passed`, so it is a new regression relative to integrate2 rather than an
existing oracle discrepancy. A targeted rerun of
`NestedGenericInferenceWaveTests` confirms 5/6 passed and the same deterministic
failure (`artifacts/plan-b/integrate4/test-results/regression-nested-generic/`).

Root cause: J1's iterative `ContainsAnyInInferenceCandidate` walks every
`ObjectType` property/signature looking for `any`. `TransformMetadata` has a
`target: Function` member, and the built-in `Function` interface contains
`any` members (for example `prototype: any` and `arguments: any`). The
contextual-return provisional `T = TransformMetadata` is therefore misclassified
as any-like and replaced by the argument candidate `T = IncompleteMetadata`;
the call then succeeds and fails later at the declared return type with
`TS2322`, instead of rejecting the argument with `TS2345`.

Isolation evidence confirms this mechanism: replacing `Function` with
`() => void` or a clean `TargetLike { invoke(): void }` interface makes
candidate match integrate2 (`TS2345(22,26)`). Keeping `Function` only in
`TransformMetadata` reproduces `TS2322(22,5)`; keeping it only in
`IncompleteMetadata` matches integrate2. Using `{ prototype: any }` yields the
constraint-fallback argument diagnostic.

Upstream provenance: pinned Go `internal/checker/inference.go` ignores sources
with `source.objectFlags&ObjectFlagsNonInferrableType != 0` (or
`source == nonInferrableAnyType`) in `inferFromTypes`. `types.go` defines
`ObjectFlagsPropagatingFlags = ObjectFlagsContainsWideningType |
ObjectFlagsContainsObjectOrArrayLiteral | ObjectFlagsNonInferrableType`, and
`checker.go` propagates the flag while constructing object-literal/union types
(for example `13325` and `25301–25308`). It does not recursively inspect
arbitrary named interface members. The C# graph walk over all `ObjectType`
members is broader than pinned Go and must be narrowed (for example to actual
any-bearing or Go-`NonInferrableType` propagating types) before the J1 port can
be accepted.

## Evidence and decision

All raw data is under `artifacts/plan-b/integrate4/` (ignored by git):
`starting-state/`, `reference/` (sibling patch, prior reports, frozen
reference clips), `build/`, `test-results/`, `runs/`,
`conformance/13x6/`, `inputs/`, and rejected attempts in `attempts/`.
No old baseline, old evidence, oracle, or sibling worktree was modified, and no
release, push, remote execution, performance sampling, or artifact commit was
performed.

Decision: keep the J1 port and this 0034 record uncommitted as HOLD pending a
J1 fix for the `NestedMetadata` regression and a fresh full serial xUnit gate.

## Integrate5 disposition (2026-12-29)

This 0034 HOLD record and the index updates are committed separately on
`integration/plan-b-20261229`. The rejected J1 source and new test were
confirmed as the integrate4-only port (tracked diff SHA-256
`CED4C1A9…7359E` matches integrate4's archived source patch; new test SHA-256
`2083C033…1288` matches both integrate4 and the sibling original), archived
with the new test under `artifacts/plan-b/integrate5/j1-rejected/`, and
precisely reverted with `apply_patch`. Product source and tests are back to
`c798381`/`aca9547` before the 0035–0037 ports.
