# Experiment 0143: night14 thisB `this` grammar container boundaries and scan cache

- Night14 migration: source thisB final record renumbered from 0124; independently reviewed ACCEPT and integrated as `62965a6` with `Checker.Classes.cs` SHA-256 `B2A2BB66…782A8AF0`, `Checker.ImplicitThisTraversal.cs` SHA-256 `3F9DCE2E…311215860`, test SHA-256 `5BF955A6…824C76`; fresh targeted **4/4** and existing this cohort **114/114** under `artifacts/night/night14/runs/targeted-thisB/`; combined acceptance is Experiment 0146.
Date: 2026-12-31 (Asia/Shanghai), night 1231 / thisB

- Status: **Accepted follow-up to uncommitted Experiment 0123.** Starting HEAD remains
  `aa447d1`; this record preserves 0123 and supersedes only its grammar-boundary candidate.
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Reproduced review boundaries

- **Static block:** fixed Go `IsStatic` always treats `ClassStaticBlockDeclaration` as static.
  The received 0123 candidate relied on parser modifiers, which omit `Static` for `static {`.
  The valid nested-`infer` counterexample (`inputs/mechanism`) showed the static method body
  control reporting TS2526 while the static block missed it. After the fix both match Go.
- **Member decorators:** instance method, field, and getter decorators were checked with the
  member's own `this` binding; Go checks them in the outer container. `decorator-valid` TS2526
  counts changed from Go **6**, pre-fix **4**, post-fix **7**: all three missed instance positions
  are restored; the candidate-only constructor-decorator TS2526 under TS1206 is pre-existing.
- **Computed names:** Go skips the member and class/interface when locating the `this` container
  for a computed property name. The raw review field snippet ending in `] {}` is rejected by
  fixed Go with TS1005 and is retained as a failed exploratory input. A parseable nested-array
  expression (`inputs/computed-nested`) avoids the candidate parser's pre-existing
  `LooksLikeIndexSignature` colon heuristic and exposes the same boundary: Go **7** TS2526,
  pre-fix candidate **4** (four missing direct class/interface computed-name positions plus one
  nested-interface false positive), post-fix **7** exact match.
- **Scan cost:** `ContainsThisTypeSyntax` now uses a `ConditionalWeakTable` node cache. One
  iterative walk collects `ThisTypeSyntax` spans and caches every visited class, interface, and
  class-expression container by span containment, so nested declarations no longer rescan their
  subtrees. The scan remains non-recursive.

## Narrow changes

- `Checker.Classes.cs` treats static blocks as static, preserves the outer grammar environment
  for member decorators/computed names, and passes the pre-strip environment through nested
  object-type members so nested interface computed names still see the outer interface `this`.
- `WithGrammarThisBinding` preserves `TypeParameterEnvironment` declared constraints/owner and
  `SignatureTypeParameterEnvironment` owner when copying or stripping `this`.
- No parser change or deferred-binding wrapper was introduced. The parser limitation for raw
  computed-name arrow types remains a separately recorded residual.

## Evidence and reruns

- Source build: Release single-node `-m:1 -nr:false`, 0 warnings / 0 errors.
- New regression class: **4/4**; existing `this` suite: **90/90**. TRX files are retained under
  `artifacts/night/thisB/outputs/tests/`.
- Review matrices: `computed-nested` post-fix **7/7** exact; `decorator-valid` all three new
  misses restored (one pre-existing extra remains); `mechanism` static-block miss restored
  (one pre-existing static-method-body branch miss remains); `computed-parseable-valid` keeps
  one pre-existing direct-interface-computed miss.
- Legacy probe remains 0 diagnostics. Legacy main/extra matrices still remove **10** and **6**
  TS2526 positions with **0** additions, with previous Go-only/TS2370 residuals unchanged.
- R6 check and emit remain Vue **42**, Hono **53**, routing-controllers **0**, ts-essentials
  **0**, stdout identical to the prior 0123 runs, and emitted artifacts **922/922** byte-identical
  to fixed Go (**461 JS + 461 maps**).
- Summary SHA-256: `9B5D444BE5D4E9BDC229610D2E19C6EC1848E4D0DF1767565EE4ED1F3652E263`;
  review matrix SHA-256: `05B325404144A02AF6A2CD56AFCC9EDA09DD59FCFE223B4E5A7D5C1228356415`;
  candidate `TypeScriptCS.Core.dll` SHA-256:
  `E60A274AA82DE6A9BFFB6B337B612BBC7494DBBEC26D87E9EB1602E1E64C72F0`.

## Remaining

Pre-existing TS2526 misses (including nested-`infer` static-method-body second branch and direct
interface computed `this`), the invalid constructor-decorator extra, prior 11/39 illegal main
misses, and TS2370 relation differences remain outside this follow-up. The raw computed-name
arrow rest syntax remains unparseable by the candidate parser. No full xUnit suite, cleanup,
network, commit, push, release, version/deployment change or performance claim was made.
