# Experiment 0082: logical AND definitely-falsy extraction

Date: 2026-12-30 (Asia/Shanghai)

- Source candidate worktree / branch: `n31-vueA` on `night/n31-vueA`.
- Renumbering provenance: this is the read-only vueA candidate originally numbered 0079 in the source worktree; it is renumbered to 0082 here because tree-local Experiments 0079–0081 are already assigned. The candidate files were migrated with the vueB fixes as local commit `32a85fc`; final night2 evidence is recorded in Experiment 0084.
- Starting base: `9e032c3e547948f8b0c65ef8a324b553076e8e4c` (int12 realFinal).
- Fixed Go commit: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: one r6 Vue common cause, targeted tests, AOT publish, four-project check/emit
  position audit and direct-Go 922-artifact audit. No subagent, network, push, release,
  version/deployment change, cleanup, old-evidence rewrite or full xUnit run.

## Cause and upstream provenance

Pinned Go `internal/checker/checker.go checkBinaryLikeExpression` handles
`AmpersandAmpersandToken` by combining `extractDefinitelyFalsyTypes` with the right operand.
`getDefinitelyFalsyPartOfType` maps primitive `string` to `""`, `number` to `0`, `bigint` to
`0n`, and `boolean` to `false`; under non-strict null checking the source is
`getBaseTypeOfLiteralType(rightType)`.

The candidate used `NarrowTypeForTruthy(left, false)` for both `&&` result construction and
the long-chain combiner. That kept the full primitive type instead of extracting its
definitely-falsy literal, so `(parts[0] && parts[0].length) || 0` became
`string | number` instead of `number`. The same root produced three false TS2365 reports
in Vue `packages/shared/src/codeframe.ts` and one false TS2322 in Hono
`src/middleware/cache/index.ts`.

The fix adds `ExtractLogicalAndFalsyTypes`, `ExtractDefinitelyFalsyTypes`,
`GetDefinitelyFalsyPartOfType` and `GetBaseTypeOfLiteralType` in `Checker.Flow.cs`, and uses
them in `Checker.cs` logical-AND result assembly. No diagnostic suppression or weak-type
compatibility was added.

Minimal probe `(text && text.length) || 0`: Go narrows to `number` (positive accepts numeric
use, negative rejects passing it as `string`); before the fix the candidate inferred
`string | number`. Both strict and non-strict positive/negative Facts are recorded in
`LogicalFalsyExtractionRegressionTests.cs`.

## Verification

- Offline single-node Release build: 0 warnings / 0 errors.
- Targeted regression cohort (`LogicalFalsyExtractionRegressionTests`,
  `ConditionalSourceConstraintRegressionTests`, `AuditWave4RegressionTests`,
  `AuditWave5RegressionTests`): **104/104**, TRX SHA-256
  `F7AA8AAA98F4838ADF55B0057CF74F3582EE0D78B38642AEC17AFACD9F003D77`.
- Native AOT `artifacts/night/vueA/outputs/publish/win-x64-aot/tscs.exe`:
  SHA-256 `3073C777398A96C875B2FF2EF463F8859B99CBFFEECD85B1FF830270AB4E99E7`,
  17,902,080 bytes, `Version 0.4.0`. The first publish attempt lacked MSVC `link.exe` in
  PATH (retained log `logs/candidate-aot-publish.log`); the retry initialized `vcvars64`
  and succeeded. This was a host environment failure, not a product experiment.
- r6 four-project check/emit exact diagnostic-position audit against the pre-fix baseline
  (`outputs/r6/diagnostic-audit.json`):

| Variant | Project | Baseline → candidate | Removed | Added | Changed |
| --- | --- | ---: | ---: | ---: | ---: |
| check | vue | 48 → 45 | 3 | 0 | 0 |
| check | hono | 60 → 59 | 1 | 0 | 0 |
| check | routing-controllers | 0 → 0 | 0 | 0 | 0 |
| check | ts-essentials | 0 → 0 | 0 | 0 | 0 |
| emit | vue | 48 → 45 | 3 | 0 | 0 |
| emit | hono | 60 → 59 | 1 | 0 | 0 |
| emit | routing-controllers | 0 → 0 | 0 | 0 | 0 |
| emit | ts-essentials | 0 → 0 | 0 | 0 | 0 |

  Vue removals are TS2365 at `codeframe.ts` 28:7, 45:41 and 57:20; the Hono removal is
  TS2322 at `cache/index.ts` 77:3 (`number | boolean | true` -> `boolean`).
- Direct-Go emit audit (`outputs/r6/emit-artifact-audit.json`): **922/922** candidate
  artifacts byte-identical to pinned Go — 461 JavaScript + 461 source maps, 0 missing /
  0 extra / 0 changed. Per project: ts-essentials 146, routing-controllers 214, hono 314,
  vue 248.

## Evidence and remaining

Read-only sibling evidence is separated under `n31-vueA/artifacts/night/vueA/{inputs,baseline,outputs,logs}` with
baseline binary diagnostics before the fix and AOT candidate diagnostics/artifacts after it.
Probe inputs live in `inputs/probes/`, baseline captures in `baseline/`, final captures in
`outputs/`.

Remaining r6 diagnostics are Vue **45**, Hono **59**, routing-controllers **0** and
ts-essentials **0** in both check and emit. Two other high-yield Vue avenues were measured
only as minimal probes and not applied to keep this round to one common cause:
conditional spread-array literal contextual typing (3 Vue sites) and primitive/template
union `+` result typing (3 Vue sites). Their probes remain under `inputs/probes/` as
follow-up candidates. Inherited frozen-105/official-949 gaps were not rerun because this
was a targeted round; no performance claim is made.
