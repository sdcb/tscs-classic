# Experiment 0158: day1231 zodSafe Zod v4 `classic/schemas.ts` OOM reduction and cache-key rejection

Date: 2026-12-31 (Asia/Shanghai), day1231 / zodSafe

- Status: **Rejected candidate; research evidence only, no product source change retained.**
  Starting source tree was clean at `72f6fe7` (including accepted thisB `62965a6`).
  The experimental key patch was preserved as `artifacts/night/zodSafe/backup/candidate-key-v1.patch`
  (SHA-256 `8FCC8DB1B86D1852CD72A75186C12A2142CEC2367BAE1D8625199C864D6DBB9E`),
  then removed with `apply_patch`; the tracked product source is clean and only this record
  plus its index entry remain as docs changes.
- Provenance: fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`;
  pinned Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a`.
  The independent input copy at `artifacts/night/zodSafe/inputs/v4-classic-schemas`
  has 91 files, 857,374 bytes, aggregate SHA-256
  `9900078AF64D5CD8EC3F402772F8188118B466A34C0AF4C593669B08F499397D`;
  every bounded run reports `inputUnchanged: true`. Oracle baselines, candidate outputs,
  inputs, reduced cases and traces remain under separate paths in `artifacts/night/zodSafe/`.
- Isolation: every bounded compiler run attached a Windows Job Object with **1536 MiB
  process and 1536 MiB Job limits**, and a wall timeout. Offline single-node build:
  `dotnet build src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release --no-restore -m:1 -nr:false`
  (0 warnings / 0 errors). No full xUnit, network, commit, push, release/version/deployment,
  r6 check/emit or 922-byte comparison was run.

## Current thisB retest

Run `runs/thisb-v4-classic-schemas-40s.json` (SHA-256
`244537DE3E8F8E839E3B6ED51CD1AD84C949F1AE7B2BDFC6CDF9E3F9DB2F5AA2`):

- Fixed Go: exit 2, 2 diagnostics (`TS2339 captureStackTrace`), 202.7 ms, peak 166,551,552 B.
- Current HEAD `72f6fe7` candidate: exit -1, `memoryLimitExceeded=true`, 18,838.3 ms,
  peak process 1,236,197,376 B / Job 1,237,532,672 B, 0 diagnostics.
- Both runs report `jobAttachSucceeded=true`; input digest unchanged.

The thisB retest therefore still reproduces the Zod v4 OOM. This corroborates Experiments
0132 and 0143: the rejected deferred-`this` wrapper (0132) only hid the OOM while producing
44 diagnostics, and accepted thisB (0143) preserves grammar boundaries and the scan cache
but does not resolve this instantiation-key explosion.

## Constrained minimization

Reduced cases replace only the copied input's `schemas.ts`; Go and candidate baselines remain
separate. A 10 s exploratory cutoff produced SLA noise, so only the 30 s terminal runs below
are used as minimizer evidence.

| Reduced `classic/schemas.ts` | Candidate under 1.5 GiB | Fixed Go | Evidence run |
| --- | --- | --- | --- |
| imports only (5 lines) | exit 2, 5.39 s, 115.7 MB, 14 diag | exit 2, 0.13 s, 22 diag | `reduce-v4-imports-15s` |
| lines 1-121 (`ZodType`/`_ZodType` interfaces) | exit 2, 8.40 s, 124.9 MB, 32 diag | exit 2, 1.45 s, 38 diag | `reduce-v4-121-15s` |
| lines 1-1624 | exit 2, 11.31 s, 357.8 MB, 59 diag | exit 2, 0.23 s, 35 diag | `reduce-v4-1624-30s` |
| lines 1-1759 | exit 2, 12.89 s, 708.5 MB, 42 diag | exit 2, 0.20 s, 13 diag | `reduce-v4-1759-30s` |
| lines 1-1809 | exit 2, 13.13 s, 730.7 MB, 41 diag | exit 2, 0.26 s, 10 diag | `reduce-v4-1809-30s` |
| lines 1-1848 (+ `ZodPipe`) | exit 2, 16.98 s, 1,175,805,952 B peak, 39 diag | exit 2, 0.25 s, 6 diag | `reduce-v4-1848-30s` |
| lines 1-1890 (+ wrapper tail) | **OOM**, 19.78 s, 1,234,788,352 B peak, 0 diag | exit 2, 0.24 s, 4 diag | `reduce-v4-1890-30s` |
| lines 1-1809 + `ZodPipe` only | exit 2, 27.17 s, 1,152,827,392 B peak, 38 diag | exit 2, 0.40 s, 6 diag | `sel-v4-pipe-30s` |
| lines 1-1809 + `ZodReadonly` only | exit 2, 16.59 s, 803,741,696 B peak, 40 diag | exit 2, 0.48 s, 8 diag | `sel-v4-readonly-30s` |

The 1625-1890 wrapper tail is the decisive growth region: adding it crosses the limit, and
within that tail `ZodPipe` creates the largest jump once preceding declarations have populated
the semantic caches. The generated/recorded intermediate cases (for example
`reduce-v4-1048`, `reduce-v4-1208`, `reduce-v4-1384`, `sel-v4-203-pipe`) are retained in
`inputs/` and `runs/` as provenance, including rejected time-cutoff experiments.

## Hotspot and cache diagnosis

- `traces/thisb-v4-classic-schemas/hang.speedscope.json` (SHA-256
  `BB16859C2C7D00C90B8D20C2BCCE6306353E47D4C5E4241BCDC8CE17E98F826B`,
  4.0 s sampled thread profile, no timing claim): 3.78 s of sampled main-thread work
  was in `Checker.CheckCall`/`CheckArgumentsWithContext` and
  `TypeRelations.IsAssignableTo`/`IsObjectAssignableTo`; leaf hotspots included
  `TypeSubstitutionHelpers.ContainsIdentity` (520.7 ms), `TypeSubstituter.Apply`
  (433.3 ms), `ApplyCore` (238.8 ms), `TypeSymbol.InstantiationKeyPart` (182.2 ms),
  `TypeRelations.Materialize` (108.0 ms), `TypeInstantiationIdentity.Substitute`
  (106.7 ms), and `ResolveConditionalTypeCore` (83.5 ms).
- A temporary `TSCS_ZOD_TRACE=1` diagnostic probe (removed before final build) logged
  semantic cache growth in `outputs/candidate/instrumented-v4-full-30s/stderr.txt`
  and `instrumented-v4-keys-15s/stderr.txt`. With instrumentation overhead, the process
  reached 1.240 GB and timed out at 30.4 s; the last samples observed `Promise`
  22,754 cached instances, `ZodError` 19,453, `Props` 16,722, `ZodOptional` 16,672,
  `ZodTransform` 15,045 and `$ZodTypeInternals` 9,223. Keys for the same displayed
  instantiation changed because `DeferredInstantiationKeyPart` fell back to
  `ConditionalType@RuntimeHelpers.GetHashCode(type)` and polymorphic `this` keys used
  `tp:this@<constraint hash>`. The repeated check is active cache-miss work, not a wait.
- `dumps/thisb-v4-classic-schemas-8s/hang-triage.dmp` is a controlled 8 s heap capture
  (541,835,831 B; process peak 506.1 MiB while the Job limits were active). The local
  `dotnet-dump` analyzer rejected CLR metadata version 10, so its heap statistics are
  unavailable and are retained only as an unreadable diagnostic capture.

## Rejected cache-key candidate

The tested candidate, in `Symbols.cs` only, used an `InstantiationIdentity`
(symbol + canonical argument keys) as the fallback part for deferred conditionals whose
materialization remained deferred. It did **not** make inherited `this` lazy or copy the
0132 `PolymorphicThisBoundType` approach.

- Full Zod v4 run `runs/candidate-key-v1-v4-classic-40s.json` (SHA-256
  `413C9D6595F1BDF80678E289C25003103243F383FE8E043B1D3D2EE73B45244E`): exit 2,
  30.50 s, peak 1,048,461,312 B, **42 diagnostics**; fixed Go was exit 2, 2 diagnostics.
  The false-positive cascade starts at `classic/schemas.ts(234,16)`, `(740,16)`, `(821,16)`
  with `TS2345` around `default`/polymorphic `this` (`ZodDefault<default>` versus
  `ZodDefault<ZodType<...>>`). Diagnostics were not swallowed or normalized away.
- The candidate avoids OOM at this input but fails diagnostic parity (42 vs 2), so it is
  rejected. The two `TS2526` false positives from 0132 are absent under accepted thisB,
  but the underlying `this`/`default` relation mismatch remains. Per the gate rule, r6
  check/emit and direct-Go 922-byte comparison were not run after this targeted failure.
- Restored final build: `TypeScriptCS.Core.dll` SHA-256
  `C071DAA2461EDE9C5DFFCA124E0111327A54B1FCBDE53FE32CF730438AAB8875` and `tscs.dll`
  `D4DEC15C9CE9B4611A2425AE5C0939FD2D756DC60158697566241D9DDEBB5812` (0 warnings / 0 errors).

## Remaining

Fix canonical identity for deferred conditionals and polymorphic `this` without changing
type identity, then close the remaining `this`/`default` TS2345 mismatch against Go. Use
the bounded reduced cases above and require diagnostic parity before running r6/Vue/Hono
or direct-Go emit comparisons. No performance claim is made.
