# Experiment 0236: day1231 p06-neg3 merged interface type-parameter target follow-up

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0219; it is assigned anchor Experiment 0236 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `p06-neg` neg3 review follow-up.
- Status: **Accepted uncommitted candidate** — preserves Experiments 0234/0235 and all
  evidence under `artifacts/night/neg/` and `artifacts/night/neg2/`. Resolves the HOLD
  counterexamples for merged interface constraints/defaults and declaration order, adds
  permanent positive/negative tests, and retains all prior TypeNeg, conformance, R6 and
  922-artifact results. Changes remain uncommitted. No commit, push, release, tag, deployment,
  configuration, version, network, subagent, cross-thread message, goal, full xUnit suite or
  performance claim was made.
- Provenance: base `30e7774`; pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. All new evidence is
  isolated under `artifacts/night/neg3/`; old evidence was read only and untouched.

## Confirmed HOLD counterexamples and accepted changes

1. **False TS2428 on later default.** Fixed Go accepts:
   `interface I<T, U> {}` / `interface I<T, U = string> {}` / `interface I<T> {}` because the
   merged `U` symbol has a default on any declaration, making the minimum arity 1. The prior
   candidate inspected only the first declaration and reported three TS2428. The target model
   now aggregates every declaration of each same-name parameter.
2. **Missed TS2428 when the first declaration is unconstrained.** Fixed Go merges the constraint
   from the first declaration that supplies one; for `I<T>` / `I<T extends string>` /
   `I<T extends number>` all three declarations report TS2428 against `string`. The prior
   candidate skipped comparison when the first declaration had no constraint and missed all
   three; now it reports all three.
3. **Merged metadata used by normal checking.** `InterfaceSymbol.ComputeEffectiveTypeParameters`
   now produces the declaration-order unique parameter list with the first non-null constraint
   and first non-null default across all same-name declarations, mirroring pinned Go
   `getConstraintDeclaration` / `getResolvedTypeParameterDefault` / `hasTypeParameterDefault`.
   `UpdateEffectiveTypeParameters` and `BundledLibraryLoader.BuildMergedProgramInterface` detect
   metadata changes rather than names only. This also makes the merged later constraint apply
   to type-argument checking (TS2344) and the merged later default apply to instantiation/arity.
4. **Empirical review of the remaining provisional-argument fallback risk.** Added a cyclic
   merged-renamed interface fixture `h2-merged-renamed-this` using `Box<T>` plus `Box<U>`, with
   `self: this`, `keys: keyof this`, `value: T` and `extra: U`, instantiated as
   `Box<number, string>`. Fixed Go and final candidate have identical diagnostic positions/codes
   for TS2428/TS2314 and both self/call/key checks; the effective-argument path is therefore
   covered by a permanent test in addition to the reflection identity test.

## Rejected or retained exploratory cases

- No neg3 source change was rejected. Extra probe `h1d-merged-default-arity` also checks zero
  explicit type arguments and still exposes the pre-existing candidate diagnostic-code choice
  TS2314 where Go reports TS2707; the semantic one-argument default/usage behavior is fixed and
  asserted, while the unrelated arity-code wording is retained as exploratory evidence rather
  than expanded in this scoped change.
- The previously recorded `056-cycle-target-index-any` TypeNeg residual remains unchanged.

## Verification and evidence

- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`):
  0 warnings / 0 errors. Final Core DLL SHA-256
  `145626ED60CFEF0597D4F4D5DF179CAAFE70001120DB500BA58505470898FEA3`.
- Native AOT: `artifacts/night/neg3/runs/final/aot/publish/win-x64-aot-final/tscs.exe`,
  **19,973,120 B**, `Version 0.5.0`, SHA-256
  `AD527F13D72AFD4752361006E263B0B81CB5B2DE76A5E8338F742547461F6AFE`.
- Permanent regression class: **20/20** (15 prior Facts + 5 neg3 Facts); TRX SHA-256
  `DA9894225716B76F7F3B5A74B443DAEA21A4DEE7C015CFB2536BAC5BA09E5B0A`.
- Adjacent targeted cohort: **130/130**; TRX SHA-256
  `427CD85CF1C5643A65ACB213D440B6DBEF92759AB6FB4C7433389D73EFEE1368`.
- New probe audit: **6/6** Go diagnostic-key exact (`h1a`, `h1b`, `h1c`, `h1e`, `h1f`, `h2`);
  `artifacts/night/neg3/audits/probes.json` SHA-256
  `90DA489365B494D7AD79DAA4A9487E9CADC308A7471C7413E825195C10E40E59`.
- TypeNeg60 final AOT: **59/60** Go-exact, **50/60** unchanged vs baseline (49 baseline exact
  retained, same 10 improved cases, 056 residual), zero regressions. Summary SHA-256
  `8110E69359245030144CA13C850725DB18D90C481CA97D94EAF9476C9D03A3AC`.
- Frozen blind105 with pinned runner: **74 pass / 15 fail / 16 skip**, executed raw stdout
  exact **81/89**, one-sided missing 0. Summary SHA-256
  `C8319818305A1E75B7DA65D67255E866C74AD6F0E9570DF3F22E0DE236F9058F`; results SHA-256
  `EB8C10710F013D5E3D0DD82A4CC8E115A64EEC5D6ECF9B8DD9CBCE4A3F5EA417`.
- Frozen official949 (curated + heldout-v1…v9, all ten suites exit 0): **754 pass /
  65 fail / 130 skip**, executed raw stdout exact **819/819**, one-sided missing 0.
  Invocations SHA-256
  `1E0FA011CDEBD63957B4C581F407F822BEC1A2085C7D31AF06CA42C79C3B2AA9`.
- R6 check/emit with final AOT: Vue **33**, Hono **39**, routing-controllers **0**,
  ts-essentials **0** in both variants; candidate stdout is byte-identical to
  `scopePatchD g1` for all projects. Direct-Go and baseline artifact audit: **922/922**
  byte-identical, missing/extra/changed 0. Audit SHA-256
  `E0DA41344F3CB4A8C60012A404E38A186BBCD9CE79BAC20E5B385F3E30D0623D`; check summary
  `5019C069F21750F2EDE746EEAE0175DD2B638F1570265D17C5890A36094F902D`; emit summary
  `0747B00DDF79D1ADFE7E2410700CD0672BD49BFB8D41013EF48E89088CB9BD22`.
- `git diff --check` passed. No full xUnit suite, commit, push, version/config change or
  performance claim is made.
