# Experiment 0160: day1231 zodJoin instance-key and polymorphic-this overload-holder combination

Date: 2026-12-31 (Asia/Shanghai), day1231 / zodJoin

- Status: **Combined candidate retained in the worktree; not committed.** The independent
  key-cache candidate from Experiment 0159 and the read-only `../d31-zodDefault` final
  overload-holder fix each have their own archived source patch. Their combination removes
  the full-Zod OOM, removes 40 of the 42 key-only diagnostics, preserves the 2 Go
  `captureStackTrace` diagnostics exactly, and leaves 2 pre-existing `ZodJSONSchema` TS2430
  false positives identified below. R6 check/emit, direct-Go 922-byte comparison, identity
  stress negative cases and targeted xUnit all passed.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `tsgo.exe`
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Starting tracked source is `72f6fe7` plus the uncommitted Experiment 0159 key changes.
- Independent evidence root: `artifacts/night/zodJoin/`, with inputs, Go baselines,
  candidate outputs, runs, backups, R6 check/emit and audit kept in separate paths.
  Input aggregate digest remains `9900078AF64D5CD8EC3F402772F8188118B466A34C0AF4C593669B08F499397D`
  and every bounded run reports `inputUnchanged=true`. No network, full xUnit, commit,
  push, version/tag, release or deployment change was made.

## Separate diffs

- `backup/key-only-source.patch` — SHA-256
  `44A82300D3004DFDA5B741E449B0E11D7E4384E3C9BA9A72B9638AD44AC24558`.
  Source-only snapshot of the Experiment 0159 canonical key, receiver identity and cache
  bounds work before any sibling semantic overlay.
- `backup/zoddefault-only-source.patch` — SHA-256
  `AEDF837FE09BFDE499DE34C290A68803D16C47EF0D6DD0DEE5E44C6154D9F93A`.
  The read-only `../d31-zodDefault` final candidate is exactly one line in
  `TypeSubstituter.ApplyObject`: carry `IsSyntheticOverloadHolder = obj.IsSyntheticOverloadHolder`
  when rebuilding an object type. Its regression test is preserved separately as
  `backup/zoddefault-test.cs` (SHA-256 `F199A91E…55B7E`).
- `backup/combined-source.patch` — SHA-256
  `9FF41DD3D8D3EA2BC2815BB126DC88A23362B233FADB1A4D41FF6A96877CB2F5`.
  Contains both source changes; no diagnostic or test was weakened.

The default overlay fixes the earlier 42-diagnostic cascade where a substituted overload
holder named `default` became the polymorphic-`this` receiver (`ZodDefault<default>` instead
of `ZodDefault<the enclosing receiver>`). The key changes remain independent: identity keys
are used only for cache lookup, while relation/assignability logic still sees original
objects and receiver identities.

## Full and reduced inputs under isolation

Every bounded compiler run attached the 1536 MiB process and 1536 MiB Job limits plus wall
timeout isolation (`result.json` records `jobAttachSucceeded=true`).

| Input | Go oracle | Key-only parent | Combined candidate | Evidence |
| --- | --- | --- | --- | --- |
| Full Zod v4 `classic/schemas.ts`, 40 s | exit 2, **2 diag**, 234.4 ms | exit 2, **42 diag** (OOM already avoided), peak 869 MB | exit 2, **4 diag**, 18.01 s, peak 1,203,838,976 B | `runs/combined-v4-classic-40s.json` `1A7A3BEF…EC8A` |
| `sel-v4-pipe` reduced, 40 s | exit 2, **6 diag**, 228.3 ms | exit 2, **38 diag**, peak 1,153 MB | exit 2, **6 diag**, 13.89 s, peak 1,011,908,608 B | `runs/combined-sel-v4-pipe-40s.json` `77ED0CAD…A1FA` |
| `reduce-v4-1848`, 40 s | exit 2, **6 diag**, 1,415.2 ms | exit 2, **39 diag**, peak 1,176 MB | exit 2, **6 diag**, 31.25 s, peak 1,018,343,424 B | `runs/combined-reduce-v4-1848-40s.json` `BF5A5791…F8EF` |

The combined full-Zod stdout contains the same two Go `core/util.ts` `TS2339` lines
byte-for-byte, followed by two extra `TS2430` diagnostics at
`classic/schemas.ts(2030,18)` (`ZodJSONSchemaInternals`) and `(2034,18)` (`ZodJSONSchema`).
Those same two false positives are present verbatim in the key-only parent output and in the
older deferred-this Experiment 0132 output, while Go does not emit them. They arise from the
recursive `_ZodJSONSchema = ZodUnion<[..., ZodArray<ZodJSONSchema>, ZodRecord<..., ZodJSONSchema>]>`
heritage check and are not introduced by the overload-holder line or by identity merging.
The reduced pipe and 1848 runs match Go's diagnostic count/positions; only the pre-existing
`ZodReadonly` missing-name code wording differs (`TS2552` did-you-mean versus Go `TS2304`).
No performance claim is made from these wall-clock observations.

## Identity safety stress cases

`inputs/identity-stress` exercises cross-module declarations with the same names `Node` and
`Wrapped`, different generic type arguments, polymorphic `this` inside generic carrier
returns, and same-named overload holders with different interfaces. Run
`runs/combined-identity-stress.json` (SHA-256 `9646DA3B…D76A`) produces **5/5 diagnostics at
the exact Go codes, positions and messages** (`TS2741` at 4:7, `TS2322` at 5:7, 24:7 and
40:7, `TS2741` at 62:7). The expanded xUnit test adds the same-named declaration/generic
argument case plus conditional-alias, recursive-conditional, `this`-receiver and overload
negative cases. No same-name or same-shape identity was incorrectly merged.

## R6 and targeted tests

- Targeted xUnit filter (new key-bound tests, copied `zodDefault` overload-holder regression
  tests, and existing `ThisRelationWave11Tests`, `ThisSubstitutionCacheRegressionTests`,
  `ThisConditionalRestRegressionTests`, `OverloadRelationWave12Tests`) passed **25/25**.
  No full xUnit suite was run.
- R6 check/emit four projects: Vue **42**, Hono **45**, routing-controllers **0**,
  ts-essentials **0** diagnostics, matching the night14 baseline counts. Emitted artifacts
  total **922/922** (461 JS + 461 maps), byte-identical to fixed Go and the night14 baseline,
  0 missing/extra/changed files. Audit `runs/r6-audit.json` SHA-256
  `D6BD33F011AFE16A2750D16DFDDF96144592D12B7E0816657C159CBAD3F1536C` reports
  `directGoByteExact=true` and `zeroChangedVsNight14=true`.
- Final single-node Release build: 0 warnings / 0 errors. `TypeScriptCS.Core.dll` SHA-256
  `A29FAFC5D57BCC4ED19063696BBE583CA8A08B45F87B2C3838079EFD5845D33C`; `tscs.dll`
  `5CF21C3AE690309335C7D1DFF4933D7197BBD20ECD42E2102F4B5E3BE2B2DF56`.

## Remaining

Resolve the two separate recursive-heritage `ZodJSONSchema` TS2430 false positives without
weakening interface dominance checks, then full Zod v4 should align with Go's two
`captureStackTrace` diagnostics. The combined key/default changes are otherwise supported
by separate patches, reduced/Go comparisons, identity stress negatives, targeted xUnit and
R6/922 evidence. No cleanup, old-evidence modification, commit, push, release or deployment
action was performed.
