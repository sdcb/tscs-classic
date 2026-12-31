# Experiment 0224: night0101 ky2 assertion comment and source-map boundary

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `ky2`. Status: **Accepted bounded regression fix migrated into `p06-anchor`**. Only the ky2 incremental emitter/test delta relative to 0221 was applied; the four resulting tracked files are byte-identical to read-only `p06-real`. Original 0220/0221 evidence remains unchanged, targeted verification was rerun before the item commit, and the combined gate is Experiment 0231 (independent a3 evidence under `artifacts/night/a3/`). No push, release, tag, deployment, version change, config change, or performance claim was made.
- Provenance: pinned `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed `tsgo.exe` 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. New Native AOT: 19,963,392 B, SHA-256 `8684D0A4CFF25E27A39B424AB779A21A26D936C38534F7986163E75E02B97DA5`, `Version 0.5.0`; built offline with single-node MSBuild (`-m:1 -nr:false`, `NuGetAudit=false`, shared compilation and build servers disabled) from the local NuGet cache. Original evidence root: `artifacts/night/ky2/`; independent a3 evidence is under `artifacts/night/a3/`.

## Audit of Experiment 0221 and confirmed counterexample

- 0221's existing JSON/logs are internally consistent: targeted logs were 1/1 and 2/2, direct-Go audit was 922/922 (461 JS + 461 map), and `ky` emit was 62/62. That evidence was valid for its comment-free frozen `ky` input; it did not cover comments adjacent to erased assertions or the resulting source-map columns.
- Fixed Go and the old `30e7774` AOT both preserve `/*keep*/` in `export const x = (a?.b as { b?: unknown } /*keep*/)?.b;` (`target: es2022`, `sourceMap: true`). The 0221 elision branch emitted `a?.b?.b`, dropping the comment and changing the subsequent mapping. This is a newly introduced regression from 0221, not an old format difference.
- Empirical Go matrix showed the actual boundary: same-line comments trailing the operand before `as`, each erased assertion type, nested parentheses, non-null `!`, and angle assertions are preserved in inner-to-outer order; comments inside `as <type>` or inside the type syntax are dropped. 0221's single `EmitErasedAssertionComments` call only covered operand-to-`as`, so it missed every later preserved gap and the corresponding wrapper-end mappings.

## Incremental product change relative to kyFix

- `JavaScriptEmitter.cs`: the elided-assertion branch now calls the new `EmitElidedAssertionComments` helper; the non-null comment block is delegated to extracted `EmitErasedNonNullComments`. The 0221 optional-chain precedence/elision condition and `JavaScriptEmitter.OptionalChains.cs` remain unchanged.
- `JavaScriptEmitter.Comments.cs`: `EmitElidedAssertionComments` walks the erased wrapper chain from inner to outer (`ParenthesizedExpression`, `AsExpression`, angle `TypeAssertionExpression`, `NonNullExpression`), replays preserved comment gaps in output order, maps each erased wrapper end, and finishes with comments to the outer closing parenthesis. This retains the 0221 parenthesis-elision result while restoring comment and source-map parity. Source comments cite pinned `internal/printer/printer.go` `emitPartiallyEmittedExpression` provenance.
- `EmitTailRegressionTests.cs` adds two permanent tests: `OptionalChainAssertionElisionPreservesErasedWrapperComments` (after-type, both-sides, double assertion, nested/mixed parentheses, non-null, angle, line comment, dropped inside-as comment, plain member/call negative controls) and `OptionalChainAssertionElisionPreservesCommentsAndSourceMap` (exact JavaScript and pinned-Go mappings). The 0221 positive/negative test remains intact.

## Targeted and Go-backed evidence

- Targeted filter (`AssertionParenthesesElide|OptionalChainAssertionElision`, offline single node): **4/4 passed, 0 failed, 0 skipped** (`logs/targeted-r1.log`, SHA-256 `F481506CB924F115E59B634912990BAADABC8918FFD9A0B9B0281EF6FCC76182`).
- `ky2-comment-matrix` fixed-Go baseline versus new AOT JavaScript: byte-identical 11-case matrix (SHA-256 `587D4B4F9D9F205C763587B6B9031E997FE9C8F66390ACF731FA20BCF3CC9C17` on both sides).
- `ky2-map` fixed-Go baseline versus new AOT JavaScript map: byte-identical (484 B, SHA-256 `DD62613F75DD58D183FE2B1EC7BCD90B550F09E2BDADA53589092232C16A1EB6` on both sides).
- First comment-only helper attempt (without wrapper-end mapping) produced identical JavaScript but mismatched maps; it is retained under `outputs/ky2-candidate/` and superseded. Adding `MapSourcePosition(SourceMapRanges.GetEnd(wrapper))` produced `outputs/ky2-candidate-v2/` with exact maps for all elided cases; only the pre-existing retained-plain-member map gap remains in the broader probe.
- Pre-existing boundaries retained without widening: Go preserves a comment immediately after the erased opening `(` (`(/*before-base*/ a?.b as T)?.b`), while both the old 30e7774 path and this candidate still drop it; Go drops a next-line block comment after the erased type, while the candidate retains it. Neither was introduced by 0221. One syntax-invalid newline/as exploratory probe (`TS1005`) is excluded from semantic conclusions.

## Extended and full smoke regression

- Extended three-project replay (`runs/extended-r1/`, 5 variants, 0 skipped): `type-fest` check remains 3/3 canonical; `ky` remains Go 0 vs AOT 7 diagnostics but **emit 62/62 artifacts exact, 0 changed**; `react-hook-form` remains Go 0 vs AOT 27 diagnostics with 120/120 emitted files exact. Full-pass remains 1/5; raw stdout exact 0/5, LF-normalized 1/5, stderr 5/5. Summary SHA-256 `47E48624537AAB12E281F898389F46437B7A644AC4CE8DF6FCD610E7AE2BA020`.
- R6 check/emit with new AOT: Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0**; disk/artifact checks pass. `comparisons/r6-vs-day11.json` reports `allFourProjectsCheckAndEmitEquivalent=True` (SHA-256 `D7D1D5B3B650A8DB8A4FF6F79A6CCB3F8E0B5A415E7FC43ABF39210BD52D6F24`).
- Direct-Go r6 audit: **922/922 byte-identical** (461 JS + 461 maps), 0 missing/extra/changed, 0 regressions (`comparisons/r6-artifacts-direct-go.json`, SHA-256 `CA152E6148E67811D0B7136A04DF1A8528ACAE3F00136F79E35084081D356590`).

## Remaining boundaries and evidence correction

- 0221's phrase that only the value-position `(a?.b)` residual remained was incomplete: 0221 did not cover erased-assertion trailing comments/source maps; 0224 records and fixes those newly introduced cases without editing the old record. The value-position residual and the two pre-existing opening/next-line comment differences above remain. Existing `ky` 7 and `react-hook-form` 27 diagnostic gaps remain unchanged; no product behavior outside emission/comment mapping was changed.
