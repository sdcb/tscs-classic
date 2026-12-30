# Experiment 0079: night cliA — 0075 speedFinal huge-file allocation candidate

Date: 2026-12-31 (Asia/Shanghai)

- Worktree: `C:\Users\sdfly\tscs-workspaces\n31-cliA` on `night/n31-cliA`,
  base `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; no commit, push, release, version or
  deployment change.
- Inputs/evidence: only read-only shared evidence at
  `C:\Users\sdfly\source\repos\tscs\artifacts\day\speedFinal` (Experiment 0075) and fixed
  benchmark fixture at
  `C:\Users\sdfly\source\repos\tscs\artifacts\benchmarks\latest\{medium,declarations,huge-file}\candidate`;
  independent copies/output/baselines are under this worktree `artifacts/night/cliA/` with
  `inputs/`, `baselines/`, `outputs/`, `generated/`, `evidence/` separated.
- Pinned oracle recorded without execution: `C:\Users\sdfly\source\repos\typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree read-only
  `artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, 29,468,672 B.
- Status: **non-Checker candidate; deterministic allocation/count and targeted correctness
  evidence only; no formal performance claim.** No development-machine timing/profiling, no full
  xUnit, no network, no old-evidence modification.

## Attribution

Experiment 0075 recorded a valid-sampling `speedFinal` FAIL for dawn3 vs int8 round-int8:
`huge-file` folded 1.028357 (95% CI [1.019538, 1.043930]) and `compile3` 1.020426
([1.016063, 1.025973]), without a path/commit attribution. The default CLI one-shot path uses
`Compiler.CompileProject` parse/bind/check/emit and does not enter incremental/query/selective
paths. Fixed `huge-file` metrics are 1 module, 0 loaded libraries, 16,384 statements/value symbols,
0 diagnostics and 2 emitted files, so the bundled-library cross-loader cache is outside this
fixture's hot path.

The fixture has 16,384 identical `{ count: number; text: string }` annotations and 16,384
two-property object literals. Top-level const literals take `IsCertifiedObjectLiteralMatch`, so
the hot allocations are the per-annotation simple `ObjectType`, its two `TsProperty` instances,
and emitter property-name class-reference checks:

- `c3c73aa` gave every `TsProperty` a 16-byte `TsPropertyKey` struct plus an 8-byte
  `SymbolKeyType` reference; ordinary string keys paid that 24-byte per-property cost.
- `TypeResolver.CreateSimpleObjectType` created `() => properties` even though the array was
  already resolved when the cached simple object type was constructed (80 B closure/delegate per
  type across 16,383 cache hits).
- `4a2d611`/`36f2380`'s property-name emit path entered
  `WriteClassReferenceIdentifier -> TryWriteClassAliasReference -> GetClassAliasTempName` for all
  32,768 property names even with no active class plan.

## Candidate

Three non-Checker files (`+76/-11`):

- `src/TypeScriptCS.Core/Semantic/TsType.cs`: compact `TsProperty` key metadata behind one
  `_keyStorage` slot (common string/default symbol keys allocate no key object; unique/custom
  symbol keys allocate `KeyStorage` on demand), preserving `Key`, `MatchesName`, record equality
  and `SymbolKeyType`; add `ObjectType.CreateWithResolvedProperties` to store an already-resolved
  property array directly.
- `src/TypeScriptCS.Core/Semantic/TypeResolver.cs`: `CreateSimpleObjectType` uses that direct
  factory instead of a capturing `() => properties` delegate.
- `src/TypeScriptCS.Core/Emit/JavaScriptEmitter.ClassReferences.cs`: direct source-slice write
  when no class plan is active or alias substitution is suppressed; active plans keep the
  existing lookup.

## Deterministic evidence

Independent probe `artifacts/night/cliA/scripts/DeterministicCompileProbe` counts only
`GC.GetAllocatedBytesForCurrentThread` (no timing) in fresh processes, 0 warmups, 1 sample per
process, equal-length output paths:

| huge-file mode | baseline B (3 processes) | candidate median B (5 processes) | delta | delta % |
| --- | ---: | ---: | ---: | ---: |
| `emit` | 72,142,032 | 70,306,952 | −1,835,080 | −2.544% |
| `noemit` | 62,529,360 | 60,694,176 | −1,835,184 | −2.935% |

Source-model attribution: 16,384 simple object types × 80 B closure/delegate = 1,310,720 B,
plus 32,768 annotation properties × 16 B compact key = 524,288 B, total 1,835,008 B. Emitter
fast guard skips 32,768 inactive class-alias lookups (deterministic count only).

Output equivalence: `huge-file` `index.js` (1,075,508 B, SHA-256
`449A1DA21B718D2D7541A51EB3698F589CF1BF484EC64E4F2A89982EA2B759D5`) and `index.d.ts`
(1,217,690 B, SHA-256 `769F85493C4E93C881C6EE0EF5A8FD78215268CB69BB425AEC41DB7DEDABF8E2`)
match baseline byte-for-byte; `medium` 128/128 and `declarations` 65/65 files have zero SHA-256
differences. Parallel medium/declarations are not assigned per-thread allocation claims.

Targeted single-node Release build: 0 warnings/0 errors. Targeted xUnit **71/71** PASS
(`TypeResolverObjectCacheTests`, `UniqueSymbolPropertyIdentityRegressionTests`,
`EmitTailRegressionTests`, `JavaScriptEmitterPerformanceTests`,
`TypeRelationsAllocationWaveTests`; TRX `targeted-candidate.trx` SHA-256
`1C83813CCF23B8E35D867F2AAC82816AAD055A973D845CAB4321A6AE130BFA88`) and **22/22** PASS
(`CompilationTests`, `UniqueSymbolObjectLiteralBindingRegressionTests`; TRX
`targeted-compilation.trx` SHA-256
`B756B4E0EDDA83C89442DC41030345E428317BFBBF5E4670BE640DBAD20115FB`). No full xUnit.

## Rejected experiment and remaining work

- Rejected and reverted: an 8-slot inline buffer in
  `Checker.Helpers.ReportObjectLiteralDuplicatePropertyNames` to replace the small-literal
  `Dictionary<TsPropertyKey, ...>`. Deterministic allocation count was unchanged because
  certified top-level const literals bypass this Checker branch; it also violated the
  non-Checker-first preference.
- Not retained: replacing `ObjectType`'s polymorphic-`this` resolver field with a state object
  produced no measurable size/count benefit on this fixture.
- Remaining: deterministic allocation/count is not a 3800X AOT wall-time result. A quiet
  independent formal `huge-file`/`compile3` A/B is still required after integration. The candidate
  targets the huge-file simple-object/property-name path; the `compile3` `declarations` component
  remains mainly exposed to Checker/relation changes and was not rewritten.

## Night1 integration addendum

- The three non-Checker source files were migrated byte-for-byte from `n31-cliA` into
  `night/n31-integrate` as local commit `4d8b5e7` (+76/−11).
- Independent night1 targeted rerun on that commit: Release single-node build 0 warnings / 0 errors;
  `cohort-71` **71/71** TRX SHA-256
  `886096A60003F46DBAB022176758C9E24D7F5A1FEA82618C93C8056BC9305133`;
  `cohort-22` **22/22** TRX SHA-256
  `7BD0D3FB695B3A713D4754F003808EFA8E0F0B2297210EADF6136C34B00D2BD3`.
- Sample-count correction: the source `deterministic-counts.json` field
  `method.processesPerVariant: 3` is not accurate for the candidate. The authoritative
  `allocatedBytes` arrays contain **3 baseline processes** and **5 candidate processes** per mode;
  the 3/5 pairing in the table is correct. The immutable sibling JSON is not edited; night1 records
  the corrected interpretation in `artifacts/night/night1/baseline/clia-reference.json`.
- The clean gateA `9e032c3` AOT executable at
  `artifacts/night/gateA/runs/round-9e032c3-baseline/publish/win-x64-aot-round-9e032c3-baseline/tscs.exe`
  (SHA-256 `0560CFCAF0417EE50DED6F3A4ED500586622E3665DFE084DE3AA3E178D6A7591`)
  and the cliA deterministic evidence hashes are retained read-only as reusable baseline references
  for the combined night1 gate and later quiet-host formal timing work; no formal performance claim
  is made here.
