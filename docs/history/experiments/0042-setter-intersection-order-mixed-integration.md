# Experiment 0042: Setter-intersection spread P1/P2 follow-up integration

Date: 2026-12-29 (Asia/Shanghai)

- Worktree / branch: `tscs-wt-plan-b-safe-20261229` on
  `integration/plan-b-safe-20261229`.
- Starting commit: `067fbc48d47b3d286545cda7c9bd68bf28dd6352` (Experiment 0041
  documentation; product base `183f64198639e12bde4ed7f20c5627c65d77aa27`).
- Candidate source/test commit: `3c65a485da2fe3f2687c9d7b25d46cfc6e4f1d46`
  (`fix: keep spread intersection members and first-declaration order`).
- Status: **ACCEPTED**. Relative to night1 `183f641`, frozen 105 and official
  949 are unchanged, r6 extended four-project outputs are byte-identical with
  0 added diagnostics, and the only test-count change is the seven new passing
  Facts. No performance claim is made. Nothing was pushed.

## Ported follow-up delta

Only the second incremental delta and new tests from the read-only sibling
checkpoint `../tscs-wt-spread-mixed-20261229` (relative to the initial four-file
port in `../tscs-wt-spread-both-20261229`) were ported onto `183f641` with
`apply_patch`. No sibling or source worktree was edited or staged, and no
artifacts were committed.

- **P1 — keep concrete object members when an optional/union intersection also
  contains a non-object member.** `SpreadPropertyCollector.TryCollect` adds
  `skipUnsupportedIntersectionMembers` (default `false`). The checker's
  `CollectObjectSpreadProperties` path enables it so array and type-parameter
  intersection members are skipped while concrete `ObjectType` members are
  still merged and collected. The static/direct `TryCollect` path keeps strict
  behavior, so direct `{ a: number } & T` remains an intersection.
- **P2 — order merged intersection properties by Go
  `Symbol.Declarations[0]`.** `TsProperty` gains `FirstDeclaration` while
  `Declaration` keeps accessor-kind semantics. `SpreadPropertyCollector`
  compares `FirstDeclaration ?? Declaration`, carries the earliest contributor
  declaration through merging and setter-only normalization, and preserves it
  on object-literal properties. `Checker.Helpers.cs` records `FirstDeclaration`
  for object-literal properties, shorthand properties, methods, getters and
  setters, and preserves the earlier setter declaration when a getter replaces
  a setter-first pair. `TypeResolver.cs` updates interface/class getter
  replacement, `InferSimpleObjectLiteralType`, `AddOrReplaceProperty` and
  `AddOrMergeMemberProperty` to keep the earliest declaration and left-side
  declaration for optional merges. Provenance comments cite pinned
  `typescript-go` commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a`
  (`compareSymbolsWorker` / `getNamedMembers` / spread semantics).

The port keeps all existing `295b722` heritage changes and `4b00ba4` setter
semantics. `Checker.Helpers.cs`, `SpreadPropertyCollector.cs` and the test file
are byte-identical to the fixed sibling candidate. `TypeResolver.cs` applies
only the equivalent hunks at the integration-tree locations, and `TsType.cs`
only adds `FirstDeclaration`.

| File | SHA-256 in `3c65a48` | Change |
| --- | --- | --- |
| `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs` | `421E7D3013DF7C631E9244A790678EF4EE4811A9BFA0E475304E984D2E2DEFE1` | 30 lines changed |
| `src/TypeScriptCS.Core/Semantic/SpreadPropertyCollector.cs` | `3E2885593D1E7E967BBA685D11C21C44EF24F7611AE03956711A70A5BDE4546A` | 51 lines changed |
| `src/TypeScriptCS.Core/Semantic/TsType.cs` | `730BC5B33B6C7E4411A98677B62FEBED1A1AFCAEF2F67DB8CA8C2235C7ADFD8B` | +7 lines (`FirstDeclaration`) |
| `src/TypeScriptCS.Core/Semantic/TypeResolver.cs` | `2A7880F45A724A4C2A127B71A7AA696A73F1CBE8D268152658F222475B14B1C3` | 34 lines changed |
| `tests/TypeScriptCS.Tests/OptionalPropertyReadAndPresenceRegressionTests.cs` | `9026D3DBF4123682CAF94FCBA980F71B5D31560E5B7770299E3D5B80A8A46B3D` | +197 lines (7 new Facts) |

Pre-build and post-commit source hashes are identical
(`allSourceHashesEqual=true`).

## Verification

All local gates were run single-node with node reuse disabled; the full serial
xUnit run occurred once. Evidence is under `artifacts/plan-b/night2/`.

| Gate | Result | Evidence |
| --- | --- | --- |
| Release solution build | exit 0, **0 warnings / 0 errors**, 52.271 s | `build/solution/` |
| Targeted xUnit (setter) | **19/19** (12 night1 Facts + 7 new Facts) | `test-results/targeted-setter/targeted-setter.trx` |
| Targeted xUnit (spread-related) | **63/63** | `test-results/targeted-spread-related/targeted-spread-related.trx` |
| Targeted xUnit (heritage preserved) | **18/18** | `test-results/targeted-heritage/targeted-heritage.trx` |
| Targeted xUnit (safe1 ported cohort) | **105/105** | `test-results/targeted-ports/targeted-ports.trx` |
| Targeted xUnit (nightMixed 39-class related cohort) | **309/309** (broader substring match on the integration tree; includes all 127 nightMixed cases) | `test-results/targeted-nightmixed-related-127/` |
| Single full serial xUnit | **3,900 / 3,900 passed, 0 failed, 0 skipped**, 206.427 s; TRX SHA-256 `391E13AFEB0AD9292FE86F75C5E9D543AD444F2168305BD330DF7A50DE1F1132` | `test-results/full-serial/full.trx` |
| Native AOT | exit 0; `tscs.exe` 17,384,448 B, SHA-256 `2D91211CF78FFD32EA73495A039E19BE6285E555713B5C96A6AA564C8204B07E`, `Version 0.4.0` | `build/aot/`, `publish/win-x64-aot-night2/` |
| Direct probes (Go / night1 AOT / night2 AOT) | 21 cases: all 17 nightMixed cases byte-identical to the fixed sibling candidate; 14 improved vs night1 (11 Go-exact, 3 improved with retained display boundaries), 3 unchanged retained boundaries; all 4 night1 probes remain Go-exact and night1-identical | `probes/summary.json`, `probes/matrix-comparison.json` |
| Frozen 105 (`blind-13x6`) | **60 pass / 29 fail / 16 skip**; `repoClean=true`, `inputsUnchanged=true`, `environmentAccessDeniedCount=0`; vs night1 **0 changed / 0 status / 0 candidate / 0 oracle** (105/105 identical); vs `0fb1fd4` 3 changed (same as night1), 1 status, 0 oracle | `blind-13x6/`, `comparisons/blind-vs-night1.json`, `comparisons/blind-vs-0fb1fd4.json` |
| Official 949 replay | **748 pass / 71 fail / 130 skip**; 10/10 suites exit 0, `infraOk=true`, `inputsUnchanged=true`; vs night1 **0 changed across 949**, 0 status, 0 oracle; vs `0fb1fd4` 1 change (`heldout8/generics/fixingtypeparametersrepeatedly3` fail→pass), 0 oracle changes | `official949/`, `comparisons/official949-summary-vs-night1.json`, `comparisons/official949-summary-vs-0fb1fd4.json` |
| r6 default (90 s) | Vue **123** diagnostics exit 2 in 85.16 s (no timeout), Hono **78**, routing-controllers **0**/pass, ts-essentials **0**/pass; `binaryUnchangedDuringRun=true`, `environmentAccessDeniedCount=0`, `repoClean=true`, `inputsUnchanged=true` | `r6-check-default/`, `comparisons/r6-vs-night1.json`, `comparisons/r6-vs-0fb1fd4.json` |
| r6 Vue 240 s extension | Not required: default Vue completed under 90 s; no timeout occurred to retain/retest | `r6-check-default/anchor-summary.json` |

### Direct probe details

- Night1 probes: `original-setter`, `setter-intersection`, `intersection-order`
  and `intersection-simple-return` remain byte-identical to Go and night1.
- P1 counterexamples: `p1-array-union`, `p1-typeparam-union` and
  `p1-union-branch` now match Go with 0 diagnostics (night1 had false
  positives). Display cases keep `{ a?: number | undefined; }`/`{b}|{a}` and
  remove the `{}` false positive; `p1-union-branch-display` and
  `p1-union-branch-typeparam` improve over night1 while retaining documented
  array-member or `{a}`-versus-`{a}&T` display gaps. Direct array/type-parameter
  intersection displays are unchanged from night1.
- P2 counterexamples: literal intersection order (direct and return), nested
  spread order, optional spread merge order and setter-first interface/object
  literal order (direct, literal and return) now match Go exactly. The
  cross-declaration merged interface case now orders `p, q` correctly but
  retains the existing `p: undefined` versus Go `p: number` read-type gap.

### Comparison against night1 and `0fb1fd4`

- Against night1 (`183f641`): frozen 105 **0 changed**, official 949
  **0 changed**, r6 four projects **0 added / 0 removed, stdout byte-identical,
  inputs identical**, full xUnit 3,893→3,900 (only the seven new Facts).
- Against frozen `0fb1fd4`: frozen 105 keeps the same three safe1 changes
  (`privatenamesnodelete` fail→pass plus two candidate/oracle gap closures) with
  0 regressions and 0 oracle changes; official 949 keeps the single safe1
  heldout-v9 fail→pass with 0 regressions; r6 has 0 added diagnostics
  (Hono 81→78, routing-controllers 14→0, Vue 123 unchanged, ts-essentials 0
  unchanged).

## Retained attempts and tooling details

- **Official-949 path guard:** the repository's night1 copy of
  `run-official949.ps1` rejects outputs outside `artifacts/plan-b/night1`.
  Attempt 1 failed with that guard (exit 1) and is retained under
  `logs/official949-attempt1-path-guard.*`. A copy under
  `artifacts/plan-b/night2/scripts/run-official949.ps1` changes only the output
  guard from `night1` to `night2`; all input/pinned hash guards are unchanged.
  Attempt 2 completed with 10/10 suites exit 0.
- **Frozen runner restoration:** the Release solution build rebuilt the local
  ignored conformance runner to `D4322957…` while the frozen-input guard
  expects `A31959A0…8A5F`. The main-tree runner was copied read-only into the
  local ignored path and verified (`logs/frozen-runner-restore.txt`); all final
  clean-tree conformance evidence records HEAD `3c65a48` and
  `inputsUnchanged=true`.
- **AOT metadata wrapper:** `dotnet publish` itself exited 0; the PowerShell
  wrapper's metadata step initially lost `git` after applying `vcvars64.bat`'s
  trimmed PATH. Metadata was recovered from the raw logs/files into
  `build/aot/{metadata,payload}.json` and records the wrapper recovery.
- **Vue default timing:** Vue completed in 85.16 s under the default 90 s
  threshold on this run, so the conditional 240 s extension was not needed.

## Boundaries and remaining gaps

- Direct (non-union) `{ a: number } & number[]` spread still yields `{}` (an
  existing `4b00ba4` gap; Go enumerates array members and preserves `a`).
- Optional/union display now preserves concrete `a` but does not enumerate
  array interface members (`[n: number]`, `length`, methods) that Go shows.
- Direct `{ a: number } & T` retains the existing TS2741 shape/diagnostic-code
  difference versus Go's TS2322 with a nested property line.
- Union branch with a type parameter now matches the fixed sibling candidate
  and removes the `{}` false positive, but Go still displays `{a} & T` in the
  union member.
- Cross-declaration merged interface setter-first read type remains
  `p: undefined` versus Go `p: number` (order is now correct).
- Frozen 105 retains 29 fail / 16 skip (including the accepted conditional-target
  residual and `subtypingwithstringindexer3` oracle-baseline discrepancy);
  official 949 retains 71 fail / 130 skip; r6 retains Vue 123 and Hono 78
  diagnostics versus oracle 0.
- No old baseline, oracle, sibling worktree, or old evidence was modified; no
  artifacts were staged or committed; no push, release, remote access, or
  performance sampling occurred.

## Evidence map

- Full report, commands, raw logs and reusable scripts:
  `artifacts/plan-b/night2/README.md`, `artifacts/plan-b/night2/scripts/`,
  `artifacts/plan-b/night2/logs/`.
- Starting state, candidate patch, source hashes and commit:
  `artifacts/plan-b/night2/starting-state/`.
- Builds/AOT: `artifacts/plan-b/night2/build/{solution,aot}/` and
  `artifacts/plan-b/night2/publish/win-x64-aot-night2/`.
- Targeted and full xUnit: `artifacts/plan-b/night2/test-results/`.
- Probes: `artifacts/plan-b/night2/inputs/`,
  `artifacts/plan-b/night2/probes/{go,night1,night2}/`,
  `artifacts/plan-b/night2/probes/summary.json` and
  `matrix-comparison.json`.
- Frozen 105: `artifacts/plan-b/night2/blind-13x6/` and
  `artifacts/plan-b/night2/comparisons/blind-vs-*.json`.
- Official 949: `artifacts/plan-b/night2/official949/` and
  `artifacts/plan-b/night2/comparisons/official949-*-vs-*.json`.
- r6: `artifacts/plan-b/night2/r6-check-default/`,
  `artifacts/plan-b/night2/reference/night1-r6-extended/`, and
  `artifacts/plan-b/night2/comparisons/r6-vs-*.json`.
