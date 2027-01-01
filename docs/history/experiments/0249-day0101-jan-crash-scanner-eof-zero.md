# Experiment 0249: jan crash scanner EOF zero numeric literal guard

> Integration provenance (2027-01-01): migrated from the `j03-qa` uncommitted final change and kept its original Experiment 0249 number; the combined integration is recorded in Experiment 0255.

- Date: 2027-01-01 (Asia/Shanghai), jan-qa crash shift.
- Status: **Accepted minimal scanner fix with permanent positive/negative tests and frozen 100-case verification.** Base HEAD `8500b3e`; uncommitted working-tree changes are limited to `src/TypeScriptCS.Core/Syntax/Scanner.cs`, `tests/TypeScriptCS.Tests/ScannerTests.cs`, this record, and the history index. No commit, AOT, full test suite, performance sample, network access, version change, input change, or reselection was performed.
- Provenance: fixed `typescript-go` HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, TypeScript submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`; fixed oracle SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; existing runner SHA-256 `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`; frozen 0.6.0 AOT candidate SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.

## Root cause and accepted change

- Frozen blind case `janqa/parser-grammar/scanneres3numericliteral1-06ddcde1` is `tests/cases/conformance/scanner/ecmascript3/scannerES3NumericLiteral1.ts`: a `@target: es2015` comment followed by `0` at EOF. Oracle exits 0 with empty stdout/stderr and no diagnostics. The frozen AOT candidate instead exited `-1073740791`, wrote a 1,229-byte stderr trace, and had 16 unparsed stderr lines beginning `IndexOutOfRangeException` in `Scanner.ScanNumber()`.
- In `Scanner.ScanNumber()`, the legacy-zero branch consumes `0` and sets `_position` to the byte length when the literal ends at EOF. The following fractional-part probe used `if (Current == '.')`; `Current` directly indexes `_bytes[_position]`, so it read one byte past EOF. The pinned Go scanner's `char()` returns `-1` at EOF, making its analogous `.` comparison false.
- Accepted one-condition guard: `if (!AtEnd && Current == '.')`. This is the smallest semantic fix: EOF is terminal for the fractional probe, while all non-EOF numeric scanning and diagnostics remain unchanged.
- Added two permanent tests in `ScannerTests`:
  - Positive `ScansZeroNumericLiteralAtEndOfFileWithoutReadingPastBuffer`: scans the exact `@target` comment plus terminal `0`, expects `NumericLiteral` text `0`, no diagnostics, then `EndOfFileToken`.
  - Negative `ReportsMalformedZeroExponentAtEndOfFileWithoutThrowing`: scans terminal `0e`, expects `NumericLiteral` text `0e`, one TS17008 diagnostic, then `EndOfFileToken` without swallowing malformed syntax.

## Verification

- Offline restore used only the existing local package cache; MSBuild was single-node with `-m:1 -nr:false`. No network source was needed.
- Pre-fix targeted xUnit run of the two new tests: **1 failed / 1 passed**. The positive test failed with `IndexOutOfRangeException` at `Scanner.Current` via `Scanner.ScanNumber()` line 1387; the negative `0e` test passed.
- Post-fix targeted xUnit run: **2/2 passed**, zero skipped. Final TRX: `artifacts/jan/crash/test-results/scanner-eof-zero-fixed.trx`, SHA-256 `D04D7A520E6D7064176705B49BFA645147D83A8154470CF208ABE0C8EBFA2D42`.
- The same offline test-project build produced the managed Release CLI candidate (no AOT, `Version 0.6.0`): `tscs.exe` SHA-256 `BF01AF5144185266AA9E98591FD395C6851EA59870610E5C319CF0E5E5E00C7D`; core `TypeScriptCS.Core.dll` SHA-256 `6850B231BD24C230EA256B0E75D959B8DA059BCAA3162A833BF9505187AA60BB`.
- Frozen validation reused `artifacts/jan/qa/manifest.json` unchanged: `jan-qa-blind-20270101-v1`, SHA-256 `31B254AF2D3D60E83B94F0EE04F699AE299F6C38C1D8A060E47934830F92A194`; selection lock SHA-256 `433AF031D4E36FA45E6281D980BE8A5DA424A6508D2E530CD3FCA6DAEC984C6D`; selector SHA-256 `E6FCF23D3211DA136F4C6EB861ECA2CCF925E209BBD4359E1D56C9BF5065EC5B`.
- Selection summary remained frozen: seed `tscs-jan-qa-blind-v1-20270101-j03-qa`; 10 semantic strata x 10 cases; 7,586 eligible single-config pool; exclusion union 830 paths (blind105 105 configurations / 78 sources, official949 949 configurations / 752 unique sources); candidate overlap 0. All 100 result IDs/sources, source raw hashes, one-unit materialization, single configuration, and unsupported-directive count 0 were rechecked on the new run.
- Frozen 100-case result comparison (run with existing main-tree runner, runner exit 0, no timeout):

| Measure | Old frozen AOT | Fixed managed Release |
| --- | ---: | ---: |
| pass / fail / skip | 67 / 29 / 4 | 68 / 28 / 4 |
| executed | 96 | 96 |
| raw stdout exact | 70/96 | 70/96 |
| raw stdout+stderr exact | 69/96 | 70/96 |
| parsed diagnostics exact | 70/96 | 70/96 |
| exit code exact | 85/96 | 86/96 |
| candidate unparsed cases | 1 | 0 |
| candidate status in baseline | 69 pass / 27 fail / 4 skip | 70 pass / 26 fail / 4 skip |

- Exactly one of 100 cases changed substantively: `scannerES3NumericLiteral1` went fail -> pass; oracle exit 0 and candidate exit 0, both stdout and stderr empty, zero diagnostics, zero unparsed lines, all checks passed. The other 99 candidate substantive signatures and all 100 oracle signatures were unchanged.
- The 4 `custom-lib-fixture` skips and 3 oracle-vs-official-baseline discrepancies remain unchanged; no input was skipped differently or reselected. New baseline: `artifacts/jan/crash/baselines/jan-qa-blind-20270101-v1.crash-fixed.json`, SHA-256 `3427F281A6BC494AE8DDF4E595F7037D7EA6F69F86EA57AEEDB7FA2B292DA9FA`.
- Full evidence: `artifacts/jan/crash/comparison.json` (100-row old/new checklist plus selection summary, SHA-256 `497821816ADA5E2440873ED51E946A7662D3DA83D3E54FBF581C91CBDD0C43D7`) and `artifacts/jan/crash/runs/run-fixed/` (`invocation.json`, raw runner stdout/stderr, `results.json`, `summary.json`, `inventory.json`).

## Rejected experiments

- **Rejected without implementation: make `Scanner.Current` return a sentinel at EOF globally.** It would change every scanner caller, could mask future missing bounds checks, and is broader than the observed numeric-literal failure. The accepted branch-local `AtEnd` guard matches the pinned Go EOF behavior at the exact failing decision.
- **Rejected without implementation: catch `IndexOutOfRangeException` in the scanner or CLI and recover.** That would hide a compiler defect, risk accepting malformed input, and weaken exit/diagnostic semantics instead of fixing the out-of-bounds read.
- **Rejected: alter or exclude the crashing/skip samples or touch frozen inputs/baselines.** The frozen manifest, selection lock, 4 runner-level skips, and old evidence were preserved unchanged; only a new baseline and comparison were added under isolated evidence paths.

## Boundaries

- Only `ScannerTests` targeted verification was run, not the full xUnit suite or a formal gate. The frozen 100-case manifest was replayed and audited, including complete raw stdout/stderr and exit codes; no AOT rebuild or performance claim is made.
- Residual failures remain the 26 candidate diagnostic mismatches and 3 oracle-baseline discrepancies observed before this fix; this experiment closes only the scanner EOF crash.
