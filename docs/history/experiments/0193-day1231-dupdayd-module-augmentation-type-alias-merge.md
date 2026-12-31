# Experiment 0193: day1231 dupDayD module-augmentation type-alias merge

Date: 2026-12-31 (Asia/Shanghai), day1231 / dupDayD
- Migration note: migrated from read-only sibling `d31-dupDayD`; renumbered 0186→0193. Initial stage evidence is retained; final integrated TS2300 source/tests follow the review-remediated tree in 0194.

- Status: **Accepted independent local candidate; intentionally uncommitted.** Based on
  clean day8 `6c74fe1`, this tree overlays exactly the three source files and two regression
  tests from read-only sibling `d31-blindPairD`, then adds one narrow reversible fix in
  `src/TypeScriptCS.Core/Semantic/ModuleBinder.cs` and one permanent five-Fact regression file.
  The earlier three-file/two-test overlay was not modified to accommodate the new
  investigation.
- Provenance: pinned `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen manifest
  `E382683F453E33A14099264E21AFCF3270F1B6249855741FBAAF944C4D0D1ADB` and selection lock
  `D71DA89D41575AE378123353E9DF12621ACF73B439EBB57679F3A8A96F7853CC`. Candidate
  framework-dependent `tscs.exe` SHA-256
  `34B26A2838CC502F4E4317EB49D9F3B5DE34367B5E14C255CA55421355A4350B`, `TypeScriptCS.Core.dll`
  `134BA3A0C427086519273E405506C0503BF1F4E0D1642BF14110CD8A2CFE086A`.
- Evidence layout: independent inputs, Go baselines, pre/post candidate outputs, R6 runs,
  reports and scripts are separated under `artifacts/night/dupDayD/` (`inputs/`, `baselines/`,
  `outputs/`, `runs/r6/`, `reports/`, `scripts/`). No prior evidence was edited or deleted.

## Go root cause and legal-merge boundary

The pinned Go checker's `mergeModuleAugmentation` merges exported augmentation symbols into
the target module through `mergeSymbol` / `mergeSymbolTable`. For the target 105 shape,
`index.d.ts` contributes a named `export type {Row2}` alias while the augmentation contributes
`type Row2<T>`. Go resolves the existing alias target to the `interface Row2` in `common.d.ts`
before testing `getExcludedSymbolFlags(TypeAlias)`; `TypeAliasExcludes` contains `Type`, and
`Interface` intersects it. `reportMergeSymbolError` therefore emits TS2300 on the augmentation
alias (`a.d.ts(3,8)`) and the reexport specifier (`index.d.ts(1,14)`), then returns the source
symbol as the merged export.

The same compatibility check defines the legal negatives confirmed against fixed Go:

- A value-only reexported `const` resolves to no type-space flags, so an augmentation
  `type value = string` legally merges with the value export; both value and type uses remain
  valid with zero diagnostics.
- An augmentation `interface` merging into a reexported interface remains legal and keeps
  existing merging behavior.
- A fresh augmentation type alias can be exported and can reference another alias declared in
  the same augmentation private scope.
- A type-space collision reports both declarations: direct interface, local export alias,
  named reexport alias (including `Foo as Bar`, anchored on the exported name), and `export *`
  (anchored on the resolved target declaration) all match Go locations and TS2300 text.

## Local implementation

`ModuleBinder.MergeAugmentedModule` previously skipped `TypeAliasDeclarationSyntax` entirely,
which caused the residual candidate errors `TS2305` for `C` and two `TS2315` diagnostics for
non-generic `Row2`, while suppressing the two Go TS2300 diagnostics. The patch:

- binds exported augmentation type aliases into the target module's type table/export binding
  and registers the declaration in the existing private augmentation namespace scope;
- resolves an existing export through `ResolveExportCore`, canonicalizes import aliases with
  `ResolveCanonicalExportTypeSymbol`, and tests the existing `TypeAlias` exclusion mask through
  `SymbolFlagsAdapter.GetExcludedSymbolFlags`;
- preserves an existing value-only binding when the merge is legal, while reporting the
  appropriate merge diagnostic (TS2300, or TS2567 for an enum target) at both real declaration
  origins when incompatible, then retaining the source alias as Go does;
- leaves class/enum/function/variable declaration binding in module augmentations untouched;
  that broader pre-existing gap remains explicitly out of this patch.

Source comments retain provenance to pinned `internal/checker/checker.go`
`mergeModuleAugmentation` / `mergeSymbol` / `getExcludedSymbolFlags`.

## Permanent and targeted validation

Added `TypeAliasModuleAugmentationRegressionTests.cs` (SHA-256
`096A79BA2DC962080C407ED60C9C2CF4ACC29BCAB998927238F7E9860FB3F5BE`) with five active Facts:

1. augmentation type aliases export and resolve within augmentation scope;
2. the exact 105 reexported-interface/type-alias shape reports both TS2300 positions;
3. a direct interface collision reports both TS2300 positions;
4. an `export *` interface collision anchors the second diagnostic on the resolved target;
5. value-only reexport plus augmentation type alias legally merges and compiles.

Directed tests passed **24/24** (five new Facts, existing `ModuleAugmentationWaveTests`, four
`BlindNextD1231RegressionTests` Facts and five `BlindEndD1231RegressionTests` Facts), single-node
offline Release build with 0 warnings / 0 errors. The twelve frozen Go probes achieved **11/12**
LF-normalized exact stdout+exit matches; the sole mismatch is pre-existing broader gap
`augment-other-kinds` (augmentation `class` / `enum` / `function` / `const` are still not bound;
Go exits 0, candidate reports TS2305 for `K`/`E`/`f`/`v`). Probe audit: `reports/probe-audit.json`
SHA-256 `2EB6081D3068DADA61FDA45D8D0236788581D9A9860182E01CCA3E974D4382DC`.

## Blind105 pre/post per-case result

An independent pre-patch 105 run and post-patch 105 run used the same frozen manifest,
selection lock, oracle, runner and a fresh output root for each:

- pre: **73 pass / 16 fail / 16 skip**, results SHA-256
  `1F91BF5439F2B1E646C1267EC0BD08134423EAE9084ACBB907EBDE016CCC9BF5`;
- post: **74 pass / 15 fail / 16 skip**, results SHA-256
  `6AE0061F7A6A53B7E6DDBC999633B5B06A48D92BC39371B2DA2CE91358B3B769`;
- post executed raw stdout exact Go: **81/89**, 8 executed mismatches, 0 one-sided/missing,
  16 double-missing skips, 105 total;
- exactly **one case changed**:
  `blind13x6/module-resolution/mergesymbolreexportedtypealiasinstantiation-1190f497`
  moved fail -> pass, candidate codes `2305,2315,2315` -> `2300,2300`, exit code 2 matched
  Go, and raw stdout matched Go exactly (both TS2300 diagnostics at the expected columns).
  The other 104 cases had identical status and candidate/oracle stdout projections.

Pre/post audit: `reports/blind105-pre-post-audit.json` SHA-256
`4890AFB70DBCB86817FCEE4D4BA45A7E3E8046504C60C270ECBD409951037916`.

## R6 check/emit and 922-byte comparison

R6 ran serially against the prebuilt candidate through the tracked protocol functions
(automatic protocol rebuild suppressed because the candidate had already been built with
`-m:1 -nr:false`). Check and emit each had candidate diagnostics **Vue 41 / Hono 40 /
routing-controllers 0 / ts-essentials 0** (oracle 0 for all four), matching empty stderr,
consistent exits, no timeout/memory-limit flags and `binaryUnchangedDuringRun=true`. Relative
to the read-only night14 baseline there were **0 added diagnostic lines** and the expected
previous removals only (Vue 1, Hono 5 per variant).

Emit produced **922/922** artifacts (**461 JS + 461 maps**: Vue 248, Hono 314,
routing-controllers 214, ts-essentials 146). Independent SHA-256 and byte comparison found
all 922 candidate artifacts identical to fresh direct-Go output and to the read-only night14
artifact baseline. Check summary SHA-256
`2F52B6DB04FCEE9D1951B56BBF7DCB34CD6F20EC4DCDFED9FD5328F06C53CC61`; emit summary SHA-256
`2076A97ADF2BF9C07F739B4886791B00505C341502BE4B368AD6C1D39ED4A5FC`; R6 audit SHA-256
`16583BB9B3137DEB26A40A5B0E71FC84915C5DE3E40B90655E0FE4683E8559CE` (`allGood=true`).

## Boundaries and remaining work

- This is a local, reversible uncommitted patch; no commit, push, release, version/tag change,
  deployment change, network access, subagent, cross-thread message, goal, cleanup, full
  xUnit run or performance claim was made.
- The broader module-augmentation binding gap for class/enum/function/variable declarations in
  `augment-other-kinds` remains; it was deliberately not folded into this narrow fix.
- Blind105 still has 15 failures and 16 skips; R6 still has known Vue/Hono diagnostic residuals.
- No official949, TypeNeg, observer, LSP or full correctness-gate run was performed for this
  focused task; `git diff --check` is clean.
