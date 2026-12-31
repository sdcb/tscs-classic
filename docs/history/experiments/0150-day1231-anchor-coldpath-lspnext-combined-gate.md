# Experiment 0150: day1231 anchor coldPath + lspNext combined full gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean HEAD
  `729fba60e4ef8ea9868c72d72b918537d09e3099` passed the complete serial gate in
  `artifacts/night/day1/runs/c0` against the read-only local baseline
  `artifacts/night/anchor/runs/a0` from Experiment 0147. Per-item commits are `cea95bf`
  (coldPath, Experiment 0148) and `729fba6` (lspNext, Experiment 0149) on top of `fec64bd`.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. The fixed Go,
  `anchor/runs/a0`, and sibling trees remained read-only. No subagents, cross-thread messages,
  goals, network, cleanup/deletion of prior evidence, push, release, version/tag, deployment or
  weakened tests occurred.

## Integration and rollback disposition

- ColdPath migrated the exact sibling source and test plus its rejected-iteration record as
  Experiment 0148; targeted verification passed **11/11**, with duplicate-overload and
  enum/namespace ordering probes matching Go and `a0`. No combined regression appeared, so no
  rollback patch was required.
- lspNext migrated the exact sibling tool and test delta plus its rejected-iteration record as
  Experiment 0149; targeted cohort **27/27** and real stdio incremental diagnostics **10/10**
  passed, covering watched-files refresh and cancellation. No combined regression appeared, so
  no rollback patch was required.
- `artifacts/night/day1/` separates 212 frozen inputs, day1 baseline pins/manifests, authoritative
  outputs under `runs/c0`, fresh observer outputs and fresh joinedC outputs. Day1 orchestration
  validation on `runs/v01` reported parse errors 0, static pass, forbidden hits 0, guards
  **15/15** and host DryRun pass; full DryRun `runs/dry0` exited 0.
- Baseline pins SHA-256
  `C070EF01E5C8F27C13946A3FB5E5AE41A0BBF598E5BB934FCAC84C7772440FF4`; input manifest
  `969A81A4CE61D1A6A3F4E9EC2DE7F01DBAA08B45F4D5F296790753CE8CF3431F`; 41-file `a0` evidence
  manifest `6D6E756191625BFD7ACC2F3020EA24F7BE8F59FE1A32DE1E48A4AA00CF4DF5B3`.

## Authoritative combined gate `runs/c0`

- Single-node Release build (`-m:1 -nr:false`, no shared compilation/build servers, offline
  NuGet source) exited 0 with 0 warnings / 0 errors and a clean worktree at `729fba6`.
- Single serial full xUnit **4,490/4,490** (`full.trx` SHA-256
  `D5EEF53481FEE23E55B1E388C0E0CF876BA1D275F6F425008F9C0DB8A75BEBC5`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/c0/publish/win-x64-aot-c0/tscs.exe`: **19,859,968 B**, SHA-256
  `97FDE21DCE814B7318EB2939145F89237545387A809E5D3739C5576E7178B45A`, reports
  `Version 0.5.0`.
- The baseline `a0` AOT SHA-256 `0501AA2A57A2D95AA1986CFBC326D159FC5F446F305D62C1FE6159195862B5FF`
  is a **locally rebuilt executable hash**, not a GitHub release attachment; likewise
  `97FDE21D…7178B45A` is this local gate's candidate executable hash. GitHub release assets
  and their published checksum manifest are separate from local evidence and were not changed.
- Probes: matrix **9/9** a0-identical (8/9 Go-exact with unchanged legacy `file-order`
  residual), emit **3/3** a0-identical, alias **6/6** equivalent. TypeNeg **45/60** Go-exact
  and **60/60** a0-exact; `type-neg/gate.json` SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- Blind105: strict adjacent candidate projection **105/105**, 0 changed vs `a0`, statuses
  **66 pass / 23 fail / 16 skip**; executed non-skip **89**, raw stdout exact Go **73/89**
  (16 mismatches, 0 one-sided missing, 16 double-missing skips excluded); audit SHA-256
  `7A85868B8D4C81FBF5757C90CF0C0FD55CF5D0B1B1C0BEC71C62DD9CB9F7503E`.
- Official949: strict adjacent projection **949/949 identical**, 0 changed vs `a0`, statuses
  **754 pass / 65 fail / 130 skip**; executed non-skip **819**, raw stdout exact Go **819/819**
  (0 mismatches, 0 one-sided missing, 130 double-missing skips excluded); audit SHA-256
  `3FF6747A6E4FBB55F64D015C1D0403D2F4C365B85F93958A2EFB26556D7E8F23`.
- R6 check/emit: strict v2 diagnostic exit 0; Hono **45**, Vue **42**, routing-controllers **0**,
  ts-essentials **0**; added/changed/removed 0, input identity true; authoritative v3
  `noNewRegressions=true`, `allArtifactsIdentical=true` (SHA-256
  `257C17A1076096E4608379FA6E66E33A4F3760942987E04D5377396E21BE5A9A`); direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps), 0 changed/regressed vs `a0`; audit
  SHA-256 `3B8533C76372B8B9A2D7B9D24091FCED6B472E0D68669454A038280281DE4D1F`.
- LSP and Watch host smokes passed (`smokes/summary.json` SHA-256
  `AA03E412CA2963647B31A93169D71606DFDED29785334541F007ECF899D8286D`). Combined adjacent
  audit **31/31**, failed 0, verifying 212/212 day1 inputs, 41/41 read-only `a0` evidence files,
  strict raw stdout/status parity and reference pins; audit SHA-256
  `2360681B71C38628B754FC1DB0A6108E24625A148F36DDB7A9E335FA0DA77D71`; round summary SHA-256
  `48A41ACF3F7143BC28EBC98524228E76F2CD5EA94A31C627618EC440D58B4026`.
- Read-only baseline checks remained unchanged: `a0` executable `0501AA2A…5862B5FF`, round
  summary `3E88BF28…F696BE2`, adjacent audit `82479E01…C4511C3`.

## Fresh observer and Hono acceptance

- Fresh observer and joinedC helper builds against integrated Core DLL SHA-256
  `4F14A29380B1EF0817D5FCF8D18BD66B154EFDA6096292403866FBEB4BBE386C` both exited 0 with
  0 warnings / 0 errors.
- 320-step default: **6 scenarios / 345 generations / 3,477/3,477 assertions**, failed 0,
  checked 2,814, skipped 1,015, fallbacks 170, `formalPerformanceClaim=false`; report SHA-256
  `3D72C983690AE0EB9EEE6C02D5F2AE9588D2BD803995C83EBC82B576B093D6F4`.
- 320-step local: **7 scenarios / 351 generations / 3,544/3,544 assertions**, failed 0,
  checked 1,898, skipped 2,626, fallbacks 102, `formalPerformanceClaim=false`; report SHA-256
  `47CF43D915F0EF75FC955A7E5C812C4B674AAFF08874D95A7E66C322CA3B0AC2`.
- Hono six-generation: **6/6 PASS**, warm/cold diagnostic counts
  `45, 45, 45, 45, 46, 45`, 47-library order equal each generation, checker callbacks
  consistent with sequence `204→63→32→12→203→203`; report SHA-256
  `1B2ACAC1C89C7D43FAD25879375BA5AFADAE242A91995010A45F975F5C6FEA54`.

## Rejected/hold and residuals

- Rejected/intermediate iterations remain recorded in Experiments 0148 (duplicate first group
  entry, missing fixture `export default`, integer-rounded allocation summary) and 0149
  (two-module FullRebuild fixture, 26/27 watcher-refresh failure, incomplete probe v1). No new
  combined regression or rollback was needed.
- Residuals are unchanged: official949 65, R6 Vue 42 / Hono 45, blind105 23 failures / 16 skips,
  TypeNeg 45/60, legacy `file-order`, and the pre-existing duplicate-interface parser/binder
  boundary noted in Experiment 0148. No formal performance claim or speedup is made.
