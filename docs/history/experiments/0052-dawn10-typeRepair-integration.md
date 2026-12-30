# Experiment 0052: Plan B dawn10 typeRepair integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on `integration/plan-b-safe-20261229`.
- Starting HEAD: `651d81f` (Experiment 0051 tidy9 documentation commit; product tree equal to
   `12a873a` plus the whitespace-only Conditional test trim).
- Final product HEAD: `75dea22a048bea928c9c7f898ca0303fed10672e` (documentation commit
   follows this record).
- Adjacent baseline: `artifacts/plan-b/dawn9/` (the actual directory; there is no `final`
   wrapper), AOT `publish/win-x64-aot-dawn9/tscs.exe`, 17,721,856 B, SHA-256
   `93B06B6DF15F66DBDAC7068758943DD825568D16904C7CB8044F48F62F4888C2`.
- Pins verified: pinned Go checkout `../typescript-go` at
   `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean; oracle
   `../tscs/artifacts/tools/tsgo.exe` SHA-256
   `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen runner
   `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`; frozen 105
   manifest/lock and 949/r6 inputs validated by the reused scripts.
- Status: **Accepted**. One reviewed item (`typeRepair`, together with the provisional
   member/`this` prerequisite from its reviewed `typePack` baseline) was migrated in one
   local commit, targeted-verified, and passed one combined serial full round with no new
   regressions. No item was held. No push, release, network use, deployment/version/config
   change, or performance claim was made.

## Inputs, baseline adaptation, and commit

The read-only source was `../tscs-wt-typepack-20261230` at `92c38d9` with its reviewed
uncommitted `src/tests` (`typeRepair` portable manifest: eight semantic files, four
existing test files, and `TypeRepairRegressionTests.cs` with 8 Facts). That sibling is
based on the older dawn6-era `92c38d9`, whereas this worktree starts at dawn9 `651d81f`;
the dirty sibling therefore contains already-integrated dawn7/dawn8/dawn9 changes mixed
with the reviewed `typePack` final2 (`vue4`/provisional lookup) and `typeRepair`
increments.

Only the delta relative to dawn9 was extracted. Preserved dawn9-only semantics:

- `Checker.cs` retained the dawn7 `ResolveValueSymbolType` flow thread-state bridge
  (`CaptureFlowThreadState`/`RestoreFlowThreadState`), while adopting the reviewed mapped
  property and binding-property `this` hunks. Its final SHA-256 is
  `3A919BD2005AEFA3E84E137C850492EA713A8A518C06ED892CD76CA2A085B45A`; this is the
  intentional difference from the sibling manifest's `C7EB8BE2...`.
- `def62c2` symbol-shadow/unique-symbol distinction in `Checker.Helpers.cs` was kept
  (the sibling's reviewed symbol-key port is already present in dawn9).
- The `12a873a` string-index-`any` relation and the dawn7/dawn8 flow, `indexOnly`, and
  `4a2d611` emitter/source-map work were preserved; `git diff 4a2d611..75dea22` has no
  Emit/Syntax changes.
- Needed `typePack` final2 provisional interface-member lookup/shared `this` binding
  machinery was included because `typeRepair`'s cross-file mapped-cycle tests query a
  provisional `Node` and because the specified target is Vue 54; this also brings the
  reviewed `VueVNodeMembersRegressionTests` additions and `TypePackIntegrationRegressionTests`.

Commit `75dea22a048bea928c9c7f898ca0303fed10672e` (`fix: integrate typeRepair
polymorphic this and provisional mapped cycles`) changes 10 files, +2403/−56:
`Checker.Helpers.cs`, `Checker.ImplicitThisTraversal.cs`, `Checker.cs`,
`DeferredTypes.cs`, `Symbols.cs`, `TsType.cs`, `TypeResolver.cs`,
`VueVNodeMembersRegressionTests.cs`, `TypePackIntegrationRegressionTests.cs`, and
`TypeRepairRegressionTests.cs`.

Final source hashes match the reviewed `typeRepair` manifest for the seven unmodified/
adapted files: `Checker.Flow.cs` `2776D0A6...A1CB4`, `Checker.Helpers.cs`
`93E7912B...61451`, `Checker.ImplicitThisTraversal.cs` `9E8988B0...0643`,
`DeferredTypes.cs` `6E015F15...00B87`, `Symbols.cs` `C5CF5D68...1F010A`, `TsType.cs`
`D5374DDE...483E2`, and `TypeResolver.cs` `832DB24A...80C3` (all full hashes are in
`artifacts/plan-b/dawn10/MANIFEST.json`). Reviewed test hashes: `TypeRepairRegressionTests.cs`
`C18F2D8E...D374`, `TypePackIntegrationRegressionTests.cs` `07FAB7B1...20F2`, and
`VueVNodeMembersRegressionTests.cs` `86056C80...505519`. Existing `Overload...` stayed
`ED274F7D...58E7B`; existing `ConditionalSourceConstraintRegressionTests.cs` retained
dawn9's tidy9 whitespace hash `35B59B5F...4AEEF` (not overwritten with the older sibling
bytes).

## Per-item verification

All builds used a single MSBuild node and node reuse disabled (`-m:1 -nr:false`,
`UseSharedCompilation=false`, build servers disabled). The initial item AOT probe under
`item-typeRepair/publish/win-x64-aot-item-typeRepair/` was built before the script's
explicit `-m:1` flag was added and is retained only as intermediate evidence; the final
AOT and all conclusions below use the full-round `-m:1 -nr:false` binary `D98A6055...24B3`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, 0 warnings / 0 errors; 52,188.6 ms | `dawn10/build/solution/` |
| `TypeRepairRegressionTests` | **8/8** (initial 5/8 before adding the provisional lookup prerequisite is retained) | `item-typeRepair/cohort-type-repair-v2/` |
| Port-new cohort | **87/87** | `item-typeRepair/cohort-port-new/` |
| Mainline preserved cohort | **102/102** | `item-typeRepair/cohort-mainline-preserved/` |
| Vue cohort | **191/191** | `item-typeRepair/cohort-vue/` |
| Conditional cohort | **115/115** | `item-typeRepair/cohort-cond/` |
| Hono cohort | **162/162** | `item-typeRepair/cohort-hono/` |
| typeNeg 60 (final AOT) | **45/60 Go-exact**; dawn9 reference 28/60 Go-exact; +17 improved, **0 regressed**, 0 new false positives, 0 new misses | `item-typeRepair/typeNeg-60-final-aot/`, `audits/typeNeg-60-final-aot-audit.json` |
| Independent `this`/negative probes (final AOT) | **5/5 exact fixed Go** | `item-typeRepair/probes-final-aot/summary.json` |

The remaining 15 non-Go-exact typeNeg groups (`006`, `017`, `018`, `019`, `021`, `027`,
`034`, `037`, `039`, `041`, `042`, `044`, `050`, `055`, `056`) are the same inherited
boundaries recorded by the reviewed typeRepair report.

## Combined round on `75dea22`

The independent `artifacts/plan-b/dawn10/scripts/` and `inputs/` copies were derived from
dawn9/dawn2 and updated with `apply_patch` to default to round `dawn10` and adjacent
baseline `dawn9` (`publish/win-x64-aot-dawn9/tscs.exe`, SHA `93B06B6D...88C2`); `run-aot.ps1`
now also passes explicit `-m:1`. After an input-copy omission was corrected (the failed
empty matrix directory is retained as `probes/matrix-attempt1-empty/`), the remaining
stages were resumed once with `-Stages Probes,Blind,Official949,R6,Compare`; the already
completed Build/Targeted/FullXunit/AOT stages were not rerun.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, 0 warnings / 0 errors | `dawn10/build/solution/` |
| Targeted serial cohorts | **441/441** (4+28+111+103+18+90+15+72) | `dawn10/test-results/` |
| Single full serial xUnit | **4,160 / 4,160 passed, 0 failed, 0 skipped**, 248,772.9 ms; TRX SHA-256 `A204F58446645707C8BBA5499545BB2C217A3A39266FD755B5C67B76A8EB1A6E` | `dawn10/test-results/full-serial/` |
| Native AOT | exit 0, 30,543.2 ms; **17,757,696 B**; SHA-256 `D98A60558DD8F5175D11EB5B3D5E8236B03CF3F58EA480997E683B77158E24B3`; Version 0.4.0 | `dawn10/build/aot/`, `dawn10/publish/win-x64-aot-dawn10/` |
| Matrix / emit / alias probes | matrix **9/9** dawn9-identical (Go 8/9; unchanged legacy `file-order`); emit **3/3** dawn9-identical; alias **6/6** equivalent, inputs unchanged | `dawn10/probes/{matrix,emit-check,alias-repro}/` |
| Frozen 105 | **61 pass / 28 fail / 16 skip**; **105/105** candidate/oracle/status projections identical to dawn9; 0 changed, 0 oracle changes; results SHA-256 `9DAC812CD2B8AAF4D4A0357F305898E977DDE0974C79E4AB4D652852EE62935C` | `dawn10/blind-13x6/`, `dawn10/audits/blind105-per-case-audit-v2.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites complete; **949/949** complete candidate projections, stdout, diagnostics, statuses, and oracle projections identical to dawn9; candidate stdout exact Go 944/949 (5 legacy differences unchanged) | `dawn10/official949/`, `dawn10/audits/official949-per-case-diagnostics-v2.json` |
| r6 default check/emit | All four projects completed with no timeout/OOM; check/emit Vue **54/54**, Hono **67/67**, routing-controllers 0/0, ts-essentials 0/0; `binaryUnchangedDuringRun=true` for both check and emit | `dawn10/r6-check-default/`, `dawn10/r6-emit-default/` |
| r6 full-stdout + artifacts | v3 `allAnchorsClean=true`, `allProjectsCompleted=true`, `allInputsIdentical=true`, `allNoAddedDiagnostics=true`, `allArtifactsIdentical=true`, `noNewRegressions=true`; Vue check/emit 69→54 (0 added, 1 changed, 15 removed), Hono 67→67, routing/ts-essentials 0→0; direct Go audit **922/922** artifacts match (461 JS + 461 maps), 0 missing/extra/changed vs dawn9, 0 regressions | `dawn10/comparisons/r6-check-emit-vs-dawn9-v3-full.json`, `dawn10/audits/r6-artifacts-direct-go-v2.json` |

The full serial suite adds 19 Facts over dawn9's 4,141 (4,160 total). AOT resource peaks
stayed below the limits (Hono check 769,679,360 B / emit 773,844,992 B; Vue check
154,296,320 B / emit 171,311,104 B), and the final candidate binary hash was identical
before and after the typeNeg/probe reruns. Full xUnit, AOT, 105, 949, and r6 each ran in
one serial round; no performance claim is made.

## Error/iteration evidence retained

- `item-typeRepair/cohort-type-repair/` retains the first pre-prerequisite 5/8 run;
  `cohort-type-repair-v2/` is the authoritative 8/8 run after adding the reviewed
  provisional lookup/`vue4` baseline delta.
- The first full-round orchestration stopped at Probes because the initial dawn10 input
  copy omitted dawn9's matrix inputs. `probes/matrix-attempt1-empty/` is retained (empty);
  inputs were copied from dawn9 and the orchestrator was resumed for the remaining stages,
  so Build/Targeted/FullXunit/AOT were not rerun or overwritten.
- `audits/blind105-per-case-audit.json` is retained as the initial diagnostic projection
  that accidentally included wall-clock `durationMs`; `blind105-per-case-audit-v2.json`
  uses the authoritative `compare-results.ps1` projection (duration/workDirectory removed).
- No product experiments were rejected; no HOLD patch or rollback was needed. The
  intermediate non-`-m:1` item AOT is retained separately and is not used for acceptance.

## Boundaries and evidence map

Retained boundaries: Vue 54 and Hono 67 residual candidate diagnostics (Go oracle 0);
frozen 105 28 fail / 16 skip; official 949 70 fail / 130 skip and the five legacy
complete-stdout differences; matrix legacy `file-order` and the three unchanged emit-check
probe differences; typeNeg 15 residual groups listed above. All are unchanged relative
to dawn9 except the reviewed Vue reduction 69→54 and typeRepair improvements.

Evidence root: `artifacts/plan-b/dawn10/`. Authoritative per-item evidence is under
`item-typeRepair/`; combined evidence is under `build/`, `test-results/`, `publish/`,
`probes/`, `blind-13x6/`, `official949/`, `r6-check-default/`, `r6-emit-default/`,
`comparisons/`, and `audits/`; `logs/run-round-gates.log` records the first pass and
`logs/run-round-gates-resume.log` records the successful Probes→Compare resume. Reusable
scripts/inputs and pins are under `scripts/` and `inputs/` with `scripts/USAGE.md` updated
for dawn10/dawn9. No sibling tree was modified, no old evidence was overwritten, and no
push/release/network/deployment/version change was performed.
