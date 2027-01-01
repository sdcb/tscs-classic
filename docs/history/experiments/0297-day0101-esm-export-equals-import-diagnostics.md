# Experiment 0297: day0101 ESM export= named-import diagnostics

> Integration provenance (2027-01-01): migrated from `j03-esm` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0297. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai), tscs 0.6.0 holiday sprint / `j03-esm`.
- Status: **Accepted uncommitted candidate** on base `8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8`.
  It fixes blind `esm-modules/importnonexportedmember7` and records the rejected
  broader-default experiment and retained boundaries. No commit, push, tag, release,
  version/config change, network, subagent, cross-thread message, goal, AOT build,
  full xUnit run, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Inputs, Go baselines, managed candidate outputs, audits, and test results remain
  under separate paths in `artifacts/jan/esm/`.

## Confirmation

- The pinned Go original is
  `_submodules/TypeScript/tests/cases/compiler/importNonExportedMember7.ts`
  (`target: es2015`, `module: es2015`, `esModuleInterop: true`): `a.ts` declares
  `class Foo {}; export = Foo;`, and `b.ts` has `import { Foo } from './a';`.
- Fixed Go emits exactly `a.ts(2,1) TS1203` followed by `b.ts(1,10) TS2595`.
  The read-only frozen `p06-anchor` rc6-g2 per-case result is executed (not skipped)
  and emits only `b.ts(1,10) TS2614` from the AOT candidate.
- Relevant Go implementation points are `checkExportAssignment`,
  `getExternalModuleMember`, `errorNoModuleMemberSymbol`, `reportNonExportedMember`,
  `reportInvalidImportEqualsExportMember`, `getSymbolIfSameReference`, and
  `mergeModuleAugmentation` in pinned `internal/checker/checker.go`.

## Accepted root-cause fix

- `ModuleBinder` now records explicit `export =` ownership instead of inferring it
  from a synthetic `default` export. `ReportExportEqualsInEsModule` mirrors Go's
  `TS1203` gate for ES2015-or-later module kinds, excluding `preserve`, with the
  CommonJS/ESM file-format split and ambient-file condition.
- Named-import failure keeps the existing real-default `TS2614` suggestion rule and
  separates `export =` modules. The matching local symbol uses `TS2595` for ESM/
  preserve/Node module kinds, `TS2597` for JavaScript importers, and `TS2616`
  otherwise; different or missing names use `TS2305`.
- Local/`export =` reference comparison resolves named/default imports and namespace/
  `import = require` aliases to canonical declaration or module identities, with
  cycle guards. This matches Go when aliases with different local names resolve to
  the same declaration, and preserves `TS2305` for same-named aliases resolving to
  different declarations.
- Named re-exports now use the same invalid-import-equals diagnostic and expose the
  found-but-unknown alias binding to downstream importers, avoiding a duplicate
  downstream `TS2305` (matching the Go probe). Valid aliased re-exports stay clean.
- Module augmentation follows Go's `mergeModuleAugmentation` target check: augmenting
  a class/function `export =` module reports `TS2671` and does not merge, while
  augmenting a namespace/module `export =` target remains allowed.
- Circular export lookup now suppresses a spurious missing-member diagnostic for a
  consumer of a cyclic named re-export, while the participating alias positions keep
  their existing `TS2303` diagnostics.

## Rejected experiments and retained boundaries

- **Rejected broader `TS2614` default rule.** Treating every real default export as
  sufficient for `TS2614` matched fixed Go on the `export-default-named` and existing
  `ModuleTests` provider fixture, but changed
  `ModuleTests.ReportsMissingExportedMembersWithAliasAndLocalSuggestions` from
  `2305/2459/2460` to `2614/2614/2614`. That rejected state is preserved in
  `test-results/esm-export-equals-cohort.trx` (96/97). The change was reverted; the
  two default+named matrix probes remain recorded differences, and no existing test
  expectation was edited.
- **Rejected name-only or one-hop identity checks.** Go probes `same-target-imports`,
  `different-target-imports`, `two-namespace-aliases`, `two-import-equals-cjs`, and
  `same-default-aliases-esm` require transitive alias/namespace identity rather than
  comparing identifier text or only direct symbol objects.
- **Rejected broad alias-cycle rewrite.** `cycle-export-equals` still lacks the
  existing C# alias-cycle `TS2303` diagnostics (Go also reports duplicate positions);
  the new path only adds correct `TS1203`/`TS2595` and terminates safely. Expanding
  the general cycle graph was left out to avoid destabilizing frozen alias-cycle
  behavior.

## Verification and evidence

- Offline single-node Release restore/build (`--source` local package cache,
  `-m:1 -nr:false -p:UseSharedCompilation=false`): **0 warnings / 0 errors**.
  Final Core DLL SHA-256
  `600B385FB369393A78A8677FFE464BD8595DBADAC9F8785B386A4CD7A55DDBB8`.
- Permanent regression class `EsmExportEqualsImportRegressionTests`: **14/14**,
  0 failed, 0 skipped; TRX SHA-256
  `C026F12D8C25BDFC5E9086CD9D37024825949DB3C334E9B733440B56A66A4F6B`.
- Targeted adjacent cohort (new class plus `ModuleTests`,
  `ModuleAugmentationWaveTests`, `AliasCycleAdversarialRegressionTests`,
  `HeldoutExportEqualsMappedPropertyTests`, `ExportEqualsNamespaceTypeWaveTests`,
  `AmbientExportEqualsNamespaceMergeRegressionTests`,
  `NodeExportEqualsDefaultImportTests`, and
  `HeldoutV8VerbatimModuleSyntaxImportEqualsTests`): **97/97**, 0 failed, 0 skipped;
  TRX SHA-256
  `87DB87C35BD325CBE0A7D8F824A500EA76F5BD031D62E7621736A69A745B3875`.
- Targeted oracle matrix: **31/34** cases match fixed Go after the same CRLF-to-LF
  normalization used by the frozen harness; raw stdout logs are retained separately.
  The target case matches at `a.ts(2,1) TS1203` and `b.ts(1,10) TS2595`. The three
  retained differences are `cycle-export-equals`, `export-default-named`, and
  `moduletests-provider-default-named`; audit SHA-256
  `A0287A9DF3E92D008D9A048FC00180141401274C60D9B6E3B2A20F0CCD9967DD`.
- Evidence map under `artifacts/jan/esm/`: `inputs/`, `baselines/`,
  `candidate/run4/`, `test-results/`, `audits/boundary-run4.json`, and `scripts/`.

## Limits

- No full xUnit, AOT build, blind105/official949/TypeNeg rerun, or performance sample
  was run; aggregate gate counts and performance are not claimed.
- The pre-existing cycle-alias `TS2303` gap and the existing default+named `TS2614`
  behavior remain outside this blind-case fix.
