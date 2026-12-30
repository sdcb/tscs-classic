# Experiment 0061: correct3 mixed index and array concat integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `cc4a90f` (int4, Experiment 0059/0060); fixed behavioral oracle
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and frozen
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Adjacent baseline: int4 `cc4a90f`, AOT SHA-256
  `CA38CD828C28FEBFCBCB22440422BFD75544B8586B7E42D6BDF7CAFEDB54B0E0`
  (17,806,848 B), evidence `artifacts/day/int4/runs/round-int4`.
- Read-only source: `../tscs-day-correct-1230`, cumulative uncommitted correct1–correct3
  delta. Four files were migrated as `ad73e5d` (`feat: integrate correct3 mixed index and
  array concat domain`, +936/-57): `TsType.cs`, `Checker.cs`, `Checker.Helpers.cs` and new
  `tests/TypeScriptCS.Tests/MixedIndexSignatureRelationRegressionTests.cs` (16 Facts).
  `TsType.cs`/`Checker.cs`/`Checker.Helpers.cs` were 3-way merged against the shared
  `c487dc2` base with 0 conflicts, preserving lsp4, inc2, life3 and all correct3 changes;
  the sibling experiment numbering was not copied.
- Regression fix commit: `41e1b04` (`fix: resolve provisional interface index signatures
  during relation`, 3 files, +352/-23) is appended after `ad73e5d`; the failed first-round
  evidence is retained unchanged.
- Status: **Accepted after fix**. No push, release, version, deployment or fixture-pinning
  changes. No formal performance claim is made.

## Integrated behavior

- Intersection index signatures aggregate by key: equal-key value types intersect, distinct
  string/number keys remain separate, array/tuple constituents contribute numeric index
  signatures and apparent members (`length`, tuple elements, array members) alongside object
  constituents, and constituent fast paths remain gated by inferable-index state.
- `indexSignaturesRelatedTo` / `typeRelatedToIndexInfo` now check an applicable declared
  source index signature before source properties, preserve non-inferable interface/class
  missing-index diagnostics, retain the mixed string-index `any` guard, and keep inferable
  object-literal member checks. Array `concat` parameter domains resolve through the new
  `ArrayLikePropertyResolver` wired by `Checker`.
- The regression fix recovers declared interface index signatures through the existing
  provisional-member path instead of treating a recursive resolver sentinel as an empty
  index table. `InterfaceSymbol`/`TypeResolver` merge provisional own, merged-declaration
  and inherited index signatures with cycle guards; relation defers only tables that remain
  genuinely unavailable.

## Regression found and fixed

- First complete round `artifacts/day/int5/runs/round-int5` (AOT
  `C5837225C95744A2AB514CD7618DEADA71966D0B02A4FEC2F6C3279A40A5DD19`) passed Build,
  Targeted, IncrementalTargeted, FullXunit, AOT and Probes, then failed TypeNeg with
  `cases=60 candidateGoExact=44 referenceGoExact=45 candidateReferenceExact=59` and
  `regressions=057-cycle-source-index-any`.
- Case `057-cycle-source-index-any` has recursive interface `Node` with
  `[key: string]: any` and `kind: typeof useNode`. While `Node` members were resolving, a
  reentrant index query returned the provisional sentinel; treating it as empty added a false
  `TS2322` on line 4. int4 and fixed Go emit only line 5 `TS2741`.
- `41e1b04` fixes both directions: the recursive interface with an applicable declared index
  signature matches fixed Go (only line 5 `TS2741`), including late-declared and inherited
  index signatures, while the otherwise identical interface with no index signature still
  reports `TS2322` `Index signature for type 'string' is missing in type 'Node'.` matching
  fixed Go. Probes live under `artifacts/day/int5/inputs/probes/`.

## Verification

- Pre-fix targeted: offline single-node Release build 0 warnings/0 errors (45.91 s);
  `MixedIndexSignatureRelationRegressionTests` **16/16**, relation/index cohort **100/100**,
  LSP/query cohort **48/48**, inc2 short differential **16/16** (later broader relation rerun
  **289/289**). LSP real protocol: completion **23** checks, signatureHelp **20** checks;
  current-Core semantic observer short: 7 generations / **56/56** assertions, skipped 20,
  checked 58, fallbacks 2 (`fix2-observer-short`).
- Final complete round `artifacts/day/int5/runs/round-int5-r2` exited 0 on all stages against
  int4 `cc4a90f`:
  - Build: offline single-node Release, 0 warnings/0 errors; frozen runner restored and
    verified.
  - Full serial xUnit: **4,228/4,228** passed (TRX SHA-256
    `51E9F4EF22F2FE677A94CCD9563946C93FAF9714831187285D012A5AC9507D88`).
  - AOT: `81CA2D05F266A331CB81B0C65649E486F466D7AD2ADC2A7212749023CFDADFE6`,
    17,825,792 B, Version 0.4.0.
  - Probes: matrix 9/9, emit 3/3, alias-repro 6/6 equivalent with inputs unchanged.
  - TypeNeg 60: **45/60** candidate Go-exact, **60/60** candidate int4-exact, 0 added /
    0 removed; case 057 now matches fixed Go and int4.
  - Frozen 105: **61/28/16** pass/fail/skip, 105/105 candidate/oracle/status projections
    identical to int4 and 0 changed.
  - Official 949: **749/70/130**, 949/949 complete projections identical to int4,
    944/949 stdout exact fixed Go; existing 5 legacy differences unchanged.
  - r6 check/emit: Vue **53**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
    authoritative full-stdout v3 `noNewRegressions=true` (Vue 54→53, removed 1, added 0);
    direct-Go audit **922/922** artifacts byte-identical (461 JS + 461 maps), 0 changed /
    0 regressed vs int4.
  - HostSmokes: existing LSP and Watch smokes PASS; independent audits PASS
    (`round-audit-summary.json` all gates true).
- Independent 48-case mixed probe using final AOT vs int4 and fixed Go
  (`artifacts/day/int5/runs/mixed48/summary.json`): **48/48** Go match, **17** improved vs
  int4, **31** same, 0 false accepts/rejects, 0 diagnostic mismatches or regressions.
  Concat counterexample (`artifacts/day/int5/inputs/correct3-concat.ts`): candidate and Go
  both emit `TS2322` with the incompatible `concat` parameter domain; int4 emitted legacy
  `TS2741`. Inputs, cold/adjacent baselines and candidate outputs are separated under
  `artifacts/day/int5/inputs` and `artifacts/day/int5/runs/mixed48/{go,baseline,candidate}`.

## int2 speed1 FAIL and noise record

- Historical upstream record independently read without modifying it:
  `../tscs/artifacts/day/speed1/report.md`, 10,722 B, SHA-256
  `B29610ADBA0BA3A52DBD8FA1A42CE797B575D1FEB76F8E7AC987AE0D4B792A81`, verdict **FAIL**
  (record: `artifacts/day/int5/baseline/speed1-report-record.json`).
- Result: structural 0 / noise 2 / divergence 0 / point 3 / CI 3; **116/124** checks
  passed and **1,316** main pairs were equivalent. Noise failure: `reverse/HugeFile`
  NoiseControl raw p95 relative **21.1850% > 20%** threshold. That noise gate invalidates
  causal attribution.
- Metric failures (point estimates and CI upper bounds over the 1.02 threshold):
  declarations `1.026656` CI `[1.019429, 1.035854]`; huge-file `1.027874` CI
  `[1.008694, 1.045883]`; compile3 `1.020680` CI `[1.014381, 1.027709]`. Passing groups:
  version `1.004314`, medium `1.007637`, overall4 `1.016563`. No retry or sample pooling
  was performed; this correctness integration makes no performance claim.

## Evidence and boundaries

- Reused int1 parameterized orchestration copy: `artifacts/day/int5/scripts/` (dry-run,
  fresh-output guards, offline single-node commands, frozen runner restoration).
- Independent evidence: `artifacts/day/int5/` with `baseline/`, `inputs/`, `scripts/`,
  `runs/round-int5` (retained failure), `runs/round-int5-r2` (final full gate),
  `runs/mixed48`, `runs/fix2-targeted`, `runs/fix2-lsp-protocol` and
  `runs/fix2-observer-short`.
- Remaining baseline gaps are unchanged: frozen 105 retains 28 fail/16 skip, official 949
  retains 70 fail/130 skip, and r6 retains Vue 53 / Hono 67 diagnostics. The fix only
  recovers interface index signatures through the provisional path; other unavailable
  provisional tables remain conservatively deferred. No formal performance claim, push,
  release, version or deployment change is part of this record.
