# Experiment 0201: day1231 vueRepeatD day8 dedicated-host 3x15 verification

- Date: 2026-12-31 (Asia/Shanghai), day1231 / vueRepeatD.
- Migration/audit note: documentation-only record of read-only sibling `d31-vueRepeatD`
  evidence under `artifacts/night/vueRepeatD/`; no product, test or evidence file was
  changed, and no build or test was rerun.
- Status: **Descriptive verification PASS (`formalClaim=false`); no performance claim.**
  The fixed day8 build passed every correctness/protocol gate for three scenarios with
  three warmup pairs and fifteen measured pairs each. Timing and allocation fields remain
  raw observations without interpretation.

## Actual version

- Product: day8 `4755b07d274a2656cc4afdeb0f1745a5d723bce6`, 240 Core source files,
  source-tree SHA-256 `0F5614AACCBF0B32C4CD97C7278C395A3B8F55E9CCD7AE6ED43A5923EE174B9B`,
  empty delta `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`.
  This is separate from the day7 `3996e7e` and day9 `b772a73` records.
- Pinned oracle: `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Observer probe SHA-256
  `70418B6441AC793053412E707211E9C0B3FFBB3FABF39ECCF1770149F846D7B8`; transport ZIP
  `6C2B4B63217A526E3B770D933276BCC04994EFDF14002AF2D7E66B8152FFB210` (`39,247,944` B).
- Run host: dedicated-run machine label `3800X` (AMD Ryzen 9 5950X).

## Inputs and protocol

- Frozen Vue R6 input: 615 files, tree SHA-256
  `F1E0576289D4BE987A742F0A5770BE303920CA13B347ACAFAC69D54ECF4A30F3`; deterministic
  edit sequence SHA-256
  `4B7D59B192A63B4FF86D7AC794CD99ECE5FF4921E54C57C205C01EE06EF71497`.
- Scenarios: `css-vars-stable`, `make-map-stable`, `make-map-api-break`.
- Preregistered protocol: `3` warmup pairs plus `15` measured pairs per scenario (`9`
  warmup and `45` measured pairs total), seed `20261231`, single serial Worker,
  alternating cold/local order; timeout `4200 s`; process/job caps `2048/4096 MiB`;
  quiet CPU threshold `20%`.

## Verified result

- Paired diagnostics matched content, hash and count on `45/45` measured and `9/9`
  warmup pairs. Actual callback counts were observed, nonzero, and matched certified
  references and session statistics.
- `css-vars-stable`: `Incremental`, local reuse applied (`true`), `1/258` checked/skipped,
  `41` diagnostics, local/cold actual callbacks `14/163`.
- `make-map-stable`: `Incremental`, local reuse applied (`true`), `1/258`, `41`
  diagnostics, callbacks `28/163`.
- `make-map-api-break`: `Incremental`, local reuse applied (`false`), `124/135`, `58`
  diagnostics, callbacks `163/163`.
- Every pair retained the same `36`-library set and full library order. Residual target
  processes were `0` after worker, post and final checks; the worker exited `0`, did not
  time out, remained Job-attached and stayed within memory caps. Quiet samples were at
  most `10%`, `6%` and `8%`.
- Key evidence: `artifacts/night/vueRepeatD/evidence/final-verdict.json` (SHA-256
  `ED9591DB7F69336AA1CD032BE37DA7253BF2725BAB1910D4B61FBB34ECEAA0A5`),
  `source-tree-verification.json` (SHA-256
  `B65652116E34E613E78BE503F5A127B3C04564369E05BAF17F885737A97FB11B`) and
  `report.md`.

## Boundaries

- Covers only the fixed day8 build, frozen input and three deterministic edits inside
  `UpdateForDiagnosticsAsync`; it excludes initialization, baseline certification,
  serialization, watch/LSP/emit and other projects.
- Per task, r6 check/emit and the 922-artifact comparison were not rerun; day8 Experiment
  0186 gate evidence is retained. No acceleration claim, version change or deployment
  change is made.
