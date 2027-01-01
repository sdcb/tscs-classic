# Experiment 0257: weak2 string apparent weak-gate correction

> Integration provenance (2027-01-01): migrated from the `j03-real` uncommitted final weak22 series; originally Experiment 0250 on that branch, renumbered to 0257. Combined integration is Experiment 0262.

Date: 2027-01-01 (Asia/Shanghai)

- Starting state: uncommitted Experiment 0256 on `holiday/j03-real` at `8500b3e`. Fixed Go checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **Accepted local uncommitted review correction.** Experiment 0256 remains preserved; its core ky/RHF gains are retained. No commit, push, tag, release, version change, AOT, full xUnit, conformance suite or performance claim.

## Independently confirmed regression

- Review counterexample `declare const s: string & {_?: never}; const x: {match?: any} = s;` is accepted by fixed Go. The frozen rc6-g2 baseline compiled CLI also accepts it because pre-0256 code skipped weak common-property checks for all intersection sources. The current candidate before this correction rejected `match` and `search` with TS2559, a new regression introduced by the static primitive table used in `TryCheckIntersectionWeakTypeFailure`.
- Expanded Go matrix established the exact boundary: `match`, `search`, `replace`, `split`, `at`, string-literal intersection `match`, and a `declare global { interface String }` member are accepted on `string & {_?: never}`; a module-local `interface String` member in an external module, a disjoint optional target, and a `declare global { interface Object }` member remain TS2559.
- The existing static String table omits `match`/`search` and does not reflect the active checker's merged global String interface. Reusing the general `StringApparentPropertyResolver` directly would also admit Object-only members and over-accept compared with Go.

## Accepted correction

- `src/TypeScriptCS.Core/Semantic/TsType.cs`: add a thread-local `StringInterfacePropertyResolver` delegate used only by the intersection-source weak common-property gate. Primitive `string` and string-literal constituents consult the active String interface, with the static table retained as fallback; other primitive and literal kinds are unchanged.
- `src/TypeScriptCS.Core/Semantic/Checker.cs`: install a String-only provisional relation resolver (`includeObject: false`) alongside the existing general String apparent resolver. The existing general resolver keeps its Object behavior for ordinary property lookup.
- `tests/TypeScriptCS.Tests/WeakPrimitiveIntersectionRegressionTests.cs`: add a sixth Fact covering all positive String members, string-literal `match`, global String augmentation, and negative module-local String, disjoint, and global Object controls.

## Rejected or avoided experiments

- Hardcoding `match`/`search` was rejected because it would leave other merged String members and global augmentations stale.
- Calling the existing general String apparent resolver in the weak gate was rejected after fixed Go and candidate comparison showed it would also accept a global Object augmentation member.
- Changing the existing general String resolver globally was rejected to avoid altering unrelated string property relationships; the new String-only hook is limited to the weak gate.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, shared compilation/build servers disabled): CLI and tests 0 warnings / 0 errors. Final framework-dependent CLI hashes: `tscs.exe` `BF01AF51…00C7D`, `TypeScriptCS.Core.dll` `BE0827AE…7A97F12`, `tscs.dll` `74FE0C6B…618346` (full hashes in evidence report).
- Expanded Go/CLI probe is exact stdout/exit parity at three expected TS2559 diagnostics; previous `weak-positives` and `weak-controls` probes remain exact.
- Targeted xUnit: weak/optional/non-nullable cohort **22/22** (including the new sixth Fact) and existing String/Set cohort **7/7**, 0 failed, 0 skipped.
- Compiled-CLI frozen ky/RHF replay: ky **6→3**, RHF **27→26**, **0 added**, with emit artifacts byte-identical at ky **62/62** and RHF **120/120**. Removed sites remain the three ky `LiteralUnion` errors and RHF `getValidateError.ts:16`.
- Baseline context remains blind105 **76/13/16** raw **83/89**, official949 **754/65/130** raw **819/819**, TypeNeg **59/60**, Vue **23**, Hono **31**; those full gates were not rerun.

## Evidence

- `artifacts/jan/weak2/inputs/reverse-string-apparent/` holds the fixed-Go/baseline/current matrix.
- `artifacts/jan/weak2/runs/targeted/` holds offline build outputs and final TRX logs.
- `artifacts/jan/weak2/runs/real-replay/r1/` holds the final compiled-CLI ky/RHF replay and artifact comparisons.
- `artifacts/jan/weak2/REPORT.md` records full hashes and verification details.
