# Experiment 0123: declC custom declaration files and case-sensitive emit rewrite

- Night11 migration: **Accepted cumulative declA/declB/declC work; integrated as `3bfcf4d`.** Source evidence remains read-only under `../n31-declA/artifacts/night/{declA,declB,declC}/`; fresh night11 targeted/emit/target-105 evidence is under `artifacts/night/night11/declC/`; combined acceptance is Experiment 0128.

## Scope and pins

- Continued the uncommitted declA/declB work in `n31-declA` only; no commits, pushes, releases, version/deployment changes, network, subagents, goals, cleanup, or old-evidence edits.
- Fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean); oracle SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- `artifacts/night/declA/`, `artifacts/night/declB/`, and all main-tree shared inputs/results were read-only; all new inputs, Go/original baselines, candidate outputs and logs are separated under `artifacts/night/declC/`.

## Confirmed regression and repair

- Review counterexample (`rewriteRelativeImportExtensions`, source `import "./component.D.TS";`):
  - Fixed Go output: `import "./component.D.TS";`
  - Pre-fix candidate output: `import "./component.D.js";`
  - Original HEAD-equivalent baseline output: `import "./component.D.TS";`
  - Post-fix candidate output: `import "./component.D.TS";`
- Root cause: after declA made `IsDeclarationFileName` case-sensitive, `JavaScriptEmitter.Modules.cs` still used `OrdinalIgnoreCase` on `.ts/.tsx/.mts/.cts`, so uppercase suffix paths entered rewrite. Pinned Go `core.ShouldRewriteModuleSpecifier` uses case-sensitive `tspath.HasTSFileExtension` after excluding declaration names.
- Fix is confined to `JavaScriptEmitter.Modules.cs`: case-sensitive suffix checks in `ShouldRewriteRelativeImportSpecifier` and `RewriteModuleSpecifierValue`. Positive lowercase implementation paths and mixed-prefix `.D.ts`/`.D.mts`/`.D.cts` still rewrite exactly as Go; standard/custom declaration paths and uppercase suffixes remain untouched.
- Added regression Fact `PreservesCaseSensitiveTypeScriptExtensionBoundariesAcrossEmitModes` in `tests/TypeScriptCS.Tests/RewriteRelativeImportExtensionsWaveTests.cs`, covering ESM, CommonJS, dynamic import, JSX preserve, mixed prefix case, uppercase suffix, standard declarations, and custom `.d.css.ts`.

## Emit probe matrix (Go / original / pre-fix / post-fix)

All evidence uses pristine inputs copied into fresh per-compiler work directories. Original baseline is the pre-change AOT `d7a8bf0` binary (SHA-256 `A42D6A57BB8EB60305CED4DCFC6A3A7476EF1B5612C380D15ABF011CDFC9F0E4`); `d7a8bf0..b72d898` changes only one unrelated `importType.Attributes` line in `JavaScriptEmitter.Modules.cs` outside rewrite logic.

| Probe | Original vs Go | Pre-fix candidate vs Go | Post-fix candidate vs Go |
| --- | --- | --- | --- |
| 01 exact `./component.D.TS` counterexample | match (preserved) | **mismatch** (`.D.js`) | match (preserved) |
| 02 static ESM case matrix (18 specifiers) | mismatch | **mismatch** | match |
| 03 dynamic-import case matrix | mismatch | **mismatch** | match |
| 04 CommonJS case matrix | mismatch | **mismatch** | match |
| 05 JSX-preserve case matrix | mismatch | **mismatch** | match |

Key boundaries in the static matrix after repair: `.D.TS`, `.d.TS`, `.D.TSX`, `.d.MTS`, `.d.CTS`, `.TS`, `.Ts`, `.d.ts`, `.d.mts`, `.d.cts`, and `.d.css.ts` are preserved; `.D.ts` -> `.D.js`, `.D.mts` -> `.D.mjs`, `.D.cts` -> `.D.cjs`, and lowercase `.ts/.tsx/.mts/.cts` rewrite as Go dictates. JSX preserve maps `.d.tsx`/`.tsx` to `.jsx` but preserves `.D.TSX`.

## Verification

| Check | Result | Evidence |
| --- | --- | --- |
| Rewrite emitter class | **7/7** pass | `outputs/tests-rewrite-post-fix/rewrite-relative-post-fix.trx` |
| Extended original targeted cohort | **54/54** pass | `outputs/tests-targeted/targeted.trx` |
| Complete smoke filter | **6/6** pass | `outputs/smoke/complete-smoke.trx` |
| Conformance self-check | **37/37** pass | `logs/conformance-selfcheck.txt` |
| declA original probes | **8/8** exact | `outputs/original-declA-probes/comparison-vs-go.json` |
| declB Node usage matrix | **16/16** exact | `outputs/node-matrix/comparison-vs-go.json` |
| Frozen 105 | **62 pass / 27 fail / 16 skip**; target PASS; **105/105** projections identical to declB | `outputs/frozen105/summary.json`, `results.json`, `comparison-vs-declB.json` |
| Official groups | 1 pass/4 runner skip; heldout v6 **6/6**; v1 `.d.ts` **1/1** | `outputs/official-*/summary.json` |
| Real projects r6 check | `routing-controllers` and `ts-essentials` **2/2 PASS**, 0/0 diagnostics | `outputs/real-projects/20261225-r6-check/summary.json` |
| Real projects r6 emit | **2/2 PASS**; routing 214/214, ts-essentials 146/146 artifacts exact, 0 missing/extra/changed | `outputs/real-projects/20261225-r6-emit/summary.json` |

## ModuleA mainline boundary

- Main tree is clean at `dd1150c` and contains moduleA commit `bfcb0ea`.
- Relative to the worktree base `b72d898`, main's `ModuleBinder.cs` changes are only at lines ~543 and ~1145 (moduleA ambient resolution-mode call); current work's `ModuleBinder.cs` hunks are at ~4014 and 7621+, disjoint. Main has no diff in `JavaScriptEmitter.Modules.cs` across `b72d898..dd1150c`, so the emitter fix applies to the merged-moduleA boundary without touching `ModuleGraph`/`Compilation`.

## Key hashes

- Go emit baseline / original baseline / pre-fix / post-fix summaries: `4490F373F75050877F17B3133BB02F7B7412672D8E43DE72FD457B95AF9CEEBA` / `50897C3093C187B5FF2658C7255BC94ECAA70658336285E9F5A5F095B68365C4` / `5D9845A8929A175337BAA8CE93D5F5E1F4B34A7946CB40E3C3EFEF3A5662CE38` / `F5A68A1FC01EAB2CB96837272A3583C1C87A3DADEC00718B97BF490F92DD0868`
- Emit comparison: `AFEC0B5AC1EEDAFF5432F41E179F4C236F43B9DC8233B0409D86D46D3F8D552F`
- Rewrite test TRX: `A47F1961ACE2565691F1E8E2AA8B1B3AE76431D598ADEFF9646131B4F9B30F89`
- Targeted 54-test TRX: `E39B9E98D1A0D8E8F31439E3706E3A5C249E5A9F3156D15A0F7339F214A93627`
- Complete smoke TRX: `9CD4247547C23676911F780612D42DC03DC71D8A4192148C635AA3FE9FDA8501`
- Frozen 105 summary/results/comparison: `5994C444FE62616A125A4ECBC90C4E3608BA8BA7B63D8C8582653129C45E8FBB` / `00EA6CF79774AEBD1F32A6B3B0646DAD7F9C08A34DE8DCBE1B9F850B50A6F346` / `8189325AA83E39692D39B6C157E3E4A872C61868ED9E8D80F110486728DD64C4`
- R6 check/emit summaries: `FDC94D8A204F103691C379C5F18E6BC9B8119BC5DB55A5FA3E84275D4C3A838A` / `0795E5D9ABEAAA3FFBC683891EEEE19854E738C1BC9FB1C8D10FA00C3C8DA1BA`
- Final build `TypeScriptCS.Core.dll`: `D3110DA2E55A9891CEBE26BAD1DB9D1C2166C84E4EE549C800BDE747F65FED31`.

Pinned blind manifest SHA-256 `E382683F453E33A14099264E21AFCF3270F1B6249855741FBAAF944C4D0D1ADB` still matches selection lock; shared historical results remain `C969B8E2BA328F41D0C35068910B1221BA0FFF5262B3A7D807BB241CEA500750`. No baseline was edited.

## Remaining

- Frozen 105 retains 27 existing failures and 16 runner skips; unchanged from declB/current-HEAD baseline.
- Four official `nonjsExtensions` cases remain runner-skipped for unsupported `@allowarbitraryextensions`; tests and baselines were not weakened.
- Full xUnit, full official949, Vue/Hono r6 emit, and custom-extension declaration-emission generation remain outside this targeted slice.
- Mixed-case arbitrary-extension extensionless resolution remains a separate parser/filename follow-up; this repair covers emit rewrite semantics.
- Legacy `20261223` exploratory residual observations recorded by declA remain out of scope and were not rewritten.

## Night11 integration verification

- Exact 17-file declA/declB/declC delta plus `CustomDeclarationFileRegressionTests.cs` applied to current mainline; moduleA/moduleBinder, festB/TypeResolver and compJoin/IncrementalSemanticSession increments preserved. Targeted cohort **67/67**, TRX `artifacts/night/night11/runs/targeted-declC/trx/declC-targeted.trx` SHA-256 `5FA87A93264A274D0D18773B741BEC4BE1B97F4E0C3325C802E4C54B13E35F52`.
- Five emit probes under `artifacts/night/night11/declC/outputs/post-fix-emit/` (summary SHA-256 `2686175CA3AE9FA6D2CD0F5D72740753C1BBECE66BE6A27789D4BF6596E2B064`) all have candidate exit equal to fixed Go and `main.js` SHA-256 identical to the Go baseline.
- Target frozen105 case `blind13x6/declarations/declarationfileforhtmlfilewithindeclarationfile-02b723fd` under `artifacts/night/night11/declC/target105b/`: candidate exit 0 and empty stdout exactly match fixed Go; combined full gate is Experiment 0128.
