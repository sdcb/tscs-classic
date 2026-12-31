# Experiment 0219: day1231 p06-forin C9 `for...in` target assignability and flow

- Date: 2026-12-31 to 2027-01-01 (Asia/Shanghai), p06-forin.
- Status: **Accepted candidate migrated into `p06-anchor`.** The exact Checker and test change
  was migrated from read-only `p06-forin`, renumbered from conflicting sibling 0213; targeted
  verification was rerun before the item commit and the combined gate is Experiment 0222.
  This tree already contains Experiment 0218 (p06-vue C1), so the original standalone 31-Vue
  count below is provenance while the combined expected count is 33→28. No push, release, tag,
  version change, configuration change, deployment, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`, 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Inputs, fixed-Go baselines, candidate outputs, comparison reports, and run logs remain separate
  under `artifacts/night/forin/`; independent a2 evidence is under `artifacts/night/a2/` (Experiment 0222).
- Scope source: the C9 clustering from migrated Experiment 0218 (p06-vue). This round implements
  only C9 and does not import the C1 string-plus candidate or any other candidate.

## Product change

- `CheckForInStatement` now mirrors pinned `internal/checker/checker.go
  checkForInStatement`/`getIndexTypeOrString`/`getExtractStringType`: it resolves the string-like
  index keys of the iterated RHS type, falls back to `string` when extraction is `never`, and
  checks assignability **from that index type into the target type** instead of checking `string`
  into the target. `keyof ParserOptions` therefore accepts `for (key in options)` while a numeric
  or too-narrow literal target still reports TS2405.
- Flow association matches pinned `internal/checker/flow.go getAssignedType` and
  `getTypeAtFlowAssignment`: a non-destructuring `for...in` reference is always marked assigned,
  and its flow type is `GetAssignmentReducedType(declaredType, string)`. A `keyof` literal union
  is preserved because assigning `string` is not assignable to the reduced union; mixed unions
  such as `string | number` or `string | undefined` narrow to `string`. This also preserves a
  numeric target's declared type while suppressing the downstream TS2454 cascade after TS2405.
- New permanent regression class `ForInTargetAssignabilityRegressionTests` adds three tests:
  positive `keyof`/literal/property targets and valid flow uses; invalid numeric and too-narrow
  targets with exact TS2405 locations and no TS2454/TS2322; and valid union targets narrowing to
  `string`. No expectation was weakened and no file/line/code special case was added.

## Independent Go probes

- Shared frozen positive probe `for-in-keyof.ts` (read-only absolute input): fixed Go exit **0**,
  0 diagnostics; final AOT exit **0**, 0 diagnostics; stdout identical.
- Independent positive/negative probe `inputs/probes/for-in-targets.ts`: fixed Go exit **2** with
  exactly two TS2405 diagnostics at `(39,6)` and `(50,6)`; final AOT exit **2**, same two
  locations/codes/messages and LF-normalized stdout exact. Windows AOT emits CRLF while Go emits
  LF, which is retained in `comparisons/probes.json`; authoritative LF-normalized equality is in
  `comparisons/probes-audit.json`.
- Positive probe shapes cover `keyof`, literal union, property target/path, `string | number`,
  `string | undefined`, and `any`; negative controls cover numeric target and `"a"` target against
  a two-key object. Invalid numeric body flow remains `number` with no TS2454 or TS2322.

## Verification

- Offline single-node Release build/test (`-m:1 -nr:false`, shared compilation disabled, local
  package cache only): **0 warnings / 0 errors**. Final related filter (three new regressions plus
  `ForInNarrowingRegressionTests`, `ForInOfThisTargetFlowRegressionTests`, and
  `ForLoopFlowRegressionTests`): **17/17** PASS. TRX:
  `runs/g1/test-forin-related/forin-related.trx`. An additional
  `HeldoutV7SuperCallThisOrderTests` filter covering `for (this.x in ...)` passed **4/4**
  (`runs/g1/test-forin-super-this/forin-super-this.trx`). No full xUnit suite was run.
  The first authoring run retained in `runs/g1/test-forin-target/forin-target.trx` failed only
  because raw-string line numbers were miscounted (expected 7/12, actual 3/8); the assertion was
  corrected to the observed source positions and not weakened.
- Final Native AOT candidate `outputs/aot-g2/tscs.exe`: **19,962,880 B**, SHA-256
  `4643FEEC8286A9A103B89B46689C57BBDF6E1F8ADAFD2F132A25F800E403083D`,
  `Version 0.5.0`. An earlier non-AOT publish attempt is retained under `outputs/aot-g1/` as a
  setup artifact only; it was not used for any gate.
- TypeNeg: **49/60** strict Go diagnostic-key matches, **60/60** candidate diagnostics identical
  to day11, **35/60** raw LF-normalized stdout exact vs Go; 0 added or removed diagnostics.
- blind105: **74 pass / 15 fail / 16 skip**; executed non-skip raw stdout exact **81/89**
  (8 mismatches, 16 double-missing skips excluded, 0 one-sided missing); **105/105** per-case
  projections identical to day11; 0 added or removed diagnostics.
- official949: **754 pass / 65 fail / 130 skip**; executed non-skip raw stdout exact **819/819**
  (0 mismatches, 130 double-missing skips excluded, 0 one-sided missing); **949/949** per-case
  projections identical to day11; 0 added or removed diagnostics.
- Real r6 default check and emit: Vue **33→31**, Hono **39**, routing-controllers **0**,
  ts-essentials **0**. Candidate stdout/stderr are identical between check and emit for every
  project; oracle stdout is unchanged from day11; no timeouts. Strict removal in Vue check and
  emit is exactly the same two C9 diagnostics and nothing else:
  `packages/compiler-core/src/parser.ts(1044,10): error TS2405` and
  `packages/compiler-core/src/parser.ts(1045,19): error TS2454`. Added lines: **0**.
- Direct-Go emit artifacts: **922/922** byte-identical (**461** JS + **461** maps), 0 missing,
  0 extra, 0 changed; **922/922** also byte-identical to day11 candidate artifacts, 0 regressions.

## Evidence map

- Inputs and baselines: `artifacts/night/forin/inputs/`,
  `artifacts/night/forin/baselines/go/`.
- Candidate outputs: `artifacts/night/forin/outputs/aot-g2/`.
- Runs: `artifacts/night/forin/runs/g1/` (build/tests) and
  `artifacts/night/forin/runs/g2/` (blind105, official949, r6 check/emit).
- Audits: `artifacts/night/forin/comparisons/probes-audit.json`,
  `type-neg-summary.json`, `blind105-audit.json`, `official949-audit.json`, `r6-audit.json`.
- Reproducible helper scripts: `artifacts/night/forin/scripts/`.

## Remaining boundaries

- Vue retains **31** residual R6 diagnostics and Hono **39**; because C1 is not imported, Vue is
  31 rather than the p06-vue 0218 value of 30. No residual was suppressed, waived, or hard-coded.
- C9 itself has no remaining observed divergence in the frozen probe, regression controls, or r6
  target lines. Other clusters, including C1/C2/C3/C5 and the remaining TypeNeg/blind mismatches,
  are unchanged and outside this round. No performance claim is made.
