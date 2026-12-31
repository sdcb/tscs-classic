# Experiment 0191: day1231 ambPairD ambBday migration on day7 — HOLD on invalidation test conflict

- Date: 2026-12-31 (Asia/Shanghai), day1231 / ambPairD.
- Migration note: migrated from read-only sibling `d31-ambPairD`; renumbered 0180→0191. This HOLD record preserves the original failing assertion/evidence; final correction is recorded in 0192.
- Status: **HOLD — migrated candidate is Go-exact on the focused ambient/incremental matrix, but one existing day7 invalidation test now fails its pre-migration diagnostic expectation.** Source and tests remain uncommitted. No commit, push, release, version, tag, deployment, network, subagent, cross-thread message, goal, full xUnit run, or performance claim was made.
- Base: clean `day/d31-ambPairD` HEAD `d71aa5e4bdf7a5d731cddeae559030790952f0fa` (day7 product). Pinned typescript-go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only input: uncommitted 0155/0156 ambientD/ambBday source and 18-test class in `../d31-ambientD`, plus the night14 gate scripts/typeNeg inputs. Independent evidence is under `artifacts/night/ambPairD/` with `inputs/`, per-run `baselines/`, and `outputs/` separated.

## Bounded migration

Migrated the ambBday-scoped delta with no product changes outside it:

- `ModuleGraph.cs` exposes relative-specifier classification.
- `ModuleBinder.cs` skips relative static ambient edges, reports TS2439 in the origin file, binds unresolved synthetic ambient imports/import-equals/re-exports, and defers TS2307 until use.
- `ModuleSymbols.cs` adds deferred missing-module diagnostics and symbol links.
- `Checker.Classes.cs` resolves `import()` type queries from the declaring syntax node.
- `Checker.cs` reports deferred missing-module diagnostics on first use.
- Added the 18-fact `AmbientRelativeImportExportRegressionTests` class, byte-identical to the sibling source (SHA-256 `2D3810C001B924C39CF8B9F1EF1DDCC7F685FA95A95662393E9849AD1CA71E7F`). No existing test was modified or weakened.

Diff numstat for the five Core files matches the sibling delta exactly. Final Release Core DLL SHA-256 is `3852B3A6244AC77EF22F7170FE8CD2D4CFC6EB609C1DF7FDCA88A15422F5F5F7`; AOT candidate `build/aot-02/tscs.exe` is 19,925,504 bytes, SHA-256 `F3F7155B44F0CA0D8C9EF53ADA8E5F2797FBB2A6956EF91F8C46EF1482E2F24E`.

## Blocking regression and minimal counterexample

`SemanticIncrementalLocalReuseTests.PinnedAmbient_RelativeReExportInsideAmbientModule_InvalidatesAmbientConsumer` (line 990) fails. Its fixture is the minimal counterexample:

- `global.d.ts`: `declare module "ambient-pkg" { export { value } from "./src/target"; }`
- `src/target.ts`: `export const value: number = 1;` edited to `export const value: string = "x";`
- `src/consumer.ts`: `import { value } from "ambient-pkg"; export const bad: number = value;`

The day7 test expects warm/full diagnostics to contain TS2322 after the edit. That was true only because the old `PopulateAmbientEdges` path incorrectly resolved the relative static re-export in the script ambient module. Pinned Go emits **no diagnostics for both states** (exit 0); the migrated candidate's AOT/DLL cold CLI and observer cold/warm results also emit **0/0**, because Go's `collectModuleReferences` omits the relative static ambient edge and leaves the imported alias unknown. This is therefore a contract conflict with the old test expectation, not a warm/cold divergence.

Reproducer evidence: `inputs/repro-day7-relative-reexport/`, `runs/final-observer/local-repro/outputs/summary.md` (SHA-256 `492DA3278EAB1207BAD1B265C0622C60A8E4DEEE11E7F14B67AC05DC3AEB40FD`), and `runs/final-go-diff/repro-aot/outputs/comparison.json` (SHA-256 `F29CF9B06A0AB4ECDFA3E1C4F869CFB213D87F205CF797F7AA694BC3F9C052B9`). Under the requested rule, this is **HOLD**: the old test cannot pass alongside Go-exact ambientD behavior without a product/test contract decision.

## Directed verification

- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`): 0 warnings / 0 errors.
- Migrated class: **18/18** passed; `runs/final-targeted/ambient-relative/ambient-relative.trx` SHA-256 `30E075DD20987F5C723D670D98DB5681A6C54D951271AB88DDD9721308EA14AB`.
- Expanded targeted cohort (migrated class plus semantic local-reuse, ambient module, module augmentation, VSCode augmentation, and dynamic import-type classes): **78/79** passed; the sole failure is the latent expectation conflict above. TRX `runs/final-targeted/cohort/cohort.trx` SHA-256 `DD6993AD1C267458A89266C2DE2611B9D5BB11F58A8E3F17E8D9B6581D28A286`.
- No full xUnit suite was run.

## Day7 incremental/reuse and Go matrix

Four independent sequences ran through the real `IncrementalObserver` with both `semantic` and `semantic-local` drivers (52 generations per driver, 1,040 observer assertions each, 2,080 total). Every generation passed exact warm/cold diagnostics, source identity, syntax reuse, checker-entry accounting, library-order, and cold-parity assertions:

- `incremental-eligible` (15 generations): leaf body edits 1/5/13 returned `Incremental` with 3 checked and 13 skipped files under semantic-local; real import edits `dep-a -> dep-b -> dep-a` fell back via `QuerySurfaceChanged`; ambient target changes fell back via `GlobalScope`; declaration edit/removal/readdition and external augmentation changes fell back safely. Summary SHA-256 `F237C8207B2F15228CD4B2EA89DC33FAE9585491E37F523CDE36D497BFABE5EC`.
- `incremental-missing-baseline` (9 generations): missing source and ambient `import()` targets existed initially; adding both recovered eligibility and the next leaf edit reused 2 checked / 6 skipped files; query deletion/readdition and source deletion/readdition re-entered fail-closed fallback, then recovered reuse again. Summary SHA-256 `83D54305A07F8C2CA367B04DC028EB730F98E25B0FDF7467490870711AD7CDA1`.
- `incremental-ambient` (26 generations): broad repeated-edit matrix covering declaration add/delete/re-add, real import switches, missing-to-present resolution, relative ambient static unknown behavior, mapped ambient exports, cross-file ambient aliases, import-equals, and external augmentation; all baseline-unresolved generations stayed `SessionIneligible` full rebuilds. Summary SHA-256 `5D9726D179CBE9B015A037F5E5A3B70743FB5B1627EFA7D9122CC14E985FFF6F`.
- `repro-day7-relative-reexport` (2 generations): the minimal counterexample, 0/0 diagnostics in Go, cold CLI, and warm/cold observer.

For every one of the 52 generation states, the AOT candidate, framework-dependent DLL CLI, fresh observer cold run, observer warm run, and pinned Go oracle matched in diagnostic count, relative file, 1-based line/column, code, message, and exit status. AOT comparison SHA-256 values: eligible `3AB998C738720874AAE2C56DEBCE21A0242EFF3479AF0A14DC8864F5D3991EDF`, missing `D8502E91EF62F678CFA1B816324CFDFFE3FAE3AD3775BD70ED37CC44F69F9CB8`, comprehensive `7798FD6DF4F38D5284746EBA84743269601262763DA49FC651C8B042BF21D434`; repro is above. These are correctness observations only and support no performance claim.

## TypeNeg and R6

- TypeNeg per-case: **49/60** Go-exact, matching the day7 recorded count from Experiment 0174; the 11 residuals are the pre-existing `this`/keyof/heritage cases, none ambient-specific. `runs/type-neg-02/outputs/summary.json` SHA-256 `04FC65E9388F105147DCE87A1DAAD0DCBFF2FEF6D0E998F7DD8F5179D1E9A100`.
- R6 check/emit and the 922-byte direct-Go comparison were **not run**: the targeted cohort failed 1/79, and the requested gate permits R6 only after targeted pass. No 922 result is claimed.

## Superseded local evidence and decision needed

An in-progress reconstruction had two extra initializer lines in `BindDeferredMissingErrorBinding`; they were removed with `apply_patch` so the migrated Core source exactly matches the sibling delta. Pre-final run directories (`runs/targeted-01`, `runs/targeted-02`, `runs/repro-observer-01`, `runs/incremental-*`, `runs/go-diff-*`, `build/aot-01`, `runs/type-neg-01`) and the early comparison-harness exit-code mapping failure (`runs/go-diff-*-01`) remain untouched and non-authoritative; final results use `runs/final-*`, `build/aot-02`, and `runs/type-neg-02`.

Decision required before adoption: update/rework `PinnedAmbient_RelativeReExportInsideAmbientModule_InvalidatesAmbientConsumer` to assert Go-exact behavior while retaining its snapshot-edge and `GlobalScope` invalidation checks (or replace its fixture with a Go-resolved relative `import()` query), or reject/defer the ambientD migration. After that decision and a passing targeted cohort, rerun R6 check/emit and the 922-byte direct-Go audit.
