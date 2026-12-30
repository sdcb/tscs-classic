# Experiment 0059: life3 LSP snapshot and affected-path integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `602a810` (Experiment 0058 / int3).
- Item commit: `4d638c6` (`feat: integrate life3 LSP snapshot and affected-path fixes`,
  3 files, +1,078/-14): `tools/Lsp/LspServer.cs`, `tools/Lsp/ProjectSession.cs`,
  `tests/TypeScriptCS.Tests/LspSnapshotConsistencyRegressionTests.cs`.
- Read-only source: `../tscs-day-check-1230` on `day/check-1230`, dirty with the cumulative
  life1+life2+life3 fixes. All three files are SHA-256 identical to sibling; the conflicting
  life-only numbering was not copied.
- Status: **Accepted**. No new regression and no fix/revert required.

## Merged fixes

- `didClose` requests disk refresh and preserves overlays of all still-open documents;
- `ProjectSession` keeps `_forceCreateRequired` / `_refreshFromDiskRequired` and
  `_unpublishedAffectedPaths` under `_gate`, so superseded close/change/reopen requests cannot
  lose cumulative affected paths or downgrade a fresh-disk compile;
- document lifecycle changes cancel in-flight queries by `ProjectSession` (not by path), so
  superseded cross-file rename/query requests return `null` while client cancellation keeps
  `-32800` and duplicate-ID/frontier behavior remains intact;
- new six-case `LspSnapshotConsistencyRegressionTests` covers life1/life2/life3 review
  counterexamples (disk close, multi-document changes, rapid close/change/reopen, cross-file
  rename and retention boundaries).

For the intersecting `tools/Lsp/LspServer.cs`, life3 and lsp4 were combined by a clean 3-way
merge (0 conflicts); the interim life3 commit uses the exact sibling `B8CCB9B0…9435` file, and
the subsequent lsp4 commit adds its completion/signature changes without dropping any life3
hunk (final merged SHA-256 `CD6B5DBE…91F8`).

## Verification

- Offline single-node Release test-project build: exit 0, 0 warnings / 0 errors, 48.20 s.
- `LspSnapshotConsistencyRegressionTests`: **6/6**; related life3 cohort (snapshot consistency
  + LSP protocol + ProjectAnalysis query/lifecycle + HostSyntaxReuse): **27/27**.
- Three review-counterexample batches: life consistency **6/6**, lsp2 lexical probe
  **13/13**, lsp4 review probe **4/4**.
- Original protocol smoke: 8/8 groups PASS; completion protocol **23** checks PASS; signature
  protocol **20** checks PASS; editLab small run 1 warmup + 2 measured PASS (2/2 tscs, 2/2 Go,
  2/2 differential, timeout guard PASS); current-Core semantic cold differential 7 gens/
  56 assertions PASS (skips 20, fallbacks 2).
- Combined full gate against int3 `602a810` (`artifacts/day/int4/runs/round-int4/`): exit 0,
  13/13 stages; full serial xUnit **4,212/4,212** (TRX
  `E06B5ACBC393987D629050946D953ED45E2A5C2AA7BE4784E86551A4E9B6C5B6`), AOT
  `CA38CD828C28FEBFCBCB22440422BFD75544B8586B7E42D6BDF7CAFEDB54B0E0` (17,806,848 B,
  Version 0.4.0), frozen 105 61/28/16 (105/105 projections identical to int3), official 949
  749/70/130 (949/949 identical to int3, 944 stdout exact Go), r6 Vue 54/Hono 67/routing 0 /
  ts-essentials 0 with v3 `noNewRegressions=true` and 922/922 Go-exact artifacts (0 changed
  vs int3), typeNeg 45/60 Go-exact, LSP/Watch smokes and audit gates PASS.

## Boundaries

Previously recorded `ProjectAnalysis.CreateAsync` boundary-only cancellation and closed-project
session retention remain unchanged; no performance claim is made.
