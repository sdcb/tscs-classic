# Experiment 0131: night12 vueNext libC overlay and real Vue source-skip feasibility study

Date: 2026-12-31 (Asia/Shanghai), night 1231 / vueNext

- Night12 migration: source vueNext research record renumbered from 0123 to 0131; source evidence remains read-only under `../n31-vueNext/artifacts/night/vueNext/` and shared r6 inputs; no product/test change and HOLD status retained; night11's later libC integration (Experiments 0127–0128) does not remove these Vue eligibility/closure reasons; combined acceptance is Experiment 0134.
- Status: **HOLD / quantified research; no product source change and no Vue source-skip claim.** Current mainline (`aa447d1`) plus a temporary exact `libC` overlay still fails Vue semantic-incremental eligibility at the first unresolved `estree-walker` edge. `libC` canonicalizes bundled-library merge order and passes the counterexample/Hono checks, but it does not change eligibility, the binding-phase `InitialLoadedLibraryFiles` closure guard, the physical `LoadedLibraryFiles` sequence, or the discarded active-check accounting. Under the prohibition on relaxing sequence/closure guards or preloading old libraries, the evidenced result is fail-closed.
- Worktree / branch: `C:/Users/sdfly/tscs-workspaces/n31-vueNext` on `night/n31-vueNext`, starting clean HEAD `aa447d13939bcb48c921360984ff90e8fd8147d1`.
- Fixed oracle rechecked read-only: `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only sources audited before work: current-tree Experiments 0109–0112, `../n31-vueInc` uncommitted Experiments 0085–0088 and evidence `artifacts/night/vueC/`, night7 `artifacts/night/night7/joinedC/hono6-vue6/` and recovery patch, and `../n31-libStudy` Experiments 0101–0104 (head `4cb9884`, uncommitted audited `libC` candidate). Sibling trees were read-only throughout.
- Boundaries observed: no network, subagent, cross-thread message, goal, cleanup/deletion, old-evidence rewrite, commit, push, release/version, deployment change, project-name special case, old-library preload, audit relaxation, full xUnit, or formal performance claim. All source/test overlay and revert edits used `apply_patch`; builds/tests used single-node MSBuild `-m:1 -nr:false` and local NuGet cache only.

## Temporary libC overlay boundary

The exact `libC` source/test delta was applied over `aa447d1` only for verification and then reversed with `apply_patch`. The overlay manifest is retained at `artifacts/night/vueNext/inputs/libC-overlay-manifest.json` (`SHA-256` recorded in the final evidence manifest).

| File | `../n31-libStudy` libC hash | overlay-on-mainline hash | final state |
| --- | --- | --- | --- |
| `src/TypeScriptCS.Core/Semantic/BundledLibraryLoader.cs` | `7FFB039C…1BAD803` | `7FFB039C…1BAD803` | restored to `6814B4A1…0BD231` |
| `src/TypeScriptCS.Core/Semantic/Symbols.cs` | `910D02DF…80757E` | `05815868…6B849` | restored to `CD9E0D31…B781C` |
| `src/TypeScriptCS.Core/Semantic/TypeResolver.cs` | `67D43693…6B0BC` | `3F713519…CA5E5` | restored to `8AC46E2C…BCCEC` |
| `tests/TypeScriptCS.Tests/SemanticIncrementalJoinedBRegressionTests.cs` | `9F2AFAE9…4A18C5` | `9F2AFAE9…4A18C5` | restored to `D51F0B47…3A5955` |
| `tests/TypeScriptCS.Tests/BundledLibraryPlanOrderRegressionTests.cs` | `51242759…220C5B` | `51242759…220C5B` | removed |

The tracked overlay delta was 4 files (`+183/−13`) plus the new 189-line regression test file. `git diff --exit-code -- src tests` exited 0 after restoration, proving no product or test difference remains in this tree. Built Core hashes were baseline `5AF8E2E9…1D56F` and libC overlay `7F3334A7…13D71AE`.

## Independent measurement setup

An independent probe under `artifacts/night/vueNext/probes/IncrementalVueProbe/` was authored for this study. It runs the real `SemanticIncrementalSession(enableExperimentalLocalReuse: true)` and a fresh cold `ProjectSnapshot` for every generation, while separately recording:

- canonical cold/warm diagnostic count and hash;
- full `LoadedLibraryFiles` physical order and the attribution `InitialLoadedLibraryFiles` order;
- actual external `SemanticCheckEntryCounter` callbacks (project and bundled-library), session-reported stats, and `actual − stats` shadow work;
- checked/reused source, declaration, and JSON file counts, decisions, fallback reasons/detail, eligibility, and library-query attribution size.

Inputs are separated under `artifacts/night/vueNext/inputs/sequences/`: real Vue 6-generation sequence SHA-256 `DD7F9167D0C5EAF7189598CD34181C3B119AC2931406EB979468048811A269AE`; Hono 6-generation sequence SHA-256 `81E47CEA462AC43320107BDA25ED063903801BC3BAEC1BE5E49500137B77BE97`. Both projects were read from the shared main-tree r6 immutable inputs only. Each run writes cold data under `baselines/` and warm/report data under `outputs/`, never mutating the project or prior evidence.

## Current mainline and libC results

### Real Vue: still blocked before incremental selection

Both baseline `aa447d1` and `aa447d1 + libC` behaved identically in every semantic and callback field across all six generations:

| Gen | Decision | Fallback | Diag | Cold P/B/T | Warm actual P/B/T | Warm stats P/B/T | Shadow | Source checked/reused | Declaration checked/reused |
| ---: | --- | --- | ---: | --- | --- | --- | ---: | --- | --- |
| 0 | Baseline | — | 42 | 127/36/163 | 127/36/163 | 127/36/163 | 0 | 124/0 | 135/0 |
| 1 | FullRebuild | `SessionIneligible` | 42 | 127/36/163 | 127/36/163 | 127/36/163 | 0 | 124/0 | 135/0 |
| 2 | FullRebuild | `SessionIneligible` | 42 | 127/36/163 | 127/36/163 | 127/36/163 | 0 | 124/0 | 135/0 |
| 3 | FullRebuild | `SessionIneligible` | 42 | 127/36/163 | 127/36/163 | 127/36/163 | 0 | 124/0 | 135/0 |
| 4 | FullRebuild | `SessionIneligible` | 42 | 127/36/163 | 127/36/163 | 127/36/163 | 0 | 124/0 | 135/0 |
| 5 | FullRebuild | `SessionIneligible` | 42 | 127/36/163 | 127/36/163 | 127/36/163 | 0 | 124/0 | 135/0 |

Baseline eligibility detail is `unresolved-or-dynamic-edge:C:…/packages/compiler-core/src/babelUtils.ts`; Experiment 0109 identified the exact static `estree-walker` edge. Because `previous.Eligible` is false, every update takes the early `SessionIneligible` full fallback and never reaches active-subset checking. Thus this path has **0/6 source-skip generations, 0 reused source files, 0 saved project callbacks, and 0 shadow callbacks**; totals are cold 978 = warm actual 978 = warm stats 978.

Each full compile reports 259 files (124 source + 135 declarations), 36 physically loaded libraries (9 before checking), and 210,122 module library-query events over 882 distinct keys in 111 modules. The `libC` overlay changes only one internal query observation (210,122→210,121), while diagnostics, physical library order, initial-library attribution order, decisions, and callbacks remain exactly equal. That one-event delta is already a warning that raw query-event counts are not a stable certificate; any future proof must compare canonical merged results or canonical contributor fingerprints.

### Real Hono: libC is non-regressive

Hono remained fully eligible and identical between baseline and libC in all six generations:

| Gen | Decision | Diag | Cold P/B/T | Warm actual = stats P/B/T | Shadow | Source checked/reused | Declaration checked/reused | Local reuse |
| ---: | --- | ---: | --- | --- | ---: | --- | --- | --- |
| 0 | Baseline | 53 | 157/47/204 | 157/47/204 | 0 | 157/0 | 109/0 | no |
| 1 | Incremental | 53 | 157/47/204 | 21/42/63 | 0 | 21/136 | 0/109 | yes |
| 2 | Incremental | 53 | 157/47/204 | 1/31/32 | 0 | 1/156 | 0/109 | yes |
| 3 | Incremental | 53 | 157/47/204 | 1/11/12 | 0 | 1/156 | 0/109 | yes |
| 4 | Incremental | 54 | 157/47/204 | 156/47/203 | 0 | 156/1 | 0/109 | no |
| 5 | Incremental | 53 | 157/47/204 | 156/47/203 | 0 | 156/1 | 0/109 | no |

All six generations have cold/warm diagnostic equality, full library-order equality, and callback conservation. Totals are cold 1,224 vs warm actual/stats 717 (507 callbacks saved; 450 project callbacks saved), 5 generation source-reuse hits, 450 reused source-file records, 0 shadow. `libC` only changes internal query-event totals (62,708→62,662; 88,475→88,434; 88,553→88,512; 62,786→62,740), with identical diagnostics, decisions, library order, and callback counts.

### libC counterexamples verified

Targeted Release test run (`-c Release --no-restore -m:1 -nr:false`, filter `BundledLibraryPlanOrderRegressionTests|SemanticIncrementalJoinedBRegressionTests`): **6/6 passed**, TRX `artifacts/night/vueNext/observations/libC-targeted-tests/libC-overlay-targeted.trx` SHA-256 `E38B524FA64960FC67AAEF0F7851C28A9CB05E45FCC4944B81D80E0FB29A64F8`. The checks cover:

- `ReadonlyMap` source-order-independent `forEach, get, has, size` message (matches pinned Go and makes cold/warm cached message equal);
- `Promise.all` retaining tuple and iterable overloads under iterable-first `lib`;
- `RegExp` using Go global-library priority (`exec, test, source, global`);
- same-declaration and user cross-declaration method overload counterexamples preserving source order;
- user call/construct `Box<any>` vs `Box<string>` counterexample preserving source order;
- `SemanticIncrementalJoinedBRegressionTests` cold parity under canonical merge.

## Why libC alone cannot produce real Vue source skip

1. **Eligibility blocks Vue before incremental planning.** `libC` only changes four semantic traversal loops in `BundledLibraryLoader` and overload ordering during bundled-library merges; it does not touch `IncrementalSemanticEligibility`. The measured current-mainline and libC runs both fail at `babelUtils.ts`/`estree-walker` on every update.
2. **The previously rejected `vueIncB` did not deliver source skip after eligibility.** Read-only Experiments 0087/0088 and `../n31-vueInc/artifacts/night/vueC/` show:
   - `makeMap.ts` generations 3/4 had `localReuseApplied=false`, reused only 135 declaration files, and still checked all 124 source modules (127 project callbacks, including 3 repeated on-demand entries, plus 36 bundled callbacks = 163). There was no source callback saving.
   - `cssVars.ts` generations 1/2/5 attempted a one-source active subset (1 project + 13 bundled = 14 real callbacks), then failed attribution at `binding-phase loaded-library closure changed`; the returned full fallback added 127 + 36 = 163 callbacks. External actual was **177** vs reported/cold **163** on each of those three generations (+14 shadow each), and **1,020 actual vs 978 cold/stats (+42 shadow)** over six generations. Cold/warm diagnostics and physical full library order were equal, yet callback conservation failed and source skip remained zero.
3. **libC leaves the failure mechanism untouched.** It sorts loaded libraries for semantic merging by Go priority but deliberately keeps `LoadedLibraryFiles`/`InitialLoadedLibraryFiles` as physical load order. Guard code in `IncrementalSemanticSession` still requires exact physical sequence/initial closure before accepting an active subset. Our baseline-vs-libC comparison confirms those orders, eligibility, decisions, and callbacks are byte-for-byte unchanged (apart from internal query-event counts). Therefore it cannot remove the +14 shadow or admit the 1-source `cssVars` subset.
4. **Allowed constraints rule out the shortcut fixes.** Replacing exact closure/sequence checks with subsequence acceptance was already falsified by Vue (`lib.dom` at full index 3 before `lib.es5` at index 0) and by `subsequence-nonempty`; preloading prior libraries was already falsified by `preload-stale-order` (masks 1→0 shrink and injects stale order). We performed no guard relaxation and no preload.

The potential payoff remains large if a new proof exists: the read-only `vueIncB` active prefix did 14 callbacks vs 163 full on a `cssVars` source edit, i.e. a possible 149-callback saving per such edit; the current behavior instead does +14 shadow. That payoff is not accepted here because no proof yet makes the 13-vs-full library closure and skipped-module cache diagnostic-equivalent without prohibited preload/relaxation.

## Next steps (gated, fail-closed)

1. **Separately design and review Vue eligibility** for exact ambient module declarations (`declare module "specifier"` in pinned script/global declaration files) with dynamic/relative/undeclared/augmentation controls. Do not revive `vueIncB` by weakening tests; the current 42-diagnostic base must remain intact.
2. **Build a canonical query certificate on top of libC.** Keep physical `LoadedLibraryFiles` telemetry; define per-query `(kind, name)` canonical contributor order by Go lib priority plus a merged-symbol fingerprint independent of unrelated lazy loads. Compare fingerprints for skipped modules against the current full program without injecting prior libraries. Cache per `(plan digest, program-global digest, query key)` first: the real Vue full compile currently records 210,121 events / 882 keys across 111 modules, so replaying raw events would be costly and (as observed) event-count-sensitive.
3. **Eliminate shadow before checking, not merely relabel it.** Move cheap bind-phase eligibility/closure checks ahead of checker entry, or compile binding-only/canonical preflight so a rejected active subset performs zero project/bundled checker callbacks. Acceptance needs `actual == stats` on every generation, full-parity on fallbacks, and zero discarded active callbacks.
4. **Solve source-level cycle skip separately.** The 124-source weak component around `makeMap` remains fully checked (`localReuseApplied=false`); source reuse there needs a per-module type/export dependency proof, not a library-order relaxation.
5. **Re-run acceptance only when all gates can pass:** 6-generation real Vue with cold/warm diagnostics and library semantics equal, actual callbacks including shadow conserved (shadow reduction to 0), at least one genuine reused source file, all counterexamples (`preload-stale-order`, `subsequence-nonempty`, library growth/shrink/order, user overload/call-construct regressions) passing, and real Hono explicitly unchanged at `204→63→32→12→203→203` with 0 shadow.

## Evidence

All independent evidence is under `artifacts/night/vueNext/`, with probe source/build, inputs, per-run cold baselines, warm outputs/reports, and comparisons separated. Key artifacts:

- `inputs/libC-overlay-manifest.json` — exact sibling hashes, overlay hashes, revert hashes.
- `observations/baseline-vue/outputs/vue-report.json` — SHA-256 `4A2230BB6B77D5345289FBC778D768E1CD5DA90E4EA27216F0C6CEC7CE251B67`.
- `observations/libC-vue/outputs/vue-report.json` — SHA-256 `6B5483ADFCBFC2F671F59CCE129A4AB175A279B1F6566EFC3E5842B5AD067233`.
- `observations/baseline-hono/outputs/hono-report.json` — SHA-256 `0EB8D7633CDE9DC4AB4CE2A1F36B683DB367E69B2AADB059AD9562772F8F3A06`.
- `observations/libC-hono/outputs/hono-report.json` — SHA-256 `1884C86B4482026586614DEBA7AE6E099BEAF8FF81E1ACFB29DB966ACD6D5885`.
- `observations/comparison-baseline-vs-libC.json` — SHA-256 `21D9DA154CC3EDC87E16583160D3C48769DD983A982DD5E75B87258B20218112`.
- `observations/libC-targeted-tests/libC-overlay-targeted.trx` — SHA-256 `E38B524FA64960FC67AAEF0F7851C28A9CB05E45FCC4944B81D80E0FB29A64F8`.
- `build/base/TypeScriptCS.Core.dll` — `5AF8E2E9…1D56F`; `build/libC/TypeScriptCS.Core.dll` — `7F3334A7…13D71AE`.
- Probe implementation `probes/IncrementalVueProbe/Program.cs` — SHA-256 `020A01FDB393FADFC7F76735400191BCF1B9F3FB38BD2C778B4D08F1F4510384`.

## Remaining

- No source file changed in the final worktree; `libC` is not integrated, and the rejected `vueIncB`/`vueLeaf` guards remain unreintroduced.
- No full xUnit, AOT, LSP/Watch host gate, or timing/performance claim was run because the measured path is not eligible and the experiment is a HOLD study.
- Vue remains at **42 diagnostics** and Hono at **53 final diagnostics** on the shared r6 inputs; neither residual was weakened or modified.
