# Experiment 0110: vueIncB negative-query positives, NoChanges and path-accounting review fixes (isolated)

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night7

- Status: **Attempted integration `9f90c18`; isolated/withdrawn by `79e3e86` after real-checker acceptance failure — not present in final night7 product.** This is the night7 renumbering of read-only source vueInc Experiment 0086. The source record below preserves the first round, review fixes (NoChanges 0/0, repeated checker callbacks/path accounting, exact joinedB library-order guard), and source evidence under `../n31-vueInc/artifacts/night/vueIncB/`.
- Night7 exact-delta migration: only the stressA joinedB → vueIncB delta was applied (7 files + 2 new tests; `ProjectSnapshot.cs`, hostD Watch.Core/CLI, moduleA and already-integrated joinedB were preserved). Targeted cohort **93/93** passed and TRX is retained at `artifacts/night/night7/runs/targeted-vueIncB/trx/vueIncB-targeted.trx`.
- **Unresolved risk exposed by independent real-checker validation:** joinedC `semantic-local` real acceptance `artifacts/night/night7/joinedC/hono6-vue6` passed Hono **6/6** (cold/warm diagnostics, 47-library order, actual checker callbacks all consistent), but Vue **3/6** generations failed `checkerCallbacksConsistent` (diagnostics 42/42 and 36-library order were equal on all six). On fallback generations 1/2/5 (`FullRebuild / LoadedLibraryClosureChanged`), cold/expected and internal stats were 163 callbacks (project 127 + bundled 36), while the actual warm callback counter observed **177** (project 128 + bundled 49); incremental generations 0/3/4 matched. Diagnostics stayed equal, but the real Checker path was inconsistent and the existing joinedC audit failed.
- Disposition: per night7 rule, audits were not weakened and no claimed skip/diagnostic-equivalence was accepted with unexplained extra checker callbacks. vueIncB was reverted from the product in `79e3e86`; recoverable patch `artifacts/night/night7/vueIncB-recovery/0001-feat-integrate-vueIncB-ambient-unresolved-and-path-accounting.patch` SHA-256 `169317E2CBDB1F9D2B56D2842781C5367C8BCC092C2F4BCBD8E56BFCB8F1F364` and the intact failure output remain. moduleA is preserved; full night7 gate covers moduleA only.
- Boundaries: the source record's own observer results remain provenance, but they did not substitute for the required joinedC external-callback acceptance in night7. No host/joinedB file was overwritten.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai; night1231 vueIncB)

- Worktree / branch: `n31-vueInc` on `night/n31-vueInc`, continuing the uncommitted
  Experiment 0085 candidate; starting HEAD remains `d1deb05`.
- Fixed Go oracle checked read-only with `git -c safe.directory=... rev-parse HEAD`:
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/vueIncB/` with separated inputs,
  baselines and outputs. Prior `artifacts/night/vueInc/` and sibling evidence were
  preserved read-only.
- No network, subagent, cross-thread message, goal, cleanup, old-evidence rewrite,
  commit, push, release, version, deployment config, project special case, full xUnit,
  or performance claim. Builds/tests used `-m:1 -nr:false` and local NuGet cache only.

## Independent-review reproduction and fixes

1. **NoChanges path-count regression reproduced before the fix.**
   `inputs/synthetic/nochanges-min/work` (two independent acyclic files, `types: []`,
   one empty/ no-op generation) produced **19/20 FAIL** in
   `observations/review-nochanges-before-fix/outputs/summary.md` (SHA-256
   `60B688546B2B38CC1EE586E07CB06BA55267A3EC06DB8C26E59B90AED5838914`):
   `checkedModulePaths=-1 expected>=0; unexpectedCheckedModulePaths=-1 expected=0`.
   `IncrementalSemanticSession` now records genuine `0/0` when
   `activePaths.Count == 0`. The same input now passes **20/20**
   (`observations/review-nochanges-after-fix/outputs/summary.md`, SHA-256
   `6C7BB41D2DA2BA526940C83345BA1832AA4876E176DFD2667DC9CC94F7632285`) with
   `NoChanges, checkedFiles=0, skippedFiles=2, checkedModulePaths=0,
   unexpectedCheckedModulePaths=0, projectEntries=0`.
2. **Residual-cycle local reuse with repeated checker callbacks is now path-accounted.**
   `inputs/synthetic/residual-cycle-duplicate` creates a changed leaf whose transitive
   closure contains a two-module cycle with implicit function return types. The update
   observes `localReuseApplied=true, checkedFiles=3, skippedFiles=1,
   checkedModulePaths=3, projectEntries=4, unexpectedCheckedModulePaths=0` and passes
   **20/20** (`observations/review-residual-cycle-duplicate/outputs/summary.md`,
   SHA-256 `822AA84CCA0D9A9249B6082ECC0B7D8C34CBFC75C9E537306FE02A3F781BF625`).
   Observer assertions in `ObservationRunner`, `SemanticScenarioDefinitions` and
   `SemanticLocalReuseScenarioDefinitions` now require active-file coverage,
   `checkedModulePaths >= checkedFiles`, zero unexpected paths, project callback count
   `>= checkedModulePaths`, and exact total breakdown instead of one callback per file.
   Full-compile/fallback generations retain exact cold project-entry equality.
3. **joinedB library-order protection migrated exactly.**
   `IncrementalSemanticSession` now uses `!StringSequenceEqual(fullLoadedLibraries,
   previous.Result.LoadedLibraryFiles)` and fails closed with detail
   `current loaded-library sequence changed while skipped modules still query bundled
   libraries` whenever the reconstructed sequence changes while a skipped module has
   library queries. `tests/TypeScriptCS.Tests/SemanticIncrementalJoinedBRegressionTests.cs`
   is byte-identical to joinedB, SHA-256
   `D51F0B47C50924F15C2694AB62CAF6522D1255182F18A03B303A1B0853FA5955`.

## Verification

- Final targeted cohort (joinedA + vueInc + joinedB + vueIncB regression classes):
  **93/93 passed**, TRX
  `artifacts/night/vueIncB/observations/targeted-tests-final/vueIncB-targeted-final.trx`
  SHA-256 `355B464FB94DC465AC1BBF3A4BA3168504BDD48647D0E045F4F367BFB697F648`.
  New `SemanticIncrementalVueIncBRegressionTests` (2 Facts) covers NoChanges `0/0`
  and repeated callbacks in residual-cycle local reuse.
- Complete smoke:
  - Default syntax `validate --long-steps 14`: **7 scenarios / 37 generations /
    369/369 assertions**, summary SHA-256
    `467423577EC61380381FE522B6EC1CB96612861F2EFC39E97F49980FD1DCBC02`.
  - `semantic-suite --long-steps 320`: **6 / 345 / 3477/3477**, summary SHA-256
    `C6A25CE6FFAD0459B88A49548DAEEDC99F28E01CEE8F9E0C31727E0457DA6560`.
  - `semantic-local-suite --long-steps 320`: **7 / 351 / 3544/3544**, summary SHA-256
    `52BFAFC86C6A6D9C8798F787729BDA9C8CCFA2A5ACC9F915B23A0AF8DC8C78DF`.
- Real Vue 6 generations: **60/60 PASS**, summary SHA-256
  `3B044F8F49304FEE4CAA6C69B660DF7327B26EE76F26EA0F91596F7636CA2E5F`.
  Decisions `Baseline:1, Incremental:2, FullRebuild:3`; generation 3/4
  `checkedFiles=124, skippedFiles=135, projectEntries=127, checkedModulePaths=124,
  unexpected=0`; generation 1/2/5 fail closed at `LoadedLibraryClosureChanged`
  (binding-phase loaded-library closure changed). Every generation has exact cold/warm
  45 diagnostics.
- Real Hono 6 generations: **60/60 PASS**, summary SHA-256
  `EE6F0D357D3306CC7747D633EE2DFCC4DECD52D333F06224AA95B55EEC79F746`;
  1 Baseline + 5 Incremental, 0 fallbacks, 995 skipped, warm checker entries 717 vs cold
  1224, final diagnostics 59. Hono pinned-recovery 6 generations: **60/60 PASS**,
  summary SHA-256 `EDD1B6057909C409D45B8D04EBF4C23984AB3428E509A3300DDFDFC8C8632D7D`.
- Library-order counterexample: **20/20 PASS**, generation 1
  `FullRebuild / LoadedLibraryClosureChanged` with the sequence-change detail; baseline
  warning `[Symbol.iterator], entries, keys, values` is replaced cold/warm by
  `forEach, get, has, size`. Summary SHA-256
  `85C944F47F827FFF52058A1BC7F6B940C6C5476287BB82EADF0566A4F9563BB3`.
- Library closure shrink: **30/30 PASS**, loaded libraries `8 → 8 → 0`, both
  incremental generations check 3 / skip 2 with `localReuseApplied=true`; summary
  SHA-256 `C9F77366F57B1CBE9CFF8FCCAC89A2572B8C8C0010B86BEF40A4DFE13FF10211`.
- All six joinedA counterexample controls re-ran PASS under
  `observations/counterexamples/`: incB augmentation (20/20), incC re-export leaf
  (20/20), incC type change (20/20), incD combo (20/20), incD cycle local reuse
  (20/20), library shrink (30/30).

## Exact joinedB → vueIncB difference

The joinedB source/test migration boundary is exact: the library-sequence guard hunk in
`IncrementalSemanticSession.cs` and the joinedB regression test file match; the latter's
SHA-256 is identical. Files that remained byte-identical to joinedB include
`ModuleGraph.cs`, `BundledLibraryLoader.cs`, `IncrementalLocalReuse.cs`,
`ProjectSnapshot.cs`, `SnapshotObservation.cs`, both joinedA test files and the
StressA probe file. Sibling joinedB documentation was read but not copied.

| File (joinedB → vueIncB) | joinedB SHA-256 | vueIncB SHA-256 | Delta |
| --- | --- | --- | ---: |
| `Compilation/Compilation.cs` | `AA7488AF…3FC55` | `C7E78D53…27F1A` | +11 / −15 |
| `Session/IncrementalDependencyPlan.cs` | `5A24F3DB…14A68` | `112AF8D3…2B484` | +73 / −6 |
| `Session/IncrementalSemanticSession.cs` | `55B60469…60FA` | `4AE6F838…3A6EB` | +71 / −13 |
| `tools/IncrementalObserver/ObservationRunner.cs` | `427F8802…9571` | `6A601095…985FB` | +49 / −5 |
| `tools/IncrementalObserver/WarmDrivers.cs` | `AEBD27EB…33926` | `B8E1BE71…3C5ED` | +2 / −0 |
| `tools/IncrementalObserver/SemanticScenarioDefinitions.cs` | `F1B70B8D…C48D` | `A28D82BA…0E59EF` | +23 / −4 |
| `tools/IncrementalObserver/SemanticLocalReuseScenarioDefinitions.cs` | `FA01F6B4…AA4A1A` | `AE4D5219…2DC64B5` | +42 / −18 |

The first three rows are the vueInc/vueIncB-specific eligibility, ambient-query and
checked-path accounting differences; the observer rows add path-level fields and unify
scenario assertions. New in `vueIncB` relative to joinedB:
`tests/TypeScriptCS.Tests/SemanticIncrementalPinnedUnresolvedProbeTests.cs` (269 lines)
and `tests/TypeScriptCS.Tests/SemanticIncrementalVueIncBRegressionTests.cs` (153 lines).
The joinedB regression test is shared byte-for-byte.

## Source/evidence chronology

Final core source writes: `IncrementalSemanticSession.cs` 17:30:25 UTC,
`ObservationRunner.cs` 17:30:40 UTC, scenario observer definitions 17:30:44 / 17:31:06 UTC,
new regression tests 17:32:08 UTC. All smoke and real-project evidence was generated afterward
(default smoke 17:33:08, Vue 17:38:07, Hono 17:40:00 UTC). The joinedB test file's trailing
blank line was normalized at 17:42:13 UTC and the final targeted cohort re-run at 17:43:09 UTC;
no core or observer source changed after 17:31:06 UTC.

## Remaining boundaries

- Vue `cssVars.ts` single-leaf local reuse remains fail-closed at
  `LoadedLibraryClosureChanged`; Vue's two incremental generations reuse the 135 pinned
  declarations while checking all 124 source modules.
- No full xUnit, AOT, LSP/Watch host gate or performance claim was run; all prior evidence
  remains preserved.
