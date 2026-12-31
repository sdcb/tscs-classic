# Experiment 0161: day1231 zKeyB generic overload-holder identity collision repair

Date: 2026-12-31 (Asia/Shanghai), day1231 / zKeyB

- Status: **Review HOLD confirmed and repaired in the working tree; not committed.**
  Independent review found that Experiment 0159/0160 assigned the same synthetic
  overload-holder key `(same declaration, "f", [])` to different generic instantiations
  of one overloaded interface. The counterexample was reproduced before the repair, the
  key-only overload-holder identity was removed, and the original targeted/identity/R6
  smoke was rerun. The two existing `ZodJSONSchema` TS2430 false positives remain separate
  and were not treated as part of this repair. No `zRelD` was overlaid.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Starting source is `72f6fe7` plus the uncommitted Experiment 0159 key and Experiment 0160
  `zodDefault` overload-holder-flag changes. The untouched Experiment 0160 snapshot remains
  at `../zodJoin/backup/combined-source.patch`, SHA-256
  `9FF41DD3D8D3EA2BC2815BB126DC88A23362B233FADB1A4D41FF6A96877CB2F5`; its copy under
  `artifacts/night/zKeyB/backup/zodJoin-combined-source.patch` has the same hash.
- Independent evidence root: `artifacts/night/zKeyB/`, with inputs, Go baselines,
  candidate outputs, runs and backups separated. Bounded runs retained the 1536 MiB
  process/Job limit and wall timeout isolation; all report `inputUnchanged=true`.
  No network, full xUnit, commit, push, release, version/tag or deployment change was made.

## Confirmed counterexample and fix

`inputs/overload-generic-collision` contains the review's strict-mode case:

```ts
interface Over<T> {
  f(x: T): T;
  f(x: T[]): T[];
}
type Boxed<X> = { v: X };
declare const s: Boxed<Over<string>["f"]>;
declare const n: Boxed<Over<number>["f"]>;
const wrongN: Boxed<Over<number>["f"]> = s;
const wrongS: Boxed<Over<string>["f"]> = n;
```

- Before repair (`runs/pre-overload-generic-collision.json`, SHA-256
  `C83F8A92694F0D6EF97665141DEDF24D49ADCE1263EB7817F97545CD0B80B3A6`): candidate exit 0,
  **0 diagnostics**; fixed Go exit 2, 2 `TS2322` diagnostics. Both same-argument positive
  assignments remained valid.
- Root cause: `TypeResolver.AddOrMergeMemberProperty` attached key identity
  `(declaration node, property name, empty arguments)` to every synthetic overload holder.
  `Over<string>` and `Over<number>` share the declaration node and property name, so both
  holders serialized to the same `recv:f@…<>` key; `Boxed<...>` alias lookup then reused one
  instantiation for the two different function types.
- Repair: removed `InstantiationKeyIdentity` assignment from `AddOrMergeMemberProperty` for
  the synthetic overload holder. It now falls back to its own object identity in key
  generation, while `IsSyntheticOverloadHolder = true` propagation from the `zodDefault`
  line remains. All other identity-key changes (conditional aliases, receivers, interface
  instances, clone propagation, cycle-safe traversal) are unchanged. The source-only fix
  is captured in `backup/fixed-combined-source.patch`, SHA-256
  `AE61543717D85998F1FA0DED00DED0B658C18945D673757A0365ED0B05112744`; comparison with the
  preserved `zodJoin` patch removes only that six-line identity block (plus diff index hashes).
- After repair (`runs/fixed-overload-generic-collision.json`, SHA-256
  `6AE03C549F1847C00DB924349FD256A2024F7BD2EE5EF3FD269ABA72EF1443F9`): candidate exit 2,
  **2 diagnostics at Go's exact positions** `main.ts(11,7)` and `(12,7)`, both `TS2322`;
  same-argument positive assignments still produce no error. Exact Go elaboration text is
  `Boxed<{ overload signature ... }>` while tscs displays `Boxed<f>`; codes, positions and
  rejection behavior match.
- A regression Fact was added to `ZodKeyInstantiationBoundTests`: it asserts diagnostics
  `[2322, 2322]` at `(8,7)`/`(9,7)` on the compact test source and includes both positive
  same-argument assignments, so the test fails both on missed rejection and over-rejection.

## Retained Zod and reduced-input evidence

| Input | Go | Repaired candidate under limits | Evidence / comparison |
| --- | --- | --- | --- |
| Full Zod v4 `classic/schemas.ts`, 40 s | exit 2, 2 diag, 292.4 ms | exit 2, **4 diag**, 15.15 s, peak 1,204,285,440 B | `runs/fixed-v4-classic-40s.json` `4C2F044F…B9E`; stdout SHA-256 `DC997211…8E9E`, byte-identical to pre-repair `zodJoin` combined output |
| `sel-v4-pipe`, 40 s | exit 2, 6 diag, 221.6 ms | exit 2, **6 diag**, 14.21 s, peak 1,008,652,288 B | `runs/fixed-sel-v4-pipe-40s.json`; diagnostic count/positions match Go (existing missing-name wording differs) |
| `reduce-v4-1848`, 40 s | exit 2, 6 diag, 214.4 ms | exit 2, **6 diag**, 13.34 s, peak 1,032,060,928 B | `runs/fixed-reduce-v4-1848-40s.json`; diagnostic count/positions match Go (same wording caveat) |
| `identity-stress` cross-module/generic/this/overload negatives | exit 2, 5 diag | exit 2, **5 diag** at identical Go codes/positions/messages | `runs/fixed-identity-stress.json`; no same-name or generic identity merge |

The full-Zod 4-diagnostic stdout is unchanged from Experiment 0160: the two Go
`captureStackTrace` lines plus the known `ZodJSONSchemaInternals` / `ZodJSONSchema`
`TS2430` pair at `classic/schemas.ts(2030,18)` and `(2034,18)`. Removing the overload-holder
identity did not reintroduce OOM or diagnostic drift under the 1.5 GiB Job cap. Wall-clock
numbers are observation only; no performance claim is made.

## Targeted tests and full smoke

- Targeted xUnit filter (`ZodKeyInstantiationBoundTests` now 4 Facts,
  `PolymorphicThisOverloadHolderRegressionTests` 4 Facts, plus existing
  `ThisRelationWave11Tests`, `ThisSubstitutionCacheRegressionTests`,
  `ThisConditionalRestRegressionTests`, `OverloadRelationWave12Tests`) passed **26/26**.
- R6 check/emit four projects: Vue **42**, Hono **45**, routing-controllers **0**,
  ts-essentials **0** diagnostics, matching the night14 baseline counts. Emitted artifacts
  total **922/922** (461 JS + 461 maps), byte-identical to fixed Go and night14 baseline,
  0 missing/extra/changed files. `runs/r6-audit.json` SHA-256
  `BFDBD03DFF06466D0D5A1657C3F46B49826DB1249F3813660BA80497AF02D6F8` reports
  `allGood=true`, `directGoByteExact=true`, `zeroChangedVsNight14=true`.
- Final Release build (`-m:1 -nr:false`, `--no-restore`): 0 warnings / 0 errors;
  `TypeScriptCS.Core.dll` SHA-256
  `68586E91C74F02FABA3A594C300D77E892A56A10DEEAB36E2214434C8358023A`;
  `tscs.dll` `5CF21C3AE690309335C7D1DFF4933D7197BBD20ECD42E2102F4B5E3BE2B2DF56`.

## Remaining

The independent review's collision is fixed and its evidence is retained under
`artifacts/night/zKeyB/`. The two recursive-heritage `ZodJSONSchema` TS2430 false positives
remain the only full-Zod diagnostic delta versus fixed Go. No old evidence was modified,
no cleanup or destructive action was performed, and no full xUnit/commit/push/release/
deployment or performance claim was made.
