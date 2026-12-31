# Experiment 0192: day1231 ambGuardD Go-verified contract correction and relative import-query recovery

- Date: 2026-12-31 (Asia/Shanghai), day1231 / ambGuardD.
- Migration note: migrated from read-only sibling `d31-ambPairD`; renumbered 0181→0192 (HOLD record 0180→0191). The Go-disproved old assertion evidence remains in 0191; final code preserves original failure snapshot/edge/fallback coverage, corrects it to Go-exact empty output, and adds the legal relative import-query change Fact.
- Status: **Accepted guard correction — targeted, per-generation Go/cold/warm, TypeNeg per-case, R6 check/emit, and 922-byte direct-Go audit all passed.** Changes remain uncommitted. No commit, push, release, version/tag change, deployment change, network, subagent, cross-thread message, goal, full xUnit run, or performance claim was made.
- Base: clean day7 product HEAD `d71aa5e4bdf7a5d731cddeae559030790952f0fa` plus the uncommitted ambientD/ambBday candidate recorded as HOLD in Experiment 0191. Pinned typescript-go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/ambGuardD/`, with fixture `inputs/`, per-run cold/Go `baselines/`, and candidate/observer/audit `outputs/` kept separate.

## Before/after contract

Experiment 0191's HOLD was a single latent expectation conflict in `SemanticIncrementalLocalReuseTests.PinnedAmbient_RelativeReExportInsideAmbientModule_InvalidatesAmbientConsumer`:

| Scenario | Old day7 expectation | Pinned Go (baseline / break / recovery) | Corrected candidate + assertion |
| --- | --- | --- | --- |
| Script ambient static relative re-export `export { value } from "./src/target"`; target `number -> string` | TS2322 after the edit | 0 / 0 / 0 diagnostics, exit 0 | 0 / 0 / 0 diagnostics, exit 0; `Assert.Empty` |
| Script ambient relative `import()` query `export type Copy = import("./src/target").Value`; target `number -> string -> number` | not covered | 0 / TS2322 / 0, exit 0 / 2 / 0 | 0 / TS2322 / 0, exit 0 / 2 / 0; exact consumer diagnostic asserted |

The first fixture input, snapshot edge, fallback, and invalidation assertions are preserved unchanged: eligible baseline, empty baseline diagnostics, `global.d.ts` module observation, single `reexport-value` edge resolved to `src/target.ts`, `FullRebuild` decision, `GlobalScope` plan fallback, and cold parity. Only the Go-disproved TS2322 expectation was replaced by the Go-exact empty-diagnostics assertion, with provenance explaining that `collectModuleReferences` omits relative static ambient edges.

A second Fact, `PinnedAmbient_RelativeImportQueryInsideAmbientModule_ReportsTs2322AndRecovers`, adds the legal Go-resolvable relative `import()` query without removing coverage. It asserts:

- snapshot `ImportTypeReferences` for `global.d.ts` contain `./src/target` resolved to `src/target.ts` across all captured resolution modes;
- target `Value: number -> string` forces `FullRebuild` with `GlobalScope`, matches cold compilation, and emits consumer TS2322 `Type 'number' is not assignable to type 'string'.`;
- target `Value: string -> number` again forces `FullRebuild` with `GlobalScope`, matches cold compilation, and returns to zero diagnostics.

## Per-generation Go and warm/cold evidence

Both independent fixture sequences ran through the real observer with both `semantic` and `semantic-local` drivers. Every scenario has three generations (initial, break, recovery), 30 observer assertions per driver, and all passed:

- `contract-reexport`: Go and candidate 0 / 0 / 0; AOT CLI, DLL CLI, observer cold, and observer warm exact at every generation, in both drivers. Observer summaries: local SHA-256 `37811A6667D24579376E1003107378BF94EAA6442529255A99A983A80E98597E`, semantic `7183E85464080347369B12BD263DD1BD62AFE82C657D83E6E809CED0F137BA5E`.
- `relative-import-query`: Go and candidate 0 / 1 / 0, with break diagnostic `src/consumer.ts(2,14) error TS2322: Type 'number' is not assignable to type 'string'.`; AOT CLI, DLL CLI, observer cold, and observer warm exact at every generation, in both drivers. Observer summaries: local `7FA5E98D77EC881DA61E2309E28B4859AF3C19EC627E2674DE370638B9F8233B`, semantic `8C438307FB91566E2AF47DBF1C506065DE024C383D1BE098E779193E700E0B0E`.
- AOT Go comparison files: contract `0DD86F12AD38BF50C1D5A959B61CF8D3CA01757DFCD0DD74B3A6F0CB72C42BFF`, query `672A5AB4E903D3D75B7519112A734EA92CCF64AB1773FCAC75254C5D657F66FE`; DLL comparisons: contract `27B914E861950E0AAD052A6EDB0C3EE89179842775F667459F15CDA4B99E7AE6`, query `99ECB69F42C5EA1219B76DAFAE4BAA184DDD4B1103CA38F14508D3D164CDD932`. Semantic-observer Go comparisons also passed 3/3 generations for each fixture.

## Directed verification

- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`): 0 warnings / 0 errors. Core DLL SHA-256 `3852B3A6244AC77EF22F7170FE8CD2D4CFC6EB609C1DF7FDCA88A15422F5F5F7`; `SemanticIncrementalLocalReuseTests.cs` SHA-256 `A8AEC2BC3AF260AD44A9C3838B6ED109A1615BDF08F0C6CFCC2330A5A1E1FF35`.
- Relative ambient pair: **2/2** passed; `runs/targeted/relative-02/relative.trx` SHA-256 `1AA007CB5F2C2A732144BAD0046142F0B5AD5B0B8E1854517819A74F487C4BEA`.
- `SemanticIncrementalLocalReuseTests`: **36/36** passed; `runs/targeted/local-class-01/local-class.trx` SHA-256 `2ECBCF2F000D60E2D7AB948F9DFD3BADC29660B53006B7EBCF42A93F52E3960F`.
- Expanded targeted cohort (migrated ambient class plus local reuse, ambient module, module augmentation, VSCode augmentation, and dynamic import-type classes): **80/80** passed; `runs/targeted/cohort-01/cohort.trx` SHA-256 `0FBBAC8117133A78BBFC3534127F091EE8437747AB58D6E4E9AC5314AE574A21`. No full xUnit run.
- TypeNeg per-case: **49/60** Go-exact; the 11 residuals are the pre-existing `this`/keyof/heritage cases, none ambient-specific. `runs/type-neg-01/outputs/summary.json` SHA-256 `D3B822BE9A2E6EC02C7AA65462547A9ECAB112D094BCFC7B422A998F652F02AB`.

## R6 check/emit and 922-byte direct-Go audit

Using the day7 v0.5.0 gate scripts (protocol SHA-256 `1A609C20589745C30C1A3FE4BD8671A327B20B77E30B0A159B6898421F12934C`, expected candidate `Version 0.5.0`) against the fixed day7 baseline under read-only `../d31-anchor/artifacts/night/day7/runs/g0/`:

- Fresh independent AOT candidate: `build/aot-01/tscs.exe`, 19,925,504 bytes, `Version 0.5.0`, SHA-256 `E17335D7EDAD39751F7231A2CE2631AFF213AE71016F51BB6F36CD978E625560`.
- R6 check: Vue **41**, Hono **40**, routing-controllers **0**, ts-essentials **0**; `runs/r6-check-01/anchor-summary.json` SHA-256 `EA93B26983217A836E4E1E91A02E15E4EB816B3F11B4330DE6752F8C730F0422`.
- R6 emit: same diagnostic counts; `runs/r6-emit-01/anchor-summary.json` SHA-256 `14D7E94B348C024BCF437FCF7C1EEE2424F73456C8C79B7748B52F3E1DF7BCD8`.
- Check/emit vs day7 baseline: zero added/removed/changed diagnostics, stdout byte-identical for all four projects; `outputs/r6-check-vs-day7.json` SHA-256 `12986D5FC4739AA6EAE23BBD00C6A000EC73B4326387D01C0D86EC0D65018740`, emit `36A6A362052143BEE9944DD81B07328CA006A78685A8B6F0D92CB484485BE121`.
- Strict v2 check/emit comparison: all four projects `checkEquivalent=True emitEquivalent=True checkDisk=True emitDisk=True emitDiskArtifacts=True`; emit file counts Vue 248, Hono 314, routing-controllers 214, ts-essentials 146. `outputs/r6-check-emit-v2.json` SHA-256 `945B2B9D43F4AFD30D4876A5E0430907005A18296D1BA8D91A649841DC73FFB0`.
- Full-stdout v3: `anchorsClean=True completed=True inputsIdentical=True noAddedDiagnostics=True artifactsIdentical=True noNewRegressions=True`; counts 41→41, 40→40, 0→0, 0→0 with added/changed/removed all 0. `outputs/r6-check-emit-v3-full.json` SHA-256 `C22C8FD8DD18662329A77AF056EDF08EDA3739C63D499145A3265503CAE35C64`.
- Direct-Go artifact audit: **922/922** byte-identical (461 JavaScript + 461 source maps), missing 0, extra 0, changed 0, `allArtifactsMatchGo=true`, `zeroRegressionsVsBaseline=true`. `outputs/r6-artifacts-direct-go.json` SHA-256 `53A881454FF84C1C5F08A2621A3E3BD0D971AB71D3A4255E76EE68D80CEF6F01`.

## Retained iterations and boundaries

Experiment 0191 and all its HOLD evidence remain unchanged. Pre-final ambGuardD artifacts are retained untouched and non-authoritative: `runs/targeted/relative-01` (expectation initially assumed one snapshot import-type observation; the graph records three resolution modes, corrected to assert all), `work-preflight`, and `runs/go-diff-preflight`; final evidence uses `*-02`, `runs/observer`, `runs/final-go-diff`, `runs/type-neg-01`, and `runs/r6-*-01`.

No full xUnit suite, blind105, official949, host smokes, or formal performance measurement was run. The requested targeted/Go/R6/922 gates all pass; no performance claim is made. Changes remain uncommitted for later integration decision.
