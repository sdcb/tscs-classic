# Experiment 0170: day1231 enumBday enum-member evaluator and finite mapped keys

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / enumBday; follow-up to accepted local
  candidate [Experiment 0169](0169-day1231-enummap-numeric-enum-mapped-type.md).
- Status: **Accepted local correction, intentionally uncommitted**. Started from the exact
  0169 worktree state (7 modified tracked files + 2 untracked files, no staged changes) and
  preserved all 0169 source benefits and old evidence untouched. New independent evidence is
  under `artifacts/night/enumBday/` with separated `inputs/`, `baselines/`, `outputs/`,
  `reports/`, `scripts/`, and `logs/`.
- Fixed oracle: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Version remains
  `0.5.0`. No subagents, goals, cross-thread messages, network, cleanup/deletion, push,
  release, deployment, tag, or full xUnit run occurred; no performance claim is made.

## Confirmed review counterexample and root cause

The independent review's two minimal counterexamples were reproduced against the 0169
candidate before changing source:

- `enum E { A = 1, B = E.A }; type M = { [K in E]: K }; const bad: M = { 1: 2 }; const missing: M = {};`
  produced candidate exit 0 with empty stdout. Pinned Go produced exit 2 with TS2322 at
  `(3,18)` and TS2741 at `(4,7)` (the review noted the missing-property family; Go's exact
  single-key diagnostic is TS2741).
- `const V = 1; enum E { A = V };` with the same mapped object checks produced candidate
  exit 0; Go produced TS2322 at `(4,18)` and TS2741 at `(5,7)`.

The root cause was evaluator divergence. `Symbols.EnumSymbol.BuildEnumType` is a syntax-scan
fallback that did not evaluate `E.A` property references or constant variables, so it marked
the enum `HasUnknownValues=true`. `TypeResolver.GetEnumMembers` evaluated both members as
numbers and `GetEnumType` therefore returned the symbol's stale raw `EnumType` directly.
`EnumerateMappedKeyTypes` then refused finite-key expansion and `NormalizeMappedIndexKey`
turned the enum into `{ [x: number]: E }`; because the stale enum accepted unknown numbers,
both required-property/type errors were swallowed.

Boundary follow-up found the same evaluator gap for cross-enum references
(`enum F { X = E.A }`, including `E["A"]`) and namespace-exported constants
(`namespace NS { export const X = 2 } enum E { Y = NS.X, Z }`): Go produced finite mapped
keys, while the interim candidate still produced a numeric index signature. A control with
`declare function val(): number; enum N { A = val() }` confirmed genuinely unknown computed
members must remain a numeric index signature.

## Accepted correction

- `EnumSymbol.ReplaceDeclaredType` allows the richer checker result to replace the stale
  syntax-scan declaration type. `GetEnumType` now canonicalizes an all-numeric enum from
  `GetEnumMembers` into an `EnumType` with `HasUnknownValues=false`, distinct known numeric
  values, member-name map, and ordered `NumericMembers` (including duplicate values). If the
  existing metadata already matches, the existing instance is kept.
- `EvaluateEnumConstantVariable` unifies constant-variable folding for both ordinary bindings
  and namespace-exported values, preserving source-order and cycle guards.
- `EvaluateReferencedEnumMember` resolves cross-enum property and element member references
  through the referenced enum symbol, with a recursion guard for cyclic definitions.
- Genuine unknown computed enum members still flow to the numeric-index-signature path;
  finite keys are used only when every member resolves to a number.

## Rejected and superseded iterations retained

- Pre-fix probe outputs are retained in `outputs/pre-fix/probes/`: both review counterexamples
  show candidate exit 0 versus Go exit 2.
- The first evaluator unification passed the initial 11-test targeted run
  (`outputs/targeted/v1/`) but was **superseded as incomplete** after the same-class
  cross-enum and namespace probes still showed candidate exit 0 versus Go exit 2. Those
  confirmed target-internal gaps were fixed before final validation.
- Expanded targeted run `outputs/targeted/v2/` is retained as a rejected expected-position
  attempt: 11/12 passed because the new cross-enum test expected column 18 instead of 19;
  the implementation produced the correct four diagnostics. Only the expected columns were
  corrected, after which v3 passed 12/12 and the final namespace addition passed v5 13/13.
- Raw probe stdout initially showed only 1/10 exact because candidate writes CRLF while Go
  writes LF. The normalized audit applies the repository's conformance rule
  (CRLF/lone-CR to LF): **10/10 exit-code matches, 10/10 diagnostic location/code matches,
  4/10 normalized stdout exact**. The remaining six differences are display aliases in
  TS2322 target names (`E` versus `E.A` / `E.A | E.B`), not swallowed diagnostics or changed
  codes/positions.

## Targeted and smoke verification

- Final single-node Release build (`-m:1 -nr:false`, `UseSharedCompilation=false`,
  `--disable-build-servers`): 0 warnings / 0 errors. Final `tscs.exe` SHA-256
  `194AC5D3335013969B41382D65A9150A1068673A102554E9EF7F86F9E8402153`, `tscs.dll`
  `C402A88E7F2A6AF1DDEFA8A62D132DD81C31A089720EA9762D30FF21F71BC6E3`, Core DLL
  `ABF5825F62A44E4C568969512DB3942F6BFF5E4BD1B97934276C743D8D78D2A6`.
- `NumericEnumMappedTypeRegressionTests`: **13/13**, TRX
  `outputs/targeted/v5/numeric-enum-mapped-targeted-v5.trx` SHA-256
  `958531F071D4710757286A49769F8C33755F42FA7F5CA29C9F97F2E6084DE041`. The five new
  facts cover same-enum member property references, constant variables, unknown computed
  control, cross-enum property/element references, and namespace-exported constants; all
  prior positive, negative, duplicate, optional, and constructor-readonly facts remain.
- Expanded adjacent mapped/enum cohort: **75/75**, TRX
  `outputs/targeted-adjacent/v2/numeric-enum-mapped-adjacent-v2.trx` SHA-256
  `76D0DF02839F97E86253C6F87D76F65F082DF9D08C8B6524F7194AD2F489F461`.
- Complete `FullyQualifiedName~Enum` targeted cohort: **147/147**, TRX
  `outputs/targeted-enum-cohort/v2/enum-cohort-v2.trx` SHA-256
  `1AA54FD2B0F5E9509898FC1257840B8218EEB21A3D7145BAF8549BDFB99A52DC`.
- Complete smoke unit classes (`SemanticBundleAndSmokeTests` + `CompilationTests`): **25/25**,
  TRX `outputs/smoke/v2/enum-bday-smoke-v2.trx` SHA-256
  `23403AA348E1F222350BCC2890904A4A70FD13A4899F613C48D1BE5A1C9DEFEF`.
- Full HostSmokes (LSP + Watch, Release/no-build reuse): **PASS**, summary
  `outputs/host-smokes-v2/smokes/summary.json` SHA-256
  `2FC0BB38D9B93D5743885AE15488642836220DBE5DBFA517BB0E87B17B842E74`.
- Probe matrix: 10 cases, results `reports/probe-matrix-v3.json` SHA-256
  `D2F1184951D77AAE4272B960DFBEBFE725101E46F90C0F0085E349880B5FE9F2` and normalized
  audit `reports/probe-matrix-v3-normalized.json` SHA-256
  `7A309C7E146A045D5FE42515FE5A3188257740C66A50BCFF401B86EFE6E30C8D`.

## Preserved blind105 and R6 gains

- Final frozen105 run `outputs/blind105-v2/` (`results.json` SHA-256
  `7B23F1EBBB5EFA424BB305990F7BD2C2B04EE19DEE7487FD3DBF1A707013007B`) and audit
  `reports/blind105-audit-v2.json` SHA-256
  `875E7E21DDDFF4227D50D8587267EA04F1A701974FE06D70F471FA026FA77222` preserve the single
  0169 improvement: statuses **67 pass / 22 fail / 16 skip**, candidate projections 104/105
  identical, oracle projections 105/105 identical, only
  `blind13x6/mapped/numericenummappedtype-034a94f1` fail→pass, **74/89 executed raw stdout
  exact** (16 double-missing skipped excluded). The three sibling blindFix cases remain
  untouched.
- Final R6 check/emit (`outputs/r6-check-v2/`, `outputs/r6-emit-v2/`) and audit
  `reports/r6-audit-v2.json` SHA-256
  `D6D6FED6CD8C44159CADB84123EC1F657F0AA60918148F8B97D1F19E6B050E1A` preserve Vue
  **42→41** (one old false Vue TS2353 removed, zero new diagnostics), Hono 45,
  routing-controllers 0, ts-essentials 0. `reports/r6-baseline-delta-v2.json` SHA-256
  `B8402265624B57C52E3564398E391572B5710EA29457E231590C40C3526C3698` records the sole delta
  as removedCount=1 / addedCount=0. Emit remains **922/922 byte-identical to direct Go**
  (248+314+214+146), 0 missing/extra/changed, 0 changed versus r14 baseline, 0 regressions.
- Final Core DLL SHA-256 `ABF5…D2A6` matches the 105-v2 and R6-v2 tool identity payloads.

## Residuals

- This worktree still has 22 fail / 16 skip in frozen105 and the three existing exit-code
  mismatches owned by sibling `../d31-blindFix`; no sibling changes were imported.
- R6 still has candidate-only diagnostics (Vue 41, Hono 45); strict old-baseline parity is
  intentionally not claimed because this fix preserves the Vue 42→41 improvement.
- Six negative probe stdout strings still differ only in enum alias display text in TS2322
  messages; exit codes, diagnostic codes, and source locations match Go 10/10.
- The broader pre-existing missing-element-access TS7053 limitation remains documented from
  0169; no existing test was weakened or removed.
