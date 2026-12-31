# Experiment 0196: day1231 hostDayD real Vue watch and stdio LSP verification

Date: 2026-12-31 (Asia/Shanghai), day1231 / hostDayD
- Migration note: migrated from read-only sibling `d31-dayProofD`; renumbered 0188→0196. Documentation-only reference observations; renumbered 0188→0196.

- Audit note: docs-only record of frozen sibling evidence `artifacts/night/hostDayD/`;
  no product, test, tracked-document or evidence file was changed by this audit.
- Status: **Functional host verification PASS (`noPerformanceClaim=true`).** The pinned
  day7 product matched the cold and reference states across the in-process Core probe,
  real CLI watch process and real stdio LSP host; superseded r1/r2 probe results are kept.

## Actual version

- Product: clean day7 HEAD `d71aa5e4bdf7a5d731cddeae559030790952f0fa`.
- Fixed oracle: `typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe`
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Built product: AOT `tscs.exe`
  `863F7C6283B70FA7C0C710C2270E9631FA44468E31F3A0376A1154A59D83D834` (`19,921,408` B);
  LSP `tscs-lsp.exe`
  `27979CFAE271BAB268DC945C73F8F748F638D8FC2C6B3521D0624C097ABBD152`; `tscs-lsp.dll`
  `23DCFA0B8F9A2CCB13A59D9858959491FEA5AFD5D7033D80A42D56C774C11073`; Core DLL
  `90258500C3C4DF365B75964AF67C391193FB29043885BDABFBFF394DCE684E86`.
- Run host: actual CPU is AMD Ryzen 9 5950X (the historical host label is `3800X`).

## Inputs

- Independent pristine Vue R6 copy: 615 files, `9,386,658` B, canonical tree SHA-256
  `1556CF7DC5078DDAA5403EEE39FDC800203502EA6BB98B99065F5454D390FFDC`; day7 stage file
  SHA-256 `B502CE591406AB4EEF90936755497B258218DC9097FF3B8F853EA0B0752D5F2D`.
- Six generations: pristine; edit/restore `packages/shared/src/cssVars.ts`; API-break/
  restore `packages/shared/src/makeMap.ts`; second stable edit to `cssVars.ts`.
- Reference comparison uses the read-only day4 `vueHostsNew` baseline and asserts exactly
  one removed old false positive per generation (Vue `42->41`, API-break `59->58`) with
  zero added or extra removals.

## Limits and layer distinctions

- This is functional host evidence, not a timing or memory benchmark. CLI watch and stdio
  LSP checks cover process lifecycle, protocol snapshots, cold equivalence, telemetry,
  relative paths, forbidden outputs and shutdown; they do not measure checker callbacks.
- Actual checker callback parity belongs to the in-process Core probe: observed callbacks
  must equal session-reported counters and zero shadow entries, and library order must
  match cold references. Core callback parity alone does not prove a watch/LSP host path,
  and host protocol equality alone is not callback evidence; both layers are retained.
- External disk-change coverage uses project-local `packages/shared/src/makeMap.ts` via
  `workspace/didChangeWatchedFiles` on an open incremental session. Outside-project
  watched-input coverage remains historical (Experiment 0063 and existing tests).
- No r6 check/emit, 922-artifact comparison or full xUnit run was repeated here.

## Failures and rejected/superseded runs

- Core r1 used stale day4 expectations (`42/59`) and failed with six diagnostic-count
  mismatches (`41,41,41,58,41,41` observed); all semantic, library-order and callback
  checks passed. It was superseded by `stages-day7.json` and core r2, with r1 retained.
- Host r2 LSP closed the final open document and incorrectly waited for 58 diagnostics.
  The product correctly cleared published diagnostics when retiring the session, so the
  probe timed out and left the external disk break in its workspace. The expectation was
  corrected and host r3 passed; r2 evidence remains unchanged.

## Observations

- Core warm r2: generations `0..5` produced `41,41,41,58,41,41` diagnostics
  (`Baseline` then five `Incremental` decisions). Checked/skipped plus entries were
  `259+0/163`, `1+258/14`, `1+258/14`, `124+135/163`, `124+135/163`, `1+258/14`.
  Actual callbacks equalled reported statistics every generation (`163` or `14`), shadow
  totals were `0/0/0`, full/initial library order matched (`36`/`9` libraries), and the
  API-break generation added `17` diagnostics and removed `0`.
- CLI cold/watch r3: all 6 cold runs exited `2`, wrote no outputs, used relative in-workspace
  paths and left no live PID. Watch produced exactly 6 snapshots; cold-versus-watch full
  blocks and points matched `6/6`, telemetry matched, Ctrl+C helper reported `sent`, watch
  exited `2` with its `snapshots=6` marker, PID was dead, and no `out`, new `.tsbuildinfo`
  or extra snapshot appeared.
- stdio LSP r3: 6 cold sessions used sync kind `1` and exited cleanly with null shutdown
  result; warm sessions used sync kind `2` and matched cold states `6/6` with the expected
  `+17/-0` API delta. Closing `makeMap` after a disk API break reached 58 diagnostics on
  27 published documents (`Incremental`, `124+135/163`); closing the last document
  cleared all published diagnostics (0 diagnostics across 29 published documents).
  Restore-and-reopen returned to 41 diagnostics on 20 documents (`Baseline`,
  `259+0/163`); close plus external break/restore reproduced 58/27 then 41/20, all equal
  to cold baselines.
- LSP PID checks were alive at `11/11` checkpoints, exit was `0` with no forced cleanup,
  `12` incremental stderr lines and quiet tails were stable, and the workspace was
  restored unchanged.

## Remaining

- Host parity deliberately does not assert strict parity with the stale day4 `42/59`
  expectations; the sole accepted delta is the removed Vue TS2353 false positive.
- No performance claim is made from host timing or process counts.
