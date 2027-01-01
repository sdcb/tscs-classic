# Experiment 0250: jan crash2 empty-exponent TS1124 diagnostic contract

> Integration provenance (2027-01-01): migrated from the `j03-qa` uncommitted final change and kept its original Experiment 0250 number; the combined integration is recorded in Experiment 0255.

- Date: 2027-01-01 (Asia/Shanghai), jan-qa crash2 review follow-up.
- Status: **Accepted direct-defect correction; Experiment 0249 EOF guard and replay benefit preserved.** Base HEAD `8500b3e`; working-tree product/test changes remain limited to `src/TypeScriptCS.Core/Syntax/Scanner.cs` and `tests/TypeScriptCS.Tests/ScannerTests.cs`. Experiment 0249 and its evidence remain unchanged and are superseded only for the empty-exponent negative expectation. No commit, AOT, full suite, performance sample, network access, version change, input change, or reselection was performed.
- Provenance: fixed `typescript-go` HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; TypeScript submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`; fixed oracle SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen 0.6.0 AOT candidate SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`; existing runner SHA-256 `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`.

## Independent contract reproduction

- The review's HOLD finding was verified from fixed Go source, generated diagnostics, and actual executables rather than accepted statically. On exact EOF input bytes `0e` in a minimal `noEmit` project, all tools used the runner's `--project tsconfig.json --pretty false` contract:

| Tool | Exit | Output |
| --- | ---: | --- |
| fixed Go oracle | 2 | `zero-exponent.ts(1,3): error TS1124: Digit expected.` |
| frozen 0.6.0 AOT | 2 | `zero-exponent.ts(1,2): error TS17008: An exponent value in a numeric literal must be specified.` |
| current managed before crash2 fix | 2 | same legacy TS17008 output as frozen AOT |

- Fixed Go `Scanner.scanNumber()` consumes an empty exponent fragment and calls `diagnostics.Digit_expected`; the generated table defines code **1124**, text `Digit expected.`, and `Scanner.error()` records zero length at current `s.pos`. C# generated table already defines `[1124] = "Digit expected."`, while TS17008 is the JSX missing-closing-tag diagnostic. The previous C# line emitted custom text at `[e]` span (column 2) and the Experiment 0249 negative test incorrectly asserted TS17008.
- Evidence: `artifacts/jan/crash2/repro/contract.json` (pre-fix), SHA-256 `3B243CA7ED9515D9D59C74EE24CED1256631B9E9A74925CC099DEA5EADE44391`.

## Accepted correction and permanent tests

- In `Scanner.ScanNumber()` empty-exponent branch, replaced `ReportError(17008, TextSpan.FromBounds(exponentStart - 1, _position), customText)` with `ReportError(1124, new TextSpan(_position, 0), DiagnosticMessages.Format(1124))`. This matches fixed Go code, message, and EOF zero-width position while retaining the accepted `if (!AtEnd && Current == '.')` EOF guard.
- Kept positive test `ScansZeroNumericLiteralAtEndOfFileWithoutReadingPastBuffer` unchanged. Updated negative test `ReportsMalformedZeroExponentAtEndOfFileWithoutThrowing` to assert code 1124, message `Digit expected.`, and `TextSpan(2, 0)` at EOF while still expecting token text `0e` and `EndOfFileToken`.
- Targeted offline single-node xUnit (`-m:1 -nr:false`): **2/2 passed**, zero skipped. TRX: `artifacts/jan/crash2/test-results/scanner-eof-zero-crash2-fixed.trx`, SHA-256 `182A76DAACF2E5CB86F0A058E9146570E5CD38BA3EF5B6D9EB01A65BE70223BF`.
- Post-fix direct reproduction now shows fixed oracle and current managed candidate both exit 2 with `zero-exponent.ts(1,3): error TS1124: Digit expected.`; frozen AOT remains the immutable legacy TS17008 baseline. Evidence: `artifacts/jan/crash2/repro/contract-after-fix.json`, SHA-256 `22AB1CA36922FFD5B155B75538B690E9AD33A6D261515D8F7448E9F4B380B6AF`.
- Managed Release candidate (`Version 0.6.0`, no AOT): `tscs.exe` SHA-256 `BF01AF5144185266AA9E98591FD395C6851EA59870610E5C319CF0E5E5E00C7D`; `tscs.dll` `491153B4D8D35515255DBBD6FE428E4BE577E69A0CD7811FCF22E2749542926D`; `TypeScriptCS.Core.dll` `470B566C25F566465CCD0BDD208B1A147BC43CF13AA1EFBE789499E8A7FE6AB5`.

## Frozen 100-case target replay

- Unchanged manifest `jan-qa-blind-20270101-v1` SHA-256 `31B254AF2D3D60E83B94F0EE04F699AE299F6C38C1D8A060E47934830F92A194`; selection lock SHA-256 `433AF031D4E36FA45E6281D980BE8A5DA424A6508D2E530CD3FCA6DAEC984C6D`; selector SHA-256 `E6FCF23D3211DA136F4C6EB861ECA2CCF925E209BBD4359E1D56C9BF5065EC5B`. Selection summary remains seed `tscs-jan-qa-blind-v1-20270101-j03-qa`, 10 strata x 10 cases, 7,586 eligible single-config pool, exclusion union 830 paths, candidate overlap 0.
- Target run with existing main-tree runner exited 0 with no timeout and unchanged inputs during run. All 100 IDs/sources, source raw hashes, one-unit materialization, single configuration, and zero unsupported directives were rechecked.
- Result remained **68 pass / 28 fail / 4 skip**, 96 executed; raw stdout **70/96**, stdout+stderr pair **70/96**, parsed diagnostics **70/96**, exit **86/96**, candidate unparsed **0**. Exactly **0** substantive cases changed from the crash1 fixed run; versus old frozen AOT only `scannerES3NumericLiteral1` remains fail -> pass. The 4 `custom-lib-fixture` skips and 3 oracle-baseline discrepancies are unchanged, and all 99 other candidate substantive signatures and all oracle signatures match.
- New normalized baseline: `artifacts/jan/crash2/baselines/jan-qa-blind-20270101-v1.crash2-fixed.json`, SHA-256 `9F39DF0F7DF0E432129E12751C9BDE81ECCA3629D7D137731EEA2D9C801C0E81`.
- Comparison and full 100-row old/crash1/target checklist plus selection summary: `artifacts/jan/crash2/comparison.json`, SHA-256 `9A111E7E4670B9FD9CB082ED45151D4BEF2459A8819D6B2DCAC3C26249A01664`. Raw target evidence: `artifacts/jan/crash2/runs/target-fixed/`.

## Rejected experiments

- **Rejected: retain TS17008/custom text and only adjust the test wording or leave the new negative test as-is.** Actual fixed Go reproduction disproves that contract; TS17008 belongs to JSX missing closing tags. Keeping the wrong expectation would hard-code an invalid diagnostic and span.
- **Rejected: remove or weaken the negative test because the frozen AOT also has the legacy behavior.** Frozen AOT is an immutable baseline, not permission to preserve an incorrect scanner diagnostic; the test now enforces the fixed Go contract.
- **Rejected: rewrite Experiment 0249, old evidence, frozen AOT, or frozen manifest/baseline in place.** Existing records and hashes were preserved; Experiment 0250 and isolated `artifacts/jan/crash2/` evidence supersede only the erroneous negative expectation.
- **Rejected: broaden into a general numeric-diagnostics or global `Current` refactor.** Only the confirmed empty-exponent report site was changed; the EOF guard and other numeric diagnostics remain untouched.

## Boundaries

- Only targeted `ScannerTests` and the unchanged frozen 100-case manifest were run. No full xUnit suite, formal full gate, AOT rebuild, or performance claim is made. Residual 26 candidate diagnostic mismatches, 3 oracle discrepancies, and 4 runner skips are unchanged.
