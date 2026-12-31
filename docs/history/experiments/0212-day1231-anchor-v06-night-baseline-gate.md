# Experiment 0212: day1231 v0.6 night anchor full baseline gate

- Date: 2026-12-31 (Asia/Shanghai), tscs 060 night / anchor.
- Status: **Accepted independent baseline revalidation.** Clean HEAD
  `30e7774afaab44d46b64dcc9c80e2310b5642513` passed the full serial main gate and
  extended gates recorded under `artifacts/night/anchor/runs/g1` (with supplemental
  rejected-attempt records preserved beside it). No version, product, tag, release, push,
  deployment or performance change was made; the local AOT still reports `Version 0.5.0`.
- Provenance: pinned Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed
  `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Shared day11 inputs remained read-only and were addressed by absolute path; outputs,
  fixed-Go baselines and candidate outputs remain separated under the anchor directory.

## Reusable short-path runner

- Authored `prepare-v06-anchor.ps1`, `run-v06-anchor.ps1` and `run-v06-extended.ps1` under
  `artifacts/night/anchor/scripts/` from the read-only day11 script set. The main wrapper runs
  every main stage serially through the single-node offline MSBuild/test protocol and then
  invokes the extended gates. A fresh `-Round` selects a fresh
  `artifacts/night/anchor/runs/<round>`; existing evidence is never overwritten.
- `baseline/pins.json` pins HEAD `30e7774`, the read-only day11 `g0` reference, 212 shared
  frozen inputs, and expected counts. Baseline hashes: `pins.json`
  `91E9083BE56808989E767592B22856B04D7FBA54C91EEDB631857B7434EA36E4`,
  `input-manifest.json` `61C678FFA9BEEB5DE8554C9DB767E016625B5CC0A66A0E6B8F85623975A07B42`,
  `day11-g0-evidence-sha256.json`
  `2F2D19B4041B218CE3C862198C46C9A3403D5125230FF17EA9B5AB6FBE103120`.
- The machine-readable anchor rollup is `artifacts/night/anchor/anchor-summary.json`
  (SHA-256 `95D12A12157C577EA5B7D891EF71D2A4A1E23DDEF550BD6EAE26E54E9737CE5D`).
- Two harness assumptions from the day11 reference were corrected in the copied anchor audit:
  it now verifies the previous day11 `g0` blind round as an exact 105/105 checkpoint with zero
  changed cases (not the earlier adjacent round's one change), and it resolves the isolated
  `v4-classic-schemas` input path. Rejected attempts are preserved: the original
  `audits/adjacent-round-audit.json` remains failed on `previousBlind105GatePassed` and is
  superseded by `audits/adjacent-round-audit-v2.json`; the initial Vue probe attempt using a
  raw source tree is retained in `extended/logs/vue-6gen.*` and superseded by
  `observations/vue-6gen-r2`; the partial five-case `aot-zod-g1` is retained and superseded by
  the complete `aot-zod-g1-r2`.

## Actual 0211 integration and historical accuracy

- Commit `30e7774` is the actual local integration of Experiment 0211, with parent `fb24301`
  (Experiment 0210). It changes five files (+149/-11): `Checker.cs` (+61/-11),
  `Checker.Jumps.cs` (+2), `VueTs2578HiddenDiagnosticsRegressionTests.cs` (+56), the 0211
  record (+28), and the history index (+2). There is no separate merge commit to look for;
  the single local commit is the merge point.
- The four candidate files are byte-identical to the read-only `d31-scopePatchD` files:
  `Checker.cs` `55A923FF6885CD26BF0DFE99C1EEDB50CD5CDF10867D40BEDC56133896488E76`,
  `Checker.Jumps.cs` `276E7E38AE7E50B81CFBD3BABDA43F9209C0FEFB921A634ACCDF5B2B0D923AAF`,
  the Vue regression test file `82F523D4897D993C7F4D82A57CF3FA229E2561159FACE69AD182ECEE0B6121FD`,
  and the 0211 record `89F348873FB59BD003F32850C2B3AC3DAD698A1E2A324805A02F13D74897BBBE`.
  The 0211 wording “Accepted uncommitted emergency candidate” was accurate for its original
  pre-commit experiment snapshot and is retained unchanged; it must not be read as the state
  of HEAD after `30e7774`.
- This anchor independently reran the full serial xUnit suite that 0211 did not run, and
  reproduced its retained counts. It also corrected a stale current-state figure: the Hono
  six-generation warm diagnostics are **39,39,39,39,40,39**, matching Experiment 0208, not
  the older `40/41` sequence previously left in `STATE.md`.

## Main gate (`artifacts/night/anchor/runs/g1`)

| Gate | Result | Key evidence |
| --- | --- | --- |
| Offline single-node Release build | exit 0, 0 warnings / 0 errors | `build/solution/` |
| Serial full xUnit | **4,624/4,624**, 0 failed | `test-results/full-serial/full.trx` SHA-256 `1BC1D456D7AF81EDC43EA61AFA004B98189EDB7C195F388B9C4E32063C4CBCFC` |
| IncrementalTargeted | **63/63**, 0 failed | `test-results/targeted-incremental-host/metadata.json` |
| Local Native AOT | **19,961,856 B**, SHA-256 `4B534F077424106CA4EBB751A8467ADF56D5EEC20A5120AA4CAA5CDED10BC0C2`, `Version 0.5.0` | `publish/win-x64-aot-g1/tscs.exe`; `build/aot/metadata.json` SHA-256 `410602A712C3D8F75EF498E12803C0D7397F5BD3E530CF87E8D792D22344B56A` |
| TypeNeg 60 | **49/60 Go-exact**, reference 49, candidate projection **60/60**, +0/-0 | `type-neg/gate.json` SHA-256 `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30` |
| Blind 105 per-case | **74 pass / 15 fail / 16 skip**; raw stdout **81/89 executed**, 8 mismatches, 16 double-missing skips excluded; candidate/oracle/status **105/105**, changed 0 | `blind-13x6/results.json` SHA-256 `A2FF64220B74C9FE23B8990AA06E2FCF3D5B1B71EF5D94146EF8EEB2BB74BEF8`; audit `1A9C9F032D198B527C28B5770930093FC9129A66B1F407092692B1D4DC01416C` |
| Official 949 per-case | **754 pass / 65 fail / 130 skip**; raw stdout **819/819 executed**, 130 skipped excluded; projections **949/949**, changed 0 | `official949/invocations.json` SHA-256 `6089D045D0431FBA305035330251316C20AE60D3C2B5F08CCD1150EE2E883611`; audit `964893E3F11C1767CCF2FCC35BF66CB03206C5D2A2F5D60827303C347F32407B` |
| R6 default check/emit | Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0** in both passes; strict unchanged vs day11 `g0` | `r6-check-default/anchor-summary.json` `434830B7C1BF70173223A288CC5C988B5CB2424FA126A9385AE4BFCDC071FC25`; emit `BD482B42754A7F0528A47BA4C1D4AD093BC34CB0D0D9AEC7170025046957D6D9` |
| R6 922 artifact audit | **922/922** byte-identical to fixed Go (461 JS + 461 maps), 0 missing/extra/changed, 0 regressions vs day11 `g0` and vs `d31-scopePatchD g1` | `audits/r6-artifacts-direct-go-v2.json` `8904D94046AE8753D9604CE6D7ED92DAA19C7918A6F7133B9A04C46E865F0092`; `audits/r6-artifacts-vs-scopepatchd-g1.json` `6CF61B11ECB993AC6982E99AC35FC5F359F4CD3868F3D2F353A4B5CCA2AB2059` |
| R6 full-stdout vs scopePatchD `g1` | `anchorsClean=true`, `completed=true`, `inputsIdentical=true`, `artifactsIdentical=true`, `noNewRegressions=true` | `comparisons/r6-check-emit-vs-scopepatchd-g1-v3-full.json` SHA-256 `308C182CB5CEE18E41B72F730ADBC4B5686CCACE7681BCD8599580ABC3D9A10F` |
| Probes | night-order matrix **9/9**, emit check **3/3**, alias repro **6/6** equivalent to day11 `g0` | `probes/matrix/`, `probes/emit-check/`, `probes/alias-repro/` |
| LSP / Watch host smokes | both PASS | `smokes/summary.json` SHA-256 `C52D4DA80AFC606295DEB5CCD18AD73E2D1172D5476CAC9D6140CF9F2DDF39CF` |
| Corrected adjacent audit | **33/33 PASS** | `audits/adjacent-round-audit-v2.json` SHA-256 `E2436CB12A0E0EFFE9AF5BD646E0781BD59E0736D54E9CED0F135E6A20F64A61`; summary-v2 `4C13EEC8D28E4A48A5BC7369D927C8593353F7EDA571DD9F80B38E9A68F829D4` |

## Extended gates (`artifacts/night/anchor/runs/g1/extended`)

- Real Vue six-generation: five Incremental/local reuses, callbacks
  **14/14/28/28/14**, shadow **0**, **33** diagnostics, 123 reused sources per reused
  generation, cold/warm/library equality true. Summary SHA-256
  `9792810186869BC7D41F1A71B6E8E0FCB8A9FE8BFDD2B58AD422F59A7E85E647`.
- Real Vue API break/recovery: 7 generations, diagnostics
  **33,50,33,141,33,37,33**, one conservative **163**-callback pass per generation, shadow
  **0**, `localReuseApplied=false`, cold/warm/library equality true. Summary SHA-256
  `467F34EB5E732677A06C18F9F69C755CFB6DB5674FA69F91154A0D40BBB52D1B`.
- Real Hono six-generation: **6/6 PASS**, diagnostics **39,39,39,39,40,39**, cold
  callbacks 204 each, warm callbacks **204→63→32→12→203→203**, loaded-library order
  equal and callback consistency true. Report SHA-256
  `72A255FB886FC54D2CEE283AC8E9583C8EFF52C4F9C1BBE392D326551CBC1FE7`.
- 320-step observer: default **6/345/3,477**, local **7/351/3,544**, both passed with
  0 failed assertions and `formalPerformanceClaim=false`. Reports:
  default `B6D5C29555BFEA2247F858421F241582DA9A54604BE92A43D2E95847D8ACCD5C`, local
  `656AF749DD86F55661CFEAC51EBFE080542BF4FF21E53A60262D6E491270C838`.
- Bounded AOT Zod, eight cases (`classic-plus-coerce`, `-coerce-number`, `-coerce-string`,
  `-coerce-types-only`, `classic-plus-compat`, `v4-classic-outer`, `v4-classic-schemas`,
  `negative-interface-lazy3`), all under **1536 MiB process + 1536 MiB Job / 40 s**:
  **8/8** exit and normalized stdout match fixed Go, inputs unchanged, Job attached, no
  timeout/OOM (peak 1,148.6 MiB process / 1,149.9 MiB Job); raw stdout exact 0/8 only
  because of the known Go LF vs candidate CRLF output convention. Evidence:
  `artifacts/night/anchor/aot-zod-g1-r2/` and `extended/summary.json` SHA-256
  `50E2488F5A59848952B48851E8C6301AA1E5F9467BD89EAA26E3FF01F2B55783`.

## Residuals and boundaries

- Retained baseline residuals: TypeNeg 49/60, blind105 15 fail / 16 skip plus 8 raw
  stdout mismatches, official949 65 fails, R6 Vue 33 / Hono 39. TS2774 short-circuit
  `&&` and stripped-directive/queryEdgeD evidence remain as recorded in Experiments
  0208–0211 and were not changed by this anchor.
- This is a correctness baseline only. Elapsed times were observed on a busy shared host and
  are not cited as performance results; no speedup or performance claim is made.
