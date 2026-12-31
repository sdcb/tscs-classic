# Experiment 0203: day1231 arrInheritD inherited-array property-index risk triage

- Date: 2026-12-31 (Asia/Shanghai), day1231 / arrInheritD.
- Migration/audit note: documentation-only record of read-only sibling `d31-finalPairD`
  evidence under `artifacts/night/arrInheritD/` (sibling note 0191, renumbered 0203);
  no product, test or evidence file was changed by this audit.
- Status: **Risk not reproduced; no product change.** The frozen day9/fullPairD product
  was snapshotted before investigation. All 17 matrix cases showed no legal
  property-index false positive, so the conditional checker fix was rejected.

## Actual version and freeze

- Pinned oracle: `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Comparison AOTs: day8
  `51A00AF9D0F6ADC1C9C580A732BE7F73A7A0D83CE742D79B62571E7C7E82C3F3`; frozen
  fullPairD/day9 candidate
  `E06791D53715DDE1250493729282489D4DB3E3025FF2FDBE7563206B9EBE58BE`.
- Before investigation, all 12 files in the uncommitted product delta were copied and
  hashed. The accepted incremental patch is empty (`0` B, SHA-256
  `E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855`); all nine
  `src/` and `tests/` product files remained byte-identical to the start snapshot
  (`baselines/after-product-unchanged.json`, SHA-256
  `0211548850BD089DE85762F7CD820A3F1EDF0ACBB922ED8AE8167B91C5545AC2`).

## Inherited-array matrix

- The 17-case matrix (`comparisons/risk-matrix.json`, SHA-256
  `48F5D9E2FFF0BB09E5B18785E4749542F5AC2BC2C30A1586BF410FEB28C98836`) covers the
  exact shape `interface A extends Array<string> { tag: string }` with
  `a["tag"]`, `a["length"]` and `a["map"]`, inherited-property-only access, class
  inheritance, branded number index and intersection, ordinary numeric and
  numeric-string indexes, readonly/generic/optional/any properties, and skipped/checked
  libraries.
- **13/13 legal cases**: fixed Go, day8 and the frozen candidate all exited `0` with empty
  stdout; `legalFalsePositiveCases` is empty, so no legal property or numeric index was
  falsely diagnosed.
- **4/4 illegal controls**: the frozen candidate reports a diagnostic and day8 is silent.
  The object-branded negative matches Go exactly with TS7053; the three
  inherited-array illegal string/branded-literal negatives report TS7053 at column 17
  while Go reports TS7015 at column 19. These are true-positive errors on invalid access,
  not legal-index false positives; the code/position difference remains a separate
  diagnostic-fidelity residual.
- The suspected day9 legal-property false-positive risk is not real. No checker change
  was made, including no tuple branch and no rejected broad index-guard extension.

## Frozen-product gates

- Directed xUnit filter over IndexGuardD, BlindEnd, BlindNext and Vue TS2578 cohorts:
  **26/26 passed**, `0` failed, `0` skipped (`test-results/directed.trx`, SHA-256
  `049C9B205D8A2BA49C651E5B2E11123C8F88B7D2534E9F498030BA77DD132427`).
- TypeNeg: **49/60** established key-exact, **60/60** identical to the day9 adjacent
  baseline, `0` altered; full-message exact is `36/60` (`comparisons/type-neg-per-case-v2.json`).
- R6 check/emit matched day9 with zero added, removed or changed diagnostics: Vue `33`,
  Hono `39`, routing-controllers `0`, ts-essentials `0`, byte-identical stdout for all
  four projects. Direct-Go artifact audit was **922/922** byte-identical (`461` JS plus
  `461` source maps), with `0` missing, extra, changed or regressed artifacts
  (`comparisons/r6-artifacts-direct-go.json`).

## Boundaries

- Retain the three inherited-array illegal-access TS7053/TS7015 diagnostic-code and
  position differences for a separate fidelity experiment.
- Existing fullPairD residuals remain unchanged: augmentation relative re-export alias,
  TypeNeg 11, blind105 failures/skips, indexGuardD matrix and R6 Vue/Hono diagnostics.
- Full xUnit and official949 were not run; no formal performance measurement or
  performance claim was made.
