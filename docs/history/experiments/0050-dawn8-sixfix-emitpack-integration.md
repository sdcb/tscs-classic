# Experiment 0050: Plan B dawn8 sixFix, emitPack, and emitTail integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on `integration/plan-b-safe-20261229`.
- Starting HEAD: `4efddc1` (Experiment 0049 documentation commit; product tree equal to dawn7 `0e099ac`).
- Final product HEAD: `4a2d6117c938081d700bfce31cfb4f9ca49ffd9f` (docs commit follows this record).
- Adjacent baseline: `artifacts/plan-b/dawn7/final/` (the actual final directory), AOT
  `publish/win-x64-aot-final/tscs.exe`, SHA-256
  `2907276841CE378EB4741AA25DF37ADE498A3BF252A0DAAAD7D46FE2D0FC6161`.
- Pins verified before every gate: pinned Go checkout `../typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen runner
  `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`.
- Status: **Accepted**. Both reviewed items were validated separately and committed
  locally. The combined round passed its single serial full xUnit, AOT, frozen 105,
  official 949, and r6 gates with no new regressions. The exact `tail2-to-tail3` patch
  fixed all three emitTail runtime regressions; no class self-reference part was held or
  isolated. No push, release, network use, deployment/version/config change, or
  performance claim.

## Migration commits and provenance

All sibling trees were read only. Source edits were made with `apply_patch`; artifacts
and old evidence were never overwritten or deleted.

| Commit | Item | Exact scope | Isolated validation |
| --- | --- | --- | --- |
| `def62c2a0bb306eb1b08bf453127b28a297dd1ef` | sixFix from `../tscs-wt-sixfix-20261230` | `Checker.Helpers.cs` and `UniqueSymbolPropertyIdentityRegressionTests.cs`; 2 files, +104/−9; both resulting files byte-identical to the sibling (`34974204…F85F1`, `D94140B4…4389`) | Release build 0 warnings/errors (47.68 s); `UniqueSymbolPropertyIdentityRegressionTests` 30/30 |
| `4a2d6117c938081d700bfce31cfb4f9ca49ffd9f` | emitPack from `../tscs-wt-emitpack-20261230` plus exact `tail2-to-tail3.patch` | 18 files, +3138/−227: 14 tracked Emit/Syntax changes, 4 new files, and the two-file tail3 fix. All 16 non-tail files remain byte-identical to emitPack; the final `ClassReferences.cs` and `EmitTailRegressionTests.cs` are byte-identical to `tail3/final` (`2002D550…22BC5`, `70414718…C521E`). Patch SHA-256 `F46BA16420CAB114BC97BEE761327302D51FC0C3AFB8F82AA12E51B28AD77CCD` | Release build 0 warnings/errors (52.71 s); new regressions 38/38; comment3 cohort 97/97; mapsEnd cohort 279/279; tail2/tail3 cohort 284/284; combined symbol identity 30/30 |

The tail3 sync changes only `JavaScriptEmitter.ClassReferences.cs` and
`EmitTailRegressionTests.cs` and preserves all emitPack extra fixes (including comments,
r6 map fixes, mapsEnd, and existing tail semantics). It adds three exact emission Facts:
enum-member name shadowing (identifier and string member), private auto-accessor self
reference without a class alias, and static-block `var` shadowing. The original emitPack
extras and every prior test assertion were retained.

## Targeted and regression rechecks before the combined round

- sixFix Release CLI: full `UniqueSymbolPropertyIdentityRegressionTests` 30/30.
- emitPack Release CLI: `EmitCommentCommonCauseRegressionTests` +
  `R6MapOnlyResidualRegressionTests` + `EmitTailRegressionTests` 38/38; broad
  comment3/mapsEnd/tail2 cohorts 97/97, 279/279, 284/284; combined symbol identity
  class 30/30.
- Final AOT class self-reference runtime probes (`runtime-final/summary.json`): all
  three cases compile with exit 0 for Go, `dawn7`, and the candidate, and all runtime
  observations match Go **3/3**—enum member shadow returns a finite number, private
  `accessor #x = C` self-reference returns `C`, and static-block `var C = 1` yields
  `seen === 1`. Candidate emitted bytes retain pre-existing formatting/private-storage
  naming differences from Go, so acceptance here is runtime equivalence.
- Final AOT symbol-shadow probes (`symbol-shadow-final/summary.json`): **6/6** cases
  match Go exit codes and complete stdout byte-for-byte—shadowed plain `Symbol.foo` and
  augmented `SymbolConstructor.foo` now report Go TS2322, shadowed/augmented unique
  symbols and well-known duplicate keys retain TS1117, and the iterable generator case
  remains clean. The first two are improvements over dawn7; the remaining four were
  already identical.

## Combined full round on `4a2d611`

The parameterized dawn8 orchestrator copy ran the following stages once, with
`-m:1`, `-nr:false`, `UseSharedCompilation=false`, build servers disabled, and pinned
reference `dawn7/final/publish/win-x64-aot-final/tscs.exe`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 49,024.7 ms | `dawn8/build/solution/` |
| Targeted serial cohorts | **441/441**: diagnostic-order-stack 4, optional-property 28, loader/snapshot 111, spread/heritage 103, semantic-context 18, cache 90, threadstatic 15, cross-file-global 72 | `dawn8/test-results/` |
| Single full serial xUnit | **4,068 / 4,068 passed, 0 failed, 0 skipped**, 223,014.4 ms; TRX SHA-256 `9718B4150DAEE7DB05A87968637DCD94449D8BD0A67F3A9592F208718C030232` | `dawn8/test-results/full-serial/` |
| Native AOT | exit 0, 28,981.4 ms; **17,643,008 B**; SHA-256 `F21D118322B327420C83C3661D934951B818C5F8EB3A6DAEC84BDB040C868835`; Version 0.4.0 | `dawn8/build/aot/`, `dawn8/publish/win-x64-aot-dawn8/` |
| Matrix / emit / alias | matrix **9/9** dawn7-identical (Go 8/9, unchanged legacy `file-order` TS2304); emit-check **3/3** dawn7-identical; alias repro **6/6** output-equivalent with unchanged inputs | `dawn8/probes/{matrix,emit-check,alias-repro}/` |
| Frozen 105 | **60 pass / 29 fail / 16 skip**; **105/105** full case projections identical to `dawn7/final` (0 added/removed/status/candidate/oracle changed); results SHA-256 `6285854663F7C4B8174DD86606073D403D17E20F8CCC97A0BCEDF536AC94EEDF` | `dawn8/blind-13x6/`, `dawn8/comparisons/blind-vs-dawn7.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites exit 0, `infraOk=true`, inputs unchanged; **949/949** complete candidate output+diagnostic projections identical to `dawn7/final` | `dawn8/official949/`, `dawn8/audits/official949-per-case-diagnostics.json` |

The full serial suite adds 40 Facts over dawn7's 4,028 (2 from sixFix and 38 from
emitPack/tail3) and removes none.

## Official 949 complete per-case diagnostics

In addition to status counts, `compare-results.ps1` projections for all ten suites
(status, reasons, complete candidate/oracle standard output and diagnostics, hashes,
artifacts, checks, differences, and source materialization) report **0 changed cases**
against `dawn7/final`. The independent audit in
`audits/official949-per-case-diagnostics.json` confirms **949/949** identical candidate
full projections, **949/949** identical complete candidate stdout, **949/949** identical
candidate diagnostic arrays, **949/949** identical statuses, **949/949** identical oracle
projections, and zero added/removed IDs.

Candidate full stdout is byte-identical to the pinned Go oracle in **944/949** cases. The
five remaining legacy differences are unchanged from dawn7 and therefore are not new
regressions:

- `heldout-v1` `heldout/jsx/contextualTypingOfOptionalMembers-01aeb8fb`: extra TS7006(29,9).
- `heldout-v4` `heldout4/jsx/jsxcallbackwithdestructuring-236c218c`: extra TS7031(26,27).
- `heldout-v5` `heldout5/types/enumliteraltypes2-003f9afa`: two extra TS2345 diagnostics versus Go exit 0.
- `heldout-v8` `heldout8/types/objectrest-010decf9`: missing one TS2339(46,90) relative to Go.
- `heldout-v9` `heldout8/esm-modules/arrayfromasync-03334874`: extra TS2488(22,23).

## r6 full-stdout diagnostics and direct 922-artifact Go audit

All four default projects completed on both check and emit with no timeout, so the
conditional 240 s Vue extension was not triggered:

| Project | Check diagnostics | Check time | Emit diagnostics | Emit time | Emitted files |
| --- | ---: | ---: | ---: | ---: | ---: |
| Vue | 109 | 28.06 s | 109 | 38.93 s | 248 |
| Hono | 70 | 7.56 s | 70 | 8.11 s | 314 |
| routing-controllers | 0 | 0.54 s | 0 | 0.75 s | 214 |
| ts-essentials | 0 | 0.14 s | 0 | 0.19 s | 146 |

Both anchors are clean (`binaryUnchangedDuringRun=true`, `environmentAccessDeniedCount=0`,
`inputsUnchanged=true`). The authoritative full-stdout v3 comparison
(`comparisons/r6-check-emit-vs-dawn7-v3-full.json`, not the capped `extra` list) reports:

- `allAnchorsClean=true`, `allProjectsCompleted=true`, `allInputsIdentical=true`.
- `allNoAddedDiagnostics=true`; for every project, check and emit each have **0 added,
  0 changed, 0 removed** diagnostic blocks and `stdoutByteIdentical=true` against dawn7.
- `allArtifactsIdentical=false` and therefore the unpinned `noNewRegressions` conjunction
  is false and the script exits 1: this is caused by intentional Go-alignment artifact
  updates, not diagnostic/input regressions.

The direct byte comparison of every emitted file against the pinned Go oracle output
(`audits/r6-artifacts-direct-go.json`, SHA-256
`FEF36F07553A5AEFEAD32BE2A733E5DF7F4DD5C00AD48CD14B551DE361927E78`) is authoritative
for the artifact delta:

- **922/922** candidate artifacts match Go byte-for-byte: 461/461 JavaScript files and
  461/461 source maps; missing vs Go 0, extra vs Go 0.
- **56** artifacts changed versus dawn7: 26 `.js` + 30 `.js.map` (Vue 39, Hono 17,
  routing-controllers 0, ts-essentials 0).
- All **56/56** changes are improvements from non-Go bytes to exact Go bytes; regressions
  versus dawn7 are **0**.

## Boundaries and unresolved items

- No migration item or class self-reference regression is held: both requested items are
  integrated, the tail3 fix is exact, and the single combined round has no new failure.
- Frozen 105 remains 29 fail / 16 skip; official 949 remains 70 fail / 130 skip, including
  the five unchanged complete-stdout Go differences listed above.
- Legacy matrix `file-order` TS2304 (Go 8/9) and the three dawn7-identical emit-check
  differences remain untouched.
- r6 residual candidate diagnostics versus the diagnostic-free Go oracle remain Vue 109
  and Hono 70, unchanged from dawn7; full stdout has zero added/changed/removed blocks.
- Elapsed times are diagnostic metadata only; no formal performance claim is made.
- The first dawn8 wrapper invocation was rejected before any gate stage by PowerShell
  `-File` stage-array binding; it is retained under `dawn8/logs/run-round-gates.log` and
  `.exit.txt`. The dawn8 copy was corrected to accept a comma-separated stage list, and
  the single completed round is recorded in `dawn8/logs/run-round-gates-direct.log`
  (exit 0).

## Evidence map

- Independent round root, parameterized scripts/USAGE/inputs, and audit tools:
  `artifacts/plan-b/dawn8/`, `dawn8/scripts/`, `dawn8/inputs/`.
- Per-item isolated evidence: `dawn8/item-sixfix/`, `dawn8/item-emitpack/`.
- Combined round: `dawn8/{build,test-results,publish,probes,blind-13x6,official949,r6-check-default,r6-emit-default,logs}/`.
- Comparisons and direct audits: `dawn8/comparisons/`, `dawn8/audits/`.
- Final AOT rechecks: `dawn8/runtime-final/summary.json`,
  `dawn8/symbol-shadow-final/summary.json`.
