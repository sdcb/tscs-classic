# Experiment 0078: int12 realFinal Hono receiver-inference integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting and adjacent baseline: `2d12223888f9ab7034c35bd05a035dcf58b08db4` (int11 final,
  Experiment 0076), evidence `artifacts/day/int11/runs/round-int11`, AOT SHA-256
  `1E93E44F428A917E98DEF4E06876691C9C1A3E959FB0A9D560A43EBA986F5158`.
- Fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF…36E5`.
- Scope: only the already targeted realFinal Hono candidate from read-only
  `../tscs-day-real1-1230`. No additional candidate development, test weakening, push, release,
  version/deployment change, network, cleanup or old-experiment rewrite.
- Historical provenance: the sibling's four rounds are consolidated without copying conflicting
  numbers into [Experiment 0077](0077-realfinal-receiver-inference-merged-history.md), including
  failed-revision/fix summaries and read-only evidence paths; existing experiments were not
  changed.

## Integration

- `e0b0401` migrates `Checker.Flow.cs`, `Checker.Helpers.cs`, `Checker.cs`,
  `Symbols.cs`, `TypeResolver.cs`, `FlatReceiverInferenceRegressionTests.cs` and
  `ExplicitThisReceiverInferenceRegressionTests.cs`.
- Four Core files and both new tests are byte-identical to the realFinal candidate. `Checker.cs`
  is a clean three-way merge against the candidate's sibling base `7f31281`, preserving int9
  cancellation/range-sync, int11 stressPort checkpoint classification and local reuse.
- `c8aa61f` adds the merged four-round history as Experiment 0077 and its index row.
- The combined behavior adds implicit-`this` receiver inference for method calls, apparent
  `Array/ReadonlyArray` conditional inference, concrete indexed-access alias simplification,
  and bound-priority refresh on higher-priority replacement, without adding diagnostics or
  weakening existing generic inference.

## Verification

- Offline single-node test build 0 warnings / 0 errors; focused new/related inference cohort
  **35/35**, TRX SHA-256
  `AA3EE49D8E3A026FA67F1DF2A989C41CDB8E1F3C5A0BE5081C3DB50775B2691A`.
- Complete gate `round-int12` at tested docs HEAD `c8aa61f` against int11 exited **0**:
  - serial full xUnit **4,328/4,328**, TRX SHA-256
    `44604098B657DAE8D4D0D8765E5724F6E7981C7D1942B62FD93C3C74C7EE1F5A`;
    IncrementalTargeted **56/56**, TRX `C2C21B6C…D7BC850`.
  - AOT `publish/win-x64-aot-round-int12/tscs.exe`: SHA-256
    `DED7B3C6113A4E45D245917C0AEDFC5DB0B6B9104FC052FD6745FE21FEE6D791`,
    17,899,008 B, Version 0.4.0.
  - r6 check and emit: Vue **48→48**, Hono **67→60** with exactly **7 removed / 0 added /
    0 changed** in each variant, routing-controllers **0→0**, ts-essentials **0→0**.
    Authoritative full-stdout v3 reports `noNewRegressions=true` with clean anchors,
    identical inputs and identical artifacts; strict v2 diagnostic comparison exited 1 for
    the seven Hono improvements and remains diagnostic-only.
  - direct-Go artifact audit **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/
    changed/regressed. Frozen 105 remains 61 pass / 28 fail / 16 skip, 105/105 identical to
    int11; official 949 remains 749 pass / 70 fail / 130 skip, 949/949 identical, 944 stdout
    exact Go.
  - TypeNeg 45/60 Go-exact and 60/60 int11-exact, 0 added/removed; probes 9/9 + 3/3 + 6/6;
    LSP/Watch HostSmokes PASS; every independent audit gate true.

## Evidence and remaining boundaries

Independent evidence is separated under `artifacts/day/int12/{baseline,inputs,scripts,runs}`;
see `artifacts/day/int12/README.md`, `baseline/evidence-sha256.json`,
`baseline/realfinal-source-hashes.json` and the round audit summary. The failed test probes and
historical revisions remain in the read-only sibling's `artifacts/day/{real1,real2,real3,realFinal}/`.

The r6 residuals are now Vue 48 and Hono 60, with routing-controllers/ts-essentials 0;
frozen 105 28 failures / 16 skips and official 949 70 failures / 130 skips are inherited
unchanged. Existing `BadReceiver` TS2684, `flat-stages`, alias-display and
`priority-merge-negative` wording boundaries remain unchanged. Windows was exercised; Linux CI
was not run, and no formal performance claim is made.
