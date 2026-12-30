# Experiment 0103: night offRest object-rest implied binding-pattern index signature

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted; integrated as `134e394`.** This is the night6 renumbering of read-only source offRest Experiment 0085. `TypeResolver.SynthesizeBindingPatternParameterType` now records a non-readonly string index signature of type `any` whenever an object binding pattern contains a rest element, matching pinned-Go `getTypeFromObjectBindingPattern`.
- Source provenance: `../n31-offRest/docs/history/experiments/0085-night-offrest-object-rest-implied-index.md` and read-only source evidence under `../n31-offRest/artifacts/night/offRest/`; three positive and strict negative Go cases and retained exploratory/normalization failures remain there.
- Night6 integration: exact `TypeResolver.cs` overflow and two new Facts in `ObjectRestAndSpreadBindingTests.cs` applied cleanly to current tree (retaining compC `UnquotePropertyName` changes). Independent object-rest cohort **6/6**, TRX `artifacts/night/night6/runs/targeted-offRest/trx/offRest-targeted.trx` SHA-256 `5EC58FEA06F33A5C4F1756C0DFEBEE720948FB0BC7D09C2E12FBB8E62EB1A460`; target official case `objectrest-010decf9` expected fail→pass in Experiment 0107.
- Boundaries: annotated rest/no-rest strict diagnostics preserved; no official baseline or test expectation weakened.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Starting base: `d1deb05` (`night/n31-offRest`, clean at session start).
- Fixed pins: typescript-go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`;
  main-tree oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: official held-out `heldout-v8/types/objectrest-010decf9`, one of the three remaining
  real official-949 candidate mismatches recorded by `../n31-officialA`.
- Evidence layout: `artifacts/night/offRest/{inputs,baselines,outputs,scripts}/`; no existing
  sibling or shared evidence was modified.

## Root cause and fix

Official `objectRest.ts` line 46 is an unannotated destructuring parameter with a rest element:
`({ aNumber = 12, ...notEmptyObject }) => ... notEmptyObject.anythingGoes`. Pinned Go
`internal/checker/checker.go getTypeFromObjectBindingPattern` records a non-readonly string
index signature of type `any` whenever an object binding pattern contains a rest element.
The implied pattern type therefore remains indexable after rest projection, matching the Go
zero-diagnostic result for this access.

`TypeResolver.SynthesizeBindingPatternParameterType` skipped rest elements without adding that
index signature. The rest variable was consequently typed as `{}` and produced one extra
`TS2339` at `objectRest.ts:46:90`. The fix tracks a rest element and constructs the synthesized
`ObjectType` with `new IndexSignatureType(PrimitiveType.String, PrimitiveType.Any, false)`, with
provenance recorded inline to the pinned Go algorithm. No expectation, input, or judgment was
changed.

## Strict Go positive and negative cases

- `inputs/go-cases/` holds six minimal cases; `outputs/go-cases/summary.json` has SHA-256
  `55B26B83FD04FE06D891AE2FBB75FE499E9D44B3AFB1364019ADD1499686891B`.
- Three positive cases (arrow, function, and nested destructuring rest) had extra candidate
  `TS2339` before the fix and now match Go exactly: exit 0 and empty stdout/stderr. Raw CRLF vs
  LF is normalized for strict text comparison, as in the sibling officialA Go-case record.
- Two strict negatives remain exact with Go after LF normalization and unchanged from the
  pre-fix baseline: an annotated rest parameter still reports `TS2339` on `{ b: string; }`, and
  a pattern without rest still reports `TS2322` from `number` to `string`.
- A sixth exploratory negative (`object-rest-no-rest-negative`) keeps the same `TS2339` code,
  position, and exit code as Go in both baselines, but the candidate retains an existing extra
  elaboration line. It is preserved separately and is not counted among the five strict exact
  cases. The first raw-newline comparison attempt under `baselines/pre-fix/go-cases/` is also
  retained; the normalized authoritative baseline is `baselines/pre-fix-r2/go-cases/`.

## Official affected-suite comparison

- Full `heldout-v8` before fix (`baselines/pre-fix/heldout-v8/`): **81 pass / 5 fail / 9 skip**
  (95 configurations); the only candidate-diagnostics mismatch was `objectrest-010decf9`.
- Full `heldout-v8` after fix (`outputs/heldout-v8/`): **82 pass / 4 fail / 9 skip**; the four
  remaining failures are unchanged oracle-versus-official-baseline discrepancies.
- `outputs/heldout-v8-compare.json` compares every projected field for all 95 configurations:
  **only** `heldout8/types/objectrest-010decf9` changed, from fail to pass, removing the sole
  extra `TS2339` at `objectRest.ts:46:90`; 94 unchanged, 0 added, 0 removed. Candidate stdout
  SHA-256 changed from `24B871B07C209C5095D20C1009C0AA117458495059F382A1C1C2FA8E0DD27C34`
  to Go's `CAAF1AB9BF834694FA101F5C01FCE0F51A5A638AC4221452FA1B3E07F162413F`.
- The complete official 949 suite was not rerun; only the affected full suite and the frozen
  105 set were executed.

## Frozen 105, targeted tests, and real projects

- Frozen `coverage-blind-20261229-13x6` (105 configurations) after fix:
  **61 pass / 28 fail / 16 skip**. `outputs/blind105-compare.json` is **105/105 identical**
  to `../n31-officialA/artifacts/night/officialA/outputs/blind105/results.json`: 0 added,
  0 removed, 0 changed.
- Added two Facts to `ObjectRestAndSpreadBindingTests`: positive arrow/function/nested rest and
  negative annotated-rest plus no-rest property/type controls. Focused run **6/6**; expanded
  object-rest / binding-pattern / unique-symbol / object-literal cohort **110/110**; TRX hashes
  are `6C1DAE74...ED495D` and `90C097B9...E7B1` respectively. Full xUnit was not run.
- Real-project R6 check on the read-only materialized main-tree inputs:
  Vue **45**, Hono **59**, routing-controllers **0**, ts-essentials **0**. Relative to the
  main-tree gate baseline (48 / 60 / 0 / 0), this is removal-only: the already-known VueB
  three Vue positions and one Hono position, with **0 additions**. All four Go oracle checks
  still exit 0 with zero diagnostics.
- Offline single-node Release builds (`-m:1 -nr:false`) completed with 0 warnings / 0 errors.
  Candidate payload digest moved from
  `BCA06D3214A3D2D54177C7EFDCEFF077CACC00E08E62AB9FE6169C6FDA5DDCE6` to
  `234A45CD886C372486E50AD32EBB6C1860242CF3F569F8A94A005B37068DCC6D`
  (`TypeScriptCS.Core.dll` SHA-256 `EA07C04449E45692EF6E342240C60D06FAFC20A7FC6400BDB53CE53EA4412A26`).

## Retained harness attempt

`outputs/real-projects-check/` is the first real-project run and is retained. Its PowerShell
harness threw at `routing-controllers` when an empty diagnostic baseline was passed to
`List.AddRange` as `$null`; this was a harness defect, not a compiler result. The harness was
fixed to guard empty lists, and the authoritative rerun is `outputs/real-projects-check-r2/`.

## Remaining boundaries

The other two real official-949 candidate mismatches (enum literal switch `never` narrowing
and `arrayFromAsync` async-iterator `TS2488`), the oracle/official baseline discrepancies, and
the 21 candidate mismatches in frozen 105 remain untouched. No commit, push, release, version,
deployment, network, cleanup, old-evidence edit, or formal performance claim was made.
