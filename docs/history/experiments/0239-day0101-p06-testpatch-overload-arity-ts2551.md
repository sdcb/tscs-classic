# Experiment 0239: day0101 testPatch overload-arity TS2551 assertion correction

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0219; it is assigned anchor Experiment 0239 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 night / `p06-testPatch`.
- Status: **Accepted test-only correction; new behavior confirmed by pinned Go.**
  Only the stale TS2339 expectation in
  `OverloadedContextualMethodWave11Tests.FiltersOverloadsByRequiredMethodArity` was
  corrected to TS2551; its input source string is unchanged and its diagnostic checks
  were strengthened to exact positions, codes, and full messages. No product source,
  configuration, or version changed. The targeted method passed **1/1**; no full xUnit
  or R6 rerun was performed.
- Provenance: working tree HEAD `af31149` with prior joinCheck/join2 changes intact;
  pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Independent evidence is under `artifacts/night/testPatch/` with input, Go/baseline
  results, candidate output, and targeted logs separated.

## Independent failure and fixed-Go confirmation

- The read-only sibling full TRX
  `../p06-a5Prep/artifacts/night/independent-full/full.trx` reported
  `FiltersOverloadsByRequiredMethodArity` expected `[2322, 2339]`, actual
  `[2322, 2551]`.
- Running the exact unchanged test source through fixed Go (exit 2) produced:
  - `index.ts(7,3): error TS2322: Type '(x: string, y: string) => string' is not assignable to type 'Callable'.`
    with `Target signature provides too few arguments. Expected 2 or more, but got 1.`
  - `index.ts(7,38): error TS2551: Property 'toFixed' does not exist on type 'string'. Did you mean 'fixed'?`
- The current combined candidate AOT produced the same exit 2 and byte-identical
  LF-normalized stdout (both SHA-256
  `DD34A3F746DB1CA9894B402CA627D6E0E63501B0D8A31F167631C572990ED804`).
  Baseline `30e7774` instead emitted the old `[2322, 2339]` behavior. The new TS2551
  result is therefore confirmed correct, and the incoming failure was a stale
  pre-narrow2 assertion.

## Test-only edit and verification

- `OverloadedContextualMethodWave11Tests.cs` now checks ordered diagnostic triples
  `(7,3,2322)` and `(7,38,2551)` and the exact full messages, including
  `Did you mean 'fixed'?`, while preserving the original input string verbatim.
  Only this method was edited (test file SHA-256
  `3E96BA7E248C8BB02CF11B4CF4F81985351CD5DE472D606CBA84BB32E50D858F`).
- The first offline single-node build attempt failed because the unqualified local
  helper name was unavailable in this test class; its log is retained at
  `logs/test-build.log` as a rejected attempt. The qualified
  `TestCompiler.CompileDiagnosticsWithPositions` call then built with exit 0
  (`logs/test-build-r2.log`) using `-m:1 -nr:false` with shared compilation and build
  servers disabled.
- Targeted VSTest filter
  `FullyQualifiedName~FiltersOverloadsByRequiredMethodArity`: **1/1 passed**, 0 failed,
  0 skipped, exit 0. Metadata and TRX are under
  `artifacts/night/testPatch/targeted/filters-overloads-by-required-method-arity/`.
- Per-case hashes, diagnostics, rejected attempt, and conclusion are recorded in
  `artifacts/night/testPatch/audits/overload-arity-go-audit.json` (SHA-256
  `3A4A9A96683934BBE2FBF0EDF3CDE52366E863A9846930B380514D0324CF972A`).
- Remaining: no residual for this case. The nine unrelated independent-vstest OOM probe
  path issues were ignored as instructed. No full xUnit, R6, performance claim, or
  product change was made.
