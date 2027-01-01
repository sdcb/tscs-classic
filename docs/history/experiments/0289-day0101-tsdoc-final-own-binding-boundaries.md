# Experiment 0289: day0101 tsdocFinal own-binding boundaries

> Integration provenance (2027-01-01): migrated from the `j03-expand` uncommitted final series; originally Experiment 0251 on that branch, renumbered to 0289. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted local working-tree fix (uncommitted).** Experiments 0287 and 0288 are retained unchanged. No commit, push, tag, release, version change, network access, AOT rebuild, full test run, or performance claim.
- Provenance: pinned `typescript-go` `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Read-only frozen 0.6.0 AOT baseline SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Final managed artifact binding: `tscs.exe` `BF01AF5144185266AA9E98591FD395C6851EA59870610E5C319CF0E5E5E00C7D`; `tscs.dll` `B4A9E7D4FE79496E4EE3B6C5838D32B0C15F7A48A8AE6B4C08B86666B2904FBD`; `TypeScriptCS.Core.dll` `3F9F35EFBD645A88BEA2F0D2FF36807293DB071FE8944E553DCC85551B6B4C08`.

## Reproduced direct defects

- The review's two counterexamples were first reproduced with fixed Go, frozen AOT, and the pre-fix managed candidate in separate work copies. Both defects were already present in the frozen baseline; they were not 0287 regressions.
- ES2015/ES2016 async function expressions bypassed the protected function-expression path through `WriteDownleveledAsyncFunctionExpression`. Outer static `this` replacement leaked into the function's own `this`, emitting `C.marker` or `_a.marker` where Go preserves `this.marker`, including named functions, alias collision (`_a` source binding), and parameter defaults.
- Explicit and synthetic nested-class constructors inherited the outer static-initializer `super` rewrite context. Nested `super.x` was emitted as outer `Reflect.get(_b, "x", _a)` instead of preserving the nested class's own `super`, for constructors both before and after the outer static `super` field, in static blocks, and in generated field-initializer constructors.

## Fixes and permanent tests

- `WriteDownleveledAsyncFunctionExpression` now wraps its core emission in `EmitWithOwnBindingContext`; arrows remain unwrapped and keep lexical outer `this`.
- `WriteConstructorWithPlan` and `WriteSyntheticConstructorWithPlan` now wrap their cores in `EmitWithOwnBindingContext`, isolating constructor parameters, bodies, and synthesized instance-field initialization from outer static `this`/`super` state.
- Seven permanent Facts were added to `ModernClassFeatureEmitterTests`: ES2015 basic own-`this`, named function with `_a` collision, parameter default own-`this`, ES2015 async-arrow lexical positive, explicit nested constructor with outer static `super` before and after, and synthesized constructor field with nested `super`.
- Rejected test-draft attempt: the first new-test run was **65/69** because three constructor expectations used one-line method source that Go prints differently from the multiline fixture, and the new default-parameter test over-constrained an unrelated pre-existing parameter-placement difference. Fixture formatting was corrected to the captured Go shape; the new parameter test now guards only its own-binding objective, while the full matrix still records the remaining byte difference. No existing test or assertion was weakened.
- Final targeted serial xUnit cohort (`ModernClassFeatureEmitterTests`, `EmitTailRegressionTests`, `ClassStaticBlockWaveTests`): **69/69 passed, 0 failed, 0 skipped**; TRX outcome `Completed`, counters total 69 / executed 69 / passed 69 / failed 0.
- Offline build and test were run through the two-slot `Invoke-JanBuild` permit wrapper at repository root, with `dotnet build` / `dotnet test` using `--no-restore -m:1 -nr:false`; final builds reported 0 warnings and 0 errors.

## Variant matrix and baseline comparison

- Fifteen isolated variants covered anonymous/named function display names, `_a` source collision, parameters, arrow positive, explicit/synthetic constructors, field order before/after, static block, no-outer-super negative, outer-`super` positive, and nested-method positive/negative controls. Each process ran serially under a 30 s timeout, 1536 MiB process limit, and 2048 MiB Windows Job limit, with stdout/stderr redirected directly to files; comparable text was read only below 1 MiB. No timeout, memory cap, or input mutation occurred.
- Emitted-byte parity with fixed Go: frozen baseline **4/15**, pre-fix managed candidate **6/15**, final managed candidate **14/15**. The two baseline-to-prefix gains were already from 0287 (nested constructor without outer super, nested method `super`); tsdocFinal newly made eight cases byte-identical: four async-function self-`this` cases and four explicit/synthetic nested-constructor cases.
- Positive controls remain exact: async arrow still rewrites lexical `this` to `_a.a`; outer class static `super.x` still becomes `Reflect.get(_b, "x", _a)`; nested methods retain their own `super`; nested synthetic constructor without a `super` expression remains unchanged.
- One residual old boundary is retained: `async-fn-es2015-param-this` still differs from Go only because the candidate keeps the default parameter on the outer wrapper (`function (value = this.marker)`) while Go moves it onto the generator (`function* (value = this.marker)`). The defect's own-`this` part is fixed (baseline `_a.marker`, final `this.marker`), and raw stdout remains exact; this hoisting/placement difference was intentionally not expanded in this round.
- Existing diagnostics differences remain recorded: several nested-constructor matrix cases have Go `TS2339` or exit `2` while the candidate emits the same bytes with different or absent diagnostics; these raw stdout mismatches were not counted as emit failures or waived.

## Complete frozen tsdoc replay

- Fresh materialization verified 60 files / 412,373 B, frozen tree digest `66815C747A686CE3F95757635E6E89846E12C824627EC4BA5851FD91B35E50D6`, and frozen config hashes; independent baseline/candidate work copies remained unchanged after all runs.
- Target emit remains **59/59 byte-identical**, with 0 missing, 0 extra, and 0 changed files.
- Retained check residual: Go exits `0` with 0 diagnostics; candidate exits `2` with one `TS2349` at `tsdoc/src/nodes/DocParamCollection.ts(37,12)`, so raw check stdout is not exact and is not reported as passing.
- Evidence: ignored `artifacts/jan/tsdocFinal/minimal/runs/{baseline-aot-v2,current-before-v2,final-managed}/`, `artifacts/jan/tsdocFinal/target/final-managed/`, `artifacts/jan/tsdocFinal/logs/`, and `artifacts/jan/tsdocFinal/trx/tsdocFinal-targeted-final.trx`.
- Remaining risks/limits: old computed-name and nested-class heritage boundaries from 0288, async default-parameter placement, checker diagnostic parity, and tsdoc check `TS2349` remain open; no full xUnit, AOT rebuild, or performance claim was made.
