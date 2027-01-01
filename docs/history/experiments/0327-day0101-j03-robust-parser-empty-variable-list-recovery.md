# Experiment 0327: day0101 j03-robust empty variable declaration-list recovery
> Integration provenance (2027-01-01): migrated from `j03-robust` uncommitted final change; originally Experiment 0263 on that branch, renumbered to 0327. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai), `holiday/j03-robust` parser continuation.
- Status: **Accepted minimal parser/grammar recovery fix with Go-first 120 + new 100
  verification.** Base HEAD `8063c53`; changes remain uncommitted in this worktree.
  Product files are `src/TypeScriptCS.Core/Syntax/Parser.cs`,
  `src/TypeScriptCS.Core/Semantic/Checker.Classes.cs`, and
  `src/TypeScriptCS.Core/Semantic/Checker.cs`; regression tests are in the new
  `tests/TypeScriptCS.Tests/ParserVariableDeclarationRecoveryRegressionTests.cs`.
- Provenance: fixed `typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen
  0.6.0 AOT `rc6-g2` SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`;
  final managed Release apphost `tscs.exe` SHA-256
  `F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0` and
  `tscs.dll` SHA-256
  `52CFBF0545D6FCA28BE63670584561D15ACA8F95B7260A465B38761108BC2316`.
  No commit, push, tag, release, version change, AOT build, full correctness gate,
  performance sample, network access, configuration change, or deletion of prior
  evidence was performed.

## Root cause and accepted changes

- `Parser.ParseVariableDeclarationList` stopped after reporting the first invalid
  token instead of following pinned `parseDelimitedList` /
  `abortParsingListOrMoveToNextToken`. It now advances invalid tokens only while no
  enclosing source/block context can resume, mirroring Go's recovery. For
  `for (const) {}` this consumes `)`, parses the following `{}` as an object binding
  declarator, and leaves EOF for the oracle's `TS1005` at column 15, matching
  `for (let) {}` / `for (var) {}` behavior and `for (const = 0; ; ) {}`.
- Ordinary empty declaration lists previously produced no `TS1123`. The checker's
  `CheckVariableDeclarationListGrammar` now reports pinned
  `checkGrammarVariableDeclarationList`'s `TS1123` at the zero-length position
  immediately after the declaration keyword. The declaration-list span now uses
  the consumed keyword end (including `await using`) so top-level, block, export,
  declared, namespace, `.d.ts`, `for`, `for-in`, and `for-of` forms align.
- The Go `checkGrammarStatementInAmbientContext` early-return state is mirrored at
  the empty-list grammar call sites. Thus the first illegal `for` in an ambient
  block reports only `TS1036`, a later `for` in the same block reports `TS1123`,
  and `declare function` body recovery reports both `TS1183` and `TS1123`.
  `TS1036` now uses the first token range (`grammarErrorOnFirstToken`), which fixes
  same-start ordering for `let;` and matches Go.
- Bare unresolved `let` in `declare namespace` / `.d.ts` no longer emits extra
  `TS1212`; ambient declaration ranges are collected lazily from `declare`
  statements and the source-file ambient flag mirrors the Go binder's
  `NodeFlagsAmbient` guard. Non-ambient bare `let` still reports `TS1212`, while a
  bare `let` inside a class method reports `TS1213`, matching
  `getStrictModeIdentifierMessage`.
- The existing parser-emitted `TS1123` fast path for `for (const of x)` was kept
  intentionally: fixed Go's checker returns before checking the loop RHS for that
  empty list, and a Go-first smoke of `let xs = []; for (const of missing) {}`
  emits only `TS1123` (no `TS2304`). Removing that path would expose downstream
  checker diagnostics not produced by Go.

## Verification

- Offline single-node Release builds and targeted tests ran through the shared
  two-slot `BuildSlot.ps1` permit with `-m:1 -nr:false`. The new class has 20 tests;
  the related parser/ambient/grammar/let cohort
  (`ParserVariableDeclarationRecoveryRegressionTests`, `ParserRecoveryTests`,
  `AmbientGrammarResidualRegressionTests`,
  `GrammarDiagnosticsAfterParseRecoveryWaveTests`,
  `LexicalLetBindingDiagnosticsWaveTests`, `ParserDeclarationTests`) passed
  **91/91**, 0 failed, 0 skipped.
- New harness `artifacts/jan/parser/probe.py` (SHA-256
  `79734151fb121227bbc45d564ab33072a4cbf52ed7ba5af4627ae732bd349c3e`) runs every
  tool process inside a Windows Job Object capped at 2 GiB, with a 15 s wall
  timeout and 1 MiB stdout/stderr capture cap. Inputs, Go baselines, frozen/candidate
  outputs, and comparisons are isolated under `artifacts/jan/parser/old120/` and
  `artifacts/jan/parser/new100/`.
- No pre-existing 120-case parser manifest was found in the worktree. `old120`
  carries forward all 89 prior inputs (69 `probe` + 20 `explore`) byte-for-byte into
  the new evidence root and adds 31 boundary cases (documented in `probe.py`).
  `new100` is a fresh 100-case matrix covering `const` / `var` / `let`, truncated
  EOF/semicolon/operator/comma forms, blocks, functions, classes, export/declare,
  namespaces, `.d.ts`, `for`, `for-in`, `for-of`, valid controls, and multi-statement
  recovery. Fixed Go ran first for both suites.
- Final matrix `cand-fix2`: **all 660 tool runs** (220 cases x Go, final managed
  candidate, frozen AOT) executed; **0 timeouts, 0 output-cap hits, 0 crashes**.

| Suite | Tool | Executed | Diag+exit exact Go | LF-normalized stdout exact | Raw byte stdout exact |
| --- | --- | ---: | ---: | ---: | ---: |
| old120 | fixed Go | 120/120 | 120/120 | 120/120 | 120/120 |
| old120 | frozen 0.6.0 AOT | 120/120 | 55/120 | 55/120 | 18/120 |
| old120 | managed cand-fix2 | 120/120 | **119/120** | **119/120** | 18/120 |
| new100 | fixed Go | 100/100 | 100/100 | 100/100 | 100/100 |
| new100 | frozen 0.6.0 AOT | 100/100 | 33/100 | 33/100 | 9/100 |
| new100 | managed cand-fix2 | 100/100 | **100/100** | **100/100** | 9/100 |

- Raw byte stdout exact counts are limited to cases with empty stdout because the
  Windows managed CLI emits CRLF while the fixed Go oracle emits LF; this record
  reports the raw counts separately and does not claim raw-byte stdout parity for
  non-empty outputs. LF-normalized stdout equality is `119/120` and `100/100`, same
  as parsed diagnostics plus exit equality.
- Per-case regression comparison against frozen 0.6.0 AOT:
  `old120` diagnostics exact **55→119**, improvements **64**, regressions **0**;
  `new100` **33→100**, improvements **67**, regressions **0**. Against the
  intermediate first-pass managed build (`cand-fix`, 118/120 and 98/100, retained in
  `candidate/cand-fix/`): **0 regressions**, **3 further improvements**. Against the
  prior managed `pre` result for the 69 legacy probe cases: **35→68**, 33
  improvements, 0 regressions.
- Comparison evidence hashes:
  `old120/comparisons/cand-fix2-vs-go.json`
  `21b52c2a76e404520863e0f9618709e75ac424373c8986610db9154d8e7a2f84`,
  `old120/comparisons/frozen-rc6-vs-go.json`
  `94db08b2922130a150b6cd7b31b91ec5d02b59af0cd66285dc4d25d9f778059e`,
  `old120/comparisons/cand-fix2-vs-frozen-rc6.json`
  `a0e21e0011be9f08f33775b2c3a1a5bbb69a6aeed45db904f704356b442f3cd2`,
  `new100/comparisons/cand-fix2-vs-go.json`
  `6fffe7b1f975c7223259d9e127f050f513c96422da60982e3d348edadecf8b21`,
  `new100/comparisons/frozen-rc6-vs-go.json`
  `3b5e28ff72484d2cfdde82e07eb43dce257abcffb83c5bcf8ad97226f42b8194`,
  and `new100/comparisons/cand-fix2-vs-frozen-rc6.json`
  `f5c82b619e8ce158db71a2c16c0d3f8985410a4d122a89bd5a09334119963c86`.

## Rejected experiments and residual limits

- **Rejected: emit `TS1123` only from the parser for every empty list.** That leaves
  the normal grammar pipeline and ambient short-circuit behavior divergent; the
  checker report was added while retaining only the oracle-confirmed `for-of`
  fast path.
- **Rejected: remove the `for-of` parser fast path and always let the checker run.**
  The Go-first `for (const of missing)` smoke emitted only `TS1123`; allowing
  expression checking would add a non-oracle `TS2304`.
- **Rejected: unconditionally skip all grammar checks after ambient `TS1036`.**
  That would suppress valid sibling diagnostics such as the second `for`'s
  `TS1123` and `declare function` body recovery; only empty-list reporting is
  gated by the reported ambient-statement error.
- **Rejected: leave `TS1036` on the full statement span or leave bare `let` as
  `TS1212` everywhere.** Both were disproved by Go-first cases (`let;` ordering and
  class method `TS1213`), and the first-pass build remains preserved under
  `candidate/cand-fix/` rather than overwritten.
- **Residual (pre-existing, not introduced here):** `old120` case
  `top-const-bind` (`const x`) still misses Go's `TS7005` implicit-any diagnostic;
  it was already mismatched in the prior managed `pre` comparison and is outside
  the empty-list/recovery change. No full `blind105`/`official949` gate was rerun
  because this task forbids full runs; no performance claim is made.
