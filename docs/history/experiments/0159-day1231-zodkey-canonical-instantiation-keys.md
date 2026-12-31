# Experiment 0159: day1231 zodKey canonical instantiation keys and bounded polymorphic-this caches

Date: 2026-12-31 (Asia/Shanghai), day1231 / zodKey

- Status: **Key/boundedness candidate retained in the worktree; not committed.** It fixes
  the bounded-reproduction caches and removes the Zod v4 OOM under the 1.5 GiB Job limit,
  but the real input still reports the pre-existing 42 `this`/`default` diagnostics versus
  Go's 2. Those diagnostics are unchanged byte-for-byte from the prior key-only experiment
  and are explicitly left for the next thread; this record does not claim full diagnostic
  acceptance.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Independent input copy `artifacts/night/zodKey/inputs/v4-classic-schemas` has the same
  91 files / 857,374 bytes / aggregate SHA-256
  `9900078AF64D5CD8EC3F402772F8188118B466A34C0AF4C593669B08F499397D` as Experiment 0158.
- Every bounded compiler run used a 1536 MiB process limit and 1536 MiB Job Object limit
  plus wall timeout isolation. Builds were single-node `-m:1 -nr:false`; no network, full
  xUnit, commit, push, version, release, deployment, cleanup of old evidence, or performance
  claim was made. r6 check/emit and the 922-byte comparison were not run because real-input
  diagnostic parity remains unaccepted (42 vs 2).

## Minimal legal reproducer and deterministic counts

`inputs/minimal-this-a` (zero diagnostics on Go and tscs) isolates a recursive conditional
alias plus polymorphic `this` methods. `inputs/minimal-this-b` adds recursive conditional
outputs and six fluent wrapper interfaces; `inputs/minimal-this-c` adds ten narrower
derived interfaces. The final zero-diagnostic run is `runs/final-minimal-this-c.json`
(candidate exit 0, 901.8 ms, 0 diagnostics; Go exit 0, 0 diagnostics).

Temporary thread-local counters (removed from CLI diagnostics before the final build;
`InstantiationCacheMetrics` remains internal for tests) measured deterministic cache growth:

- Original thisB-style behavior on `minimal-this-b`: 916 interface insertions, 178 alias
  insertions. The first alias-identity candidate produced 893 interface insertions while
  keeping 0 diagnostics.
- `minimal-this-c` after receiver/alias canonicalization but before overload-holder and
  heritage-view identity propagation: 2,205 interface insertions / 331 alias insertions.
- Final key logic on `minimal-this-c`: **2,120 interface insertions / 317 alias insertions**,
  5,757 key builds (`v10-minimal-c-metrics`). The new targeted test runs the embedded
  minimal case twice and requires identical `(InterfaceInsertions, AliasInsertions)` counts
  and bounded ranges.

`inputs/identity-negative` covers five same-shape/different-meaning cases: different type
arguments to the same conditional alias, two distinct conditional aliases, distinct
polymorphic-`this` receivers (`Boxed<MA>` vs `Boxed<MB>`), a recursive conditional alias at
different depth, and two distinct overload holders with the same method name. Final candidate
run `v10-identity-negative` emits **5 diagnostics at the same codes and positions** as Go:
`main.ts(10,7) TS2322`, `(15,7) TS2741`, `(22,7) TS2322`, `(28,7) TS2322`, `(39,7) TS2322`.
The final overload elaboration wording differs from Go, but diagnostic identity/count/position
and rejection behavior are unchanged; no same-shape identities were merged.

## Safe canonical key changes retained

- `Symbols.cs`: deferred conditionals with an existing alias `InstantiationIdentity` use the
  stable alias symbol plus canonical argument keys when materialization remains deferred;
  the old `ConditionalType@RuntimeObjectHash` fallback is avoided. Key recursion now tracks
  active types by list position (cycle marker `cycle#N`, depth cap 16) rather than reference
  hash. Interface and synthetic-`this` object keys carry `(definition, name, args)` plus
  non-generic symbol identity; the relation layer still compares the original objects.
- `TypeResolver.cs`: polymorphic-`this` constraints get the owning interface symbol or
  declaration plus normalized arguments as key identity; merged overload holders get a
  declaration-backed key identity; `CreateInterfaceThisBinding` receives the owning symbol.
- `Symbols.cs` / `TsType.cs` / `Checker.Classes.cs` / `Checker.Helpers.cs`: interface type,
  provisional/default/fallback instances, synthetic `this` constraints, narrowed/heritage
  views, mapped proxies, and JSX clones propagate the key-only identity. No relation,
  variance, or diagnostic semantics use this property.
- `Checker.cs`/`Symbols.cs` debug probes (`TSCS_ZODKEY_*`, per-object/key prints) were removed
  before the final build; only thread-local internal counters and the targeted test remain.

## Final bounded evidence

| Run | Candidate under 1.5 GiB Job | Fixed Go | Comparison / evidence |
| --- | --- | --- | --- |
| Real Zod v4 `classic/schemas.ts`, 40 s | exit 2, 16.04 s, peak 869,212,160 B, **42 diag** | exit 2, 281.1 ms, 2 diag | stdout SHA-256 `D49B6AD2…ED9A7A` byte-identical to prior key candidate's 42 diag; `runs/final-v4-classic-40s.json` `09C4E1A8…EBA` |
| Bounded `sel-v4-pipe`, 40 s | exit 2, 13.05 s, peak 743,956,480 B, 38 diag | exit 2, 262.4 ms, 6 diag | stdout byte-identical to baseline thisB `sel-v4-pipe` 38 diag (`D293C9DA…CB43`), peak 1,152,827,392→743,956,480 B; `runs/final-sel-v4-pipe-40s.json` `D9153526…3309` |
| Bounded `reduce-v4-1848`, 40 s | exit 2, 15.55 s, peak 746,442,752 B, 39 diag | baseline 30 s run 6 diag | stdout byte-identical to baseline 39-diag output (`EFD138E7…F6C50`); peak 1,175,805,952→746,442,752 B; `runs/v10-reduce-1848-40s.json` |
| Minimal `minimal-this-c` | exit 0, 901.8 ms, 0 diag | exit 0, 68.9 ms, 0 diag | `runs/final-minimal-this-c.json` `84962BDE…7AC4` |
| Negative identity suite | exit 2, 5 diag at exact Go positions/codes | exit 2, 5 diag | `runs/v10-identity-negative.json` `CCD7EFFB…A791` |

The full-input 42 diagnostics are therefore separated from key collision: the final output
is byte-for-byte the same 42-diagnostic stdout already produced by the first identity-key
candidate, and the reduced pipe/1848 outputs are byte-identical to the completed baseline.
They are the existing semantic `this`/`default` defect (including `ZodDefault<default>` vs
`ZodDefault<ZodType<...>>` TS2345), not a new key-merge regression. The next thread should
study that defect separately; this candidate's acceptance is limited to canonical key
identity and bounded cache evidence.

Targeted test: `dotnet test tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj -c Release
--no-restore --filter FullyQualifiedName~ZodKeyInstantiationBoundTests -m:1 -nr:false`
passed **2/2**. Final Release build: 0 warnings / 0 errors; `TypeScriptCS.Core.dll` SHA-256
`0457693A8EEE254A6A28EFFF6A5F72311AF15F437B39037B72BAC652940022AD`.
