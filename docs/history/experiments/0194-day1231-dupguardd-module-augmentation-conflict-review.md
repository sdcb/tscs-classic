# Experiment 0194: day1231 dupGuardD review remediation for module-augmentation type-alias conflicts

Date: 2026-12-31 (Asia/Shanghai), day1231 / dupGuardD
- Migration note: migrated from read-only sibling `d31-dupDayD`; renumbered 0187→0194 and upstream 0186→0193. Only this final TS2300 module-augmentation increment plus its dedicated regression file containing 7 Facts and 1 two-line Theory (9 test cases) are integrated; blindPairD code/tests already integrated on day9 are not repeated.

- Status: **Accepted remediation; independently verified review fixes; uncommitted.** This
  continues the uncommitted 0193 draft on day8 `6c74fe1` (including the exact three-source and
  two-test `blindPairD` overlay). The 0193 experiment record and all initial-draft evidence under
  `artifacts/night/dupDayD/` remain unchanged. New independent evidence is under
  `artifacts/night/dupGuardD/` with separate `inputs/`, `baselines/`, `outputs/`, `reports/`, `logs/`,
  `smokes/` and `runs/r6/` paths.
- Provenance: pinned `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen manifest
  `E382683F453E33A14099264E21AFCF3270F1B6249855741FBAAF944C4D0D1ADB` and selection lock
  `D71DA89D41575AE378123353E9DF12621ACF73B439EBB57679F3A8A96F7853CC`. Candidate
  framework-dependent `tscs.exe` SHA-256
  `34B26A2838CC502F4E4317EB49D9F3B5DE34367B5E14C255CA55421355A4350B`; remediated
  `TypeScriptCS.Core.dll` SHA-256
  `905C7B9E1F4B66E5207914E6AF799E72F6BEF5F88CDEA4CBF642D0567317D2F2`.

## Review findings reproduced before editing

Two independent review counterexamples were first run against fixed Go and the unmodified
0193 candidate:

1. **Direct-interface conflict must keep the original target export.** With
   `export interface Row2 { x: string }`, an augmentation `type Row2 = { y: number }`, and
   downstream `const value = r.x`, fixed Go reports only the two TS2300 duplicates and leaves
   `r.x` valid. The 0193 candidate additionally emitted `main.ts TS2339` because it replaced
   the direct interface target with the augmentation alias.
2. **A merged direct interface reports every target declaration.** With two direct
   `export interface Row2` declarations in `index.d.ts`, fixed Go reports three TS2300
   diagnostics: `a.d.ts(3,8)`, `index.d.ts(1,18)` and `index.d.ts(2,18)`. The 0193 candidate
   reported only the first target position.

Five frozen probes under `artifacts/night/dupGuardD/inputs/cases/` also cover named reexport,
local export and `export *` alias shapes: all three continue to expose the augmentation source
alias after a conflict (downstream `Row2<string>` has no extra diagnostic), matching Go. Pre-fix
candidate evidence is retained in `outputs/candidate-pre/` and `reports/probe-audit-pre.json`
(SHA-256 `888634C817CB5716DE3F660FAEA651A2E45A18C932D24D65DA267E296C3EB78F`): **3/5** probes
matched Go, with exactly the two review cases mismatching. Post-fix evidence is in
`outputs/candidate-post/` and `reports/probe-audit-post.json` (SHA-256
`E48EB11E68866A8750F21B162F8F02CA13DE30FDC31A222C5B644E6E4384B94A`): **5/5** LF-normalized
stdout and exit-code matches.

## Remediation

The fix stays limited to the 0193 type-alias augmentation path in
`src/TypeScriptCS.Core/Semantic/ModuleBinder.cs`:

- `ShouldReplaceAugmentedConflictTarget` now mirrors the two Go `mergeSymbol` branches. A
  directly declared non-alias target (for example an `export interface`) fails the initial
  exclusion check, reports the conflict and remains the exported symbol. Existing alias
  exports (direct imported alias, local export specifier or named reexport specifier) resolve
  before the exclusion check and return the augmentation source on conflict; the
  `export *` path likewise adds the augmentation export directly after reporting against the
  resolved target.
- `GetAugmentedExportConflictLocations` now yields every declaration of a target symbol,
  including all merged `InterfaceSymbol.AllDeclarations`, all `EnumSymbol` declarations, and a
  class plus its merged interfaces, while alias-specifier and export-star paths remain
  anchored to the same Go spans.

Source comments preserve provenance to pinned `internal/checker/checker.go`
`mergeModuleAugmentation`, `mergeSymbol`, `getExcludedSymbolFlags` and
`reportMergeSymbolError`.

## Regression coverage and original directed gate

`TypeAliasModuleAugmentationRegressionTests.cs` (SHA-256
`8ADCCCBDC86C8C446813A7106AACF1624C9058AAC9430BFFBBA7738117FDD723`) retains all five 0193
Facts and adds:

- direct interface conflict preserving the original target for downstream property use;
- merged direct interface target reporting every declaration;
- an `export *` / local-export theory confirming augmentation source still wins where Go
  returns the source.

The original targeted filter (expanded new class, existing `ModuleAugmentationWaveTests`, and
the two `blindPairD` overlay test classes) passed **28/28** after an offline single-node Release
build with `-m:1 -nr:false` and 0 warnings / 0 errors.

## Blind105 and host smokes

- Fresh post-remediation blind105: **74 pass / 15 fail / 16 skip** (105 total), results
  SHA-256 `5C7002FB8E8992188B540CAF81EA1374364A7DED3D65C6A23CD37CF2980F5C67`, raw stdout exact
  Go **81/89** executed with 8 executed mismatches, 0 missing and 16 double-missing skips.
- Compared case-by-case with the preserved 0193 post results, **0 cases changed**; the target
  `mergeSymbolReexportedTypeAliasInstantiation` remains pass with exact Go diagnostics, and all
  104 other cases retain identical status/stdout. Audit: `reports/blind105-vs-draft-audit.json`
  SHA-256 `598C0DDA053998FC0F2101F9C4050F7E118C95C2296A02DEAA9D4B7E4AB5B2B0`.
- Complete host smokes (`tools/Lsp/test-lsp-smoke.ps1 -Configuration Release -NoBuild` and
  `tools/Watch/test-watch-smoke.ps1`) both passed with exit 0 and required markers; summary
  `smokes/summary.json` SHA-256 `76F43EBE84DA4D66DF3047719530B49627767744745DCD0D0C97D20885E8160A`.

## R6 check/emit and 922-byte comparison

R6 was rerun serially in the independent `dupGuardD` root through the tracked protocol
functions, with the candidate prebuilt under single-node MSBuild. Check and emit each produced
candidate diagnostics **Vue 41 / Hono 40 / routing-controllers 0 / ts-essentials 0** (oracle 0
for all four), matching empty stderr, no timeout/memory-limit flags and
`binaryUnchangedDuringRun=true`. Relative to night14 there were **0 added diagnostic lines** and
the existing removals only (Vue 1, Hono 5 per variant). Emit produced **922/922** artifacts
(**461 JS + 461 maps**: Vue 248, Hono 314, routing-controllers 214, ts-essentials 146), all
byte-identical by SHA-256 to fresh Go output and the read-only night14 baseline.

Check summary SHA-256 `84348DF036682F1F356101C85F8EAB95ED2E292685F344A88A8630CF04856BE0`;
emit summary SHA-256 `0FDC206DC0C6E3C7BA3A66448E0D0EF0A4C484F48E47277FFA3E2EB63E212592`;
R6 audit SHA-256 `46E5B6F30E9284232ADA8E2D3FFCAFFA6E43903393BB0C76DFBF151B24161DDE`
(`allGood=true`).

## Remaining boundaries

- The pre-existing broader `augment-other-kinds` gap (class / enum / function / const newly
  declared in module augmentations) remains outside this fix.
- Blind105 still has 15 failures / 16 skips; R6 retains known Vue/Hono diagnostic residuals.
- No full xUnit, official949, TypeNeg, observer or LSP behavioral suite was run beyond the
  complete host smoke; no performance claim is made. No commit, push, release, version/tag,
  deployment, network, subagent, goal, cleanup or old-evidence modification occurred.
  `git diff --check` is clean.
