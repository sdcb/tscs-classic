# Experiment 0222: day1231 anchor a2 combined migration gate

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / a2.
- Status: **Accepted combined gate.** Gate HEAD `4248ff5` (items `cca791d`, `533d340`,
  `a41854a`, `783579d`, `8982a49`; `4248ff5` only aligned two existing telemetry expectations
  to the new `inc` scope) passed the full serial main and extended gates. The direct adjacent
  reference is the read-only `a1/runs/g1` baseline (`ea42004`, 4,631 tests); the historical
  product baseline cited by the round is `30e7774` / 4,624 tests. No version, release, tag,
  deployment, configuration, push, network access or performance change was made.
- Provenance: pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Shared frozen day11 inputs (212 manifest entries), `usage-classic-minimal`, and the three
  frozen real-project checkouts stayed read-only. All a2 evidence is isolated under
  `artifacts/night/a2/`, with inputs, fixed-Go baselines and candidate outputs separated.

## Migrated items and preserved provenance

- **0217 / `p06-inc` — `cca791d`:** bounded fail-closed API-change dependent recheck scope.
  Item targeted cohort **96/96** passed. `inc` callbacks were explicitly rechecked in the
  combined run: Vue six-generation stable edits remain `14/14/28/28/14`; Vue API-break states
  remain `163` callbacks each; Hono warm callbacks remain `204→63→32→12→203→203`; all shadow
  counts remain 0 with exact library equality. Existing Watch/LSP scenarios involving a
  directly referenced changed export now correctly report `localReuseApplied=true` with the
  same `checked/skipped/entries` counts and cold parity.
- **0218 / `p06-vue` — `533d340`:** strict StringLike union `+` result; item targeted **58/58**
  (including new class 3/3) and exactly three C1 Vue diagnostics removed.
- **0219 / `p06-forin` — `a41854a`:** `for...in` extracted string-key target check and assigned
  flow; item targeted **21/21** and exactly two C9 Vue diagnostics removed.
- **0220 / `real` — `783579d`:** frozen extension-pool record and replay tool migrated. The
  replay script is preserved verbatim at
  `artifacts/night/a2/scripts/provenance/real/replay-frozen-projects.ps1` with SHA-256
  `595FDCDDBF852E7EFF6C72F9FDA36223C9214CE1A6A277A6C1F92F78D199EA8F`; all 30 sibling tool
  sources are preserved with SHA-256 verification under `artifacts/night/a2/scripts/provenance/`.
- **0221 / `kyFix` — `8982a49`:** optional-chain assertion-parenthesis context; item targeted
  **3/3**; exact source/test files remain byte-identical to `p06-real`, and the original
  rejected/failed replay stages remain preserved in the 0220/0221 records.
- **0214 evidence correction — `9782a22`:** Experiment 0214 now states that
  `diagnostics/key-format-equivalence.json` contains only verifier process metadata, not a
  machine-readable zero-mismatch result; the zero-mismatch claim is attributed to the recorded
  verifier report and permanent tests instead. No historical file was altered by this wording.

## Rejected/failed stages retained

- First full xUnit round `artifacts/night/a2/runs/g1` (HEAD `8982a49`) ran all **4,642** tests:
  **4,639 passed, 3 failed**; its TRX is preserved (`48C63F53…F70D6703`). Two failures were
  stale telemetry expectations (`localReuseApplied=false` vs the new exact `true` behavior in
  `WatchIncrementalModeTests` and `LspIncrementalDiagnosticsTests`); they were corrected without
  changing checked/skipped/entries or cold parity assertions. The third,
  `WatchSafeEmitTests.EmitOptIn_MatchesColdCompile...`, passed its isolated rerun **1/1** and
  was retained as a host-load timing flake without changing the test. Commit `4248ff5` contains
  only the two telemetry assertion updates; fresh round `runs/g2` then passed
  **4,642/4,642**.
- Extended audit harness corrections are preserved, not overwritten: the initial
  `extended/audits/stripped-vue.json` recorded a false residual-extras calculation (29 vs the
  correct location/code-excluded value 28); corrected `stripped-vue-v2.json` passes. Failed
  audit retry logs for audit setup/path corrections remain under `runs/g2/extended/logs/`.
- The strict legacy v2 R6 diagnostic comparison exits **1** for the expected five Vue removals;
  that strict failure and full v3 comparison are retained. No oracle, baseline, test
  expectation or residual was changed to hide it; the independent exact-target audit is the
  only authority for the five allowed removals.

## Combined main gate (`artifacts/night/a2/runs/g2`)

| Gate | Result | Key evidence |
| --- | --- | --- |
| Offline single-node Release build | exit 0, 0 warnings / 0 errors | `build/solution/` |
| Serial full xUnit | **4,642/4,642**, 0 failed (4,624 baseline + 11 new permanent tests + 7 a1 items) | `test-results/full-serial/full.trx` SHA-256 `6B24C5425D879E8B81804ECF4C19FA7FF7290EEC1C165B51E335FCF1FB242E7E` |
| IncrementalTargeted | **63/63**, 0 failed | `test-results/targeted-incremental-host/metadata.json` |
| Local Native AOT | **19,973,120 B**, SHA-256 `68FE517184E2A24A2F3F845D53E2245D235482EC9DD58FB221C214C6C5AF3AC1`, `Version 0.5.0` | `publish/win-x64-aot-g2/tscs.exe`; metadata `FEFD9B080E200F7D57804D8B95DBCA9CB76E9D834053F50F631D678A3D1A3AE0` |
| TypeNeg 60 | **49/60 Go-exact**, 0 change vs a1; candidate projection **60/60**, +0/-0 | `type-neg/gate.json` SHA-256 `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30` |
| Blind 105 per-case | **74 pass / 15 fail / 16 skip**; raw stdout **81/89 executed**, 8 mismatches, 16 double-missing skips excluded; **105/105** projections, 0 change vs a1 | `audits/blind105-per-case-audit-v2.json` SHA-256 `AFCCE553871A20B5498B4C113319A9A7F0264358C99A2F5708AE4F7E61B96287` |
| Official 949 per-case | **754 pass / 65 fail / 130 skip**; raw stdout **819/819 executed**, 130 skipped excluded; **949/949** projections, 0 change vs a1 | `audits/official949-per-case-diagnostics-v2.json` SHA-256 `DD386EF3DCA7C7D34444D7B4270BD7C90ED979160839641B44DC39A885012342` |
| R6 check/emit | Vue **33→28**, Hono **39**, routing-controllers **0**, ts-essentials **0** in both passes | `r6-check-default/`, `r6-emit-default/`; v3 compare `D79E78955D8378BF1914574DDD3646C5048E9FB5D24EFE73B30AD9A0840B254E` |
| R6 exact improvement audit | **5/5 exact Vue diagnostics removed**, 0 added, 0 same-position changed, all other stdout bytes identical, check==emit, 922/922 direct-Go artifacts, 0 regressions vs a1 | `extended/audits/r6-targets.json` SHA-256 `54AC10EE8333BB732389574D6CFB615F69AC0C95B13EF3484FCED85072BE53C1`; `audits/r6-artifacts-direct-go-v2.json` `9ADEAD34B7A1EFC90AB9CC1C07085B69A275AABA11FE26DFC0538F7B486914B7` |
| LSP / Watch host smokes | both PASS | `smokes/summary.json` SHA-256 `7224D85565CEE8235940E037559F7F4D0C5BC3B2F0C01D6CF45186B9FF242F56` |
| Adjacent + rollup audit | **33/33 PASS** | `audits/adjacent-round-audit.json` `35AC9619BB1393F15B4F270E494877F916D66EA53E8D94AD9D23791CDD8C7338`; summary `D79056F6336B50F651CF3F840D3C7AF10FA1726B77E9052B4D05F7E25C2046A2` |

The five independently allow-listed Vue removals are exactly:
`parser.ts(1044,10) TS2405`, `parser.ts(1045,19) TS2454`,
`cacheStatic.ts(122,13) TS2345`, `transformText.ts(102,15) TS2345`, and
`vSlot.ts(362,11) TS2345`. The filtered byte comparison against a1 proves that every other
byte of check and emit stdout, line order and formatting is unchanged; all four project
artifacts remain **922/922** byte-identical to fixed Go.

## Extended gates (`artifacts/night/a2/runs/g2/extended`)

- Real Vue six-generation: callbacks **14/14/28/28/14** after 163 baseline, diagnostics
  **28** in every generation, shadow **0**, 123 reused sources, cold/warm/library equality
  true. Summary SHA-256 `FE9091098794A788823C92E8554BDDB6D8DD90658F1C6CABFFD9FF3AB9FDDA3E`.
- Vue API break/recovery: diagnostics **28,45,28,136,28,32,28**, every generation a single
  conservative **163**-callback pass, shadow **0**, `localReuseApplied=false`, equality true.
  Summary SHA-256 `F95A9A82BB09791E34EF010341E35AD245B75AF6B5D7FB67E5D6954E9EB4F0A6`.
- Hono six-generation: **6/6 PASS**, diagnostics **39,39,39,39,40,39**, cold callbacks 204
  each, warm **204→63→32→12→203→203**, library order equal and consistency true. Report
  SHA-256 `72A255FB886FC54D2CEE283AC8E9583C8EFF52C4F9C1BBE392D326551CBC1FE7`.
- 320-step observer: default **6/345/3,477** (`E7FE459807A82413BA6E4376E6CF6C18608D61A2030A29B613C171287C84BB25`),
  local **7/351/3,544** (`F76DFB448483D9A4F35955E01DDFD3E070119B7BFB88FDDF3E55FD6CC54A4E1B`), both
  passed with 0 failed assertions.
- AOT Zod **9/9** under **1536 MiB process + 1536 MiB Job / 40 s**: the preserved eight cases
  plus `usage-classic-minimal` all exited 2 with fixed-Go normalized stdout exact, unchanged
  inputs, attached Job and no timeout/OOM; peaks **1,153.8 MiB process / 1,155.1 MiB Job**.
  Raw stdout exact is 0/9 only from Go LF vs candidate CRLF. Evidence under
  `artifacts/night/a2/aot-zod-g2/`.
- Stripped-directive Vue: Go **7** diagnostics, candidate **35** total, **7/7** Go
  location/code matches, **6/7** exact blocks (known `useModel.ts(111,3)` `Ref<any, unknown>`
  vs `Ref<any, any>` wording), and **28** residual extras (down from 33). Corrected audit
  `extended/audits/stripped-vue-v2.json` SHA-256 `34379697DE39A1159B7C15AFA0BA70702DF712C02CA7F380328AC0E17FE1AE5C`.
- Frozen extension replay, 3 projects / 5 variants, serial: `type-fest/check` passes with
  3/3 diagnostics; `ky` check/emit retains its 7-diagnostic gap while emit is **62/62**
  byte-identical to Go; `react-hook-form` check/emit retains its 27-diagnostic gap while emit
  is **120/120** byte-identical. Diagnostics are unchanged from the 0220 baseline, binaries
  unchanged during replay, and the expected overall full-pass count remains **1/5**.
  Summary SHA-256 `CA53A0825431B77A35D21A1607E9FDAEC8302528574B633C8ACB1DE3619CEE4A`; audit
  `extended/audits/real-replay.json` `8E5A2AAD07342DF5F1C4A81458EE01745C683A0392B0F4C19FA532D5994A132E`.

## Remaining boundaries

- Vue now has **28** R6 residual diagnostics and Hono **39**. TypeNeg remains 49/60,
  official949 65 fails, blind105 15 fail / 16 skip with 8 executed raw mismatches, and all
  historical TypeNeg/blind/official evidence is unchanged. The real-project diagnostic gaps
  (`ky` 7, `react-hook-form` 27) are intentionally not suppressed; no performance claim is
  made. `git diff --check` passes from `af31149` and `30e7774` to the gate HEAD.
