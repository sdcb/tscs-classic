# Experiment 0053: Plan B dawn11 cycleKey integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on `integration/plan-b-safe-20261229`.
- Starting HEAD: `5bbba1abaea7959cd5da786068b75f29d023e83e` (Experiment 0052 documentation commit).
- Final product HEAD: `730c8ef6831b7dd30cdc94e921c35d163b313d6e`
  (`fix: constrain provisional name lookups by property key`, 3 files, +74/−6;
  documentation commit follows this record).
- Adjacent baseline: `artifacts/plan-b/dawn10/` (the actual directory; there is no
  `final` wrapper), AOT `publish/win-x64-aot-dawn10/tscs.exe`, 17,757,696 B,
  SHA-256 `D98A60558DD8F5175D11EB5B3D5E8236B03CF3F58EA480997E683B77158E24B3`.
- Pins verified: pinned Go checkout `../typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` clean; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen runner
  `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`; frozen 105 and
  949/r6 inputs validated by the reused scripts.
- Status: **Accepted**. One reviewed item (`cycleKey`) was migrated in one local commit,
  targeted-verified, and passed one combined serial full round with no new regressions.
  No item was held. No push, release, network use, deployment/version/config change, or
  dawn11 performance claim was made.

## Input and targeted verification of the read-only source tree

The read-only source was `../tscs-wt-cyclekey-20261230` at `75dea22a048bea928c9c7f898ca0303fed10672e`,
whose worktree had exactly three uncommitted files: `TsType.cs`, `TypeResolver.cs`, and
`TypeRepairRegressionTests.cs`. Its existing targeted evidence was checked read-only
before migration:

- `TypeRepairRegressionTests`: **10/10** passed, including the two new cross-file Facts.
- Directly related Vue VNode / unique-symbol identity / typePack classes: **43/43** passed.
- The sibling's own post-fix Native AOT probe (SHA-256 `ECB1FD16…B80C3E`) matched fixed
  Go on both the original repro and the same-name collision case.

The sibling tree was not written or built by this integration. Only the exact three-file
delta was copied into the integration worktree. The integrated files are byte-identical
to the sibling:

| File | SHA-256 |
| --- | --- |
| `src/TypeScriptCS.Core/Semantic/TsType.cs` | `9C5125C95D972EDA6843684A4A810A3191A1035F11B70687BD31858B5A3AAC73` |
| `src/TypeScriptCS.Core/Semantic/TypeResolver.cs` | `7C6C523FEFCDA25C80DA9B566766EC48BCB78F726081A01DF863909D4D8F46E2` |
| `tests/TypeScriptCS.Tests/TypeRepairRegressionTests.cs` | `9CBF0489ED03E02250091A1D87AA74F194C7D6589A2C1D5E133EC7DDD2AC66F1` |

## dawn10 false-negative counterexample and fix

The two-file input pair in `artifacts/plan-b/dawn11/inputs/cycleKey/` records both the
regression and its guard:

- **Repro** (`repro/node.ts` + `repro/use-node.ts`): fixed Go and dawn9 both report
  `use-node.ts(4,13): error TS2339: Property '[sym]' does not exist on type 'Node'.` with
  exit code 2. Dawn10 returns exit code 0 with empty stdout, so dawn10 introduced a false
  negative for a string-key destructuring lookup on a provisional inherited interface
  containing a unique-symbol property displayed as `[sym]`.
- **Collision** (`collision/node.ts` + `collision/use-node.ts`): when both `[sym]: number`
  (unique symbol) and `"[sym]": string` (string key) exist, fixed Go, dawn10, and the
  integrated candidate agree on exit code 2 with
  `use-node.ts(6,11): error TS2322: Type 'string' is not assignable to type 'number'.`
  Dawn9 instead reports the missing property `TS2339` at `(4,13)`.

The root cause is that `TsProperty.Name` is display-oriented: a unique-symbol property
is displayed as `[sym]`, while the new provisional inherited-member lookup compared
`.Name` directly and `ObjectType.GetProperty(string)` returned the result without checking
the key kind. The fix adds `TsProperty.MatchesName(string)` with provenance to pinned
`typescript-go` `internal/checker/checker.go` (`getPropertyOfTypeEx` /
`getPropertyOfObjectType`), accepting a name match only for `String` or well-known
`Symbol` keys. The guard is applied at `ObjectType.GetProperty(string)`'s provisional
branch and the five `TypeResolver` bare-name loops; key-based lookup and unique-symbol
identity semantics are unchanged.

Two new Facts preserve the behavior without weakening existing assertions:
`CrossFileProvisionalInheritedUniqueSymbolDoesNotMatchStringName` and
`CrossFileProvisionalInheritedStringRemainsVisibleBesideUniqueSymbol`.

## Per-item verification before the full round

All builds used one MSBuild node and disabled reuse/build servers (`-m:1 -nr:false`,
`UseSharedCompilation=false`). The pre-commit worktree contained only the three reviewed
files.

| Gate | Result | Evidence |
| --- | --- | --- |
| Item Release build | exit 0, 0 warnings / 0 errors | `artifacts/plan-b/dawn11/item-cycleKey/build/` |
| `TypeRepairRegressionTests` | **10/10** | `item-cycleKey/cohort-type-repair/` |
| Related Vue / unique-symbol / typePack cohort | **43/43** | `item-cycleKey/cohort-related/` |
| All `Symbol` targeted classes | **97/97** | `item-cycleKey/cohort-old-symbols/` |
| Original repro + collision (item and final AOT) | both exact fixed Go | `item-cycleKey/cycleKey-probe/`, `item-cycleKey/cycleKey-probe-final-aot/` |
| typeNeg 60 (final AOT) | **45/60 Go-exact**, 60/60 exact to dawn10, 0 added/removed | `item-cycleKey/typeNeg-60-final-aot/` |
| Existing typeRepair probes | **5/5** exact fixed Go | `item-cycleKey/probes-final-aot/` |

## Combined round on `730c8ef`

The independent `artifacts/plan-b/dawn11/scripts/` and `inputs/` copies were derived from
dawn10; their defaults and pins were updated to round `dawn11` and adjacent baseline
`dawn10` (`publish/win-x64-aot-dawn10/tscs.exe`, SHA `D98A6055…24B3`). The round ran once
serially from Build through Compare and exited 0; no output was overwritten.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, 0 warnings / 0 errors, 47,094.1 ms | `dawn11/build/solution/` |
| Targeted serial cohorts | **441/441** (4+28+111+103+18+90+15+72) | `dawn11/test-results/` |
| Single full serial xUnit | **4,162/4,162 passed**, 0 failed/skipped, 211,780.7 ms; TRX SHA-256 `21FEE8B871C68F5B2D59281CADB935D1EF7D47F28A5CCB214D506C2CCD0D6076` | `dawn11/test-results/full-serial/` |
| Native AOT | exit 0, 33,952.8 ms; 17,758,208 B; SHA-256 `17384B0D2BB64B0D900D00BE1A1F20A2C14CF1EC66D6EC04BEE81A2AE311349A`; Version 0.4.0 | `dawn11/build/aot/`, `dawn11/publish/win-x64-aot-dawn11/` |
| Matrix / emit / alias probes | matrix **9/9** and emit **3/3** identical to dawn10; alias **6/6** equivalent, inputs unchanged | `dawn11/probes/{matrix,emit-check,alias-repro}/` |
| Frozen 105 | **61 pass / 28 fail / 16 skip**; **105/105** per-case candidate/oracle/status projections identical to dawn10; 0 changed; results SHA-256 `B8E522817549C34512C4259A979B00E21E4EDC56D55F308BC748F530BA3C6AEE` | `dawn11/blind-13x6/`, `dawn11/audits/blind105-per-case-audit-v2.json` |
| Official 949 | **749 pass / 70 fail / 130 skip**; 10/10 suites complete; **949/949** full candidate projections, stdout, diagnostics, statuses, and oracle projections identical to dawn10; 944/949 candidate stdout exact Go (5 legacy differences unchanged); `infraOk=true` | `dawn11/official949/`, `dawn11/audits/official949-per-case-diagnostics-v2.json` |
| r6 default check/emit | All four projects completed with no timeout/OOM; check/emit Vue **54/54**, Hono **67/67**, routing-controllers 0/0, ts-essentials 0/0; `binaryUnchangedDuringRun=true` and `inputsUnchanged=true`; no 240 s extension needed because Vue completed inside the preserved 90 s default | `dawn11/r6-check-default/`, `dawn11/r6-emit-default/` |
| r6 full-stdout + artifacts | v3 `allAnchorsClean=true`, `allProjectsCompleted=true`, `allInputsIdentical=true`, `allNoAddedDiagnostics=true`, `allArtifactsIdentical=true`, `noNewRegressions=true`; stdout byte-identical for all check/emit projects, 0 added/removed/changed at the same position | `dawn11/comparisons/r6-check-emit-vs-dawn10-v3-full.json` |
| Direct Go audit of r6 emit artifacts | **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/changed vs dawn10, 0 regressions | `dawn11/audits/r6-artifacts-direct-go-v2.json` |

The full serial suite adds two Facts to dawn10's 4,160 (4,162 total). The r6 comparison
uses the full-stdout v3 per-position report and real artifact SHA-256 maps; the earlier
strict v2 report with capped `extra` entries is retained only as a diagnostic and was
not used to establish no-new-regressions.

## Supplementary records: cli9 formal CLI performance FAIL

The read-only report `../tscs/artifacts/plan-b/cli9/report.md` (SHA-256
`57F52BFE5DFFB1588F0714D895928F4129FD17D060A98862E1CFB6652A54F1CD`)
records an independent formal CLI non-regression experiment on the Intel 3800X host:

- Inputs: dawn3 AOT (`681BD0E1…52C6E`) baseline vs dawn9 AOT (`93B06B6D…88C2`)
  candidate; unchanged `cliPrecise` protocol, 9+155 samples per direction, four workloads
  (`version`, `medium`, `declarations`, `huge-file`), bootstrap 100000/20261228, no
  pooling and no retry.
- Verdict: **FAIL** (`structural=0`, `noise=0`, `divergence=0`, `point=1`, `ci=2`;
  121/124 checks passed).
- `huge-file` folded ratio **1.045313** (+4.5313%), 95% CI
  **[1.034614, 1.053153]**, exceeding the 1.02 threshold at point and CI upper bound;
  forward +4.7133%, reverse +4.3495%, direction divergence 0.3486%.
- `compile3` ratio **1.016415**, 95% CI **[1.011893, 1.020771]**; point estimate passes
  1.02, but the CI upper bound exceeds 1.02 by 0.000771 and is recorded as a `ci` failure.
- `version`, `medium`, `declarations`, and `overall4` pass; 1,316 main pairs are
  structurally equivalent, maximum NoiseControl p95 relative is 13.4389% ≤ 20%, and
  maximum bidirectional divergence is 0.669496% ≤ 5%.

The cli9 failure is retained as-is. Its dawn3-vs-dawn9 scope does not isolate a specific
dawn4–dawn9 commit, does not cover dawn10/dawn11, and was not retried or profiled here.
Dawn11 therefore makes no performance claim.

## Closing record: final cli11 FAIL and exploratory localization

Reviewed the read-only closing reports `../tscs/artifacts/plan-b/cli11/report.md`,
`../tscs/artifacts/plan-b/bisect8/report.md`, and
`../tscs/artifacts/plan-b/fastTest/report.md`. No build, test, profiling, retry, or
sample pooling was performed for this record.

**Final formal cli11 result: FAIL** (dawn3 baseline vs dawn11 candidate; frozen
`cliPrecise`/cli9 protocol, 9+155 pairs per direction, bootstrap 100000/seed 20261228):
`structural=0`, `noise=0`, `divergence=0`, `point=1`, `ci=3` (120/124 checks). The
threshold applies to both the folded ratio point estimate and its 95% CI upper bound:

| Metric | Folded ratio | 95% CI | Threshold | Point / CI |
| --- | ---: | --- | ---: | --- |
| version | 1.003085 | [0.997238, 1.010501] | 1.05 | PASS / PASS |
| medium | 1.003471 | [0.999117, 1.007366] | 1.02 | PASS / PASS |
| declarations | 1.018081 | [1.012834, 1.026156] | 1.02 | PASS / FAIL |
| huge-file | 1.038127 | [1.022287, 1.050926] | 1.02 | FAIL / FAIL |
| compile3 | 1.019794 | [1.014192, 1.024962] | 1.02 | PASS / FAIL |
| overall4 | 1.015591 | [1.011070, 1.020090] | 1.05 | PASS / PASS |

All 1,316 main pairs were equivalent; maximum NoiseControl raw p95 relative was
12.8523% (<=20%), maximum bidirectional divergence was 1.6911% (<=5%), and all residual
checks were 0. This is a performance-gate failure only: dawn11 correctness acceptance
remains **4,162/4,162** full serial xUnit, **105/105** and **949/949** per-case
projections identical to dawn10, r6 `noNewRegressions=true`, and **922/922** r6 artifacts
byte-identical to Go. No performance claim follows.

Localization remains undetermined. `bisect8` found no clear single-version step on
`huge-file`: its pre-registered dawn3-to-dawnN paired-median ratios [95% CI] were dawn4
1.0013 [0.9824, 1.0503], dawn5 1.0141 [0.9833, 1.0404], dawn6 1.0239 [0.9880, 1.0881],
dawn7 1.0193 [0.9761, 1.0598], dawn8 1.0198 [0.9703, 1.0517], and dawn9
1.0239 [1.0010, 1.0550]. Only dawn9's CI excluded 1; the dawn8-vs-dawn7 step was +0.05%,
and the cli8-style dawn8 raw median ratio was 1.0484 [0.9845, 1.0810]. No slowdown is
attributed to a specific commit.

`fastGuard` is exploratory only and was **not merged**. `fastTest` reports a diagnostic
protocol PASS (124/124) for dawn9 baseline vs fastGuard candidate, but fastGuard had
targeted 34/34 verification only and no full xUnit run; it is neither a formal gate nor
a benefit claim. Folded ratios [95% CI] were version 0.996198 [0.990967, 1.003424]
(threshold 1.05), medium 1.000607 [0.998028, 1.003819] (1.02), declarations 1.003290
[0.998988, 1.010608] (1.02), huge-file 0.979866 [0.967487, 0.987854] (1.02), compile3
0.994532 [0.990109, 0.998529] (1.02), and overall4 0.994948 [0.991482, 0.998586]
(1.05). No samples were pooled or retried.

## Boundaries and evidence map

Retained boundaries are unchanged from dawn10: frozen 105 28 fail / 16 skip; official 949
70 fail / 130 skip and the five legacy complete-stdout differences; r6 Vue 54 and Hono
67 residual candidate diagnostics; typeNeg 15 inherited non-Go-exact groups; matrix
legacy `file-order` and the unchanged emit-check probe differences. All prior semantics,
tests, and unpinned artifacts were preserved.

Evidence root: `artifacts/plan-b/dawn11/`. Authoritative per-item evidence is under
`item-cycleKey/`; combined evidence is under `build/`, `test-results/`, `publish/`,
`probes/`, `blind-13x6/`, `official949/`, `r6-check-default/`, `r6-emit-default/`,
`comparisons/`, `audits/`, and `logs/`; reusable scripts, full inputs, and pins are under
`scripts/` and `inputs/` with `scripts/USAGE.md` updated for dawn11/dawn10. The single
round log is `logs/run-round-gates.log` with exit 0 in
`logs/run-round-gates.exit.txt`. No sibling tree was modified, no old evidence was
overwritten, and `git diff --check` passes.
