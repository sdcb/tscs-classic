# Experiment 0054: perf1 fastGuard emitter integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `c487dc271328e497640ded7eb783f670850b6a59` (Experiment 0053 / dawn11).
- Item commit: `36f2380` (`feat: integrate perf1 fastGuard emitter guards`, six files,
  +269/-30). Final documentation commit follows this record.
- Read-only source: `../tscs-day-perf-1230` on `day/perf-1230` at `c487dc2`, dirty with the
  reviewed `perf1` delta. Its local 0054 record was not copied because this tree continues
  numbering from 0053; the exact six-file delta was reapplied with `apply_patch` and verified
  byte-identical to the sibling by SHA-256.
- Status: **Accepted**. No regression was found in targeted tests or the combined serial
  round. No push, release, deployment/version/config change, or formal performance claim was
  made.

## Migrated delta

Files: `JavaScriptEmitter.ClassFeatures.cs`, `JavaScriptEmitter.ClassReferences.cs`,
`JavaScriptEmitter.Jsx.cs`, `JavaScriptEmitter.Namespace.cs`, `JavaScriptEmitter.cs`, and
`tests/TypeScriptCS.Tests/EmitTailRegressionTests.cs` (+240 test lines). The port preserves
pinned Go provenance for the synthesized pending class assignment and makes class-alias
lookup span-only (`TryWriteClassAliasReference(int spanStart)` /
`GetClassAliasTempName(int spanStart)`); inactive CJS/namespace/JSX transform paths short
circuit before decoding identifier text, and `EmitPostClassStatements` writes decoded
`className.Value` for the synthesized pending assignment without adding a source-map segment.
New Facts cover escaped class headers/self-references, shadowed scopes, nested heritage,
source-map mappings, and no-class escaped property/shorthand/identifier nodes.

## Targeted verification

- Offline Release solution build, single-node (`-m:1 -nr:false`,
  `-p:UseSharedCompilation=false --disable-build-servers`, local NuGet cache): exit 0,
  0 warnings / 0 errors, 51.86 s.
- FastGuard new-regression cohort (`EmitTailRegressionTests`, `EscapedKeywordParserRegressionTests`,
  `JavaScriptEmitterPerformanceTests`): **37/37** passed.
- Emitter-region cohort (class features, CommonJS, JSX, namespace, source-map fidelity,
  precision, pre-analysis): **83/83** passed.
- Evidence: `artifacts/day/int2/runs/perf1-targeted/` (build/test logs, TRX, metadata).

## Combined round (once, after all three items)

Base comparison is the accepted dawn11 evidence in read-only
`../tscs-wt-plan-b-safe-20261229/artifacts/plan-b/dawn11` (AOT SHA-256
`17384B0D2BB64B0D900D00BE1A1F20A2C14CF1EC66D6EC04BEE81A2AE311349A`). Full round is
`artifacts/day/int2/runs/round-int2/` (`logs/run-round-gates.exit.txt` = 0; 13/13 stages).

- Single full serial xUnit: **4,167/4,167** passed, 0 failed/skipped; TRX SHA-256
  `C1D7AF099AE4A20FBFC7D6C525F50C4DEB9625FFB854A2EA9F27250D94728AED`.
- Native AOT (offline local restore + `--no-restore`, serial): exit 0, 17,758,208 B,
  SHA-256 `E87E9065729F13C941E576EE35CCE7F09F686DF251CFEE78576490C37540167D`,
  `Version 0.4.0`.
- Frozen 105: **61 pass / 28 fail / 16 skip**; independent per-case audit 105/105
  candidate/oracle/status projections identical, 0 changed; 84/105 stdout exact Go.
- Official 949: **749/70/130**; independent audit 949/949 candidate/stdout/diagnostics/
  status/oracle projections identical; 944/949 stdout exact Go; `infraOk=true`.
- r6 check/emit four projects: Vue **54**, Hono **67**, routing-controllers 0,
  ts-essentials 0; full-stdout v3 `noNewRegressions=true`, `allArtifactsIdentical=true`;
  direct Go audit **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/changed,
  0 regressions vs dawn11.
- typeNeg 60: **45/60 Go-exact**, 60/60 exact to dawn11 reference, 0 added/removed.
- Probes: matrix 9/9 and emit 3/3 identical to dawn11; alias 6/6 equivalent, inputs unchanged.
- LSP/Watch smokes: both exit 0 with full markers; `audits/round-audit-summary.json` all true.

## Boundaries

The historical `fastTest` exploratory signal and cli11 formal CLI FAIL remain prior evidence;
this change makes no speed, attribution, or formal performance claim. Named class expressions
with escaped self-references retain the pre-existing checker TS2304 boundary recorded by perf1,
and legitimate active transforms may still decode identifiers.
