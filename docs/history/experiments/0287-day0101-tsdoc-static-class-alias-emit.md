# Experiment 0287: day0101 tsdoc static class alias emit parity

> Integration provenance (2027-01-01): migrated from the `j03-expand` uncommitted final series; originally Experiment 0249 on that branch, renumbered to 0287. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted local working-tree correctness fix (uncommitted).** Based on branch HEAD `8500b3e`; no commit, push, tag, release, version change, network access, AOT rebuild, full test run, or performance claim.
- Provenance: pinned `typescript-go` `89d5d5b`; fixed oracle `tsgo.exe` 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (`Version 7.1.0-dev`). The read-only frozen 0.6.0 AOT evidence was used only as the before-fix baseline; the accepted candidate is the offline managed Release build from this working tree (`Version 0.6.0`).

## Boundary exclusion first

- Frozen `tsdoc` (`@microsoft/tsdoc@0.18.0`, commit `b314616a1ac607fab11b5197992550d47b49c76e`) has 60 files / 412,373 B and tree digest `66815C747A686CE3F95757635E6E89846E12C824627EC4BA5851FD91B35E50D6`. Materialization verified every file and the frozen check/emit config hashes.
- Baseline and candidate ran in separate work copies; both started from the same verified tree digest, and the source/config digest excluding `out/` was unchanged after every run.
- The old AOT baseline emitted 59 files. Exactly three differed from Go: `beta/DeclarationReference.js`, `details/StandardTags.js`, and `parser/TextRange.js`. This ruled out path, config, and fixture differences.

## Root cause and generic fix

- All three files contain public static field initializers that reference their own class name. The legacy class-field decision treated any class-name reference in a public static initializer as requiring a class-constructor temp, producing `var _a; _a = C` and `_a` substitutions where Go emitted `C`.
- The same broad walk also treated `this`/`super` owned by nested non-arrow functions or object-literal methods as lexical references of the outer class, and the active static-initializer `this`/`super` rewrite state leaked through those scopes.
- The fix follows pinned `typescript-go` `ast/subtreefacts.go` scope exclusions and `estransforms/classfields.go` `getClassFacts`: class-name references alone do not allocate a class alias; only lexical `this`/`super` (including arrows and arrow-contained scopes) do; nested functions, methods, accessors, constructors, and classes form binding boundaries. Static-super planning uses the same boundary, and non-arrow function/method emitters save, clear, and restore the outer `this`/`super` rewrite context.

## Permanent regression coverage

- Ten permanent Facts were added to `ModernClassFeatureEmitterTests`: public-static class-name negative, static-block class-name negative, function/object-method lexical-boundary negatives, and positive controls for static `this`, arrow `this`, combined `this` plus class reference, active alias with nested function `this`, and active outer `super` with object-method `super`.
- Red run before product changes: **17/22 passed, 5/22 failed** on the new negative cases. A helper-only attempt was rejected at **20/22** because nested-function and object-method `this` still inherited the outer replacement; that attempt is retained in the ignored evidence logs.
- Final targeted xUnit cohort (`ModernClassFeatureEmitterTests`, `EmitTailRegressionTests`, `ClassStaticBlockWaveTests`): **62/62 passed, 0 failed, 0 skipped**, serial run settings, offline build with `--no-restore -m:1 -nr:false`.
- Twelve minimal isolated fixtures covering the accepted positives, negatives, and combined alias/super cases: **12/12** matched Go for exit code, raw stdout/stderr, emitted bytes, and unchanged work inputs.

## Complete frozen tsdoc replay

- Old AOT before baseline: 59/59 files emitted, **3 changed** (`beta/DeclarationReference.js`, `details/StandardTags.js`, `parser/TextRange.js`), check exit `0` vs `2`.
- Accepted managed candidate: emit **59/59 byte-identical**, with 0 missing, 0 extra, and 0 changed files; inputs unchanged after both variants. Managed payload hashes: `tscs.dll` `4DA007DEDF49395593EEB12846AFA570CC656E81A75619322F4F6973D80E681A`, `TypeScriptCS.Core.dll` `AA3E38EFFFA46F478C0BA57E12D884767094BC3A6826BB93A29D372734AB240C`.
- Retained check residual: Go check exits `0` with 0 diagnostics; candidate check still exits `2` with one pre-existing diagnostic at `tsdoc/src/nodes/DocParamCollection.ts(37,12)` (`TS2349`). Raw stdout therefore remains non-exact for check. This old difference was recorded, not waived or weakened; the accepted claim is limited to the three-file emit parity and full 59-file byte identity.

## Evidence and rejected attempts

- Ignored evidence root: `artifacts/jan/tsdoc/`; `full/before-aot/` retains the old AOT replay, `full/final-managed/` the accepted replay, `minimal/runs/` the isolated fixtures, and `logs/` the red/green build and targeted-test logs.
- Rejected harness attempts are retained: the first `--no-restore` build failed because assets had not been restored; offline restore from the local package cache was then used. Two early full-replay script attempts failed before compilation because the local parameter name collided with PowerShell's automatic input variable; their partial directories remain.
- Limits: bounded frozen check/emit and targeted xUnit only; no full xUnit gate, AOT rebuild, new performance sample, or runtime claim was made. The retained tsdoc `TS2349` diagnostic remains a separate checker gap.
