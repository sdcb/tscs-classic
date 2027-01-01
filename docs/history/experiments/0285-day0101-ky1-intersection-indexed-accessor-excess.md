# Experiment 0285: day0101 ky1 intersection indexed-access and accessor excess fixes

> Integration provenance (2027-01-01): migrated from the `j03-ky` uncommitted final series; originally Experiment 0263 on that branch, renumbered to 0285. Combined integration is Experiment 0294.

Date: 2027-01-01 (Asia/Shanghai)

- Status: **Accepted local uncommitted implementation and targeted verification.** No commit, AOT build/run, full xUnit/conformance gate, version change, or performance claim.
- Starting state: `holiday/j03-ky`, clean HEAD `8063c53` (documentation commit after product a2 `8d68bfb`).
- Oracle provenance: fixed `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen rc6-g2 and a2 baseline outputs read-only under their existing ignored evidence roots.

## Accepted fixes

### I — intersection indexed access keeps the narrower property type

- `src/TypeScriptCS.Core/Semantic/TypeResolver.cs`: in `IntersectionAwareIndexedAccess.ResolveIntersection`, the redundant-supertype loop now keeps the narrower constituent. A candidate part is skipped when an existing part is assignable to it, and existing parts are removed when the candidate is assignable to them. Previously the assignability tests were reversed, leaving `Fetch | undefined` over `Fetch` and `string` over `'narrow'`.
- Permanent tests: `tests/TypeScriptCS.Tests/IntersectionIndexedAccessRegressionTests.cs` (**3 Facts**): ky/RHF-shaped `Omit & NonNullable` access and plain/narrowing intersections must pass; optional-only and unrelated intersections still diagnose; union index access still distributes to the union result.
- Root attribution: `i1`/`i4`/`i5` show the error is not specific to `NonNullable` or mapped types; `i2`/`i3` preserve the ky shape and its negative control; `p2`/`p2b` confirm the real `timeout.ts:33` duplicate TS2349/TS7006 disappears while direct property access remains intact.

### G — direct accessor excess checks with computed/known boundaries

- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`: `CheckObjectLiteralWithContext` now records unknown direct getter and setter names in `directExcessSpans` under the same contextual/reporting conditions used by the existing direct-property machinery: context present, direct excess reporting enabled, not a known property, and not a dynamically computed name (unique symbols remain eligible). `TryAdd` preserves one diagnostic per property key when getter and setter are paired.
- `src/TypeScriptCS.Core/Semantic/Checker.cs`: outer fresh-object excess reporting suppresses accessor excess diagnostics for dynamically computed names, matching Go for annotated object literals and preventing the pre-existing computed-getter false positive exposed by the boundary probe.
- Permanent tests: `tests/TypeScriptCS.Tests/ObjectLiteralAccessorExcessRegressionTests.cs` (**4 Facts**): unknown direct getter/setter and computed literal getter report TS2353; known accessors and dynamic computed accessors remain accepted in call and annotation contexts; annotations, paired accessors and `@ts-expect-error` do not duplicate or leak diagnostics; a known accessor with the wrong type remains TS2322.
- Verified boundaries with the pinned Go oracle: `g-boundaries2` (direct getter/setter, dynamic computed getter/setter, annotated getter/dynamic getter, computed literal plain/setter) matches Go line-for-line at **5/5** blocks; existing probes `g1`–`g6`, `g8`, `p3c`, `p3d` normalize to exact Go equality. Dynamic `[key]` is suppressed; computed literal `['computed']` still reports TS2353; paired accessors report once; `@ts-expect-error` is consumed with no TS2578.

## Minimal verification and separation

- Offline single-node Release restore/build used the local package cache only with `-m:1 -nr:false -p:UseSharedCompilation=false -p:NuGetAudit=false --disable-build-servers`: **0 warnings, 0 errors**.
- **I only, before G:** I cohort `IntersectionIndexedAccessRegressionTests` + `NonNullableIndexedOptionalRegressionTests` + `WeakPrimitiveIntersectionRegressionTests`: **12/12 passed**, 0 failed, 0 skipped; TRX `artifacts/jan/ky1/runs/i/i-cohort.trx` SHA-256 `FB7B6336535B7364C6EBCCA08C48BC59FC8CE7720C786CCE5C074AB1012502AC`. Framework-dependent CLI probes `i1`–`i5`, `p2`, `p2b` all matched Go; real ky after I alone was exit 2 with **1** diagnostic (`constants.ts:14`, the G boundary still open), demonstrating the phases were separated.
- **G cohort after adding G:** final cohort of 26 tests passed **26/26**; TRX `artifacts/jan/ky1/runs/g/g-cohort.trx` SHA-256 `2EDE51151C1BD4C63D336AC99495F0F6091C8CCA0F9DE7FB26DD016807BB8B57`. An initial authoring run failed 2/26 only because expected test line numbers were off by one; the failed evidence is retained as `runs/g/g-cohort-first.trx` (SHA-256 `C0DE32BBE28E0C7D10E4D3B11A23E1F9C9CD80E7951598E41C9007F222FF5D1C`) and expectations were corrected to the oracle positions.
- **Combined targeted cohort:** 15 relation/object-literal/accessor/mapped-test classes passed **56/56**, 0 failed or skipped; TRX `artifacts/jan/ky1/runs/combined/combined-cohort.trx` SHA-256 `FAC312FAAFB58760E7647353E7D0C275DE5C1F434B756BBE7BA5B79DF034AE7C`.

## Real ky and RHF acceptance (isolated inputs, line-by-line)

The framework-dependent Release candidate DLL was built under `artifacts/jan/ky1/build/` (SHA-256 `5F134EFB4A8ECB7DA048A36B546ED6BCC2E2B8F478925B3D6CBAB29852E53F48`); no AOT candidate was built or run. Frozen check/emit inputs were copied to `artifacts/jan/ky1/acceptance/inputs/` and hashed before execution:

- ky check: 36 files, manifest SHA-256 `AC58E8303C0EA2C04423876697C2CE558D8E59D8EBE62128A8973A59B0C069F9`
- ky emit: 36 files, manifest SHA-256 `7DBF44E36534B90695E325D73CE0F197D8DF39C837D8FE4D0143DE11FBF59672`
- RHF check: 170 files, manifest SHA-256 `92C336EE0E70C7F5D23DCDA75F21BC5AFC735C44EC8366DD37062E4C7881C442`
- RHF emit: 170 files, manifest SHA-256 `4052E973A535B13C99F76379F8BDBABE33F0E4730B27B7CE56E68EAB3E22DFD7`

Live Go baseline and candidate output were kept separately under `acceptance/runs/go/` and `acceptance/runs/candidate/`; frozen rc6/a2 stdout/result records were copied under `acceptance/baselines/` without executing their AOT binaries. Diagnostic blocks (including continuation lines) were compared individually:

| Case | Go | Candidate | vs frozen rc6 | vs frozen a2 | Emit files vs live Go |
|---|---:|---:|---|---|---|
| ky check | exit 0, 0 diag | exit 0, 0 diag | removed 6, added 0 | removed 3, added 0 | n/a |
| ky emit | exit 0, 0 diag | exit 0, 0 diag | removed 6, added 0 | removed 3, added 0 | **62/62 match** |
| RHF check | exit 0, 0 diag | exit 2, 26 diag | removed 1, added 0 | removed 0, added 0 | n/a |
| RHF emit | exit 0, 0 diag | exit 2, 26 diag | removed 1, added 0 | removed 0, added 0 | **120/120 match** |

- ky's a2 residuals were `constants.ts:14` TS2578 plus `timeout.ts:33` TS2349/TS7006 (the earlier `Ky.ts:516`, `Ky.ts:726`, `normalize.ts:89` W sites had already been removed by weak22). Candidate now has **0** ky diagnostics and empty stdout, so all three a2 ky residual diagnostic blocks (five physical lines) are removed with 0 added; ky emit output is byte-identical to Go at 62 files.
- RHF remains at the a2 residual count **26** with **0** changed blocks versus frozen a2 (the sole rc6→candidate removal is the already fixed W `getValidateError.ts:16` line). There are no new RHF diagnostics or artifact changes; RHF emit remains 120/120 byte-identical to live Go.
- Raw acceptance artifacts, stdout/stderr, exit files, manifests, and per-block comparison files are retained under `artifacts/jan/ky1/acceptance/` (`summary.txt`, `summary.json`, `comparisons/`, `runs/`, `baselines/`).

## Rejected alternatives and retained boundaries

- Rejected a `NonNullable`-only or mapped-type-only fix for I: `i1`/`i4`/`i5` reproduce the inverted reduction on ordinary intersections and narrowing, so the fix belongs in intersection property reduction. Rejected replacing the assignability-based reduction wholesale after review because the minimal direction correction preserves unrelated object intersections (checked by the negative half of the I tests).
- Rejected getter-only G handling and rejected reporting every accessor: Go reports unknown direct getter/setter and computed literal accessors, but suppresses dynamic computed names, accepts known accessors, and emits one diagnostic for a paired accessor. Both accessor branches and the computed-name guard were retained, with positive and negative permanent tests.
- Rejected leaving the outer fresh-object path unchanged: `g-boundaries2` showed an annotated dynamically computed getter falsely emitted TS2353 in a2 while Go emitted none; tightening that path prevented the broader condition regression.
- Retained pre-existing weak-target limitation: an all-optional weak target with an unknown direct method/getter can emit TS2345 alongside the correct TS2353 in both candidate method and accessor paths (e.g. `g-boundaries`, `g-weak-method`, `g7`); this weak-target duplicate behavior existed in the method path before G, was not broadened, and does not affect ky/RHF acceptance because their contextual literals share known properties. It is left as an orthogonal boundary rather than hidden by weakening TS2353.
- Not run: full xUnit, AOT, blind105, official949, TypeNeg, Vue/Hono R6, or performance sampling. The frozen a2 baseline remains the sole source for full-gate figures; this experiment claims only the listed targeted tests and real ky/RHF acceptance.
