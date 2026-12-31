# Experiment 0207: day1231 edgeFixD typeOnlyD import and queryEdgeD final 10/12

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / edgeFixD.
- Status: **Accepted final product candidate — queryEdgeD improves 7/12 → 10/12; only short-circuit `&&` boundary remains.** The frozen `d31-edgeConfirmD` tree contains both typeOnlyD and edgeFixD; no separate typeOnlyD-only integration was used. No performance claim is made.
- Provenance: clean day10 product `35917f1cd54e3d75e4efd2c44053163fbc8a185a`; pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Frozen change scope

- Two product files relative to `35917f1`: `Checker.cs` (64 changed lines) and `TypeResolver.cs` (32 changed lines), plus 175 added lines in `VueTs2578HiddenDiagnosticsRegressionTests.cs`.
- The original unconsumed type-query and shadowing shape `if (f) { type T = typeof f; }` remains covered: unused aliases, same-symbol references, local shadowing, closure capture, function bodies, block nesting, property shape, `typeof import`, type aliases and recursion all match fixed Go in the final matrix.
- Forced type-query resolution closes the lazy-resolution gap from the initial draft (cases 02, 04, 10 and the early case-12 diagnostics) without introducing unrelated diagnostics in the tested matrix.

## Initial 7/12 draft versus final 10/12

- Initial typeOnlyD draft (Experiment 0206, read-only evidence under `artifacts/night/edgeConfirmD/`): LF-normalized and diagnostic-tuple exact **7/12**. It exposed two independent gaps: lazy type-query resolution (4 cases, 7 extra TS2774) and short-circuit `&&` omission (2 cases, 4 missing TS2774).
- Frozen final typeOnlyD+edgeFixD tree (read-only sibling evidence under `artifacts/night/edgeFixD/`): **10/12** LF-normalized output/exit equivalent and **10/12** diagnostic tuples/TS2774 locations. Raw byte-exact remains **0/12** because Go emits LF and candidate CRLF; all 12 cases exit 2 in both compilers.
- Final DIFF cases are only:
  - `07-short-circuit`: Go TS2774 at 8:5, 12:6, 17:11, 18:11, 20:11; candidate reports 17:11 and 18:11, missing the three `&&` left-operand diagnostics.
  - `12-adjacent-combinations`: Go 17:5 and 49:5; candidate reports 17:5, missing 49:5. The earlier lazy type-query lines in this case are fixed; only the short-circuit `&&` omission remains.
- Sibling matrix evidence: `edgeFixD/comparisons/r1/matrix.md` SHA-256 `863678C00616EE8D1D4190E670C2DDFAC475407E3E1A755B81CD6F09A777D246`; `matrix.json` SHA-256 `CC4822D4E8C98093BCC1DF68C6D6CAF5A8DB1B4C8534D6873F0E6A6F5EFE5669`; `run-metadata.json` SHA-256 `7A78829C6FA98B3A01BEE210C75C707BED6FC444AF3AB0F1BA1F87D21BA1EA0D`.
- Sibling final AOT observation: 19,960,832 B, SHA-256 `47001CB1531F1CD2BCA971CC58686270798C1E3C250FB91B72BCB29867D375AA`, `Version 0.5.0`.

## Boundaries

- The final matrix preserves both the original unconsumed-type/shadowing cases and the short-circuit failures; the failures are retained as explicit residuals rather than weakened assertions or oracle changes.
- Historical product residuals remain (TypeNeg 49/60, blind105 day10 74/15/16, official949 65, R6 Vue 33 / Hono 39); the independent anchor combined gate is recorded in Experiment 0208.
