# Experiment 0206: day1231 edgeConfirmD typeOnlyD import and queryEdgeD 12-case recheck

- Date: 2026-12-31 (Asia/Shanghai), day1231 / `edgeConfirmD`.
- Migration note: migrated from read-only sibling `d31-edgeConfirmD`; renumbered 0201→0206. This is the initial **7/12** typeOnlyD draft evidence; the frozen final typeOnlyD+edgeFixD tree and **10/12** matrix are recorded in 0207.
- Status: **Accepted independent import; required matrix remains 7/12 and exposes two
  unresolved TS2774 gaps.** The `typeOnlyD` TS2774 slice was independently applied and
  matches `typePairD` byte-for-byte after integrating onto the current base. No extra
  product fix, full xUnit run, R6 gate, commit, push, release, version/tag/deployment
  change, network access, subagent, cross-thread message, goal, cleanup/deletion, or
  performance claim occurred.
- Base: clean `day/d31-edgeConfirmD` at `35917f1cd54e3d75e4efd2c44053163fbc8a185a`.
  Pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/edgeConfirmD/` with `inputs/`,
  `baselines/`, `outputs/`, `comparisons/`, `logs/`, and `scripts/` separated.

## Import parity

- Read-only `typeOnlyD` and `typePairD` stable patch IDs match exactly for
  `Checker.cs` (`bc7d3e48…`) and `TypeResolver.cs` (`009673dc…`); raw file hashes
  differ only because `typeOnlyD` sits on an earlier base.
- After independent application, this tree's `Checker.cs`, `TypeResolver.cs`, and
  `VueTs2578HiddenDiagnosticsRegressionTests.cs` are byte-identical to `typePairD`
  (`4DD1C035…`, `DB87381F…`, `0ABF2EA5…`). New regression Facts were added without
  weakening any existing assertion.

## Fresh build and matrix

- Single-node Release build (`-m:1 -nr:false`, shared compilation disabled, fresh
  evidence artifacts path) succeeded with 0 warnings / 0 errors.
- Fresh `TypeScriptCS.Core.dll`: 8,502,272 B SHA-256 `B2307614…`; `tscs.dll` 45,568 B
  SHA-256 `C483AF6F…`. The 74,240 B `tscs.exe` (`96C8EA2C…`) is a generic apphost and
  hashes identically across builds, so it is not evidence of a stale managed compiler.
- Required rerun of `queryEdgeD` 12-case `cases-v2` (`r1`, 13 input files hash-identical):
  raw stdout/exit **0/12**, LF-normalized **7/12**, diagnostic tuples **7/12**, TS2774
  locations **7/12**. All 12 cases exit 2 in both compilers.
- Candidate stdout hashes match `queryEdgeD` r3 in **12/12** cases (stderr and exit also
  **12/12**) and match `typePairD` r2 stdout in **12/12**. Thus the fresh patched binary
  reproduces the same 7/12 output; this is not a stale-binary artifact.

## Why 7/12 persists

- **Raw newline-only layer:** Go emits LF and candidate emits CRLF in all 12 cases,
  producing raw 0/12. It does not explain normalized 7/12.
- **Lazy type-query resolution (4 cases, 7 extra TS2774):** cases 02 (+6:5), 04 (+22:5),
  10 (+14:5, +19:5), and 12 (+9:5, +25:5, +33:5). The imported callback records only
  when `TypeResolver` resolves a query during the active branch recorder. Unused type
  aliases and uninvoked arrow/function bodies resolve later or are not forced while the
  recorder is active. The imported Facts use the alias inside the branch, so they force
  eager resolution and do not cover this lazy fixture shape.
- **Short-circuit `&&` omission (2 cases, 4 missing TS2774):** case 07 (-8:5, -12:6,
  -20:11) and case 12 (-49:5). `CreateKnownTruthyCallableCondition` checks only a whole
  condition; a `&&` condition has boolean type and returns without recursively checking
  its left callable operand (`f` or `h.f`).
- Case 12 contains both independent gaps. The 5 DIFF cases therefore reflect two
  mechanisms rather than one duplicated condition, and neither is stale output or only
  line endings.

## Evidence

- `artifacts/night/edgeConfirmD/comparisons/r1/{matrix.md,matrix.json,run-metadata.json,findings.json}`
- `artifacts/night/edgeConfirmD/baselines/go/r1/` and `outputs/day10/r1/`
- `artifacts/night/edgeConfirmD/logs/r1/build.log`; runner script SHA-256 `13128ABB…`
