# Experiment 0234: day1231 p06-neg TypeNeg polymorphic-this, keyof and heritage advances

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0217; it is assigned anchor Experiment 0234 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `p06-neg` independent slice.
- Status: **Accepted uncommitted candidate** — TypeNeg Go-exact advances **49/60 → 59/60**
  with ten examples removed from the residual set and zero regressions. Targeted tests,
  blind105, official949, R6 check/emit and direct-Go 922-file audit all pass against the
  read-only baselines. Changes remain uncommitted. No commit, push, release, tag, deployment,
  configuration, version, network, subagent, cross-thread message, goal, full xUnit suite or
  performance claim was made.
- Provenance: base `30e7774`; pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Shared frozen
  TypeNeg inputs were read only from `d31-negativeD`; read-only `d31-scopePatchD g1` was
  used as the R6 comparison baseline. All new inputs, outputs, baselines and audits are
  isolated under `artifacts/night/neg/`.

## Root causes and accepted changes

1. **Provisional interface signatures in imported value/type cycles.** When a value's
   inferred type references an interface whose member contains `typeof` that same value,
   the interface member table is re-entered while active. `CallSignatures`,
   `ConstructSignatures` and index access previously observed the provisional sentinel as
   empty. Added declaration-only provisional call/construct signature resolution and made
   index resolution use `GetProvisionalIndexSignatures()`. Inherited signatures and index
   values now lazily create a derived `this` binding even when the derived interface does
   not spell `this` directly. `Checker.CheckInvocation`/`CheckNew` consume these provisional
   signatures. Fixes **019**, **039**, **044** and restores both use-site diagnostics of
   **018**.
2. **Named unique-symbol property vs inherited string index.** `TryGetIncompatibleStringIndexKeyType`
   reported TS2538 after a unique-symbol named property had already resolved through an
   inherited string index signature. The check now treats a found property key as consuming
   the index, matching pinned Go `getPropertyTypeForIndexType` property-before-fallback
   order. Fixes **021** and **037** without weakening genuine string-index TS2538 cases.
3. **Interface index constraints.** `CheckInterfaceLocalIndexConstraints` reports TS2411
   when a locally declared interface property is incompatible with an applicable own or
   inherited index signature, and formats a polymorphic-`this` index value through its
   derived receiver display. Fixes the remaining diagnostic of **018**.
4. **`keyof this` key sets while provisional.** Added a declaration-only key-set fallback
   for provisional interface/`this` objects and reused `ObjectType.GetProperty` in qualified
   type queries. Lazy derived-`this` substitution was also added to provisional inherited
   property lookup. Fixes **027** (no false TS2339 on `typeof v.keys`, and existing keys pass
   the type-query constraint).
5. **Invalid `this` positions.** Type-literal member type annotations no longer inherit an
   enclosing interface's receiver-bound `this`, while computed property-name expressions
   keep the outer context (preserving the existing nested-computed-name control). Fixes the
   missing TS2526 in **017**. During interface heritage resolution, an invalid `this` that
   already reported TS2526 now yields the error type instead of an unconstrained `this`.
   Fixes the cascading value error in **050**.
6. **Merged interfaces with renamed type parameters.** `InterfaceSymbol.AddMergedDeclaration`
   now computes the effective merged parameter list using the same longest/default/constraint
   declaration order and name-union rule as the program merge path. Canonical interface
   checking reports TS2428 on every conflicting declaration using pinned Go arity/position-name
   rules. Subsequent references observe the merged arity and report TS2314. Fixes **034**.

Fixed set: **017, 018, 019, 021, 027, 034, 037, 039, 044, 050**. The sole remaining
mismatch is **056-cycle-target-index-any**: during recursive inference the reporting pass
first receives a conservative relation success; the later failing pass is no longer
diagnostic-active. This is recorded as a residual rather than forced by a name-specific
rule or a broad relation-timing change.

## Rejected and superseded iterations

- Added a keyed lookup callback to the synthetic polymorphic-`this` constraint object for
  unique-symbol keys. Probes showed property lookup already returned the right type; the
  false diagnostic came from the later incompatible-string-index check. Reverted.
- Added provisional relation property shells and relaxed the `dependsOnProvisionalReturn`
  assignment gate for **056**. The relation walker did find the missing `kind` in a later
  pass, but the reporting pass still short-circuited conservatively; the change did not fix
  056 and was reverted to avoid broad relation risk. Debug builds and runs remain under
  `artifacts/night/neg/runs/p*/` as non-authoritative exploration.
- The first combined two-file regression fixture put `keys: keyof this` and a string index
  on the same `Base`, legitimately introducing an extra TS2411. The fixture was split into
  independent index and key clusters; the failing TRX is retained as `cohort-01.trx` and the
  passing rerun as `cohort-03.trx`.
- The first TypeNeg harness run (`r1`) passed a managed DLL directly to `ProcessStartInfo`
  without the `dotnet` host and was invalid. The runner was corrected and fresh runs are
  `r2`–`r5`; final evidence is `final/type-neg`.
- The first blind105 run used a locally rebuilt conformance runner. The authoritative rerun
  `blind105-02` and all `official949` suites use the pinned read-only main-tree runner.

## Verification and evidence

- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`):
  0 warnings / 0 errors. Final Core DLL SHA-256
  `BF4CF0762D7F02DBA8B20AA07AC0F13B040F3E576FC68DD5CEF9F6255999DAAB`.
- Native AOT: `artifacts/night/neg/runs/final/aot/publish/win-x64-aot-final/tscs.exe`,
  **19,966,976 B**, `Version 0.5.0`, SHA-256
  `FA6A9BF44F137F6798F6398D07E4BC3AA57619A9C983E82CB0A3F5C7A9E9B2F2`.
- Regression tests: new `PolymorphicThisCycleRegressionTests` **7/7**; adjacent targeted
  cohort (new class plus negative/unique-symbol/lazy-interface/this-rest/type-repair/
  no-implicit-this/thread-static/Vue-VNode classes) **117/117**. Final TRX
  `artifacts/night/neg/runs/targeted/results/cohort-03.trx` SHA-256
  `15A77C21E55C5CAFC56113F118E97F8CA66860D60ED3719CA264A11912953611`.
- TypeNeg60 (final AOT, read-only inputs, read-only `scopePatchD g1` reference):
  **59/60** Go-exact, **50/60** unchanged vs baseline (all 49 baseline exact cases retained;
  10 changed cases all became Go-exact; **056** unchanged residual), zero regressions.
  Summary `artifacts/night/neg/runs/final/type-neg/summary.json` SHA-256
  `154CD840741FD1F2886A3DCE2463A6550FAC8F041632BC4F3B9B92EEE1C4C7D8`.
- Frozen blind105 (pinned runner, fixed Go oracle): **74 pass / 15 fail / 16 skip**,
  executed raw stdout exact **81/89**, one-sided missing 0. Summary SHA-256
  `2FB364EF37FCD280DE5C471E3A3EA21302A6FED6ED87DBF5784EFB1D14530C09`; per-case
  `results.json` SHA-256 `CC2E012903BABAC668177DA4021D3CDCD7649E04DC2A79AE6B5811842AD8593A`.
- Frozen official949 (curated plus heldout-v1…v9, all ten suites exit 0): **754 pass /
  65 fail / 130 skip**, executed raw stdout exact **819/819**, one-sided missing 0.
  Invocations `artifacts/night/neg/runs/final/official949/invocations.json` SHA-256
  `DCF7B3581EC67AA3EF592F23FEA449D0F5C7C84AFDF80F6DDC5F2D7C2A617776`.
- R6 check/emit with final AOT: candidate diagnostic counts **Vue 33 / Hono 39 /
  routing-controllers 0 / ts-essentials 0** in both variants; candidate stdout is byte-identical
  to `scopePatchD g1` for all projects. Summary SHA-256s: check
  `55139C2555042592DD992743493CB4B16E7F5DC25DF9B6458AAE68CD874351DC`, emit
  `DF3ECB64BAF7E57AA12CA568DCCB02BB81F00DADFB9F682146A6B8E71F24D144`.
- Direct-Go and baseline artifact audit: **922/922** byte-identical (248/314/214/146 per
  project), missing 0, extra 0, changed 0 against both the fixed Go oracle and
  `scopePatchD g1`. Audit `artifacts/night/neg/audits/r6-audit.json` SHA-256
  `E0DA41344F3CB4A8C60012A404E38A186BBCD9CE79BAC20E5B385F3E30D0623D`.
- `git diff --check` passed. No full xUnit suite, commit, push, version/config change or
  performance claim is made.
