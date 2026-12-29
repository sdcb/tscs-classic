# Experiment 0051: Plan B dawn9 indexOnly integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on `integration/plan-b-safe-20261229`.
- Starting HEAD: `ce35127` (Experiment 0050 documentation commit; product tree equal to
  `4a2d611`).
- Final product HEAD: `12a873adcd01b3c41a95e61fad966a5f79bf74d4` (docs commit follows this
  record).
- Adjacent baseline: `artifacts/plan-b/dawn8/` (the actual directory; there is no `final`
  wrapper), AOT `publish/win-x64-aot-dawn8/tscs.exe`, 17,643,008 B, SHA-256
  `F21D118322B327420C83C3661D934951B818C5F8EB3A6DAEC84BDB040C868835`.
- Pins verified before the round: pinned Go checkout `../typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen runner
  `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`.
- Status: **Accepted**. All three reviewed `indexOnly` items were migrated in separate
  local commits, validated against their original targets, and then passed one combined
  serial full round with no new regressions. `def62c2` and `4a2d611` were preserved. No
  item was held, and no push, release, network use, deployment/version/config change, or
  performance claim was made.

## Inputs, manifest, and migration commits

The read-only source was `../tscs-wt-indexonly-20261230` at `def62c2` with its reviewed
uncommitted `src/tests` and `artifacts/plan-b/indexOnly/PORTABLE_MANIFEST.json`. Source
edits were made with `apply_patch`; all sibling trees and old evidence remained
read-only. The current branch was `def62c2` plus `4a2d611` and docs, and `4a2d611` does
not touch `Semantic`, so each item was integrated onto the current semantic tree while
retaining the full emitter/syntax work.

| Commit | Item | Exact scope | Isolated validation |
| --- | --- | --- | --- |
| `c189f065be8c59e6558df12ab8e6d35e3717ef76` | `safeTypes-cond4` | 6 semantic files plus `ConditionalSourceConstraintRegressionTests.cs` (35 Facts), 7 files +3557/−276; `TsType.CreateIndexedAccessLike` uses the reviewed `UniquePropertyKey` adaptation | Release build 0 warnings/errors (63.01 s); conditional/truthiness cohort 90/90, including all 35 new Facts |
| `e6a6ee40dfb4dc618b1e31bdeb90e659de92f2b8` | `safeTypes-hono4` | `Checker.Helpers.cs`, `Checker.cs`, `TsType.cs`, `TypeResolver.cs` plus `OverloadExplicitTypeArgumentArityRegressionTests.cs` (31 Facts), 5 files +869/−19; merged `Checker.IsApplicable` with the reviewed combination and preserved `def62c2` shadowed/augmented Symbol semantics | Release build 0 warnings/errors (49.95 s); explicit-type-argument/overload cohort 87/87, including all 31 new Facts |
| `12a873adcd01b3c41a95e61fad966a5f79bf74d4` | `typepack-index-signature-any` | 11-line `TsType.cs` relation hunk plus `IndexSignatureAnyRelationRegressionTests.cs` (7 Facts), 2 files +130; no `vue4` or other typepack changes | Release build 0 warnings/errors (52.97 s); index-signature/unique-symbol cohort 56/56; original `string-index-any-relation` probe reports 6 candidate sites/codes matching Go, removing dawn8's three false-positive sites at lines 5, 9, and 10 with zero new sites |

All three regression files are byte-identical to the portable manifest hashes:
`ConditionalSourceConstraintRegressionTests.cs` `5478A207…E4F22`,
`OverloadExplicitTypeArgumentArityRegressionTests.cs` `ED274F7D…58E7B`, and
`IndexSignatureAnyRelationRegressionTests.cs` `2B89147B…D9ADA`. After the third commit,
all seven semantic files match the reviewed `indexOnly` final hashes:

- `Checker.Flow.cs` `2776D0A6…A1CB4`
- `Checker.Helpers.cs` `6FFB03F1…AEC94` (includes `def62c2`)
- `Checker.cs` `2DFB292B…E5C0BB`
- `DeferredTypes.cs` `FF1091CE…31B02`
- `Symbols.cs` `F9E40DC3…CB36E`
- `TsType.cs` `D0332AA8…39269E`
- `TypeResolver.cs` `519E50FE…C788882`

`git diff 4a2d611..HEAD` is empty for all Emit/Syntax and emitPack/tail3 test paths, so
the dawn8 emitter and 4a2d611 test additions are unchanged.

## Combined round on `12a873a`

`artifacts/plan-b/dawn9/scripts/` and `inputs/` are independent copies of the dawn8
parameterized harness. `run-round-gates.ps1`, `run-full-gates.ps1`, and `USAGE.md` were
updated with `apply_patch` to use round root `dawn9` and adjacent baseline `dawn8`
(`publish/win-x64-aot-dawn8/tscs.exe`, hash `F21D…8835`). The clean-tree round ran once
serially with `-m:1 -nr:false`, `UseSharedCompilation=false`, and build servers disabled.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 50,517.8 ms | `dawn9/build/solution/` |
| Targeted serial cohorts | **441/441**: diagnostic-stack 4, optional-property 28, loader/snapshot 111, spread/heritage 103, semantic-context 18, cache 90, threadstatic 15, cross-file-global 72 | `dawn9/test-results/` |
| Single full serial xUnit | **4,141 / 4,141 passed, 0 failed, 0 skipped**, 197,062.1 ms; TRX SHA-256 `1AB439B30F0031B5AB0B06FB075DEB5AA93FCA971CA5CDCC6B0954BA8585DD60` | `dawn9/test-results/full-serial/` |
| Native AOT | exit 0, 27,927.8 ms; **17,721,856 B**; SHA-256 `93B06B6DF15F66DBDAC7068758943DD825568D16904C7CB8044F48F62F4888C2`; Version 0.4.0 | `dawn9/build/aot/`, `dawn9/publish/win-x64-aot-dawn9/` |
| Matrix / emit / alias probes | matrix **9/9** dawn8-identical (Go 8/9, unchanged legacy `file-order` difference); emit-check **3/3** dawn8-identical; alias repro **6/6** output-equivalent with unchanged inputs | `dawn9/probes/{matrix,emit-check,alias-repro}/` |
| Frozen 105 | **61 pass / 28 fail / 16 skip** (from 60/29/16); 105/105 common IDs; 2 changed cases, 1 status change, 2 candidate changes, **0 oracle changes**; results SHA-256 `C50F3614508CCAA5E748F45A45A04C393273F6755D7F23859AC293AC48EC0773` | `dawn9/blind-13x6/`, `dawn9/comparisons/blind-vs-dawn8.json`, `dawn9/audits/blind105-changed-cases-v2.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites exit 0, `infraOk=true`, inputs unchanged; **949/949** complete candidate/output/diagnostic projections identical to dawn8 | `dawn9/official949/`, `dawn9/comparisons/official949-*-vs-dawn8.json`, `dawn9/audits/official949-per-case-diagnostics-v2.json` |
| r6 default check/emit | All four projects completed with no timeout; check/emit diagnostics Vue **69/69**, Hono **67/67**, routing-controllers 0/0, ts-essentials 0/0 | `dawn9/r6-check-default/`, `dawn9/r6-emit-default/` |

The full serial suite adds 73 Facts over dawn8's 4,068 (35 + 31 + 7) and removes none.

## Frozen 105 same-status and status-change audit

The bag-aware audit in `audits/blind105-changed-cases-v2.json` compares complete
structured diagnostic blocks, exit codes, and stdout hashes against dawn8 and the pinned
oracle:

- `blind13x6/conditional/genericconditionalconstrainedtounknownnotassignabletoconcreteobject-0d4bdc7b`:
  fail → pass. dawn8 emitted exit 0 with no output; the candidate now emits exit 2 and
  `TS2322(13,5)` with stdout SHA-256 identical to Go
  (`0D3DD7DA…3DE312`). This adds one block that exactly matches the oracle, so it is a
  closed miss, not a false positive.
- `blind13x6/conditional/conditionaltypedoesntspinforever-0a30a6a0`: fail → fail with a
  same-status candidate change. Exactly one block was removed—an erroneous
  `TS2589` at `conditionalTypeDoesntSpinForever.ts(49,73)` that is absent from Go—and
  zero blocks were added. The remaining candidate-only `TS2589` blocks at lines 19, 31,
  32, 61, and 73 and the missing oracle blocks at lines 94, 96, and 97 are unchanged
  legacy gaps.

Across all 105 cases: 1 candidate block added (oracle-matching), 1 removed
(oracle-absent), **0 new false positives**, **0 newly missed oracle diagnostics**, and
105/105 unchanged oracle outputs. Both changed cases are local improvements; every other
case has identical candidate diagnostics.

## Official 949 complete per-case audit

All ten suites have exit 0 and `infraOk=true`, with all input hashes unchanged:
curated 179/27/3, heldout-v1 49/3/12, heldout-v2 49/5/27, heldout-v3 53/3/20,
heldout-v4 57/6/21, heldout-v5 47/8/5, heldout-v6 54/3/3, heldout-v7 91/8/16,
heldout-v8 81/5/9, heldout-v9 89/2/14 (pass/fail/skip), totaling 749/70/130.

`audits/official949-per-case-diagnostics-v2.json` checks complete candidate and oracle
projections (including full stdout/stderr, diagnostics, artifacts, checks, differences,
and materialization): **949/949** candidate full projections identical, **949/949**
complete candidate stdout identical, **949/949** candidate diagnostics identical,
**949/949** statuses identical, **949/949** oracle projections identical, with 0 added
or removed IDs and an empty changed-case list. Candidate full stdout is byte-identical to
Go in 944/949 cases; the five remaining legacy stdout differences are unchanged from
dawn8 (heldout-v1 JSX optional member, heldout-v4 JSX destructuring callback,
heldout-v5 enum literal types, heldout-v8 object rest, and heldout-v9 arrayFromAsync).

## r6 full-stdout and artifact-hash audit

The default check and emit runs both completed Vue without timeout (candidate 27.86 s
check / 35.35 s emit), so the conditional 240 s extension was not triggered. The
authoritative full-stdout comparison is
`comparisons/r6-check-emit-vs-dawn8-v3-full.json` (not the capped v2 `extra` field):

- `allAnchorsClean=true`, `allProjectsCompleted=true`, `allInputsIdentical=true`,
  `allNoAddedDiagnostics=true`, `allArtifactsIdentical=true`, and
  `noNewRegressions=true`.
- Vue check/emit: 109 → **69**, 40 diagnostics removed, 0 added, 0 same-position
  changes in both variants.
- Hono check/emit: 70 → **67**, 3 diagnostics removed, 0 added, and 1 same-position
  display-text change (`compose-handlers.ts(63,14)` TS2322) in both variants.
- routing-controllers and ts-essentials: 0 → 0 in both variants; stdout byte-identical.

The direct Go artifact audit `audits/r6-artifacts-direct-go-v2.json` hashes every emitted
file on disk: **922/922** candidate artifacts match Go byte-for-byte (461/461 JavaScript
and 461/461 source maps; Vue 248, Hono 314, routing-controllers 214, ts-essentials 146),
with 0 missing, 0 extra, **0 changed from dawn8**, and 0 regressions. The four-project
r6 target is achieved at Vue 69 / Hono 67 while retaining dawn8's Go-exact 922/922
artifacts.

## Boundaries and evidence map

- No item failed or was isolated; no HOLD patch was needed.
- Frozen 105 retains 28 fail / 16 skip, including the unchanged legacy diagnostics of
  `conditionalTypeDoesntSpinForever`. The isolated index-signature probe still has
  display-text differences at lines 27, 30, and 38 while matching all six Go sites/codes.
- Official 949 retains 70 fail / 130 skip and the five unchanged complete-stdout Go
  differences. r6 retains Vue 69 and Hono 67 residual candidate diagnostics versus the
  diagnostic-free Go oracle, with zero added/changed/removed regressions versus dawn8.
- Legacy matrix `file-order` and the three dawn8-identical emit-check probe differences
  remain untouched. No formal performance claim is made.
- Evidence root: `artifacts/plan-b/dawn9/`. Per-item evidence is under
  `item-cond4/`, `item-hono4/`, and `item-index-any/`; the combined round is under
  `build/`, `test-results/`, `publish/`, `probes/`, `blind-13x6/`, `official949/`,
  `r6-check-default/`, `r6-emit-default/`, `comparisons/`, and `audits/`. The harness log
  is `logs/run-round-gates.log` (exit 0). `audits/blind105-changed-cases.json` is the
  retained first manual projection; `audits/blind105-changed-cases-v2.json` and the
  `-v2` official/r6 audits are authoritative.

## Tidy9 supplement (2026-12-30)

Two read-only sibling-tree reports were reviewed after the accepted round; neither was
modified, and no product logic, build, test rerun, or prior evidence was changed for
this supplement. The only source-tree edit in this follow-up removed one trailing blank
line at EOF in `ConditionalSourceConstraintRegressionTests.cs` (SHA-256
`5478A2070D40C012B56304047023AEE782BD716FF8CDAA6394977AE2200E4F22` →
`35B59B5FD7B808385505BBEEC6FCB44A2290F95650CAED1FF1A61DFF8C44AEEF`, whitespace only);
the hash above still describes the accepted `12a873a` round content.

- **Mixed-signature probe (48 items)** —
  `../tscs-wt-indexonly-20261230/artifacts/plan-b/mixedProbe/REPORT.md` (SHA-256
  `01947284AA2FBBAD819EC643813BEA8F71A16CDD27AF90B55BDC69FA442C62E4`): against `dawn8`
  and `safeTypes`, the isolated 48-item matrix has **4 improvements** (`S1T1`, `S2T1`,
  `S6T1`, `G01`: baseline false-positive `TS2322` converted to accepted, matching fixed
  Go) with 0 new diagnostic errors or false accepts. Go alignment is 31/48; the other
  **17 items are inherited old boundaries** (8 false rejects, 9 false accepts)
  identically present on `dawn8` and `safeTypes`. Those 17 old boundaries include
  aggregated semantic differences (overall accept/reject outcome differences), not pure
  display differences; same-site reason-text changes (`CASE1`, `G05`) and `G06`/`G08`
  target display truncation are separate legacy display boundaries.
- **Formal CLI A/B, `dawn8` vs `dawn3`** — `../tscs/artifacts/plan-b/cli8/report.md`
  (SHA-256 `00616858BDC1DE71A3A42CD21DFAD3BD97872413700C12BA607A802C466E64EF`): verdict
  **FAIL**; `huge-file` folded 1.058315 (95% CI [1.044351, 1.072961]) and `compile3`
  1.021114 (95% CI [1.014665, 1.025631]) both exceed the 1.02 threshold at point estimate
  and CI upper bound, while `version`, `medium`, `declarations`, and `overall4` pass.
  This result corresponds **only to `dawn8`** (`4a2d611`, AOT `F21D1183…8835`) versus
  `dawn3` (`f82cd8a`, AOT `681BD0E1…52C6E`) on the 3800X host; it does not cover
  `dawn9` (`12a873a`, AOT `93B06B6D…88C2`) or any later commit, and `dawn9` makes no
  performance claim.
