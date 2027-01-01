# Experiment 0322: day0101 m1 exact structured library query key
> Integration provenance (2027-01-01): migrated from `j03-mem` uncommitted final change; originally Experiment 0263 on that branch, renumbered to 0322. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai).
- Status: **Accepted local targeted step; no full gate, AOT, or performance claim.** Base HEAD was `8063c53` on `holiday/j03-mem`. The change replaces compile-path library-query `kind + ":" + name` string construction with an exact structured key and restores the legacy text only at snapshot boundaries. No commit, push, release, tag, version change, AOT, full xUnit, timing, profiler, heap dump, or performance sampling was used.
- Provenance: pinned `typescript-go` HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go `tsgo.exe` 29,468,672 B SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen rc6-g2 AOT `tscs.exe` 20,064,768 B SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.
- Built managed candidate provenance: `TypeScriptCS.Core.dll` 8,566,272 B SHA-256 `39E25397D6E28E6C46CFEA98E6CCBC5C2CBEFED59DBB9FF6D162F94AEA410F1E`; `tscs.dll` 45,568 B SHA-256 `9E688AF69E9DAC81F221FC2D1121C406CAC9C33C529E04F61EB405C6D6716E94`. These are offline build products, not AOT release artifacts.

## Adopted change

- Added internal `BundledLibraryLoader.LibraryQueryKind` (`Type`, `Value`, `Namespace`) and readonly `BundledLibraryLoader.LibraryQueryKey` storing the enum kind and raw name. Construction rejects a null name; equality compares kind and ordinal name text; deterministic FNV-1a is used only for bucket selection and hash collisions still resolve through full field equality.
- `ModuleQueryEventLog.Keys`, `LibraryQueryEvent.Key`, `_queryLoadedLibraryFiles`, `BeginLibraryQuery`, and `CompleteLibraryQuery` now use `LibraryQueryKey`. `BeginLibraryQuery` no longer concatenates strings. `SnapshotModuleLibraryQueries` and `SnapshotQueryLoadedLibraryFiles` are the only places that call `ToLegacyText()` to materialize the prior `kind:name` snapshot keys.
- Preserved cache and lifecycle semantics: per-module event logs still keep only the first occurrence in insertion order; candidate-file observations and query-loaded file lists keep their prior ordering and dedupe; module-path comparers are unchanged; exact keys use ordinal name equality; no new result cache or persistent cross-compilation state was added.

## Permanent tests

- New `BundledLibraryQueryKeyTests` checks separator-bearing names (`a:b`), NUL-bearing names, empty names, case sensitivity, exact kind separation for the same name, `ToLegacyText()` compatibility, and two distinct Type names (`hxvou8120b`, `efcsu612yw`) that collide under the production FNV bucket hash but remain distinct dictionary entries.
- `RetainComboRegressionTests` now asserts query-loaded snapshot text (`type:RetainProbe` retaining `lib.es2022.d.ts`, `lib.es2021.d.ts`) and adds an integration case where the same identifier queried as type, value, and namespace produces three distinct legacy snapshot keys while repeated queries are deduplicated. Existing first-occurrence ordering, replay, incremental reuse/cancellation, and source-retention tests remain in place.
- Minimal targeted run on the new key test plus `RetainComboRegressionTests`: **6/6 passed**, 0 failed/skipped. Combined targeted guard cohort (`BundledLibraryQueryKeyTests`, `RetainComboRegressionTests`, `BundledLibraryIndexCacheTests`, `SemanticIncrementalSessionTests`, `ZodCorrectnessRegressionTests`, `ZodKeyInstantiationBoundTests`, `ZodInstantiationKeyWriterTests`): **67/67 passed**, 0 failed/skipped. TRX: `artifacts/jan/m1/tests/targeted-guard.trx` SHA-256 `930175EDF797196E5B0B716621DCAB4929329D8E19F26AECDCAF3760AC4AC876`.
- Offline restore used only the local NuGet package cache; Release test/build used single-node `-m:1 -nr:false -p:UseSharedCompilation=false` inside the shared two-slot permit wrapper.

## Bounded Zod functional counts (no performance sampling)

Two frozen positive Zod inputs were copied read-only into isolated `artifacts/jan/m1/inputs/`. The fixed Go oracle, frozen rc6-g2 AOT, and the managed candidate were run serially with `--project <case> --pretty false` and attached process+Job limits of 1,536 MiB each with a 40 s timeout. Only exit code, diagnostic-line counts, normalized stdout/stderr digests, envelope flags, and input tree digests were recorded in `artifacts/jan/m1/functional/summary.json` (SHA-256 `495735102F266A3E5D1FCD805648CBEC6C31D93140B3F1A15337A7FE929BCB3B`).

| Input | Files / bytes (unchanged before/after) | Go / frozen / candidate exit | Diagnostic lines Go/frozen/candidate | Normalized stdout exact | stderr exact | Bounded |
| --- | --- | --- | --- | --- | --- | --- |
| `v4-classic-outer` | 90 / 856,776 | 2 / 2 / 2 | 2 / 2 / 2 | true | true | true |
| `classic-plus-coerce-types-only` | 91 / 857,134 | 2 / 2 / 2 | 2 / 2 / 2 | true | true | true |

All three tools produced normalized stdout SHA-256 `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66` on both inputs. Input tree digests stayed identical before/after (`73CC1554…DF8212` and `BE1D3EC2…679151` under the documented tree digest construction). This is functional count/diagnostic parity for the two directed inputs only, not blind105, official949, R6, or another full correctness gate.

## Rejected or intentionally excluded alternatives

- Rejected: hash-only or truncated composite keys, or deriving equality from the FNV bucket hash. Collision counterexamples must remain distinct; the structured key stores both fields and compares them fully.
- Rejected: retaining the legacy concatenated string alongside the structured key as the `HashSet`/dictionary identity. That would leave the original per-operation concatenation on the compile path; legacy text is materialized only in snapshots.
- Rejected: folding query kinds or using reference equality/interned names. Enum kind plus ordinal name equality matches the prior textual key semantics without assuming name internment.
- Excluded from this slice: interface-resolution keys, relation-family strings, instantiation argument-vector sharing, or a3 loaded-interface merge caching. Keeping this change to one hotspot preserves attribution; no performance claim or full-gate acceptance is made.

## Boundaries

- Frozen gate expectations remain unchanged: blind105 **76/13/16**, executed non-skip raw stdout **83/89** with both fields present; official949 **754/65/130**, raw stdout **819/819**; TypeNeg **59/60**; R6 Vue **23** / Hono **31**; total **1,104** byte-identical emit artifacts. They are not re-run here because this round is limited to offline build and directed xUnit.
- The change targets deterministic elimination of transient query-key string construction; it does not claim a measured peak-heap or elapsed-time improvement. Any performance statement requires a later full correctness gate and serialized sampling on a quiet host.
