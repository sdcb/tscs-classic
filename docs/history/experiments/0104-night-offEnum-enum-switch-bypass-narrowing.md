# Experiment 0104: offEnum exhaustive-switch bypass-flow narrowing

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted first enum round — retained provenance; review-fixed by enumB Experiment 0105 and integrated as `4c5b0ff`.** This is the night6 renumbering of read-only source offEnum Experiment 0085. It preserves the initial bypass-flow narrowing design and its counterexamples; review fixes that restrict the bypass to no-default switches and add unreachable update/compound fallback are recorded in 0105.
- Source provenance: `../n31-offEnum/docs/history/experiments/0085-night-offEnum-enum-switch-bypass-narrowing.md` and read-only source evidence under `../n31-offEnum/artifacts/night/offEnum/`; not modified.
- Night6 integration: final enumB source files applied cleanly on current tree (including `Checker.Flow.cs` changes alongside honoC/vueMore), with final `EnumSwitchExhaustivenessRegressionTests.cs` 12 Facts. Independent enumB cohort **12/12**, TRX `artifacts/night/night6/runs/targeted-enumB/trx/enumB-targeted.trx` SHA-256 `7168EE7DAF286702D68E75536573575016EAE2C8FD175708AF6635B69C4584A3`; target `enumliteraltypes2` fail→pass and full combined audit are in Experiment 0107.
- Boundaries: exploratory unreachable/ambient boundaries retained below; no formal performance claim.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Starting HEAD: `d1deb059f66cb352f38a79e770796481024bea91` (Experiment 0084 closeout),
  clean worktree. Candidate changes remain uncommitted in `n31-offEnum`.
- Fixed pins: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Failure-cluster input: `../n31-officialA/artifacts/night/officialA/reports/failure-clusters-v2.json`,
  real mismatch `heldout5/types/enumliteraltypes2-003f9afa` (oracle exit 0, candidate
  exit 2, TS2345 at lines 75 and 112).
- Independent evidence root: `artifacts/night/offEnum/` with separate `inputs/`,
  `baselines/`, `outputs/`, `logs/`, `reports/`, and `scripts/`.

## Root cause and accepted fix

The candidate represented an exhaustive switch's empty bypass flow by setting
`FlowState.IsUnreachable = true`. `GetFlowTypeCore` treated every unreachable state as
the synthetic unreachable sentinel and returned the declared type, discarding the
accumulated `never` narrowing. Pinned Go distinguishes the two cases
(`internal/checker/flow.go`): `getTypeAtSwitchClause` still evaluates the switch-clause
bypass narrowing even though `isReachableFlowNodeWorker` reports that bypass unavailable
for reachability, while `getFlowTypeOfReferenceEx` maps only `unreachableNeverType` back
to the declared type.

The fix adds `PreserveNarrowingWhenUnreachable` to the switch bypass state and keeps its
accumulated flow types observable while retaining unreachable reachability. Because
assignments in unreachable code must still behave like Go's
`getTypeAtFlowAssignment -> unreachableNeverType`, `UnreachableDeclaredFallbacks` tracks
symbols assigned there so only those symbols fall back to their declared type; unrelated
antecedent narrowings remain preserved.

Source deltas:

- `src/TypeScriptCS.Core/Semantic/Checker.Flow.cs`: bypass-preservation flag, unreachable
  assignment fallback set, clone support, `GetFlowTypeCore` handling, provenance comment.
- `src/TypeScriptCS.Core/Semantic/Checker.Jumps.cs`: mark an exhausted switch bypass state.
- `src/TypeScriptCS.Core/Semantic/Checker.cs` and
  `Checker.DestructuringAssignments.cs`: record unreachable assignment fallback targets.
- `tests/TypeScriptCS.Tests/EnumSwitchExhaustivenessRegressionTests.cs`: 4 new Facts
  covering exhaustive trailing-never checks, non-exhaustive residuals, return-unreachable
  declared fallback, and unreachable assignment fallback.

## Retained rejected/refined experiment

The first candidate preserved every narrowed type in the exhaustive-switch bypass state.
It fixed the official case but failed a follow-up Go probe: after
`switch (x) { ... } x = "a"; return assertNever(x);`, Go reports the declared union
`"a" | "b"`, while the first patch reported `"a"`. The retained evidence is under
`outputs/candidate-probes/`; the refined candidate under `outputs/candidate-probes-v2/`
matches Go exactly. An initial new-test run failed only because two expected line numbers
were off by two (`7/8`, retained `outputs/enum-switch-postfix.trx`); expected positions were
corrected to the actual Go-identical diagnostics, and final targeted is `9/9`.

## Verification

- Offline single-node Release builds (`-m:1 -nr:false`): 0 warnings / 0 errors. Final
  managed candidate payload digest
  `459349CF364B1E1CC25CA5DA5DE9A69061E789957F9D769E7750D4C78F10757C`.
- Go strict probe matrix: **7/7** stdout+exit exact against pinned Go. Parent round2 AOT
  (`5CBC2937…734A5A`) matched only **2/7**; the final candidate removed the spurious
  exhaustive-switch TS2345s while retaining missing-member/literal/unreachable-after-return
  negative diagnostics.
- Original official `enumLiteralTypes2.ts`: final candidate exit 0 / empty stdout, exact
  Go match; pre-fix baseline retains two TS2345 diagnostics.
- Targeted xUnit `EnumSwitchExhaustivenessRegressionTests`: **9/9**, TRX SHA-256
  `7ECE24E70A3CC60E0EB74E0555641748A808B8A899919BBBCA9286DE9F29BD16`.
- Adjacent flow/switch cohort (10 classes): **65/65**, TRX SHA-256
  `B76AC228E87DEBD4A7327B8A05548EE43BD068E46A356673B15793B2A8C6FF44`.
- Official affected suite `heldout-v5`: full 60-case rerun **47/8/5 -> 48/7/5**; full
  projection comparison changed only `enumliteraltypes2` (`fail -> pass`) and all other
  59 cases are byte/projection identical. The 7 remaining failures are all
  `oracle-diagnostics-match-baseline` discrepancies. Combined with officialA's two fixes,
  the projected official-949 totals are 752 pass / 67 fail / 130 skip; the other eight
  official groups were not rerun.
- Frozen blind105: full 105-configuration rerun **61/28/16**, full projection **105/105**
  identical to gateA baseline (0 changed).
- Real R6 check projects: Vue **45**, Hono **59**, routing-controllers **0**,
  ts-essentials **0**; normalized candidate stdout/stderr and exit codes are exact matches
  to the parent `round2` baseline for all four (0 added / 0 removed / 0 changed).
- No full xUnit run, commit, push, release, version change, deployment change, network,
  cleanup, old-evidence edit, or performance claim.

## Evidence and hashes

- `artifacts/night/offEnum/reports/v5-compare-v2.json` — `5219EADAB25A50154AC011D5DC161AD5748733AED4F397B144B1A07DE3789358`
- `artifacts/night/offEnum/reports/b105-compare-v2.json` — `87D36CCD4A80B10449B700A470B948E02F2268BB8AE362EE5E0E920A130E53BC`
- `artifacts/night/offEnum/reports/r6-compare-v2.json` — `EE9403DECF0F7078BA77E2F65DD8132EA82C72E5491CA6D5F2276D7C93CFD784`
- `artifacts/night/offEnum/reports/go-probes-compare-v2.json` — `C628CF6BACDC9F12240895FF07D5A087D7CBB78B969D50CE6CD11113CFA02B0A`
- `artifacts/night/offEnum/outputs/v5-v2/`, `outputs/b105-v2/`, `outputs/r6-v2/`
- `artifacts/night/offEnum/inputs/go-cases/`, `inputs/official/`, `inputs/manifests/`, `inputs/r6/`
- `artifacts/night/offEnum/baselines/go-probes/`, `baselines/candidate-parent-aot-probes/`

## Remaining boundaries

- Official 949 still has two real candidate mismatches untouched by this fix:
  `objectRest` extra TS2339 and `arrayFromAsync` TS2488; all oracle-baseline-only failures
  remain unchanged.
- Exploratory `switch-unreachable-matrix` retains two pre-existing TS2345s after an
  intervening `if` merge (parent had five; this fix removes three), and
  `enum-switch-negative-open` retains the pre-existing ambient-enum exhaustiveness TS2345
  unchanged from the parent AOT. Neither is part of the accepted strict Go matrix.
