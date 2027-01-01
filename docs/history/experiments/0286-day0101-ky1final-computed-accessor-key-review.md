# Experiment 0286: day0101 ky1Final computed-accessor key review correction

> Integration provenance (2027-01-01): migrated from the `j03-ky` uncommitted final series; originally Experiment 0264 on that branch, renumbered to 0286. Combined integration is Experiment 0294.

Date: 2027-01-01 (Asia/Shanghai)

- Status: **Accepted local uncommitted review correction.** Preserves Experiment 0285 and its I/G gains; no commit, AOT candidate build/run, full xUnit/conformance gate, version change, or performance claim.
- Starting state: `holiday/j03-ky` at HEAD `8063c53` with the uncommitted 0285 I/G changes. Fixed oracle remains `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, `tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Review finding reproduced before changing code

The review counterexample used invalid getter syntax without `()`; that initial parse-only evidence is retained under `artifacts/jan/ky1Final/runs/invalid-syntax-attempt/`. With valid `get [key]()` syntax:

```ts
interface Options { required: boolean; }
const key: 'extra' = 'extra';
const value: Options = {
  required: true,
  get [key]() { return 1; },
};
```

- Fixed Go: exit 2, `main.ts(8,7): error TS2353` (`'[key]' does not exist in type 'Options'`).
- Frozen rc6-g2 existing baseline binary (read-only): identical exit 2 / TS2353 at `(8,7)`.
- Pre-correction ky1 candidate (framework-dependent Release DLL): exit 0, 0 diagnostics.
- Conclusion: **confirmed new regression introduced by 0285's syntax-only computed-accessor suppression**, not a static false positive or old boundary.

## Accepted scoped correction

- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`: accessor key resolution now uses `ResolveObjectLiteralAccessorKey` for getter/setter branches and their paired-accessor checks.
  - A computed identifier whose const declaration has a string/number/template literal initializer uses that literal property name when early annotation pre-resolution still exposes a declared literal union.
  - A mutable variable declared as a union remains a dynamic computed key even if a later flow assignment narrows it to a literal, matching the pinned checker's cached late-bound member name.
  - Direct accessor excess registration now tests `resolvedKey.IndexKind is null`, preserving dynamic `[dynamicKey]` suppression, known-key acceptance, unique-symbol/well-known-symbol handling, and computed literal display names.
- `src/TypeScriptCS.Core/Semantic/Checker.cs`: the outer fresh-literal path reuses the resolved accessor key for both dynamic-name suppression and known-property lookup, and uses the first accessor declaration span for deterministic paired getter/setter diagnostic order.
- Scope stayed on accessors: the I intersection-indexed fix was untouched; method and ordinary-property excess branches were not changed; no generalized flow-analysis refactor was attempted.
- Permanent tests in `tests/TypeScriptCS.Tests/ObjectLiteralAccessorExcessRegressionTests.cs` grew from 4 to **7 Facts**: computed literal-typed keys and aliases (direct/annotated getter/setter, mutable/declared/inferred/copied/union keys), source display names (`[literalKey]`, `['extra']`, `["extra"]`, `[templateKey]`, `[`extra`]`, `[numberKey]`), declaration order for paired getter/setter and two excess keys, and mutable-union/dynamic negatives.

## Risk matrix and baseline separation

All probe processes ran through the Windows Job bounded runner (`2 GiB` memory limit, <=30s per matrix probe, <=120s per acceptance case, 1 MiB capture cap, plus batch deadline). `normalizedEqual` compares diagnostic blocks after LF/CRLF normalization. Full outputs, runner records, and hashes are under `artifacts/jan/ky1Final/runs/` and `runs/final-matrix/`.

| Probe | Go | rc6 baseline | ky1 pre-correction | ky1Final | Final vs Go |
|---|---:|---:|---:|---:|---|
| `minimal-computed-literal` | 1 | 1 | 0 | **1** | exact, fixes 0285 regression |
| `g-accessor-key-matrix` (display names, order, aliases, positive/negative paths) | 18 | 9 | 4 | **18** | exact |
| `g-union-key-risks` (known/unknown const union, reassigned/dynamic union) | 2 | 4 | 0 | **2** | exact |
| `g-symbol-key-boundary` (unique/well-known symbol computed accessors) | 3 | 2 | 3 | **3** | exact |
| `g-plain-method-keys` (ordinary property/method computed keys) | 4 | 5 | 5 | 5 | old boundary unchanged |
| `g-boundaries-existing` (weak all-optional target) | 4 | 9 | 11 | 11 | old weak-target boundary |
| `g-weak-method-existing` (weak target, method vs getter) | 2 | 3 | 4 | 4 | old weak-target boundary |

- The 18-case key matrix covers: typed const literal, type alias, inferred/copied/declared/mutable literal, narrowed const union, dynamic string getter/setter direct and annotated, known literal getter/setter, single/double/template computed syntaxes, numeric literal key, getter-first and setter-first pairs, and two unknown keys (only the first is diagnosed). Final candidate matches Go at every diagnostic block.
- rc6's old dynamic computed annotation false positives are no longer present, while 0285's accidentally lost const-literal/union annotation diagnostics are restored; direct literal-typed computed keys are now reported like Go.
- `g-plain-method-keys` and the weak-target matrices are retained as pre-existing boundaries outside this accessor-key correction: rc6 already carried the method/dynamic false positives and the plain-property direct miss; the weak-target duplicate TS2345/TS2559 also predates 0285. They were recorded, not expanded or hidden by weakening TS2353.

## Verification and artifact binding

- Offline single-node Release restore/build/test commands ran through the two-slot `BuildSlot.ps1`/`Invoke-JanBuild` permit (`-m:1 -nr:false`, shared compilation/build servers disabled, local package cache only): **0 warnings, 0 errors**.
- G test class: **7/7 passed**, 0 failed/skipped; TRX `artifacts/jan/ky1Final/runs/tests-g/g-final.trx` SHA-256 `2D24149CA4ACEC7BA64BC84C2F5CBA2DD3EBB63C967B2C866B058CB4A6B891EA`.
- Combined targeted relation/object-literal/accessor/mapped cohort: **59/59 passed**, 0 failed/skipped; TRX `artifacts/jan/ky1Final/runs/tests-combined/combined-final.trx` SHA-256 `C2B22D21B02F9BC361DA94E463D4B27B53DB57860C2454F03B74FC8BB0B4A1B0`.
- Final candidate output manifest `artifacts/jan/ky1Final/acceptance/candidate-output.sha256.txt` SHA-256 `6B1BFDBFCD18A7157E420043E3F38ECCAB9EB7404827182B74F31AE793C37A33`; entry `tscs.dll` SHA-256 `0742CCC8667AF89D692F8F8CE437D02FA0D763F2FC1649C91612C1977EADB555`; `TypeScriptCS.Core.dll` SHA-256 `8CAA21A0CC1FD3AF1FD198431468C436610BD9AF13B4E9B90E16E3456AA62EA7`.
- Final matrix provenance/summary: `runs/final-matrix/provenance.txt` SHA-256 `787C07F70C88B827D90882F6A54139636B1F7C3A421285A3FBD8DA37BEF87CD0`, `summary.txt` SHA-256 `B179F467A28FF1DCE6A50A68E2CACEC54E7DF0070D29DED40C32122601944B47`.
- Real ky/RHF acceptance rerun with final bound candidate and bounded Job runner:
  - Inputs isolated and hashed: ky check/emit 36 files each (manifest hashes `AC58E830…C069F9` and `7DBF44E3…F59672`), RHF check/emit 170 files each (`92C336EE…81C442` and `4052E973…E22DFD7`).
  - ky check/emit: Go exit 0/0 diag; final candidate exit 0/0 diag; vs rc6 removed 6 added 0; vs a2 removed 3 added 0; emit **62/62** bytes/hashes match live Go.
  - RHF check/emit: Go exit 0/0 diag; final candidate exit 2/26 diag; vs rc6 removed 1 added 0; vs a2 **0 changed**; emit **120/120** bytes/hashes match live Go.
  - Acceptance summary/provenance and all stdout/stderr/runner/input manifests are retained under `artifacts/jan/ky1Final/acceptance/`.

## Rejected alternatives and limits

- Rejected a general computed-name/flow refactor: the defect was localized to accessor excess-key resolution; scoped const-literal/mutable-union handling closed the confirmed regression and matrix without changing I, method/property paths, or global flow state.
- Rejected merely reverting the 0285 outer helper: that would restore the confirmed annotation regression for literal-typed accessors but re-introduce rc6's false TS2353 on annotated dynamic `[dynamicKey]` accessors.
- Rejected extending this patch to plain property/method excess branches after the risk matrix showed those differences already in rc6; recorded as old boundaries only.
- Not run: full xUnit, new AOT build/run, blind105, official949, TypeNeg, Vue/Hono R6, or performance sampling. The existing frozen rc6 baseline binary was executed read-only only to reproduce the new counterexample and baseline matrix; no AOT candidate was produced or claimed.
