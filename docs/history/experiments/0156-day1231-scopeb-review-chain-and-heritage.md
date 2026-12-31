# Experiment 0156: day1231 scopeB independent-review counterexamples and namespace-chain hardening

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted review-fix layer integrated with honoName as the scopeB item** — renumbered
  from the read-only `d31-honoName` uncommitted record 0148. Combined gate evidence is
  Experiment 0157.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No version, tag,
  release, deployment, network, subagent, goal or cross-thread change.

## Independent-review disposition

- **Reported merged-array counterexample already passed the base candidate.** On the unpinned
  base layer and managed build, the two-block `namespace M` `List<T> extends Array<Item>` case
  produced **0 diagnostics** matching fixed Go; nested `A`/`A.B`, cross-file import, `.d.ts`
  provider and ambient `declare namespace` variants also produced zero false TS2304.
- **Historical Array-index residual retained:** the negative probe `const badId: string =
  list[0].id` misses expected TS2322 in both the base candidate and night14 baseline. It is a
  pre-existing interface-extends-`Array` index-access gap, not a regression; evidence is
  retained rather than fixed in this round.
- **Confirmed namespace lookup-chain defect fixed:** `TypeResolver.PushDeclarationNamespace`
  pushed only the mapped namespace instead of the full `GetNamespaceLookupChain` (block plus
  shared merged namespace and parent scopes). It now pushes the full chain and returns its
  count; all callers pop the count through `PopNamespaceScopes` (`ResolveTypeAlias`,
  `ResolveInterfaceMembers`, provisional interface/index/property helpers, `ResolveClassMembers`,
  `ResolveInterfaceHeritageType`, and type-parameter declaration-scope switch).
- **Confirmed bundled-prefix typo fixed:** `Checker.GetGeneratorTypeArgument` now checks the
  real `"<bundled>/"` prefix instead of `"<bundled/>"` when selecting the resolver for bundled
  declarations, matching `TryGetExpandedPropertyOverloads`.
- Experiment 0155 gains remain intact: named function-expression self-binding and
  namespace-local heritage resolve without changing oracle/baseline.

## Tests, matrix, and historical residuals

- `ExpressionNameAndHeritageScopeTests` contains 11 Facts (five added here): exact reported
  counterexample, merged ambient namespace heritage matrix (Array/box/overload/generator and
  nested/qualified negatives), merged generic members/aliases, nested parent `A`/`A.B`, and
  cross-file merged namespace heritage with six expected TS2322 negatives.
- Independent day3 22-case matrix (`scopeB-matrix-v2.json`, SHA-256
  `0CDB1F88750B053E36A1EB1F968798F5A044D691207FBA94A36B6777B7CCAEAA`) used fixed Go, day2
  `d0` baseline AOT, and candidate CLI:
  - all **15/15** scopeB cross-file ambient/heritage repro invocations are byte-identical to
    day2 baseline (no behavior drift from structural chain/path corrections);
  - named visibility improvements: `scope-function-name.ts` diagnostics **13→1**,
    `scope-leak-negative.ts` **2→1**, `reduced-hono-name` **4→0** (Go 0), and
    `reduced-hono-visibility` **3→1**;
  - historical Go differences retained unchanged: `merged-array-trigger` (Go 5 TS2322 vs
    candidate/baseline 4), `nested-array-trigger` (3 vs 2), `merged-generic-members`
    (4 vs 6), `tsconfig-merged-cross-trigger.json` (5 vs 4), plus `scope-function-name`
    TS2552-vs-TS2304, `reduced-hono-visibility` TS2724-vs-TS2694 and `hono-reduced-full`
    TS2454 baseline-equal residual. No oracle or baseline was changed.
- Targeted suite passed **155/155** (same TRX SHA-256
  `57C016D687815E710CAFBD65E75D5853BFC618A61A05A6114A1E02645717B862`) under single-node
  Release build 0 warnings / 0 errors; output lives in `artifacts/night/day3/runs/t-scopeB/`,
  inputs in `artifacts/night/day3/inputs/scopeB` and `inputs/honoName`.

## R6 target disposition

The only admitted R6 change is Hono check/emit **45→40** with exactly five removed diagnostic
blocks and zero added/changed blocks, while Vue 42 / routing 0 / ts-essentials 0 and all
artifacts remain unchanged. The integrated check/emit, direct-Go 922 audit, host smokes and
combined evidence are recorded in Experiment 0157.

## Remaining

Historical residuals listed above remain; R6 still retains Vue 42 and Hono 40 diagnostics vs
fixed Go 0. No performance claim is made.
