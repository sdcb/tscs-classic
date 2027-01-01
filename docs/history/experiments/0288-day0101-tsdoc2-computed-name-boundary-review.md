# Experiment 0288: day0101 tsdoc2 computed-name boundary review

> Integration provenance (2027-01-01): migrated from the `j03-expand` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0288. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Evidence-only review disposition; no product or test change in this round.** Experiment 0287 and its working-tree changes are retained unchanged. No commit, push, tag, release, version change, network access, AOT rebuild, full test run, or performance claim.
- Provenance: pinned `typescript-go` `89d5d5b`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Read-only frozen 0.6.0 AOT baseline SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`; current managed candidate `TypeScriptCS.Core.dll` SHA-256 `AA3E38EFFFA46F478C0BA57E12D884767094BC3A6826BB93A29D372734AB240C`.

## Independent reproduction

- Ten isolated ES2018 fixtures covered object-literal method/getter/setter computed names, computed method `super`, class-name-only computed names, the class-shadowing semantic example, nested-class `extends this/super`, nested-class computed keys, and nested-class method-body `this`. Fixed Go, frozen AOT baseline, and current managed candidate ran in separate copied work trees; all work inputs remained unchanged.
- Baseline versus current candidate: for nine of ten fixtures, candidate stdout and emitted bytes were identical. The only changed case was `nested-class-method-body-this`: the frozen baseline wrongly added `var _a; _a = C`, while the current candidate emits no outer alias and matches Go exactly. Thus the review's claimed new 0287 regression was not reproduced; the current narrowing preserved or improved this boundary.
- Actual fixed-Go output for `static obj = { [this.a]() {} }` allocates `var _a; _a = C;` but leaves the method name as `[this.a]`; it does **not** emit `[_a.a]`. The frozen baseline and current candidate both omit `_a` and emit `[C.a]` (with the same pre-existing multiline formatting).
- Actual fixed-Go output for `static obj = { [((C = { a: 2 }) => this.a)()]() {} }` likewise allocates `_a = C` but leaves `this.a` unchanged; it does not use `_a.a` or guarantee the review's claimed key value `1`. Baseline and current candidate are byte-identical here and both emit `C.a` inside the arrow.
- Computed getter/setter names repeat the same pattern: Go allocates `_a` yet leaves `[this.a]`; baseline and current are identical. Computed method `super` makes Go allocate `_a, _b` yet leave `[super.key]`; baseline and current are identical.
- Nested-class computed-key fixture: Go reports `TS2465`/`TS2339`, still exits through emit with `_a` and `[_a.a]`; frozen baseline and current candidate identically omit the alias, emit `[this.a]`, and emit zero diagnostics. This is a pre-existing checker/emitter boundary, not introduced by 0287.
- Nested-class `extends this.Base` and `extends super.NestedBase`: Go allocates class/super temps while leaving those extends expressions syntactically as `this`/`super`; baseline and current candidate identically omit the extra temps. Class-name-only computed names (`[C.a]`) create no alias in Go, baseline, or current, beyond an existing compact-versus-multiline formatting difference identical in baseline and current.

## Disposition

- The review's exact oracle and regression claims were rejected by measurement: fixed Go does not rewrite object-literal method computed `this` to `_a.a`, and the frozen baseline already failed those boundaries identically to the current candidate.
- No speculative product change was made. Fixing the remaining old computed-name/nested-class boundaries would require broader method-name rewriting, nested-class heritage/super context, diagnostic, and printer behaviour rather than a narrow correction of 0287; those boundaries stay documented as old limitations instead of being silently weakened.

## Preserved gains and target replay

- Offline single-node Release build (`--no-restore -m:1 -nr:false`): 0 warnings, 0 errors. Targeted serial xUnit cohort (`ModernClassFeatureEmitterTests`, `EmitTailRegressionTests`, `ClassStaticBlockWaveTests`): **62/62 passed, 0 failed, 0 skipped**.
- Complete frozen `tsdoc` replay in fresh isolated work trees: 60 input files / 412,373 B, tree digest `66815C747A686CE3F95757635E6E89846E12C824627EC4BA5851FD91B35E50D6`, frozen config hashes verified, inputs unchanged after runs.
- Target emit remains **59/59 byte-identical** to Go. Retained check residual is unchanged: Go exit `0` with 0 diagnostics versus candidate exit `2` with one `TS2349`; raw check stdout is not exact and is not counted as passing.
- Evidence: ignored `artifacts/jan/tsdoc2/minimal/runs/{baseline-aot,current-managed}/`, `artifacts/jan/tsdoc2/target/current-managed/`, and `artifacts/jan/tsdoc2/logs/`. Limits: bounded fixtures, targeted xUnit, and frozen tsdoc target only; no full xUnit, AOT rebuild, or performance claim.
