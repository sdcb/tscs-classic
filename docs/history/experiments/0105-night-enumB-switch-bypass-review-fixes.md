# Experiment 0105: enumB exhaustive-switch bypass and assignment review fixes

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted final enumB candidate; integrated as `4c5b0ff`.** This is the night6 renumbering of read-only source offEnum Experiment 0086. It preserves both HOLD fixes: the bypass flag is `!hasDefault` (terminating explicit `default` falls back to declared types), and update/compound assignments in preserved unreachable flow register declared fallback plus Go-equivalent assignment relation diagnostics. The rejected broad reachable-identifier compound relation check (R6 Hono 59→64, five new TS2322 on `let result = 0n`) is retained as failure provenance.
- Source provenance: `../n31-offEnum/docs/history/experiments/0086-night-enumB-switch-bypass-review-fixes.md` and read-only source evidence under `../n31-offEnum/artifacts/night/enumB/`; not modified.
- Night6 integration: exact final diff for `Checker.DestructuringAssignments.cs`, `Checker.Flow.cs`, `Checker.Jumps.cs`, `Checker.cs` and `EnumSwitchExhaustivenessRegressionTests.cs`; targeted class **12/12** TRX `artifacts/night/night6/runs/targeted-enumB/trx/enumB-targeted.trx` SHA-256 `7168EE7DAF286702D68E75536573575016EAE2C8FD175708AF6635B69C4584A3`. Combined official949 five-case audit and full R6 check are in Experiment 0107.
- Boundaries: strict Go matrix and legacy boundaries remain as recorded below; no test weakened.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Continuing uncommitted Experiment 0085 work on top of HEAD
  `d1deb059f66cb352f38a79e770796481024bea91` in `n31-offEnum`.
- Fixed pins: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/enumB/` with separated `inputs/`,
  `baselines/`, `outputs/`, `reports/`, `logs/`, and `scripts/`.
- Parent baseline used for three-way comparison: round2 AOT at `98c90a1`
  (`5CBC2937…734A5A`, source-equivalent parent of the doc-only `d1deb05` commit).

## Confirmed review counterexamples and final fix

1. **Default-terminated switch incorrectly preserved bypass narrowing.**
   The initial candidate set `PreserveNarrowingWhenUnreachable` whenever no normal
   post-switch state merged. Pinned Go `binder.go` adds the empty switch-clause bypass
   only when no `default` exists. The fix sets the flag to `!hasDefault`; an explicit
   terminating `default` now reaches ordinary unreachable flow and falls back to the
   declared type.
2. **Unreachable update and compound assignments missed declared fallback.**
   `CheckUpdateExpression` now registers the updated symbol, and identifier compound
   assignments register their symbol as well as resolving the operand and reporting the
   Go-equivalent assignment relation while in the preserved unreachable flow. This closes
   `x++`, `++x`, `x--`, `x += 1`, and `x -= 1` counterexamples, including Go's TS2322 on
   the compound assignment itself and TS2345 at the trailing `assertNever(x)`.

Source deltas relative to Experiment 0085: [Checker.Jumps.cs](../../../src/TypeScriptCS.Core/Semantic/Checker.Jumps.cs)
default gate; [Checker.cs](../../../src/TypeScriptCS.Core/Semantic/Checker.cs) update and
compound fallback/relation handling; [EnumSwitchExhaustivenessRegressionTests.cs](../../../tests/TypeScriptCS.Tests/EnumSwitchExhaustivenessRegressionTests.cs)
three new Facts (total 12 in the class).

## Three-way measured counterexample matrix

Exact stdout+exit comparison: pinned Go, parent AOT, and candidate.

| Case | Go | Parent | Pre-enumB candidate | Final candidate |
| --- | ---: | ---: | ---: | ---: |
| Official `enumLiteralTypes2` | 0 / exit 0 | 2 TS2345 / exit 2 | 0 / exit 0 | 0 / exit 0 (Go exact) |
| Terminating `default` | 1 TS2345 / exit 2 | Go exact | 0 / exit 0 | Go exact |
| `x++` counterexample | 1 TS2345 / exit 2 | Go exact | 0 / exit 0 | Go exact |
| Update + compound combined | 7 diagnostics / exit 2 | 5 diagnostics (missing compound TS2322) | 0 / exit 0 | Go exact |
| Same-name shadowing | 2 TS2345 / exit 2 | Go exact | Go exact | Go exact |
| Property update boundary | 3 diagnostics / exit 2 | 2 TS2339 / exit 2 | same as parent | same as parent |

The strict Go matrix is **12/12** exact for the final candidate; parent AOT is 5/12.
Legacy strict probes remain exact, and the already-recorded `enum-switch-negative-open`
and `switch-unreachable-matrix` boundaries remain unchanged from the parent flow.

## Rejected intermediate and retained evidence

The first compound-assignment relation check was applied to all reachable identifier
compounds using flow-narrowed `leftType`; R6 Hono then changed from 59 to 64 diagnostics
with five new TS2322 errors on `let result = 0n` in `src/utils/ipaddr.ts`. That attempt is
retained under `outputs/r6/` and `reports/r6-compare.json` (`allEqual=false`, Hono 64,
stdout SHA-256 `13DCB35A…E49DB`). The accepted implementation limits the relation check
to `IsUnreachable && PreserveNarrowingWhenUnreachable`; reachable `+=` and non-plus
behavior is unchanged from the parent. An initial compile-name collision log is also
retained as `logs/build-tests-postfix-v2.log`; it was corrected without changing tests.

## Final verification

- Offline single-node Release builds (`-m:1 -nr:false`): 0 warnings / 0 errors. Final
  candidate payload digest
  `866B100029F6FC8B7BB108367A8CB925FC94D4FB7EB25B3CDA85F5A36966B4CD`.
- Targeted `EnumSwitchExhaustivenessRegressionTests`: **12/12**, TRX SHA-256
  `F9C83815E0AAE54CDAE8D21292830525F6BC3D580CBD8C34A2FEC6CE2F362E4C`.
- Original flow/switch cohort (10 classes): **68/68**, TRX SHA-256
  `25019D5203C0E4E3616F7E47CD1413A4BF9D2F7CF043160963454A061E9141EC`.
- Compound-assignment-focused cohort (5 classes): **47/47**, TRX SHA-256
  `32AEAD11531B9F9BCEECB4F189B79C4471EF0DFD0D1F7374D63A3B2A7D210C6B`.
- Official affected suite `heldout-v5`: **47/8/5 -> 48/7/5**, full projection only
  `enumliteraltypes2` changed; other 59 cases identical. Projected official-949 totals
  with officialA's two fixes: 752 pass / 67 fail / 130 skip (other groups not rerun).
- Frozen blind105: **61/28/16**, 105/105 full-projection identical (0 changed).
- R6 final check: Vue **45**, Hono **59**, routing-controllers **0**, ts-essentials **0**;
  normalized stdout/stderr and exit codes exact for all four (0 added/removed/changed).
- No full xUnit run, commit, push, release, version change, deployment change, network,
  cleanup, old-evidence rewrite, or performance claim.

## Evidence links and hashes

- `artifacts/night/enumB/reports/v5-final-compare.json` — `36720A55F38E02676446B630816EA696DB831739DEB3A645977F5245633D5823`
- `artifacts/night/enumB/reports/b105-final-compare.json` — `28EAE1F4962B376E1FF396A93E31B0A230A45527372E87842C578C13284B4574`
- `artifacts/night/enumB/reports/r6-final-compare.json` — `DAF5FC6C4D4B1F87B03DBCE1EDE8D59A4D74CF5206E26CF25F1389A2958D7CEC`
- `artifacts/night/enumB/reports/go-probes-compare.json` — `B36E2CCD83C20413B11915662276785C5CAD2258B8417B49647A77D28386F2ED`
- `artifacts/night/enumB/outputs/v5-final/`, `outputs/b105-final/`, `outputs/r6-final/`
- `artifacts/night/enumB/inputs/go-cases/`, `inputs/legacy-go-cases/`, `inputs/official/`, `inputs/manifests/`, `inputs/r6/`
- `artifacts/night/enumB/baselines/go-oracle/`, `baselines/parent-aot/`, `baselines/candidate-before/`

## Remaining boundaries

- Official 949 still has two real candidate mismatches untouched here: `objectRest`
  extra TS2339 and `arrayFromAsync` TS2488; oracle-baseline-only failures are unchanged.
- Retained pre-existing boundaries: property-access update/compound diagnostics,
  `enum-switch-negative-open` ambient-enum exhaustiveness, and post-`if` unreachable merge
  in `switch-unreachable-matrix`. None is caused by the accepted enumB change.
