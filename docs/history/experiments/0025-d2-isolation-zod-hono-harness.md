# Experiment 0025: D2 semantic isolation, syntax reuse, zod/Hono, and Harness calibration

Date: 2026-12-28 07:26–14:00 (Asia/Shanghai)

- Starting baseline: 5c58a70; prior freeze cd8e857-a1 no longer applies.
- Product/freeze code HEAD: 42c99ebc952a39f8d1b8357404059618891243ba; final docs-only HEAD may follow. Main commits include da84e14, eb6b4b7, a02c9dd, e99ccd7, 29bb1dd, 0c986a6, 12bf76d, a24b464, 22f5311, 08eb361, 3101596, 3d574a7, c48c5d6, 0f40653, bc2469b, b62b88f, f5bec11, 890c8b8, 990f8d3, 42c99eb.
- CI: product code 42c99eb run [52200903759](https://github.com/sdcb/tscs/actions/runs/52200903759) four jobs green; prior 22f5311/3d574a7/f5bec11 runs were also four-job green.
- Release boundary: no tag/Release/README/STATE/docs/releases/assets/packaging/version edits; v0.4.0 remains prerelease and all release tags are unchanged.

## Outcome

D2 gained per-program semantic isolation and opt-in syntax reuse wired into LSP/Watch diagnostics; zod and class-expression correctness gaps closed; Hono's OOM was removed with its correctness backlog retained honestly; the Harness and 9-warmup/31-sample A/B pipeline were calibrated; and fresh freeze 42c99eb-a3 completed with only known external-fixture and retained real-project failures. Default CLI/one-shot remains cold/full compile.

## D2 isolation and reuse

- SemanticProgramContext owns declaration-type resolver routing, declaring-class/class-by-source/class-symbol lookup, generic variance caches and strict-function-types state per program; ThreadStatic scopes restore on all exits. Standalone checkers/resolvers get isolated contexts; module program/library-loader share their owning context.
- SourceSyntaxCache/SyntaxReuseSession reuse immutable SourceText/SourceFileSyntax keyed by exact path, owned raw decoded bytes, JSON flag and experimentalDecorators; semantic binding/checking/symbols/diagnostics/emit always rebuild. Diagnostics are sliced, byte buffers owned, generations AsyncLocal-scoped and active-generation pruned.
- b62b88f wires explicit reuse into Watch (process scope) and LSP diagnostics (session scope); LSP query analysis stays cold and sessions never share caches. 54/54 host/reuse filter, 48/48 zod+D2/Host filter, 228/228 strictness, Watch/LSP smokes passed; Kepler independent review found no new P0/P1.
- Residual: reuse is opt-in/internal rather than default CLI; checker/emit incremental reuse and persisted fingerprints remain future work; real process-level OOM is not recoverable in-process.

## Correctness

- zod: v3 incomplete class members cached during provisional heritage (3 extras) and v4 optional tuple-rest positional lookup dropping undefined (2 extras) fixed in 22f5311; official zod check 2/2 diagnostics, 0 missing/extra.
- Class expressions/widening: 08eb361 made provisional member/signature/index resolution lazy; bc2469b propagated provisional through widening without cacheable wrappers and guarded all four member lists. 09g 0/0, 09e exact TS2322 parity, official 20261223 batch 4/4 on f5bec11.
- Hono: callable-declaration variance refusal was the Unknown gate. 890c8b8/990f8d3/42c99eb added marker probing plus Unreliable/Unmeasurable fallback. Independent verification: 11/11 core, 107/107 related, 15/15 parallel/ThreadStatic, bounded Hono 3/3 completed where baseline OOM'd 3/3, Vue byte-identical, full held-out v1–v9 exact 613/569/44/127 vs 17d/d6. AOT r6 Hono check 5.01s / emit 5.20s, ~407–410MiB, no timeout/OOM, still 116 extra diagnostics vs oracle 0 (retained correctness fail); Context/HonoRequest Bivariance remain P2.
- Numeric-index TS7015: four declaration forms fixed, 3 tests, 23/23 index-signature, 228/228 strictness, 0 false positives in 13 probe groups; residual P2 leak classes (arrays/tuples/primitive string/literal-union/branded string/symbol fallback).
- StackOverflow candidate: fixed two display crashes/TS7022 probes but independent verifier found three P1 semantic regressions; rejected and carried over.

## Harness calibration and performance

- Timing starts immediately before Process.Start and freezes from synchronous Exited observation (WaitForExitAsync fallback), excluding post-root-exit cleanup; attach/watchdog while alive and timeout/OOM kill delay are natural lifetime. Six Harness P2s closed (timing docs, sync timestamp, fast-exit/env-limit OOM classification, unconditional Job dispose); 25/25 Harness/Job tests.
- Raw NoiseControl samples and actual-count nearest-rank p95 added; local same-binary 31-pair smoke PASS.
- Independent script reviews closed two AB P1s (launcher descendant cleanup; FreezeManifest binding new 31/9 tools/baselines/generated runner) and nine freeze-script P1s (remote refs, sanitized Git, NUL protected paths, RID clean/removal, TRX evidence, fail-closed summaries, LINQPad outer restore, input archive).
- Quiet 3800X A/B fresh root wave1228-ab-42c99eb-a3-r2: verifier AB_ADAPTED_VERIFY_PASS (12 pins, 8 reports, raw p95, residual=0). Folded candidate/baseline ratios: vs 1c3fd91 overall 0.9886 (-1.14%); vs d6 overall 0.9962 (-0.38%, medium 1.0011); vs 74cf97b overall 1.0220 (+2.20%, huge-file 1.0313/+3.13%, declarations 1.0333/+3.33%, both directions consistent slower); vs v0.4.0 overall 0.9990 (-0.10%).
- NoiseControl raw p95 15/16 groups <=20%; d6-reverse version 20.18% (3.584 ms). Default analyzer FAIL; HOLD-threshold analyzer FAIL specifically on 74 declarations/huge-file. Raw workload samples for declarations/huge-file absent from Harness schema, so bootstrap CIs remain carry-over. Performance HOLD remains; no pass claim.
- New AB launcher passed local selftest but its ProcessStartInfo child launched via OpenSSH died when SSH closed; failed root preserved. r2 used WMI Win32_Process.Create with same pinned runner and verifier-compatible runner.pid; launcher P1 carried over, frozen scripts untouched.

## Freeze 42c99eb-a3 and environment gaps

- Manifest artifacts/goal-20261228-1400/freeze/42c99eb-a3/final-freeze-manifest.json SHA-256 F89726062E32D707864A88E42E60CD768CBE2649A7ED9988AEB5DB34F92135FD; AOT 21A6BB98E5C5BE64780167CE6E756FED4136311068F4075ABF0E28A5FA785AB7 (17,237,504B, PE CUI 3, Version 0.4.0); Harness pins BE9DA62B…F361, 9FA3B698…F41A, 4595BCFF…543A, 7BAAA10D…FD4F.
- Passed: clean/Release build, RID clean/absence assertion, clean AOT, serial xUnit 3662/3662, LSP/Watch smoke, selfcheck, curated (0 candidate regressions), held-out v1–v9, 16 robustness seeds, real 20261223, LINQPad six samples and external-state restore. Independent Full/Unit/Integration TRXs 3662/3620/42 all passed; verify-test-trxs PASS (68 allowed additions, 1 valid replacement, 0 violations).
- Retained failures: VSCode pinned checkout missing; r3 sonner dirty(6), r4 valtio(15)/is(3), r5 class-validator(164) missing summaries; r6 vue/hono/routing-controllers fail, only ts-essentials passes. No user fixtures reset/rebuilt; .reference/typescript-go lacks metadata and official typescript-go was used with lock/submodule/clean checks.

## Carry-over

Restore/redirect VSCode and r3–r5 fixtures; reduce Hono's 116-diagnostic backlog and variance P2s; redesign StackOverflow/TS7022 candidate; extend TS7015 coverage; add raw per-workload samples/bootstrap CI and fix AB launcher SSH detachment; continue performance HOLD attribution in a future quiet block. Full decisions and evidence are in artifacts/goal-20261228-1400/decision-log.md and adjacent reports.
