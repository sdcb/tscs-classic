# Experiment 0080: night liveB — WarmLab local-reuse scenarios, cold controls and timeout cleanup

Date: 2026-12-31 (Asia/Shanghai)

- Source worktree: `C:\Users\sdfly\tscs-workspaces\n31-liveA` on `night/n31-liveA`,
  base `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; the uncommitted `liveB` overlay was
  migrated into `night/n31-integrate` as local commit `91211fd` (12 files under
  `tools/LspWarmLab`, +3,492/−108, including four new files).
- Integration-only adaptation: `Program.cs` help and the existing allowed-artifact-root
  guard additionally accept `artifacts/night/night1`; `README.md` documents that root.
  The default `two-module` command, `artifacts/day` default, path-escape rejection,
  `tools/LspScenarios`, product LSP/Watch/Core code, version and deployment configuration
  are unchanged.
- Pins: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; read-only main-tree oracle
  `artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: independent tooling/functional evidence only; no compiler behavior change and no
  formal performance claim.

## Added behavior

- Default `--scenario two-module` remains the original two-project journey and is allowed
  in plain mode or with `--incremental-local`.
- Explicit `--scenario connected` and `--scenario components` require
  `--incremental-local`. They validate real local-reuse telemetry, invalidation,
  parse-error fallback/recovery, UTF-16 range edits, component independence and per-edit
  cold controls in fresh default-mode `tscs-lsp` processes.
- Telemetry validation checks all 17 fields plus conservation/asymmetric invariants
  (`modules == parsed`, `checked + skipped == modules`, `cyclic <= activeComponents`,
  skipped-component conservation, local-reuse shape, ineligible fail-closed rule and
  `observed=true`).
- Cold-control comparison records both signature canonical and full-field canonical
  diagnostics so message, source, tags, related information, code description and data
  differences cannot hide behind a matching range/severity/code signature.
- Timeout cleanup covers the cold-control initialize/observe/shutdown path as well as the
  existing hanging-child guard, recording `forcedTreeCleanup`, `resourceReclaimed`, active
  processes and `residualDescendantPids`.
- `WarmSelfTests` expanded from 11 to **26** checks, including the review counterexamples
  below and positive exact-match controls.

## liveA misjudgment revision

The earlier `liveA` run and its first self-tests contained two false-acceptance holes
which `liveB` revises and records as regression checks:

1. **Incomplete telemetry could pass.** The old validator accepted a record with
   `modules=parsed=0`, `entries=0`, `observed=false`, `activeComponents=0`,
   `skippedComponents=0` because the reduced subset still matched. The immutable source
   counterexample `n31-liveA/artifacts/night/liveB/counterexample-before-fix.json` records
   that check failing (`old validator accepted ...`). `liveB` requires all 17 fields and
   the conservation invariants; `selftest-final3.json` shows
   `audit-counterexample-incomplete-telemetry-fields-rejected` and
   `audit-counterexample-telemetry-conservation-rejected` both passing.
2. **Signature-only cold comparison hid full diagnostic differences.** The legacy
   canonical comparison considered a `message` difference equal; similar holes existed
   for `source` and extra fields such as `tags`. `liveB` adds
   `audit-counterexample-cold-legacy-signature-ignores-message`,
   `audit-counterexample-cold-message-mismatch-rejected`,
   `audit-counterexample-cold-source-mismatch-rejected`,
   `audit-counterexample-cold-extra-field-mismatch-rejected` and the exact positive
   `cold-full-fields-positive-exact-match`.

Retained failed iterations are not rewritten: `liveA` `connected-1` failed with
`edit telemetry count 1 != executed edit count 0` before `connected-final2` passed;
`liveB` `connected-final` had scenario/cold checks passing but failed because Go reported
`gracefulShutdown=false`, and the fresh `connected-final2` run passed with both servers
gracefully shut down. The final source `selftest-final3.json` is **26/26 PASS**; the
read-only `liveB` evidence also retains passing `components-final`, `two-module-plain-final`,
`two-module-local-final` and `timeout-fixed` (expected non-zero workload exit with the
timeout guard passing, forced tree cleanup and zero residual descendants).

## Night1 independent recheck

The migrated tool was built offline, single-node (`-m:1 -nr:false`), 0 warnings / 0 errors, then exercised serially by
`artifacts/night/night1/scripts/run-liveb-checks.ps1` with inputs, outputs and Go baselines
under `artifacts/night/night1/liveB/`:

- self-test: **26/26 PASS**, report SHA-256
  `49F2C35DCBE15DFF72972A9A823FCD024D502B8E5DF0A286151EEF497CB2A084`;
- default `two-module` plain: PASS, summary SHA-256
  `669D17B71CAA4B37BBF6C703300B04BD6142A4E42CAE886CA48418E7A51C5CBC`;
- default `two-module --incremental-local`: PASS, summary SHA-256
  `08CDBA6CA6A1B86629EB78B28F244EDD749D4BBC2C84A3F3B5ED82EDED711851`;
- `connected`: PASS, 13 telemetry records / 13 validations / 8 cold controls, summary
  SHA-256 `10167BACA9F57E05016E08980A6882F7BE10EDF0509A309C4274F29046ED6C2C`;
- `components`: PASS, 14 telemetry records / 14 validations / 10 cold controls, summary
  SHA-256 `0F9F00C746D82B50A7BF2C6F93F7B9F72DFCF0EB633CB0FD2885798CC54BB08F`;
- `timeout-check` (`--timeout-ms 100`): expected non-zero exit 1; timeout guard PASS,
  forced tree cleanup and resource reclamation true, 0 active processes, 0 residual
  descendants, summary SHA-256
  `B2B72596EAAEB48C1B6FBEF083A9EC849355D13E183B6E55DD52A548CFA34D48`;
- aggregate `liveB` check report: **6/6 PASS**, with single-process reuse, 0 critical
  differential differences and separated evidence paths for every run.

Remaining boundaries: these are short functional checks, not a 100-round dedicated-host
run; the Windows Job Object cleanup path is exercised while the Linux `/proc` fallback is
not. Combined compiler gate evidence is recorded in Experiment 0081.
