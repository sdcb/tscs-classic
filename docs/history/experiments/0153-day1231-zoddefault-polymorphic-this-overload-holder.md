# Experiment 0153: day1231 zodDefault polymorphic `this` synthetic overload-holder flag

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted isolated semantic fix** — renumbered from the read-only `d31-zodDefault`
  uncommitted record 0148. Exactly one Core source line and its regression test are migrated;
  the separate `zodKey`/instance-key route is **not** taken. Full combined evidence is in
  Experiment 0154.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No version, tag,
  release, deployment, network, subagent, goal or cross-thread change.

## Root cause and one-line change

When an interface declares multiple overloads with the same method name, `ResolveMembers`
merges them into a synthetic callable `ObjectType` with `IsSyntheticOverloadHolder = true`.
Generic inheritance or `this` substitution enters `TypeSubstituter.ApplyObject`, which rebuilt
the holder without copying that flag. `CanBindReceiverThis` then treated the rebuilt holder as
a polymorphic `this` receiver, binding `ZodDefault<this>` to `ZodDefault<default>` (or
`Box<wrap>`) and producing false TS2345 cascades.

- `src/TypeScriptCS.Core/Semantic/TsType.cs`: in `ApplyObject`, add only
  `IsSyntheticOverloadHolder = obj.IsSyntheticOverloadHolder,` when rebuilding the object type.
- `tests/TypeScriptCS.Tests/PolymorphicThisOverloadHolderRegressionTests.cs`: add two positive
  and two negative Facts covering overloaded `wrap`, generic `default` overloads, return
  mismatch and parameter mismatch. No instance-key/`zodKey` change is included.

## Evidence and rejected/intermediate records

The read-only sibling's original evidence under `artifacts/night/zodDefault/` separated inputs,
Go baselines, candidate outputs and run summaries, with 1536 MiB Job limits and 15 s timeouts.
Before-fix matrix-01 (`Box<wrap>`) and generic `default` evidence were preserved; negative
cases retained TS2322 at 16:7 and 12:7. The first sibling R6 wrapper attempt stopped at a path
guard and the first audit encoded residual-exit mismatch as failure; both rejected attempts
remain there and are not authoritative. The accepted sibling v2 audit recorded 922/922 Go
byte-identical artifacts. No full Zod v4 rerun, OOM workaround or performance claim was made.

## Integration verification in this tree

- Exact migration hashes: `TsType.cs`
  `36081D897BFF4A19E93B915308BAF2BEBEA9C0DD41D070C85B7671FA0282B1BB`; new test
  `F199A91E57790E4E2510D02FCF7909B0FA0EAD029544AA134AE84F2424F55B7E`, both equal to the
  read-only sibling. Diff is exactly one inserted source line plus the test file.
- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`) passed
  0 warnings / 0 errors. Targeted xUnit **22/22** passed (new class plus
  `ThisRelationWave11Tests`, `ThisSubstitutionCacheRegressionTests`,
  `ThisConditionalRestRegressionTests`, `OverloadRelationWave12Tests`); TRX SHA-256
  `703C9216639B93187423D21CFBF578CDAFD842D879F9B59B1507E208D4191F52`.
- Fixed-Go positive/negative matrix under `artifacts/night/day2/runs/t-zod/`: candidate
  **7/7 semantic** exit/code/position matches (5/7 raw stdout exact; the two negative cases
  retain pre-existing diagnostic wording differences with identical TS2322 code/position).
  Against day1 `c0`, `03-default-overloads` and `matrix-01-positive-overloaded-this` move
  from exit 2 to exit 0; `01-generic-default-this`, `02-standard-this` and
  `matrix-02-positive-single-overload` remain clean controls; `matrix-04` and `matrix-05`
  remain genuine negative TS2322 failures. Matrix SHA-256
  `C97E594AF6982BB3AD2D8F1E1FE8A6BCD5DFC62ECF692B82ACC2DB973C7A851F`.
- Inputs are separated under `artifacts/night/day2/inputs/zodDefault/`; outputs are under
  `artifacts/night/day2/runs/t-zod/`. Official949/TypeNeg changes, if any, are checked per case
  against fixed Go in Experiment 0154; regressions are rejected.

## Remaining

Full Zod v4 `classic/schemas.ts` was intentionally not rerun, so the complete 42-diagnostic
list and OOM/instance-identity work remain outside this one-line semantic fix. Negative matrix
diagnostic wording, official949/R6 residuals and no formal performance claim remain.
