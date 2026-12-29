# Experiment 0041: Setter-only intersection spread integration

Date: 2026-12-29 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `127633d97826b7a92865dc7e93267d6ede13bb43` (Experiment 0040
  documentation; product base `295b722647b38b1fa5248ed32da8bd3ed0fa0d78`).
- Candidate source/test commit: `183f64198639e12bde4ed7f20c5627c65d77aa27`
  (`fix: merge intersection spread properties before setter normalization`).
- Status: **ACCEPTED**. Relative to `295b722`, frozen 105 and official 949 are
  unchanged, r6 extended four-project results are byte-identical with 0 added
  diagnostics, and only intended setter-intersection improvements appear in the
  direct probes. No performance claim is made.

## Ported change

The uncommitted `src`/`tests` delta in the read-only sibling checkpoint
`../tscs-wt-spread-both-20261229` (`fix/spread-both-20261229`, based on
`4b00ba4`) was ported with `apply_patch` onto `295b722`, preserving all safe1
heritage changes. No sibling file was edited and no `git add` was run there.

- **New `src/TypeScriptCS.Core/Semantic/SpreadPropertyCollector.cs`** (451
  lines, SHA-256 `633BEF83D56EBE198DA65049BC650FD3ACC64B7B492B13468F165E0E3EF6CEB9`):
  collects spreadable properties in pinned-Go merge-before-normalize order.
  Intersection members are flattened, deduplicated, and resolved through the
  union/intersection property resolver; setter-only normalization is applied
  only after the merged property is known; merged properties are ordered by the
  first contributor's declaration file/position with a property-name fallback.
  Provenance comments cite pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (`getSpreadType`,
  `getSpreadSymbol`, `getPropertiesOfUnionOrIntersectionType`,
  `getUnionOrIntersectionProperty`, `isSpreadableProperty`, and
  `compareSymbolsWorker`).
- **`src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`** (SHA-256
  `53EABBF387030F55030956577B33FB9A53CB9FF5D723CC7AED49CDA8C398776C`):
  `TryCollectPureObjectSpreadProperties` and `CollectObjectSpreadProperties`
  route through `SpreadPropertyCollector`; the local
  `NormalizeSetonlySpreadProperty` helper is removed.
- **`src/TypeScriptCS.Core/Semantic/TypeResolver.cs`** (SHA-256
  `8E8DF718752234600D18DE7E925187502ACB01E18B489919E1EEA4709E4C0148`):
  `TryCollectSimpleObjectSpreadProperties` uses `SpreadPropertyCollector` with
  `UnionOrIntersectionPropertyResolver ?? _defaultUnionOrIntersectionPropertyResolver`.
  The diff against `295b722` is only this 50-line spread hunk; all heritage
  changes remain intact (heritage targeted tests 18/18).
- **`tests/TypeScriptCS.Tests/OptionalPropertyReadAndPresenceRegressionTests.cs`**
  (SHA-256 `8CB0D3EDBA0FF3AAE570842937845B888EEC1BB5DCC3D1F5137CADB5B25C643E`):
  adds three Facts (111 lines):
  `SetonlyAccessorIntersectionSpreadMergesPropertiesBeforeNormalization`,
  `SetonlyAccessorIntersectionSpreadInSimpleReturnInferenceUsesMergedGetterType`,
  and `IntersectionSpreadOrdersMergedPropertiesByFirstDeclaration`.

The three modified files are byte-identical to the sibling source delta; the
new file was verified identical after removing one trailing blank line. All
four files were committed unchanged after the pre-commit full serial gate
(source hashes before/after commit match, `allSourceHashesEqual=true`).

## Verification

- **Release solution build:** exit 0, **0 warnings / 0 errors**, 59.369 s,
  single node (`-m:1`) with node reuse and shared compilation disabled.
- **Targeted xUnit (Release, `--no-build`, serial runsettings, 0 failed / 0
  skipped):** setter suite **12/12** (includes the original `4b00ba4` setter
  counterexample `SetonlyAccessorSpreadUsesUndefinedReadTypeWhileDirectAccessUsesSetterType`
  plus all three new Facts); spread-related cohort **56/56**; heritage **18/18**;
  safe1 ported regression cohort **98/98**.
- **Single full serial xUnit (one run this round, `-m:1`,
  `MSBUILDDISABLENODEREUSE=1`, `UseSharedCompilation=false`,
  `--disable-build-servers`, `eng/xunit.serial.runsettings`, `--no-build`):**
  **3,893 total / 3,893 executed / 3,893 passed / 0 failed / 0 skipped**
  (197.742 s), outcome Completed. This is safe1's 3,890 plus exactly the 3 new
  Facts. TRX SHA-256
  `15D74A980A3C188DBBE98756981D4FC580065655F637F9DAA7B175879C599B51`.
- **Native AOT:** exit 0; `tscs.exe` 17,381,888 B, SHA-256
  `50323B2768069557332D396F9C030A5E8532EF586E634DCD38ECEB30E17B5137`,
  `Version 0.4.0`.
- **Direct three-way probes** (pinned Go `28FF1FEF…36E5`, safe1 `295b722` AOT,
  candidate AOT; `-p tsconfig.json --noEmit --pretty false`, `strict: true`,
  `target: esnext`, `noErrorTruncation: true`):
  - `original-setter`: Go, `295b722`, and candidate all exit 2 with byte-identical
    normalized output — `(2,34) TS2783`, `(9,1) TS2322`, `(11,1) TS2322`.
  - `setter-intersection`: Go and candidate match with 3 diagnostics at
    `(56,7)`, `(57,7)`, `(58,7)`; `295b722` emitted 5.
  - `intersection-order`: Go and candidate match with the two `TS2741` messages
    in first-declaration order; `295b722` differed.
  - `intersection-simple-return`: Go and candidate match with 2 `TS2322` lines;
    `295b722` emitted 3.
  - All 4/4 candidate probes match Go exactly; no probe regresses against Go or
    the `295b722` setter behavior.
- **Frozen 105 (`blind-13x6`):** 105 configurations, 89 executed, **60 pass / 29
  fail / 16 skip**, `environmentAccessDeniedCount=0`. Against `295b722`: **0
  changed, 0 status changes, 0 candidate changes, 0 oracle changes (105/105
  identical)**. Against frozen `0fb1fd4` it retains the same three safe1 changes
  ( `privatenamesnodelete` fail→pass and the two candidate-vs-oracle gap
  closures; 0 regressions, oracle 105/105 unchanged). One
  `silentCandidateVsOracle` (conditional target excluded by 0040) and four
  `silentBothVsBaseline` remain as before.
- **Official 949 replay:** ten suites, all exit 0, `infraOk=true`,
  `inputsUnchanged=true`; totals **748 pass / 71 fail / 130 skip** (curated
  178/28/3; heldout-v1 49/3/12; v2 49/5/27; v3 53/3/20; v4 57/6/21; v5 47/8/5;
  v6 54/3/3; v7 91/8/16; v8 81/5/9; v9 89/2/14). Per-suite comparison against
  safe1 `295b722` is **0 changed across all 949 configurations**, 0 status
  changes, 0 oracle changes.
- **r6:** default 90 s run: Hono **78** (exit 2), routing-controllers **0**
  (exit 0/pass), ts-essentials **0** (exit 0/pass); Vue exceeded the 90 s
  threshold and was terminated (`exit=1`, 0 diagnostics, `timedOut=true`). Vue
  240 s extension completed in 95,385.3 ms with **123 diagnostics, exit 2, no
  timeout**. Extended four-project comparison against `295b722` (safe1): Vue
  123, Hono 78, routing-controllers 0, ts-essentials 0; **0 added / 0 removed
  diagnostics, stdout byte-identical, inputs identical, exact baseline identity
  for all four projects** (`allProjectsNoAddedDiagnostics=true`,
  `allProjectsExactBaselineIdentity=true`, `allProjectsCompleted=true`).
- **Acceptance:** no new regression relative to `295b722` on any gate; the only
  differences are the three new passing tests and strict improvements in the
  new setter-intersection probes. Candidate accepted as `183f641`.

## Retained tooling attempts and actual errors

- AOT attempt 1: `link.exe` missing from default PATH → MSB3073, exit 9009,
  retained under `artifacts/plan-b/night1/build/aot-attempt1-missing-link/`.
- AOT attempt 2: `vcvars64.bat` under the 6,779-character host PATH failed with
  `The input line is too long` (exit 255); logs retained under
  `artifacts/plan-b/night1/build/aot-attempt2-vcvars-exit255/`. The successful
  build loaded VS 18 `vcvars64.bat` with a temporarily trimmed PATH and found
  `MSVC 14.52.37025\bin\Hostx64\x64\link.exe`.
- Frozen-105 attempt 1: Release solution build replaced the local ignored
  conformance runner (`70DC4B7D…07F7`), so the script's frozen runner-hash guard
  rejected it; logs retained as
  `artifacts/plan-b/night1/logs/blind-attempt1-runner-hash-mismatch.*`. The
  main-tree frozen runner `A31959A0…8A5F` was copied read-only into the local
  ignored build path and the guard passed.
- Frozen-105 attempt 2: `eng/conformance.ps1` exited 2 because the pre-commit
  worktree was dirty; logs retained as
  `artifacts/plan-b/night1/logs/blind-attempt2-engine-dirty.*` and
  `artifacts/plan-b/night1/blind-13x6-attempt2-engine-dirty/`. The final run
  used clean HEAD `183f641` with `inputsUnchanged=true`.
- r6 default Vue timeout is retained in
  `artifacts/plan-b/night1/comparisons/r6-vs-295b722-default-raw.json`
  (`allProjectsCompleted=false` due to the default 90 s timeout); the extended
  report is `r6-vs-295b722-extended.json`.

## Evidence map

- Full report, commands, and retained attempts:
  `artifacts/plan-b/night1/README.md`.
- Starting state, built-vs-committed source hashes, candidate commit:
  `artifacts/plan-b/night1/starting-state/`.
- Builds/AOT: `artifacts/plan-b/night1/build/{solution,aot,aot-attempt1-missing-link,aot-attempt2-vcvars-exit255}/`
  and `artifacts/plan-b/night1/publish/win-x64-aot-setter-intersection/`.
- Targeted and full xUnit: `artifacts/plan-b/night1/test-results/{targeted-setter,targeted-spread-related,targeted-heritage,targeted-ports,full-serial}/`.
- Probes: `artifacts/plan-b/night1/inputs/` and `artifacts/plan-b/night1/probes/summary.json`.
- Frozen 105: `artifacts/plan-b/night1/blind-13x6/` and
  `comparisons/blind-vs-295b722.json` (plus `blind-vs-0fb1fd4.json`).
- Official 949: `artifacts/plan-b/night1/official949/` and
  `comparisons/official949-*-vs-295b722.json`,
  `comparisons/official949-summary-vs-295b722.json`.
- r6: `artifacts/plan-b/night1/r6-check-default/`,
  `artifacts/plan-b/night1/r6-check-vue-240s/`,
  `comparisons/r6-vs-295b722-extended.json`,
  `comparisons/r6-vs-295b722-default-raw.json`.
- Reusable scripts and command logs: `artifacts/plan-b/night1/scripts/` and
  `artifacts/plan-b/night1/logs/`.

## Reusable commands

```powershell
# Fresh clean-tree gates and comparisons (use fresh output paths; old evidence is read-only)
& pwsh -NoLogo -NoProfile -File artifacts\plan-b\night1\scripts\run-blind-13x6.ps1 `
  -Candidate <candidate-tscs.exe> -OutputDirectory artifacts\plan-b\night1-rerun\blind-13x6 `
  -Oracle C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe `
  -Upstream C:\Users\sdfly\source\repos\typescript-go `
  -Manifest C:\Users\sdfly\source\repos\tscs\artifacts\coverage-blind-20261229-13x6\manifest.json `
  -LockFile C:\Users\sdfly\source\repos\tscs\artifacts\coverage-blind-20261229-13x6\selection-lock.json `
  -PerCaseTimeoutMs 15000 -EngineTimeoutSeconds 1200 -OuterTimeoutSeconds 1260

& pwsh -NoLogo -NoProfile -File artifacts\plan-b\night1\scripts\run-official949.ps1 `
  -Candidate <candidate-tscs.exe> -OutputRoot artifacts\plan-b\night1-rerun\official949 `
  -Oracle C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe `
  -Upstream C:\Users\sdfly\source\repos\typescript-go `
  -HeldoutV9Manifest C:\Users\sdfly\source\repos\tscs\artifacts\conformance\exploratory-heldout-v9.json

& pwsh -NoLogo -NoProfile -File artifacts\plan-b\night1\scripts\run-r6-check.ps1 `
  -Candidate <candidate-tscs.exe> -OutputDirectory artifacts\plan-b\night1-rerun\r6-default `
  -Oracle C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe `
  -ProjectRoot C:\Users\sdfly\scratch\tscs-real-projects-20261225-r6 `
  -Upstream C:\Users\sdfly\source\repos\typescript-go

& pwsh -NoLogo -NoProfile -File artifacts\plan-b\night1\scripts\run-r6-check.ps1 `
  -Candidate <candidate-tscs.exe> -OutputDirectory artifacts\plan-b\night1-rerun\r6-vue-240s `
  -Oracle C:\Users\sdfly\source\repos\tscs\artifacts\tools\tsgo.exe `
  -ProjectRoot C:\Users\sdfly\scratch\tscs-real-projects-20261225-r6 `
  -Upstream C:\Users\sdfly\source\repos\typescript-go -TimeoutSeconds 240 -Filter vue

& pwsh -NoLogo -NoProfile -File artifacts\plan-b\night1\scripts\compare-results.ps1 `
  -CurrentResults <current-results.json> -BaselineResults <baseline-results.json> -OutputPath <out.json>
```

Full build/targeted/full-serial/AOT/probe/comparison commands and AOT VS-env
instructions are preserved verbatim in `artifacts/plan-b/night1/README.md`.

## Boundaries and files

- Committed source/test files (`183f641`):
  `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`,
  `src/TypeScriptCS.Core/Semantic/SpreadPropertyCollector.cs`,
  `src/TypeScriptCS.Core/Semantic/TypeResolver.cs`,
  `tests/TypeScriptCS.Tests/OptionalPropertyReadAndPresenceRegressionTests.cs`.
- This documentation commit adds
  `docs/history/experiments/0041-setter-intersection-spread-integration.md` and
  updates `docs/history/index.md`.
- Retained boundaries: frozen 105 remains 29 fail / 16 skip (including the
  conditional target excluded by 0040 and existing `subtypingwithstringindexer3`
  oracle-baseline discrepancy); official 949 remains 71 fail / 130 skip; r6
  Hono remains 78 and Vue 123 diagnostics vs oracle 0; r6 default 90 s Vue timing
  is a host-speed boundary (240 s extension completes). No old baseline, oracle,
  sibling worktree, or old evidence was modified; no artifacts were staged or
  committed; no push, release, remote access, or performance sampling occurred.
