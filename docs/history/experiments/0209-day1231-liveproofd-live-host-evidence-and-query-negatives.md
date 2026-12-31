# Experiment 0209: day1231 liveProofD real-host four-generation evidence and TS2774 negative matrix

- Date: 2026-12-31 (Asia/Shanghai), day1231 / liveProofD.
- Migration note: migrated from read-only sibling `d31-liveProofD` draft numbering; renumbered 0208→0209 locally because 0208 is the anchor final-round gate.
- Status: **Documentation-only evidence consolidation; no performance claim (`noPerformanceClaim=true`).** Two small real-host processes passed four-generation functional checks, while the independent TS2774 matrix improved day10 **5/10 → 7/10** Go-equivalent cases with **0** new regressions and three retained residual gaps.
- Scope: only this history record and index entry were added. No product, test, version, tag, deployment, or existing evidence was changed; no build, full xUnit, R6 check/emit, or 922-artifact run was performed for this record.

## Provenance and evidence

- Both real-host runs used clean day11 product `fed6f969631a178f7ba645cb7e211e1164704806` and fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; the shared oracle `tsgo.exe` SHA-256 remained `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Sibling `d31-watchLiveD`: AOT `tscs.exe`, 19,960,832 B, SHA-256 `08D49A4E5EDD09CBAA5603F727FD04B5BB0DC7E58F19927333131B6D27D16AC6`. Accepted summary and result: `artifacts/night/watchLiveD/eligible-r4/outputs/summary-r4.json` / `cli-watch-r4/result.json`, SHA-256 `C27CC08C1480830037BAFA793264CF6B5CA17FC82BF5C8A84E080EAFFABE70DD`.
- Sibling `d31-queryLiveD`: `tscs-lsp.exe` `7BBDAF0C552BD631BAD7B7F7AC0C18FB553FFD682514F7E65B32DD65DB326C1D`, `tscs-lsp.dll` `C0E02DE959FD25FA50A305940FAC517634B74715A5BC277289A352622098ED2B`, Core DLL `5B6F9A842131ABB6C579A616C41BB857AA9B1964066D9BD4C1F40217CC3850C1`. Accepted summary: `artifacts/night/queryLiveD/outputs/summary-r4.json`, SHA-256 `F9C5166865A07BF305BC8E0F925C1D8BFD390301BC919108E5BF2335D05E8830`.
- Sibling `d31-queryGuardD/artifacts/night/queryFinalD`: matrix `r2` over ten independent inputs; `comparisons/r2/matrix.json` SHA-256 `6EAAFA2DED22FE8E0E2570B8BAADF2EFBFB38FFDE0F19DD0A42A5595C842D750`, `run-metadata.json` SHA-256 `BF01522E5823830CCD94F9FA9389AF7527433269101844C27E0596F148BC718F`. It ran a day10 baseline (`TypeScriptCS.Core.dll` 8,501,248 B, `5968AB7B9315DF71A6E9F7B63F6B69A495E2AE267B0BEE57DE434BE6764245ED`) against an ignored temporary copy with only `Checker.cs` (`D367FDCC751A0479960D390D5AF7B25C599071794AFF614D80459074CC9790D3`) and `TypeResolver.cs` (`DB87381F2BD75BDF05D5CA0D4E3E32E0D4F9B3D09B3AB8D1D290FD51D011A557`) overlaid; edgeFixD Core DLL was 8,502,784 B, `6AB1085171B68F46A700ACBD305CA856907BEE1A1EE733B602382393B4B71326`. The unchanged apphost hash is not treated as candidate identity (`comparisons/source-overlay.json` SHA-256 `DC1AAF950D36F749E432F424695F387B3035151FEC1B33588EDD4AC2F9A11C91`).

## Real host 1: CLI watch, `watchLiveD` `eligible-r4`

- One real `tscs.exe --watch --noEmit --incremental-local -p tsconfig.json` process handled four disk generations against fixed-Go cold diagnostics:

| Gen | Fixture state | Go cold | Live watch | Tuple exact | LF block exact |
| ---: | --- | --- | --- | --- | --- |
| 0 | `if(f){}` | exit 2, TS2774 `src/fixture.ts:2:5` | exit 2, same | true | true |
| 1 | `if(f){type T=typeof f;}` | exit 0, none | exit 0, none | true | true |
| 2 | local `f` shadow | exit 2, TS2774 `src/fixture.ts:2:5` | exit 2, same | true | true |
| 3 | shadow removed / type query restored | exit 0, none | exit 0, none | true | true |

- Generation 0 reported `Baseline` (`eligible=true`, `localReuseApplied=false`); generations 1–3 reported `FullRebuild` (not CLI `Incremental`) with `eligible=true`, `localReuseApplied=true`, `activeComponents=1`, `observed=true`, and checked/skipped `1/0`.
- Ctrl+C helper returned `sent`; watch exited `0`, equal to the final snapshot, with `=== watch stopped snapshots=4 ===`, stable quiet tail, no forced stop, PID dead, zero matching residual processes, unchanged clean worktree, and only `src/fixture.ts` plus `tsconfig.json` left in the workspace (no emit, tsbuildinfo, or temporary files). Summary reports `passed=true` and `0` issues.
- **Normalization/scope:** diagnostic tuples compare path, 1-based line/column, severity, code, and full message in order. `LF block exact` only maps CRLF/CR to LF and removes the Go baseline's trailing LFs; whitespace, ordering, and message text are not relaxed. This is a four-generation, one-module micro fixture with no emit and no raw-stdout byte equality claim.

## Real host 2: stdio LSP, `queryLiveD` `r4`

- One live `tscs-lsp.exe --incremental-local` process received `initialize`, `didOpen`, three ranged incremental `didChange` edits, `didClose`, `shutdown`, and `exit`. Negotiated sync was `2` with `positionEncoding=utf-16` and no pull `diagnosticProvider`.

| Gen | In-memory source | LSP version | LSP / Go TS2774 | Full tuple match | Telemetry |
| ---: | --- | ---: | ---: | --- | --- |
| 0 | `if (f) {}` | 1 | 1 / 1 | true | Baseline, checked 2 / skipped 0 |
| 1 | unused alias `type T = typeof f` | 2 | 0 / 0 | true | Incremental, local reuse, checked 1 / skipped 1 |
| 2 | same-name `const f` shadow | 3 | 1 / 1 | true | Incremental, local reuse, checked 1 / skipped 1 |
| 3 | restore `if (f) {}` | 4 | 1 / 1 | true | Incremental, local reuse, checked 1 / skipped 1 |

- Disk `main.ts` was seeded at clean generation 1 while `didOpen` supplied generation 0 in memory. After generation 3's active TS2774, `didClose` refreshed from clean disk and published one unversioned zero-diagnostic notification (empty effective diagnostics); the server stayed alive and quiet. `shutdown` returned JSON `null`, `exit` returned `0` without timeout or forced cleanup, PID was dead, workspace manifests were identical before/after, and the tracked worktree stayed clean. Summary reports `passed=true` and `0` issues.
- **Normalization/scope:** effective diagnostics are taken from the latest publish per URI, URI paths are converted to workspace-relative `/` paths, and sorted tuples compare path, 0-based start line, UTF-16 start character, severity, string code, and exact message against Go cold diagnostics converted to the same shape. LSP end positions and `source` are stored but are not part of the equality key; raw protocol bytes are not claimed identical. Coverage is the tiny two-module `main.ts`/`helper.ts` project and the close-clearing setup above.

## Independent TS2774 negatives: `queryFinalD` `r2`

- `inputs/cases-v2` contains ten independent cases; cases 01–06 are file-hash identical to the earlier six-case suite and 07–10 are new. Every Go, day10, and edgeFixD invocation exited `2` with empty stderr: **0/10 crashes and 0/10 abnormal exits**.

| Case | Go TS2774 | day10 TS2774 | edgeFixD TS2774 | edgeFixD outcome |
| --- | --- | --- | --- | --- |
| 01-typeof-alias-unused | `12:5` | `4:5,8:5,12:5` | `12:5` | **FIXED** |
| 02-nested-uncalled-functions | `23:5` | `23:5` | `23:5` | MATCH retained |
| 03-local-class-properties | `16:5,25:5` | `10:5,16:5,25:5` | `10:5,16:5,25:5` | **UNCHANGED-DIFF**: extra `10:5` remains |
| 04-same-name-shadowing | `3:5,11:5,17:5` | same | same | MATCH retained |
| 05-property-chain | `9:5,21:5` | `21:5` | `21:5` | **UNCHANGED-DIFF**: missing `9:5` remains |
| 06-nested-if | `5:5,6:7,12:7,18:7` | same | same | MATCH retained |
| 07-unrelated-generics | `5:7,10:7,17:7` | same | same | MATCH retained |
| 08-recursive-type-queries | `9:5,14:5` | `4:5,9:5,14:5` | `9:5,14:5` | **FIXED** |
| 09-unconsumed-error-aliases | TS2774 `4:5,8:5`; TS2304 `5:34`; TS2339 `9:51` | TS2774 `4:5,8:5` | TS2774 `4:5,8:5`; TS2304 `5:34` | **PARTIAL**: TS2304 matches Go; TS2339 still missing |
| 10-shadowed-type-queries | `3:5,11:5,19:5` | same | same | MATCH retained |

- Totals: day10 Go-equivalent **5/10**, edgeFixD **7/10**; **2** fixed (01, 08), **5** matches retained, **2** unchanged diffs (03, 05), **1** partial (09). Relative to day10, one diagnostic was added (`09` TS2304 `5:34`, matching Go), none were newly extra versus Go, and no Go-matched day10 diagnostic was lost. The single candidate extra versus Go is the pre-existing `03` `10:5` TS2774, so the defined regression count is **0/10**.
- **Normalization/scope:** stdout is UTF-8 decoded and compared ordinally after CRLF/CR→LF only; stderr is byte-compared raw; exit codes, ordered diagnostic keys `file:line:column:TS<code>:message`, and TS2774 line/column lists are compared. Raw stdout equality is `0/10` because of line-ending form (Go LF vs candidate CRLF); LF-normalized stdout and full diagnostics match Go in `7/10`. The matrix uses the fixed small compiler flags and cases listed in `run-metadata.json`; it is not a broad TS2774 parity or CLI watch/LSP corpus.

## Preserved rejected or superseded evidence

- `watchLiveD`: `baselines/initial-path-probe` is an invalid Go input-path probe (`TS5058`), not a product result; `outputs/summary-r1.json` is a rejected first harness (worktree/manifest assertions failed although snapshots matched); `outputs/summary-r2.json` passed comparisons but was ineligible (`unsupported-compiler-options`, config without explicit `types`); `eligible-r3/outputs/summary-r3.json` passed comparisons but remained ineligible (`global-scope-module`). All are retained and superseded by external-module `eligible-r4`.
- `queryLiveD`: `r1` failed close-event sequencing (mistook the prior version-4 publish for post-close) and was ineligible; `r2` fixed close waiting but its one-file script was ineligible (`global-scope-module`); `r3` became eligible (`export {}`) but a single module still produced `FullRebuild` and failed the harness's `Incremental` expectation. All three output trees and their `script-at-run.py` snapshots remain intact before accepted `r4`.
- `queryFinalD`: initial `comparisons/r1/matrix.json` marked `03`'s already-present day10 extra TS2774 as a regression; its raw outputs remain untouched. `r2` separates new-versus-day10 from pre-existing gaps and is authoritative; note `candidateExtraDiagnosticsVsDay10=1` is the newly added, Go-matching TS2304 in case 09, not a new non-Go diagnostic.

## Remaining gaps and boundaries

- Open in the TS2774 matrix: extra TS2774 at `03` `10:5`, missing TS2774 at `05` `9:5`, and missing TS2339 at `09` `9:51` (the `09` TS2304 now matches Go). No general TS2774, incremental-reuse, or Go residual-diagnostic parity is claimed beyond the exercised inputs.
- These results are functional correctness observations on micro fixtures and ten independent negatives. They provide no timing, throughput, memory, or large-workload performance claim; the temporary `queryFinalD` overlay is not a product integration or a substitute for R6/922/full-xUnit gates.
