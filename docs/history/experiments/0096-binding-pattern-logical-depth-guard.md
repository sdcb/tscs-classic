# Experiment 0096: deterministic binding-pattern logical depth guard

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night5

- Status: **Accepted; integrated into n31-integrate as `01512c1`.** This is the night5 renumbering of read-only source deepCI Experiment 0090. It resolves the intermittent Ubuntu deep-recursion failure in CI run `52793002705` with a deterministic logical cap for binding patterns; the existing 50,000-level regression and TS1109 expectation are unchanged.
- Source provenance: `../n31-deepCI/docs/history/experiments/0090-binding-pattern-logical-depth-guard.md` and read-only source evidence under `../n31-deepCI/artifacts/night/deepCI/` (not modified).
- Night5 integration: applied exactly on top of night4 `886a39e`; `Parser.cs` routes all three binding-pattern entry paths through `ParseBindingPattern`, rejects logical depth **≥513** before the physical `EnsureSufficientExecutionStack` guard, and preserves 512-level valid parsing; `ParserDeepRecursionWaveTests.cs` keeps the original 50,000-depth checks and adds five Facts (15 parser-deep Facts total), with no test weakening. Normal syntax paths outside binding-pattern nesting are untouched.
- Independent night5 verification: offline single-node Release solution build 0 warnings / 0 errors; `ParserDeepRecursionWaveTests` **15/15** TRX `artifacts/night/night5/runs/targeted-deepCI/trx/parser-deep.trx` SHA-256 `F088E71B9EB0ABA5CF85E21E3A04F11E074A96E064AFF7CD37DC3705150DD24D`. Independent 42-input depth matrix under `inputs/deepCI/oracle-depth-matrix`, separated baselines under `baseline/deepCI/oracle-depth-matrix` and candidate outputs under `outputs/deepCI/tscs-depth-matrix`: normal depths 1/16/64/128/256/512 in array/object × variable/parameter/function-type contexts **36/36 exact** exit+stdout against pinned Go; depth **513** in all six contexts is the deliberate tscs safety boundary (Go exit 0 / no diagnostics, tscs exit 2 / single TS1109), summary SHA-256 `C60A652F767288F56943B7F227A9EA2884EF6496C19E8E6BEB9EDE7C7CB5E187`. Combined full gate is recorded in Experiment 0100.
- Boundaries: Windows-host simulation and 1 MiB/64 MiB stack/JIT matrix from source evidence cover the cross-platform contract; native Ubuntu CI rerun remains final confirmation. Other recursive grammar families retain their existing physical guards. No formal performance claim.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai), night 1231 / deepCI

- Status: **Accepted targeted fix (uncommitted worktree candidate).** Reproduces and
  locally fixes the Ubuntu-only failure in GitHub CI run `52793002705` with a deterministic
  logical nesting cap for binding patterns. The existing 50,000-level regression depth and
  TS1109 expectation are unchanged; no test was weakened.
- Base: clean `night/n31-deepCI` at
  `c771659c2d4010ba53a488d34f0a076c19095770`.
- Fixed oracle: `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle executable
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Product diff: `src/TypeScriptCS.Core/Syntax/Parser.cs` and
  `tests/TypeScriptCS.Tests/ParserDeepRecursionWaveTests.cs` only. Evidence and the stack
  probe live under ignored `artifacts/night/deepCI/`, with inputs, oracle baselines, and
  product outputs in separate directories.

## Failure attribution and physical-stack measurements

CI `52793002705` passed Windows, native AOT, and packages; Ubuntu reported `4,350/4,351`
with `ParserDeepRecursionWaveTests.GuardsDeepBindingPatterns` failing at line 186 through
`AssertDepthGuarded` line 208: `Assert.Contains` saw an empty diagnostic collection.

The guard was physical: `ParseBindingNameOrPattern` called
`RuntimeHelpers.EnsureSufficientExecutionStack()`. On a 1 MiB thread stack, 50,000 nested
binding patterns exhaust physical stack headroom and the resulting
`InsufficientExecutionStackException` is caught by `ParseSourceFileCore`, which emits TS1109
`Expression expected.`. On a larger Ubuntu thread stack, all 50,000 valid nests can fit and
the parser returns a clean AST with zero diagnostics, so the test's `Assert.Contains`
fails on an empty collection.

The local probe (`artifacts/night/deepCI/tools/ParserStackProbe`) confirmed both the stack
and JIT/config dependence before the fix:

- `outputs/release-array-default-depths.jsonl`: on the default Windows stack, array
  patterns at depth 2,048 parsed cleanly; depth 2,560 and 50,000 emitted TS1109. The
  physical breakpoint is a stack-layout artifact, not a logical parser contract.
- `outputs/release-jit-stack-matrix.jsonl`: Release default/tiered-off/QuickJIT-off/minopts
  probes passed at 2,048 and guarded at 2,560; Debug default and Debug minopts probes passed
  at 1,792 and guarded at 2,048. JIT/codegen frame layout therefore moves the apparent
  recursion limit.
- `outputs/release-50k-stacks.jsonl`: at depth 50,000, stacks from 256 KiB through 16 MiB
  emitted TS1109, while a 32 MiB stack parsed both array and object patterns successfully
  with one statement and zero diagnostics (`52.8 ms` / `64.2 ms`). This directly reproduces
  the Ubuntu empty-diagnostics failure on the Windows host.

## Rejected first candidate: logical cap 1024

The first candidate added the same logical counter with
`MaxBindingPatternNestingDepth = 1024`. It passed the default Release class, but the 96-row cross-config matrix
(`outputs/post-fix-stack-jit-matrix.jsonl`) found four failures: Debug default/minopts on a
1 MiB stack hit the physical guard first for object patterns at depth 1,024/1,025
(diagnostic starts 3,000/3,003/3,006 instead of the logical start 3,078). Follow-up probing
(`outputs/post-fix-debug-1m-physical-threshold.jsonl`) showed Debug object patterns passed
at 960 and hit physical guard by 1,000, leaving insufficient margin at 1,024.

That 1,024 cap was rejected and its evidence retained;
`post-fix-debug-small-stack-threshold.jsonl` records the corresponding 256/512/768 KiB
Debug behavior. The accepted
cap is 512, which leaves roughly 2x headroom even in the worst observed 1 MiB Debug object
case while remaining far above normal TypeScript nesting.

## Accepted implementation

- `Parser.cs` adds `MaxBindingPatternNestingDepth = 512`, `_bindingPatternNestingDepth`,
  and one `ParseBindingPattern()` helper. The helper checks logical depth before calling
  the existing physical `EnsureSufficientExecutionStack()`, increments/decrements around
  `ParseObjectBindingPattern`/`ParseArrayBindingPattern` in `try/finally`, and reuses the
  existing `InsufficientExecutionStackException` recovery path so callers still observe the
  established TS1109 diagnostic.
- All three binding-pattern entry paths route through the helper: parameter names
  (`ParseParameterName`), speculative function-type parameter lookahead, and general
  binding names/patterns (`ParseBindingNameOrPattern`). A pattern nest is counted at every
  brace/bracket level; identifier leaves and pattern default initializers only retain the
  physical stack check.
- `ParserDeepRecursionWaveTests.cs` keeps the original 50,000-depth array/object test and
  adds five Facts:
  1. the original 50,000-depth array/object inputs guarded on an explicit 64 MiB stack;
  2. 512-level array/object variables parse cleanly with the expected AST nesting;
  3. 513-level variables guard at the same token position on 1 MiB and 64 MiB stacks;
  4. 512-level parameters and function types parse cleanly;
  5. 513-level parameters and function types guard on a 64 MiB stack.

## Verification evidence

- Pre-fix red regression: `outputs/pre-fix/parser-deep-prefix.trx` SHA-256
  `4005AE99FF13A301490EAAC9910C04656E69D4A43BFAF731E2F392B56D6C3AB4`; 13 tests,
  11 passed / 2 failed (`GuardsDeepBindingPatternsOnLargeStack` and
  `GuardsBindingPatternsBeyondLogicalDepthLimitAcrossStackSizes`) with the same empty
  diagnostic collection seen in CI.
- Final Release parser class: **15/15**; Debug parser class:
  `outputs/final-debug-targeted/parser-deep-debug.trx` SHA-256
  `05F0991F4A2108C4D1E40A0D23B521D57D1ACDC90A4B0C59DF62EF8BF4FE677A`,
  **15/15** passed.
- Final targeted parser/binding cohort (11 parser, declaration, recovery, parameter, and
  binding-pattern classes, no full xUnit): **105/105** passed; TRX
  `outputs/final-targeted/targeted-parser-binding.trx` SHA-256
  `EE9EAF5D70A376DD7B17C7DECDE828D1611D04FF9168DD0722866D75FEFD924E`.
- Final cross-config/stack matrix: `outputs/final-512-stack-jit-matrix.jsonl` SHA-256
  `17570623830329355C31D26CD35E0F7F945AC8706F272417EE01F275E7E728AF`;
  **108/108 rows expected, 0 unexpected** across Release default/tiered-off/QuickJIT-off/
  `DOTNET_JitMinOpts`, Debug default/`DOTNET_JitMinOpts`, array and object patterns, and
  default/1 MiB/64 MiB stacks. Depths 511 and 512 produced `diag=0, statements=1`;
  depths 513 and 50,000 produced one TS1109 `Expression expected.` at start 518 for arrays
  and 1,542 for objects in every configuration, with no escaped exceptions.
- Fixed-Go compatibility (`inputs/oracle-depth-matrix/`, 42 inputs;
  `baselines/oracle-depth-matrix/`, 42 Go records; `outputs/tscs-depth-matrix/`, 42 tscs
  records): for normal depths 1, 16, 64, 128, 256, and 512 across array/object and
  variable/parameter/function-type contexts, **36/36** exit codes and stdout were exact
  matches to the pinned Go oracle. At depth 513, Go returned exit 0 with no diagnostics in
  all six contexts while tscs returned exit 2 with TS1109, documenting the deliberate safety
  boundary above normal nesting. Summary SHA-256
  `BB85A502CB83A0E6239C862AF5F2DDC3C90CAB53F6BE15C00E2BBB4C6D125696`.
- `git diff --check` is clean. Builds/tests used offline local NuGet cache and single-node
  `-m:1 -nr:false`.

## Evidence layout and boundaries

- Inputs: `artifacts/night/deepCI/inputs/oracle-depth-matrix/` and pre-fix probe inputs
  generated in-memory by the probe.
- Oracle baselines: `artifacts/night/deepCI/baselines/oracle-depth-matrix/`.
- Product outputs: `artifacts/night/deepCI/outputs/` (`pre-fix`, `final-targeted`,
  `final-debug-targeted`, `final-512-stack-jit-matrix.jsonl`, and the retained
  `post-fix-*` rejected-1024 evidence).
- Diagnostic tool: `artifacts/night/deepCI/tools/ParserStackProbe/`.

This was a Windows-host investigation; native Ubuntu execution was not available locally.
The 64 MiB stack simulation reproduces the Ubuntu failure and the 1 MiB/64 MiB plus JIT
matrix exercises the cross-platform contract, but a CI rerun of `ci.yml` after integration
is still the final confirmation. Other recursive grammar families retain their existing
physical-stack guards in this minimal, binding-pattern-scoped fix. No commit, push, release,
version/deployment change, network access, subagent, cross-thread message, goal, cleanup,
deletion, old-evidence rewrite, or formal performance claim was made.
