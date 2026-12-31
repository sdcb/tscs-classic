# Experiment 0221: night0101 kyFix optional-chain assertion parentheses

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `kyFix`. Status: **Accepted bounded emitter fix migrated into `p06-anchor`** from read-only `p06-real`, renumbered from conflicting sibling 0213; prior real extension baseline is Experiment 0220. Targeted verification was rerun before the item commit, and combined independent replay/R6 evidence is Experiment 0222. The original source/test diff and rejected/failed history are preserved; no push, release, tag, deployment, version change, config change, or performance claim was made.
- Provenance: pinned `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. New Native AOT from the modified `30e7774` tree: 19,962,368 B, SHA-256 `992198004958AC170BEB3AA563FC07FC707564BAE3113424D8FCDC2522743312`, `Version 0.5.0`. Built offline with single-node MSBuild (`-m:1 -nr:false`, `NuGetAudit=false`, shared compilation and build servers disabled) from the local NuGet cache; no version change.
- Original sibling evidence root: `artifacts/night/kyFix/` (inputs, fixed-Go baselines, AOT outputs, comparisons, logs, and publish separated); prior baseline evidence remains under `artifacts/night/real/`. Independent a2 evidence is under `artifacts/night/a2/` (Experiment 0222); preserved tool copies are under `artifacts/night/a2/scripts/provenance/kyFix*`.

## Root cause and minimal product change

- `ky` `source/core/constants.ts` contains `typeof (globalThis.Response?.prototype as unknown as {bytes?: unknown})?.bytes === 'function'`.
- Pinned Go type erasure turns assertion parentheses into partially emitted expressions; the printer then compares the receiver's underlying precedence with the outer access. Because the outer `?.bytes` access is itself part of an optional chain, it requests `OperatorPrecedenceOptionalChain`; the underlying `globalThis.Response?.prototype` optional chain has equal precedence, so Go emits `globalThis.Response?.prototype?.bytes` without parentheses.
- `30e7774` classified every optional-chain participant as below member precedence in `HasMemberPrecedenceForAssertionParentheses`, so it kept `(globalThis.Response?.prototype)?.bytes`. That changed only `core/constants.js` and `core/constants.js.map`; the existing 7 `ky` check diagnostics were separate and are not fixed by this emitter change.
- `src/TypeScriptCS.Core/Emit/JavaScriptEmitter.cs` now carries an explicit `allowOptionalChainForAssertion` receiver/callee context through erased assertion parentheses. Property access, element access, call, and deep call/property access chains pass `IsOptionalChainParticipant(...)`; plain member access, plain call, `new`, tagged templates, and instantiation retain member-precedence parentheses. `src/TypeScriptCS.Core/Emit/JavaScriptEmitter.OptionalChains.cs` forwards the context from `WriteExpressionForContext`.
- `tests/TypeScriptCS.Tests/EmitTailRegressionTests.cs` adds permanent `AssertionParenthesesElideForOptionalChainButRemainForPlainMemberAndCall`: optional access/call, nested assertion parentheses, double assertion, and `typeof` optional access must elide; plain member access and plain call must retain parentheses. No path-specific condition or test weakening was added. The source comment records pinned `internal/printer/printer.go` `emitPropertyAccessExpression` precedence provenance.

## Targeted verification

- New counterexample alone: **1/1 passed, 0 failed, 0 skipped** (`artifacts/night/kyFix/logs/targeted-r1.log`, SHA-256 `A6F94C82F81B0703426173F79A6A27EF65B4AD00D1A6051CDA1FBA11E14AA97E`).
- Existing + new assertion-parentheses family: **2/2 passed, 0 failed, 0 skipped** (`targeted-r2.log`, SHA-256 `5F096102D78ACA6CB1B09FAE41FF3776635F8DBBC3CB572798A99107DF4A657A`).
- Independent probe inputs under `artifacts/night/kyFix/inputs/probes/optional-assertion/`; fixed Go baseline versus new AOT now matches optional access/call/nesting/`typeof` forms. A semantically equivalent value-position residual remains: Go emits `const p3 = a?.b;`, while the bounded fix still emits `const p3 = (a?.b);` outside a member/optional-chain receiver. It is not part of the `ky` artifact diff and was not widened in this round.

## Extended three-project replay (new AOT)

- Fresh inputs/baselines/outputs/comparisons are under `artifacts/night/kyFix/runs/extended-r1/`; all frozen source/config hashes and tree digests were re-verified, and the fixed Go and new AOT binaries were unchanged during the run.
- Executed **5 variants, 0 skipped** across `type-fest` check, `ky` check/emit, and `react-hook-form` check/emit. `type-fest` remains 3/3 canonical diagnostics (raw stdout 304 vs 307 B remains LF/CRLF-only, LF-normalized exact).
- `ky` check/emit diagnostic result remains Go 0 vs AOT 7 (unchanged), but **`ky/emit` is now 62/62 artifacts identical: 0 missing, 0 extra, 0 changed** (previously 2 changed). Both `core/constants.js` files are 8,907 B, SHA-256 `06D3E57602702C2EF29315BFA850487508EC5926E8FDF5A005D91660D3A17FFB`; both maps are 15,165 B, SHA-256 `F53E634825DB28DBC8BB9D0146DBFFC21697B8C0A67A45CA01E68CAF6C450A08`.
- `react-hook-form` remains Go 0 vs AOT 27 diagnostics, with 120/120 emitted files byte-identical. Overall extended full-pass remains 1/5 because the pre-existing diagnostic gaps are intentionally unchanged; emit artifact comparison is now 2/2 applicable variants exact.
- Summary: `extended-r1/comparisons/summary.json`, SHA-256 `9E7E84EBDB33FDD8AB951DB2A193335761E5F9AF3C6937A5426C389C7B714E7A`.

## R6 check/emit and 922-byte regression

- R6 check (`runs/r6-check-r1/`) completed all four projects without timeout: Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0** candidate diagnostics; matches the `30e7774`/day11 baseline counts (`summary.json` SHA-256 `37D35A9CDFEBD2FA9F5BA0F382C8FF5F4DDCCF2FED6B5820DEF944EA351A6242`).
- R6 emit (`runs/r6-emit-r1/`) produced the same counts and 922 emitted artifacts (248 + 314 + 214 + 146); disk verification passed for every project (`summary.json` SHA-256 `1902E8EA06EA2624F5556A3FB84E0CAF72160D622AD1AC368885380F5CD0D476`).
- `compare-r6-check-emit.ps1` vs read-only day11 `g0`: `allFourProjectsCheckAndEmitEquivalent=True`, all project check/emit disk and artifact checks true (`comparisons/r6-vs-day11.json`, SHA-256 `4DE0C9D21B4AB10DC20D327145228F45505759F4276C41FFDCDE8E30D186AFB2`).
- Direct-Go audit: **922/922 byte-identical artifacts** (461 JS + 461 maps), 0 missing, 0 extra, 0 changed vs baseline, **0 regressions**, `allArtifactsMatchGo=true` (`comparisons/r6-artifacts-direct-go.json`, SHA-256 `8CE6CF58608C8E1E1352C925BEE96F49143EA30CB0711F8A87781D7384FDA511`).

## Retained boundaries

- Existing diagnostic gaps are unchanged: `ky` 7 candidate-only diagnostics and `react-hook-form` 27; only `type-fest` passes canonical diagnostic comparison. Raw stdout exact remains 0/5 in the extended replay (LF-normalized 1/5; stderr 5/5).
- The value-position optional-chain assertion parenthesis residual (`p3`) is retained for a future bounded emitter round. No full xUnit suite was run; only the targeted new/family tests were run. No performance claim is made.
