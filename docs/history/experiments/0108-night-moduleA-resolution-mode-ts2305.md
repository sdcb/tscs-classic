# Experiment 0108: night moduleA static resolution-mode declaration member resolution (TS2305)

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night7

- Status: **Accepted; integrated as `bfcb0ea`.** This is the night7 renumbering of read-only source moduleA Experiment 0095. It threads `resolution-mode` overrides for exclusively type-only static imports/exports into the three graph resolution entry points (`ModuleGraph.AddEdge`, `Compilation.EnsureGraphModule`, `ModuleBinder.PopulateAmbientEdges`), preserving default-mode behavior for non-exclusive/inline forms.
- Source provenance: `../n31-moduleA/docs/history/experiments/0095-night-moduleA-resolution-mode-ts2305.md` and read-only evidence under `../n31-moduleA/artifacts/night/moduleA/`; prefix failures, fixed-Go 12/12 fixtures and retained non-exact negative probe remain there untouched.
- Night7 integration: exact `Compilation.cs`/`ModuleGraph.cs`/`ModuleBinder.cs` diff plus byte-identical 13-Fact `NodeNextResolutionModeMemberResolutionTests.cs` applied cleanly on top of joinedB/night6 tree. Independent targeted moduleA/related cohort **111/111**, TRX `artifacts/night/night7/runs/targeted-moduleA/trx/moduleA-targeted.trx` (SHA-256 recorded in RESULTS). Expected frozen105 **61/28/16→65/24/16**, only four Node-mode `nodeModulesImportModeDeclarationEmit1` cases fail→pass with exact Go; independent per-case audit, retained strict audit failure and combined gate are recorded in Experiment 0112. Official949 is required to remain completely identical to night6 (754/65/130, 949 stdout exact Go).
- Boundaries: no case-name special case, no official/frozen baseline edit; the exploratory wrong-mode source-spelling mismatch remains excluded from strict exact Go fixtures and was not broadened.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai)

- Worktree / branch: `C:/Users/sdfly/tscs-workspaces/n31-moduleA` on `night/n31-moduleA`, starting clean at `c771659`; final source/test/docs changes remain uncommitted.
- Fixed pins verified: Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Evidence root: `artifacts/night/moduleA/`, with separate `inputs/`, `baselines/`, `outputs/`, `logs/`, and `reports/`.
- Boundaries: no subagent, cross-thread message, goal, cleanup, deletion of existing results, push, release, version/deployment change, network access, full xUnit, or formal performance claim. Only targeted offline builds/tests were run with single-node MSBuild `-m:1 -nr:false`.

## Root cause and accepted narrow change

The pinned Go `internal/compiler/fileloader.go getModeForUsageLocation` applies a valid `resolution-mode` attribute only to exclusively type-only static import/export declarations (`internal/ast/utilities.go IsExclusivelyTypeOnlyImportOrExport`, parsed by `internal/ast/ast.go ImportAttributesNode.GetResolutionModeOverride`). `tscs` already had explicit-mode support in `ModuleResolver.Resolve`, but static module graph construction called the default-mode overload:

- `ModuleGraph.AddEdge`
- `Compilation.EnsureGraphModule`
- `ModuleBinder.PopulateAmbientEdges`

As a result, `import type` / `export type ... with { "resolution-mode": "import" }` in a CommonJS `.ts` file resolved the package `require` condition. This produced extra TS2305 diagnostics on the import/export type declarations in all four Node modes and also masked a wrong-mode missing-member diagnostic in the opposite direction.

The fix adds `ModuleGraph.GetResolutionModeForUsageLocation` and `ModuleGraph.GetResolutionModeOverride` with explicit provenance comments for those Go routines, and threads the resulting mode into all three graph resolution entry points. Invalid/absent attributes and non-exclusive forms such as `import { type X }` continue to use the containing declaration's default mode. No frozen-105 case is named or special-cased.

## Regression tests

Added `tests/TypeScriptCS.Tests/NodeNextResolutionModeMemberResolutionTests.cs` with 13 cases:

1. `TypeOnlyImportAndExportResolutionModeResolvesDeclarationMembers` (4 modes): `import type`, `export type`, and a `.d.ts` bridge re-export resolve both conditional declaration targets and their named members.
2. `NestedConditionalExportsSelectModeSpecificDeclarationFiles`: nested `types -> import/require` conditional exports select the matching `.d.ts` files.
3. `MultiFileModeSwitchingResolvesPackageScopeAndExtensionsIndependently` (4 modes): ESM/CJS package scopes and `.mts`/`.cts` files share the same project and package while resolving default and overridden modes independently.
4. `ResolutionModeDoesNotOverrideNonExclusiveTypeSpecifiersOrMissingExports` (4 modes): `import { type X }`, non-type-only `export { X }`, and ordinary missing exports still report exact Go TS2305 plus the mode-specific attribute diagnostic.

Offline Release builds of CLI, tests, and conformance tool passed with 0 warnings / 0 errors. Targeted TRX results:

- New suite: **13/13**, `outputs/xunit/node-next-resolution-mode.trx`, SHA-256 `6B967AB87E612E4278E4E969D85AB6B904479C6FFD28B8897503EE6D6636A3AD`.
- Related module cohort (new suite + HeldoutV8NodeNextRootedFixtures + ImportTypeSecondArgumentParser + ModuleOptionWave1 + PackageModuleResolver + NodeNextJsonModule): **111/111**, `outputs/xunit/module-resolution-related.trx`, SHA-256 `05688AFEB2DF9CD0FC7A5FA79302123D535E9EE53CDE0E5EFB49CA6CF1BC01F5`.

## Fixed-Go minimal fixtures and prefix evidence

Accepted fixtures under `inputs/go-cases/` were run against fixed Go and the candidate in `node16`, `node18`, `node20`, and `nodenext`:

- `positive-import-export`: import type, export type, and `.d.ts` bridge re-exports; oracle and post-fix candidate both exit 0 with empty output.
- `negative-non-exclusive`: non-exclusive inline type import/export and a missing export; oracle and post-fix candidate both exit 2 with identical five diagnostics on all four modes.
- `multifile-conditional-exports`: nested conditional exports across ESM/CJS package scopes and `.mts`/`.cts`; oracle and post-fix candidate both exit 0 with empty output.

Result: **12/12 exact** stdout + exit code, `reports/go-cases-compare.json` SHA-256 `45B83EB93ECC113B6B2FFDBC9CDE374118AA2BBB41F3C99663C252CA565D3AD3`.

Prefix evidence is preserved in `baselines/go-cases/` and `baselines/prefix-candidate/` (`reports/prefix-baseline-compare.json`, SHA-256 `F1D3AFBBE1E13D8DDAE21432067D93F1C94C4B64210F979DAFC4F56DB7670999`): before the fix, `positive-import-export` and `multifile-conditional-exports` each produced four spurious TS2305 diagnostics on all four modes instead of oracle exit 0, and `negative-member-mismatch` missed one expected TS2305.

## Affected official groups

The two official 949 groups covering NodeNext/module resolution and declaration import attributes were rerun against the night3 `r3` baseline:

- `heldout-v7`: 115 configurations, **91 pass / 8 fail / 16 skip**, 115/115 case projections unchanged.
- `heldout-v8`: 95 configurations, **81 pass / 5 fail / 9 skip**, 95/95 case projections unchanged; its four-mode `nodeModulesImportAttributesModeDeclarationEmitErrors` and `nodeModulesImportAttributesTypeModeDeclarationEmit` configurations remained pass.
- Combined: **210 configurations, 0 changed**, `reports/affected-official-groups-compare.json` SHA-256 `2D54B946C45A706AF9C7FB927B5F82365839870EF769241DA8DD808B0536FAB0`.

## Real r6 check

All four materialized r6 check projects were run serially with the candidate against the night3 `r3` baseline outputs:

- Vue: 45 diagnostics, exit 2, stdout SHA-256 `543251DA0202104A7A7F0EB0A4CB4C38736F488DB740A1278B046385166D9AAB`.
- Hono: 53 diagnostics, exit 2, stdout SHA-256 `DA16EFD438B362303AB1416C3FE7C1F70CDBBC929FF2DF9769B72EC1B20825E4`.
- routing-controllers: 0 diagnostics, exit 0.
- ts-essentials: 0 diagnostics, exit 0.

Exit code, stdout hash, stderr hash, and diagnostic count matched for **4/4** projects; `reports/r6-check-compare.json` SHA-256 `B0DFF5B1937CD5A19EA23F8DB8D3FA8751BCDCF822064C1230E9AF04730755A5`.

## Frozen 105 final independent per-case audit

The frozen 105 manifest (read from `C:/Users/sdfly/source/repos/tscs/artifacts/coverage-blind-20261229-13x6/manifest.json` by absolute path) was run once after implementation and compared case-by-case with night3 `r3`:

- Status projection: **61 pass / 28 fail / 16 skip -> 65 pass / 24 fail / 16 skip**.
- 105 configurations: **101 unchanged, 4 changed, 0 added, 0 removed, 0 regressions**.
- The four changes are exactly `nodeModulesImportModeDeclarationEmit1` under `node16`, `node18`, `node20`, and `nodenext`, each `fail -> pass`; candidate diagnostics dropped from 5 to 3 while the oracle projection stayed unchanged.
- `reports/blind105-compare.json` SHA-256 `1ABECFA6E0DD68339ACA63BE181177EE24C6A4BD81A022F3A19AA9773719E594`.

## Retained exploratory probe (not oracle-text-exact)

An earlier exploratory fixture `negative-member-mismatch` used `import type` with a wrong `resolution-mode` selecting a declaration that lacks the requested member. After the graph fix, all four modes match oracle exit code and the TS2305 code multiset (**4/4**), but exact text is **0/4**: fixed Go spells the selected declaration target path (for example `"./node_modules/pkg/import.js"`) for the two wrong-mode import-type missing-member diagnostics, while `tscs` keeps the authored specifier `"pkg"`. The fixture, prefix baseline, post-fix outputs, and non-exact probe result are preserved under `inputs/go-cases/negative-member-mismatch`, `baselines/`, `outputs/go-cases-probe/`, and `reports/go-cases-compare.json`; no diagnostic-wording behavior was broadened for this task.

## Remaining

- Frozen 105 retains 24 fail / 16 skip; no other frozen-105 behavior was changed or special-cased.
- Official 949 groups other than `heldout-v7` and `heldout-v8` were not rerun; existing official residuals remain.
- Real r6 candidate diagnostic gaps remain Vue 45 / Hono 53 relative to Go 0 / 0, unchanged byte-for-byte.
- No full xUnit, full correctness gate, integration commit, or performance claim was performed.
