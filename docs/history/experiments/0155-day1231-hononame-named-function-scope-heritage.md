# Experiment 0155: day1231 honoName named function-expression scope and namespace heritage resolution

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted base layer of migrated scopeB candidate** — renumbered from the read-only
  `d31-honoName` uncommitted record 0147. The review-fix layer is Experiment 0156; both layers
  are integrated because scopeB builds on this work. Combined gate evidence is Experiment 0157.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No version, tag,
  release, deployment, network, subagent, goal or cross-thread change; no performance claim.

## Root causes and base fixes

- **Named function-expression self-binding:** Hono `src/client/client.ts` references
  `proxyCallback` inside `createProxy(function proxyCallback(opts) { ... })`. The old scope
  contained parameters/vars/nested functions/`arguments` but not the function expression's own
  name. Pinned-Go `bindFunctionExpression` / `resolveNameHelper` bind the name only in a scope
  enclosing parameters/body without exposing it outside. `Checker.cs` now pushes an enclosing
  self-binding scope with a `DeferredFunctionExpressionType`, fills it before body checking and
  resolves it to the final signature; parameter/var/block scopes shadow it and it is popped with
  the expression. This also removes the related Hono TS2367 on `route.handler ===
  methodNotAllowed` at `src/middleware/method-not-allowed/index.ts(106,60)`.
- **Namespace-local interface heritage during property-overload probing:** Hono
  `src/jsx/intrinsic-elements.ts` extends namespace-local `HTMLAttributes` from
  `LinkHTMLAttributes` and `StyleHTMLAttributes` inside `namespace JSX`; cross-module property
  probing walked raw `Extends` without the declaration namespace scope. Resolver paths in
  `Checker.cs`/`TypeResolver.cs` now use `ResolveInterfaceHeritageType` for non-bundled
  declarations, preserving namespace-local, merged, nested and qualified bases and visibility.
  This removes the four Hono TS2304 diagnostics without name/line/position special cases.
- `DeferredTypes.cs` adds the lazy function-expression type slot `DeferredFunctionExpressionType`.

## Rejected and historical residual evidence

- The sibling's reduced positive `reduced-hono-name` drops from four TS2304 diagnostics to zero
  matching fixed Go; `reduced-hono-visibility` drops from three to the one expected negative
  visibility diagnostic while retaining its historical TS2694-vs-Go-TS2724 formatting.
- Historical residuals are not widened: Go TS2552 spelling suggestion vs tscs TS2304 for the
  out-of-scope `named`; Go TS2749 vs tscs TS2304 for a local value used as a type; interface
  extends `Array<Item>` `list[0].id` missing TS2322; extra generator-interface heritage
  diagnostics; class-expression self-name `Named` still reports TS2304 (only function-expression
  names are bound). Original sibling evidence under `artifacts/night/honoName/` remains read-only.

## Integration verification in this tree

- Final scopeB source hashes from the sibling record are `Checker.cs`
  `E434B8D02EE58928FE9BF12143493A03B19036BE09F1556307F9D5AFC3ED3851`, `DeferredTypes.cs`
  `D3E4BCC532266BF3B3FDAB6711943EED4FEDAC280DF3FB012218B0902B3D0E36`, `TypeResolver.cs`
  `867590FC135AE56531CC939AA432134AA55520901AE220220D56BC1852AA546F`; tests
  `ExpressionNameAndHeritageScopeTests.cs`
  `0823C6A8B70EE4C40BF2A5B30F1A5CC2C798E945FA44543B174AF53CCBD803CF`. In this tree,
  DeferredTypes/TypeResolver/test match byte-for-byte; merged `Checker.cs`
  `713E141BA079F27F94FCB0EDD630216B26653D41722E8FEA3BFEBC151000FA4D` differs from the
  sibling only by the already-integrated blindB evolving-any hunks at lines 2107/7306.
- Offline single-node Release build (`-m:1 -nr:false`, no shared compilation) passed
  0 warnings / 0 errors. Targeted scopeB cohort **155/155** passed (`scopeB-targeted.trx`
  SHA-256 `57C016D687815E710CAFBD65E75D5853BFC618A61A05A6114A1E02645717B862`), including
  all **11** `ExpressionNameAndHeritageScopeTests` Facts plus the preserved related/expression/
  bundle-smoke cohorts.
- Independent 22-case fixed-Go/day2-baseline/candidate matrix (`scopeB-matrix-v2.json` SHA-256
  `0CDB1F88750B053E36A1EB1F968798F5A044D691207FBA94A36B6777B7CCAEAA`) records the named
  visibility improvements and historical residual preservation summarized in Experiment 0156.

## Remaining

The five documented Hono diagnostic removals and Hono **45→40** check/emit behavior are verified
in the combined gate (Experiment 0157). No performance claim or full R6 parity claim is made.
