# Experiment 0182: day1231 zExpandD/zOuterD Zod v4 outer-entry memory boundary audit

Date: 2026-12-31 (Asia/Shanghai), day1231 / zExpandD + zOuterD
- Migration note: migrated from read-only sibling `d31-rollD`; renumbered 0173→0182. OOM values, timings and candidate hashes are historical observations of that pre-integration candidate under the then 1536 MiB/40 s boundary; they are not a current gate result or performance claim.

- Status: **Docs-only boundary audit; no product/test change and no accepted outer-entry
  fix. The Zod v4 `classic/index.ts` outer-entry OOM remains open.** The bounded real-input
  probes distinguish safe samples from memory-bounded failures under the existing
  Version 0.5.0 candidate; they make no performance claim.
- Versions and candidate/final distinction: both experiments ran the same pre-integration
  day4 candidate binary built on clean base `315cf4e3ccd0e07463491cf6c281bb2327a26b4d`
  with the final zKeyB + zRelB combination (combined candidate patch SHA-256
  `9732CF591F2A15E887BBC292DEA5470133625FEAECBD4FC56A0644938347D10F`; no edits in
  zExpandD/zOuterD). That combination was subsequently integrated through `3ffa805`
  and `0a8bf51` and passed the clean day4 combined gate at
  `72ccb99ef61d71cd099aa5e4bac4cc4fefc51834`; it is retained in final day5
  `70a1b5293017e2c3f22e00ccbf051066dae163f1` (all Version 0.5.0). These evidence files
  therefore identify the candidate build, not a rebuild of the final commit.
- Fixed oracle: pinned Go checkout
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` (29,468,672 B).
  Candidate binaries are `tscs.exe`
  `9862D8C386795EFABCC8AE4BB6E98F14CAE8161652DA422F549E070D8A4E1719`, `tscs.dll`
  `1F4D1FBDCEF7F8BD869A7E6D088FE52CEF2DD50ED27A9BF8EA950C624D7B5403`, and
  `TypeScriptCS.Core.dll`
  `D83A5399EFF2F03B20A21C3B4F647F52640C75D9484997EA9EE5B4AF0F03F3EC`.
- Evidence roots (read-only for this audit):
  `../d31-zFullD/artifacts/night/zExpandD/` and
  `../d31-zFullD/artifacts/night/zOuterD/`; inputs, Go probes/baselines, candidate outputs,
  runs, and scripts remain separated and untouched.
- Day4 reference under the same candidate and the same 1,536 MiB process / 1,536 MiB Job /
  40 s gate: real `v4/classic/schemas.ts` (91 files, 857,374 B, aggregate digest
  `9900078AF64D5CD8EC3F402772F8188118B466A34C0AF4C593669B08F499397D`) passed with
  2/2 normalized-exact Go diagnostics, 17,479.432 ms, and 1,210,290,176 B Job peak
  (`../d31-zFullD/artifacts/night/zFullC/runs/full-v4-classic-40s.json`).

## zExpandD: real mini and classic outer entries

- Relative to day4, each zExpandD input is a 90-file / 856,775-856,776 B real Zod v4
  source tree: the same 90 relative paths as day4's nested source tree (89 identical
  files; only the wrapper `tsconfig.json` changed; 75/75 v4 source files byte-identical)
  with a single-entry wrapper; this is not a synthetic reduced source. The wrappers target
  `packages/zod/src/v4/mini/schemas.ts` and
  `packages/zod/src/v4/classic/index.ts`. Input digests are
  `98C275FEC5D610A71291A2B95BDEC4D532697421F4DA5843E3469B3A4644140C` and
  `987E48CD29A3E3ABEC6FE32D3DCDD4E9F14184577BF168A72587DB516D639516`.
- Fixed Go validated both entries first: exit 2 with the same two
  `util.ts(317,99)/(318,11)` TS2339 `captureStackTrace` diagnostics, normalized stdout
  SHA-256 `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66`;
  156.412 ms / 131,842,048 B for mini and 265.483 ms / 163,446,784 B for classic outer.
- Runs were serialized under the stated limits, inputs stayed hash-unchanged, and the
  experiment stopped at the first memory-bound failure (`stopOnFirstExceedance=true`):

| Entry | Result | Elapsed ms | Peak process / Job B | Boundary decision |
| --- | --- | ---: | ---: | --- |
| `v4/mini/schemas.ts` | PASS, exit 2, 2/2 Go-exact diagnostics | 14,572.287 | 150,945,792 / 152,281,088 (9.45% of cap) | Safe sample with wide headroom |
| `v4/classic/index.ts` | OOM, exit -1 / raw -532462766, 0/2 diagnostics, `memoryLimitExceeded=true`, `timedOut=false` | 32,197.024 | 1,232,781,312 / 1,234,132,992 (76.63% of cap) | Stop; no third candidate item |

- The classic outer input adds only four files / 4,822 B to day4's classic/schemas
  closure: 65 files / 592,575 B versus 61 files / 587,753 B. Mini is 58 files /
  556,299 B (-3 files / -31,454 B). The failure is not explained by raw input volume.
  Its visible stack is an unhandled `System.OutOfMemoryException` in mapped-type/key
  materialization (`JsStringCodec.FromUtf16String` -> `TsPropertyKey.TryFromType` ->
  `ResolveMappedCore` -> `MappedType.Materialize` -> `TypeAliasSymbol.Instantiate`).
  It completed before the 40 s timeout and before the Job cap was fully sampled, so this
  is an OOM boundary under the 1.5 GiB environment, not a timeout or a claim that the
  allocation succeeded through 1.5 GiB.

## zOuterD: real-source minimization around the classic outer cliff

All six inputs use the same real Zod v4 source set and flat wrapper layout. The two
90-file cases keep the same per-file source hashes as day4 and retarget `tsconfig.json`
to `classic/schemas.ts` plus `classic/compat.ts` or `classic/coerce.ts`. The other four
91-file cases add only `packages/zod/src/v4/classic/coerce-subset.ts`, containing the
corresponding declarations/functions from `coerce.ts`; all six input digests are unique,
every input remained unchanged, and fixed Go returned exit 2 with 2 diagnostics for all
six (197.388-213.296 ms, 166,522,880-179,867,648 B Job peak).

| Case (all under 1,536 MiB / 40 s, serialized) | Input | Candidate result | Elapsed ms | Peak process / Job B |
| --- | ---: | --- | ---: | ---: |
| `classic-plus-compat` | 90 files, 856,831 B | PASS, 2/2 normalized-exact | 14,588.369 | 1,208,827,904 / 1,210,175,488 |
| `classic-plus-coerce` | 90 files, 856,831 B | OOM, 0/2, `memoryLimitExceeded=true`, `timedOut=false` | 31,151.757 | 1,234,550,784 / 1,235,902,464 |
| `classic-plus-coerce-string-number` | 91 files, 857,483 B | OOM, 0/2, `memoryLimitExceeded=true`, `timedOut=false` | 16,545.333 | 1,235,275,776 / 1,236,627,456 |
| `classic-plus-coerce-string` | 91 files, 857,194 B | PASS, 2/2 normalized-exact | 14,818.628 | 1,221,304,320 / 1,222,643,712 |
| `classic-plus-coerce-number` | 91 files, 857,210 B | PASS, 2/2 normalized-exact | 16,289.977 | 1,234,796,544 / 1,236,156,416 |
| `classic-plus-coerce-types-only` | 91 files, 857,134 B | OOM, 0/2, `memoryLimitExceeded=true`, `timedOut=false` | 16,133.654 | 1,234,972,672 / 1,236,324,352 |

- **Smallest confirmed failing subset in this search tree:** `classic/schemas.ts` plus a
  small `coerce-subset.ts` containing only two imports and the `ZodCoercedString<T>` and
  `ZodCoercedNumber<T>` interfaces. Removing both functions still OOMed; each single
  interface+function block
  (`string` 14,818.628 ms, `number` 16,289.977 ms) passed. No further outer-entry retry was
  made.
- **Observed safe-sample boundary:** day4 `classic/schemas.ts`, mini/schemas, compat,
  coerce-string, and coerce-number produced bounded 2/2 normalized-exact passes. Mini has
  the largest headroom (152 MB Job peak, 9.45% of cap); classic/schemas, compat, and
  coerce-string peaked near 1.21-1.223 GB; coerce-number passed at 1,236,156,416 B Job
  peak but sits only 167,936 B below the failing two-interface peak (1,236,324,352 B) and
  should be treated as a boundary observation, not a comfortable safe margin. Classic
  outer, full coerce, string+number functions, and two-interface types-only are confirmed
  unsafe for routine bounded sampling in this tree. Job/process peaks are sampled and may
  under-sample the allocation-failure instant, so 1.236 GB is an observed cliff rather
  than a universal heap threshold.
- Hotspots vary with the failing input: full coerce OOMs in relation recursion
  (`IsAssignableToCoreWorker` / discriminated-union assignability); string+number and
  two-interface cases fail in `BundledLibraryLoader.SnapshotModuleLibraryQueries` at
  `Compilation.cs:911` after checking; classic outer fails in mapped-type/key
  materialization. This indicates cumulative retained heap pressure near the observed
  boundary, not one isolated recursion. No safe single-point product fix was applied;
  product and tests remain unchanged and outer-entry support is not accepted.

## Evidence and remaining

- `zExpandD`: `inputs/`, `baseline/input-manifest.json`, `baseline/provenance.json`,
  `runs/boundary-summary.json` (SHA-256
  `A9185187D3C7AFA4F6C110DBD4757BF4D6D6CD3AF98E1E9DAE2B22E4CC3CA535`),
  `runs/static-import-graph.json`, and `runs/v4-mini-schemas-40s.json` /
  `runs/v4-classic-outer-40s.json`.
- `zOuterD`: `inputs/`, `baseline/input-manifest.json` (`allDigestsUnique=true`),
  `baseline/provenance.json`, `runs/boundary-summary.json` (SHA-256
  `910EE16FAFED6DA9EE7A4ED26D9627C539AD79F180855F38EE6BC4F16B60D0FB`), six run JSON
  files, six Go probes, and candidate stderr traces preserving the three failure stacks.
- Because no source or test changed, neither experiment reran build/tests, r6 check/emit,
  or the 922-byte comparison; day4 R6 evidence remains the recorded baseline. Remaining
  work is a focused retained-heap/relation investigation around the confirmed two-interface
  minimal subset and the day4-relative outer entry; until fixed, outer-entry Zod OOM stays
  an open correctness/robustness gap.
