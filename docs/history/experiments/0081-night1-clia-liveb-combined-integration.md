# Experiment 0081: night1 cliA + liveB combined integration gate

Date: 2026-12-31 (Asia/Shanghai)

- Starting/adjacent baseline: `9e032c3e547948f8b0c65ef8a324b553076e8e4c` and the
  read-only clean gateA round
  `artifacts/night/gateA/runs/round-9e032c3-baseline`, whose adjacent reference label
  is `gateA-9e032c3` and whose AOT binary is
  `publish/win-x64-aot-round-9e032c3-baseline/tscs.exe` (17,899,008 B, SHA-256
  `0560CFCAF0417EE50DED6F3A4ED500586622E3665DFE084DE3AA3E178D6A7591`).
- Fixed pins: Go checkout `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, clean; main-tree oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Local commits before the combined gate: `4d8b5e7` cliA source (three non-Checker
  files), `91211fd` liveB WarmLab tool (12 files), and `7279de5` Experiments 0079–0080
  plus index. The complete combined round ran at `7279de5`; this Experiment 0081 and
  index entry are the final documentation closeout.
- Evidence root: `artifacts/night/night1/`, with isolated 212-file `inputs/`,
  `baseline/` pins plus reusable cliA reference data, `scripts/`, `liveB/`, and
  `runs/round-night1-combined/`. No push, release, version, deployment, network,
  cleanup, old-evidence edit, or whole archived-tree restore was performed.

## Targeted evidence before the combined gate

- cliA: offline single-node Release build 0 warnings / 0 errors; targeted **71/71**
  (TRX `886096A60003F46DBAB022176758C9E24D7F5A1FEA82618C93C8056BC9305133`)
  and **22/22** (TRX
  `7BD0D3FB695B3A713D4754F003808EFA8E0F0B2297210EADF6136C34B00D2BD3`).
  The deterministic fixture evidence remains 3 baseline / 5 candidate processes per
  mode; the source JSON `method.processesPerVariant: 3` label is not used for the
  candidate count. Reusable evidence is copied to
  `artifacts/night/night1/baseline/clia/`, and gateA's AOT hash is recorded in
  `baseline/clia-reference.json`; deterministic allocation counts are not a wall-time
  performance claim.
- liveB: offline single-node `LspWarmLab` Release build 0 warnings / 0 errors;
  `run-liveb-checks.ps1` **6/6 PASS** — self-test **26/26**, default two-module plain
  and `--incremental-local`, `connected` (13 validations / 8 cold controls),
  `components` (14 validations / 10 cold controls), and expected non-zero timeout with
  timeout guard passing, forced tree cleanup/reclamation and zero residual descendants.
  The recorded liveA misjudgment revision and retained failed iterations are in
  Experiment 0080; full liveB reports remain under `artifacts/night/night1/liveB/`.

## Combined full gate — `runs/round-night1-combined`

The single serial combined round exited **0**:

- Serial full xUnit: **4,328 / 4,328**, failed 0, error 0, timeout 0; TRX SHA-256
  `99AC94EB966BF3E20B7E9A24FCC6F79F0808BCE0F3732CE89E160C35F9A2C453`.
- IncrementalTargeted: **56 / 56**, TRX SHA-256
  `AD700BDA699635DF9B0232F112CA9F4CB60380D5C67BAA4004847CCD419C013C`.
- Native AOT: `publish/win-x64-aot-round-night1-combined/tscs.exe`, **Version 0.4.0**,
  17,904,128 B, SHA-256
  `E61A5D0F2F1F0FCE726C6A15A82B61947C8F9A653E93939D1576B84A37948F14`.
- Probes: matrix **9/9 match gateA reference** (8/9 also match Go; inherited
  `file-order` TS2304 residual), emit **3/3 match reference**, alias repro **6/6
  equivalent** with unchanged inputs and matching outputs.
- typeNeg: 60 cases, **45/60 Go-exact**, **60/60 gateA-exact**, 0 added, 0 removed,
  0 regressions; `audits/` typeNeg gate passed.
- Blind105: **105/105** candidate and oracle projections identical to gateA; statuses
  **61 pass / 28 fail / 16 skip**; stdout exact Go 84.
- Official949: **949/949** candidate full projections identical to gateA; statuses
  **749 pass / 70 fail / 130 skip**; **944/949 stdout exact Go**.
- R6 check and emit: exact diagnostic positions against gateA, **0 added / 0 removed /
  0 changed** in each variant; residual diagnostics Vue **48**, Hono **60**,
  routing-controllers **0**, ts-essentials **0**. Strict v2 diagnostic exited 0; full-stdout
  v3 has `allAnchorsClean`, `allProjectsCompleted`, `allInputsIdentical`,
  `allNoAddedDiagnostics`, `allArtifactsIdentical`, `noNewRegressions` all true.
- R6 direct-Go audit: **922/922 byte-identical** artifacts (461 JS + 461 maps), 0
  missing, 0 extra, 0 changed vs gateA, 0 regressions.
- HostSmokes: LSP and Watch both passed. Round audit summary gates are all true.
- Adjacent-round audit: **24/24** checks passed, 212 isolated input hashes verified
  with 0 mismatches, fixed oracle/Go/upstream pins verified, and no new regression in
  any compiler or host gate. No item required quarantine or revert.

## Evidence paths

- `artifacts/night/night1/runs/round-night1-combined/audits/round-audit-summary.json`
  (SHA-256 `7A0C4CF582FD9BF15C3725E54DD6E6ABD9D49B564D3132ABF324A0ECECF042C7`)
- `artifacts/night/night1/runs/round-night1-combined/audits/adjacent-round-audit.json`
  (SHA-256 `CD6B7DBD0E24241B7F8F1E4B5C0860A056CB0D65063D496F1E5C01D3F5D13F9B`)
- `artifacts/night/night1/runs/round-night1-combined/audits/r6-artifacts-direct-go-v2.json`
  (SHA-256 `B19725F16C386FA12297F9E114C8FF8F8B79668E49FC9343B6256B0C32053293`)
- `artifacts/night/night1/runs/round-night1-combined/comparisons/r6-check-emit-vs-gateA-9e032c3-v3-full.json`
  (SHA-256 `C22DC4CFC05B8E4BC2B4D4C99672BEF754DEA1C75B0926358C6456B50EED028F`)
- `artifacts/night/night1/baseline/pins.json`, `input-manifest.json`,
  `clia-reference.json`, and `liveB/selftest.json` plus per-run separated evidence.

## Remaining boundaries

Inherited residuals are unchanged from gateA: R6 Vue 48/Hono 60; Blind105 28 failures
and 16 skips; Official949 70 failures/130 skips (944 stdout-exact Go); typeNeg 15
non-Go-exact cases; matrix `file-order` and emit-fixture Go differences. liveB's short
functional runs are not a formal 100-round timing run, and the Linux `/proc` fallback
remains unexercised. cliA's deterministic allocation reduction still requires a quiet
formal A/B before any wall-time claim.
