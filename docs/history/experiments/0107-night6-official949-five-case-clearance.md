# Experiment 0107: night6 official949 five-case clearance and combined integration gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night6

- Status: **Accepted combined gate — PASS.** Clean authoritative short-path round
  `artifacts/night/night6/runs/r6` exited 0 with adjacent audit **25/25**.
- Base / adjacent: started from night5 final `4cb9884`; clean source/docs/code HEAD at the
  authoritative gate was `7ea0e0e9c6a92c2da3909d2e7877b9c79715370a` (this Experiment 0107
  docs commit follows without source change). Adjacent reference: night5
  `artifacts/night/night5/runs/r5b`, AOT
  `084960DA69ADF4FB368B5356BE4FE4DE461E5C3CFD1271866E172C7BAB3E062D`.
- Fixed inputs: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Isolated night6
  inputs: 212 frozen fixtures/legacy tools; pins set xUnit minimum **4,421**, official949
  stdout exact Go minimum **949**, R6 Vue **42** / Hono **53** / routing 0 / ts-essentials 0.
  Official manifest `121CD579…8A206` and wave6 baseline `828E20AD…D487` remained pinned
  and unmodified.

## Integrated commits and records

- `70b739a` — offB final contextual typing/JSX contract repair (`Checker.cs`,
  `Checker.Helpers.cs`, new 12-Fact `Official949ContextualTypingRegressionTests.cs`).
  Experiments [0101](0101-night-officialA-contextual-constraint-closure.md) and
  [0102](0102-night-offB-jsx-contextual-contract-repair.md) preserve officialA clustering/
  rejected general JSX widening and offB HOLD counterexamples/intermediate 369/371 failures.
- `134e394` — offRest `TypeResolver.SynthesizeBindingPatternParameterType` implied
  non-readonly string index `any` for object rest; two new Facts in
  `ObjectRestAndSpreadBindingTests.cs`; Experiment
  [0103](0103-night-offrest-object-rest-implied-index.md).
- `4c5b0ff` — enumB final switch bypass/assignment fixes
  (`Checker.DestructuringAssignments.cs`, `Checker.Flow.cs`, `Checker.Jumps.cs`,
  `Checker.cs`; 12-Fact `EnumSwitchExhaustivenessRegressionTests.cs`); Experiments
  [0104](0104-night-offEnum-enum-switch-bypass-narrowing.md) and
  [0105](0105-night-enumB-switch-bypass-review-fixes.md) preserve initial default/update/
  compound HOLDs and rejected broad reachable-compound Hono 59→64 attempt.
- `906c41d` — asyncB `for await` protocol alignment (`Checker.cs`, new 7-Fact
  `AsyncIterableForAwaitRegressionTests.cs`); Experiment
  [0106](0106-night-offasync-asyncB-array-from-async.md) preserves offAsync first round and
  asyncB empty-tuple/async-intersection review fixes plus failed prefix evidence.
- `7ea0e0e` — Experiments 0101–0106 and index. All four Checker.cs-based diffs applied to
  the current combined tree with context-verified offsets, preserving night1–night5 changes.

## Official949 independent acceptance (old strict failure retained)

- Old strict audit `audit-official949-diagnostics.ps1` was left unchanged and still runs:
  `audits/official949-per-case-diagnostics-v2.json` SHA-256
  `966800B60A68E8704A1927618718E4B57F5E1FB0B8235794960B328D3AAE4A82`, process **exit 1**
  retained (strict stdout/stderr logs under `logs/subprocesses/audit-official949.strict.*`):
  `candidateFullProjectionIdentical=944`, `statusIdentical=944`,
  `oracleFullProjectionIdentical=949`, `candidateStdoutExactMatchesOracle=949`,
  `allCandidateFullProjectionsIdentical=false`, 5 changed cases, 0 added/removed.
- New independent per-case audit `audit-official949-five-case-improvements.ps1` wrote
  `audits/official949-five-case-improvement-audit.json` SHA-256
  `2EE501D8A6E9BD4F926CE93B87FAA4189C141040CD2F6ADC6DFF130C20331B16`: **passed=true**,
  `improvedCaseCount=5`, `unchangedCaseCount=944`, `allOtherCasesIdentical=true`,
  `officialBaselineAndConfigIdentical=true`, `oracleProjectionsIdenticalToBaseline=true`,
  `baselineStdoutExactMatchesOracle=944`, `currentStdoutExactMatchesOracle=949`,
  `currentFullProjectionMatchesOracle=949`, 0 added/removed/missing-target/problems.
  - Status totals changed exactly **749 pass / 70 fail / 130 skip → 754 pass / 65 fail /
    130 skip**. The remaining 65 are the untouched pinned-oracle-vs-frozen-baseline
    discrepancies; no official baseline/expectation was edited.
  - Per-suite: heldout-v1 **49/3/12→50/2/12**, heldout-v4 **57/6/21→58/5/21**,
    heldout-v5 **47/8/5→48/7/5**, heldout-v8 **81/5/9→82/4/9**, heldout-v9
    **89/2/14→90/1/14**; curated/v2/v3/v6/v7 unchanged.
  - Five improved cases each baseline fail→current pass with current candidate full
    projection/exit/stdout/stderr/diagnostics/artifacts equal to pinned oracle:
    1. `heldout-v1 heldout/jsx/contextualTypingOfOptionalMembers-01aeb8fb` exit 2→0,
       stdout SHA-256 `F97E109F3C05580BEFA9043F2FB7C7B2CCF212B23BD2B2C2C331F40DDA506A6A`
       → Go `E3B0C442…B855`;
    2. `heldout-v4 heldout4/jsx/jsxcallbackwithdestructuring-236c218c` exit 2→0,
       stdout `088E7A52…4A84F` → Go empty `E3B0C442…B855`;
    3. `heldout-v5 heldout5/types/enumliteraltypes2-003f9afa` exit 2→0,
       stdout `F4571FBE…FCF6C` → Go empty `E3B0C442…B855`;
    4. `heldout-v8 heldout8/types/objectrest-010decf9` exit 2→2,
       stdout `24B871B0…27C34` → Go `CAAF1AB9BF834694FA101F5C01FCE0F51A5A638AC4221452FA1B3E07F162413F`;
    5. `heldout-v9 heldout8/esm-modules/arrayfromasync-03334874` exit 2→0,
       stdout `F9C350F3…8CA44` → Go empty `E3B0C442…B855`.
- Adjacent audit `audits/adjacent-round-audit.json` SHA-256
  `66FE5CAFF2ACF9AB48A0FD83200D9C7C77F18340086649568AB5FC41731014D6`: **25/25** checks
  passed, 0 failed; consumes the independent improvement audit
  (`officialImprovementAudit.passed=true`) while retaining old strict failure record.

## Targeted verification

- offB: `Official949ContextualTypingRegressionTests` + `JsxGenericContextWaveTests`
  **16/16**, TRX `runs/targeted-offB/trx/offB-targeted.trx` SHA-256
  `5E708C6BB2C2C80E34394C31447AF4C17B8D89D25EC1992DAB4FA3DED3CC6E6A`.
- offRest: `ObjectRestAndSpreadBindingTests` **6/6**, TRX
  `runs/targeted-offRest/trx/offRest-targeted.trx` SHA-256
  `5EC58FEA06F33A5C4F1756C0DFEBEE720948FB0BC7D09C2E12FBB8E62EB1A460`.
- enumB: `EnumSwitchExhaustivenessRegressionTests` **12/12**, TRX
  `runs/targeted-enumB/trx/enumB-targeted.trx` SHA-256
  `7168EE7DAF286702D68E75536573575016EAE2C8FD175708AF6635B69C4584A3`.
- asyncB: `AsyncIterableForAwaitRegressionTests` **7/7**, TRX
  `runs/targeted-asyncB/trx/asyncB-targeted.trx` SHA-256
  `B4AC425B8F1AF2DBB7374DC4E904A70268CD2971755B30CA16EF30688D79EEC8`.

## Authoritative combined gate — `artifacts/night/night6/runs/r6`

- Build: offline single-node Release solution 0 warnings / 0 errors on clean `7ea0e0e`.
- Full serial xUnit: **4,421/4,421** passed (0 failed/skipped), outcome `Completed`, TRX
  `test-results/full-serial/full.trx` SHA-256
  `191095F2998E621AAF8161F6BC6B470A50B9EFEFCEB5B8E7D6A8768FBEF28043`.
- IncrementalTargeted: **56/56**, TRX SHA-256
  `2CE9A7EF2082AB30CD613DA45B703482D8F6E84F1DA8751EABE7069881C61DFD`.
- Native AOT: `artifacts/night/night6/runs/r6/publish/win-x64-aot-r6/tscs.exe`,
  SHA-256 `2633D6C4B80273A7DCDC70ADE899C0A663A16212855FAEF697CD4C50351BAF72`,
  **18,857,984 B**, Version **0.4.0**, exit 0; vs night5 18,844,160 B **+13,824 B
  (+0.073%)**.
- Probes: matrix 9/9 adjacent-exact, emit 3/3 adjacent-exact, alias 6/6 equivalent/outputs
  match/inputs unchanged.
- TypeNeg: 60 cases, Go-exact **45**, night5 reference-exact **60/60**, 0 added/removed,
  no regressions.
- Blind105: **105/105** identical to night5; **61 pass / 28 fail / 16 skip**; 0 changed.
- R6 four projects: Vue **42→42**, Hono **53→53**, routing-controllers **0→0**,
  ts-essentials **0→0**; check and emit each **0 added / 0 changed / 0 removed**; v3
  `noNewRegressions=true`, anchors clean, completed, inputs identical, artifacts identical;
  direct-Go **922/922** byte-identical (**461 JS + 461 maps**), 0 missing/extra/changed.
- HostSmokes: LSP and Watch passed; `WATCH_SMOKE_PASS` includes `ctrlc-initial-exit`,
  `ctrlc-broken-pipe`, bursts `snapshots2500=5 snapshots100k=4 peakGrowthMiB=20.4`.
- Round audit summary `audits/round-audit-summary.json` SHA-256
  `534D4F31DF5D34D17EE99DA11EF903670BC4CB507270E69D4191163B61B9928D` records blind105,
  independent official949 improvement, R6 artifacts/zero regressions, TypeNeg, incremental
  targeted, HostSmokes, adjacent audit all true; strict official exit=1 and improved=5 /
  unchanged=944 / stdoutExactGo=949 recorded.
- Supporting hashes: blind105 audit
  `07C8770CBFEABF626B64F43366F79AB53469F310F26A4BDB53655E6E87DD1648`; R6 direct-Go
  `B18DDF4A7AD4D2D40888AEF7C3E3C3D277E529D1D6BEC86A61A537C9BAE3DFB8`; R6 v3
  `A11A57B11FF3EB77020B70E130BCD3E1DD0FC9ED25F403FC83267133DAEF8B98`; TypeNeg
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`; HostSmokes
  `80A99C103713C0AA1B882CE77CD51B3BFBCEC7F33F8BB4E989316323102994F7`.

## Boundaries and remaining

- The old strict official949 audit intentionally exits 1 on the five improvements; its
  failure and report are retained, while the new independent audit accepts only these five
  exact oracle-matching improvements and proves all other 944 cases, all official
  baseline/config fields and all 949 oracle projections are unchanged. The 65 residual
  official failures are oracle-vs-frozen discrepancies and were not touched.
- R6 residuals remain Vue **42** / Hono **53**; inherited blind105/typeNeg gaps remain.
- No project-name special case, push, release, version/deployment change, network, subagent,
  cross-thread message, goal, cleanup/deletion, old-evidence rewrite, unrelated worktree, or
  formal performance claim. `artifacts/night/night6/{README,USAGE,RESULTS}.md` documents
  repeatable commands and hashes.
