# Experiment 0235: day1231 p06-neg2 review counterexamples for merged generics, provisional signatures and key identities

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0218; it is assigned anchor Experiment 0235 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 / `p06-neg` neg2 follow-up.
- Status: **Accepted uncommitted candidate** — preserves all Experiment 0234 source and
  evidence, fixes the confirmed review counterexamples for TS2428 constraints/defaults and
  declaration order, intersection temporary call/construct inheritance, implicit numeric
  `keyof` keys and provisional resolution-stack identity. TypeNeg remains **59/60** with only
  the pre-existing `056-cycle-target-index-any` residual; no new regression is observed.
  Changes remain uncommitted. No commit, push, release, tag, deployment, configuration,
  version, network, subagent, cross-thread message, goal, full xUnit suite or performance
  claim was made.
- Provenance: base `30e7774`; pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Shared frozen inputs
  and baselines were read only by absolute path; all new evidence is isolated under
  `artifacts/night/neg2/`, while `artifacts/night/neg/` from Experiment 0234 is untouched.

## Confirmed counterexamples and accepted changes

1. **Merged interface type-parameter identity and order.** `InterfaceSymbol.AddMergedDeclaration`
   and `BundledLibraryLoader.BuildMergedProgramInterface` now merge parameter names in first
   declaration order (pinned Go `appendLocalTypeParametersOfClassOrInterfaceOrTypeAlias`)
   instead of selecting a longest/default/constraint declaration. Canonical interface checking
   now resolves both sides of each present constraint and default in the source declaration's
   type-parameter environment and compares them with `TypeRelations.AreIdentical`, while
   preserving Go's relaxed rule when only one side supplies a constraint/default. Fixed probes:
   `g1a-constraint-default` (two TS2428), `g1b-order` (two TS2428, no extra TS2344, order
   `[T,U]`), and same-name augmentation remains diagnostic-free while usage TS2322 still
   fires.
2. **Intersection bases on temporary call/construct signatures.** Added recursive
   `TryGetProvisionalHeritageCallSignatures` / `TryGetProvisionalHeritageConstructSignatures`
   helpers mirroring the existing temporary index helper. They flatten `IntersectionType`
   constituents, collect available `ObjectType`/`FunctionType`/`ConstructorType` signatures
   and return `null` only when a constituent is genuinely unresolved. Fixed
   `g2-intersection-call` and `g2-intersection-construct` to match Go TS2322 + TS2339.
3. **Temporary `keyof` and implicit numeric keys.** `TryGetProvisionalInterfaceKeyOfType` now
   records a string index signature and adds the implicit `number` key when no numeric key is
   already present, matching `getIndexTypeEx`/`TypeOperations.ResolveKeyOf`. An own-index
   cyclic probe `g3c-keyof-own-index` confirms the old candidate missed TS2322 on
   `const s: string = v.keys` and the fixed candidate matches Go. The originally supplied
   inherited-Base snippet was also run against fixed Go: both Go and candidate report TS2322
   on the sample line (Go displays `keyof Leaf`, candidate expands the key union), so the
   own-index probe is retained as the behavior-distinguishing regression.
4. **Resolution stack keyed by actual type identity.** Replaced the four declaration-only
   thread-static `HashSet<InterfaceDeclarationSyntax>` guards with a shared frame stack storing
   resolution kind, resolver reference, declaration reference and the actual `TsType` argument
   references for the parameter environment. Same resolver/declaration/argument recursion is
   still rejected; `Box<string>` while resolving `Box<number>` and independent resolver scopes
   are allowed. A reflection invariant test verifies both the positive nested-generic/resolver
   scope cases and the negative same-argument recursion guard, and the stack is emptied on
   every exit.

## Preserved boundaries and extra probes

- `056-cycle-target-index-any` remains the sole TypeNeg60 mismatch: the reporting pass gets a
  conservative relation success during recursive inference and the later failing pass is not
  diagnostic-active. It is unchanged from Experiment 0234.
- Additional exploratory `(): typeof useBox` / `new (): typeof useBox` probes under
  `artifacts/night/neg2/probes/g4b*`–`g4k*` still expose an unrelated pre-existing `typeof`
  value-cycle inference gap (candidate returns `any` where Go reports TS2322). They do not
  exercise the declaration-identity guard and were not expanded into this scoped change.
- The first `blind105` attempt under `runs/final/blind105` was cut off by the tool session
  boundary leaving incomplete `work/`; it is preserved and the authoritative run is
  `runs/final/blind105-02` using the pinned main-tree runner.
- No source change from neg2 was rejected. Debug-only instrumentation used to inspect the
  resolution stack was kept only in `runs/p2dbg/` and removed from source before final builds.

## Verification and evidence

- Offline single-node Release build (`-m:1 -nr:false -p:UseSharedCompilation=false`):
  0 warnings / 0 errors. Final Core DLL SHA-256
  `B18608962713CCC0D186E15ED51F4CE0AC705751802A5C4AC132484772FB8655`.
- Native AOT: `artifacts/night/neg2/runs/final/aot/publish/win-x64-aot-final/tscs.exe`,
  **19,963,392 B**, `Version 0.5.0`, SHA-256
  `FCBEF7BCDBECEA1C291D79296B3CC660A7D095B9AB001A48C5C38CCBEC420089`.
- Permanent regressions: `PolymorphicThisCycleRegressionTests` **15/15** (7 from 0234 plus
  8 neg2 Facts); TRX SHA-256
  `27D874D50A6AD62FDE416B7F42161CA7A9BB5824FF4585742656C846A1A88944`.
- Adjacent targeted cohort **125/125**; TRX SHA-256
  `A5C1983E308F26EE4088DAA07DDB86CE72DEF8781A156B7E35E9A6EE943A62C7`.
- Probe audit: **6/6** Go diagnostic-key exact (g1a, g1b, g2 call/construct, g3b controls,
  g3c own-index); `artifacts/night/neg2/audits/probes.json` SHA-256
  `DC0F97C3763946666BF782C80D0580E50B480C047ABDE0D746EBDC4F90E425C7`.
- TypeNeg60 final AOT: **59/60** Go-exact, **50/60** unchanged vs baseline (all 49 baseline
  exact retained, the same 10 improved cases from 0234, 056 unchanged residual), zero
  regressions. Summary SHA-256
  `D05645352863B9E1F31BAA5A4C8D6A401EAA25DB0AEC17D993BD6F07F7CE8ED4`.
- Frozen blind105 with pinned runner: **74 pass / 15 fail / 16 skip**, executed raw stdout
  exact **81/89**, one-sided missing 0. Summary SHA-256
  `0CBDD70F39A9FC710ED71E398D2D62ECD0B8E6DA74C133051D82D1E8693261A1`; results SHA-256
  `A4345AB1ADC506B4A7B4C57A71DC7F138F0D15A06A07742A72A3711E86464901`.
- Frozen official949 (curated + heldout-v1…v9, all ten suites exit 0): **754 pass /
  65 fail / 130 skip**, executed raw stdout exact **819/819**, one-sided missing 0.
  Invocations SHA-256
  `E9252014BFFE0045427DFBCFED7F116E84593FC8CAEDD41464DB9CE8831AC0DE`.
- R6 check/emit with final AOT: Vue **33**, Hono **39**, routing-controllers **0**,
  ts-essentials **0** in both variants; candidate stdout is byte-identical to
  `scopePatchD g1` for all projects. Direct-Go and baseline artifact audit: **922/922**
  byte-identical, 0 missing/extra/changed. Audit SHA-256
  `E0DA41344F3CB4A8C60012A404E38A186BBCD9CE79BAC20E5B385F3E30D0623D`; check summary
  `37B31C19FF1DCEE2A1B74152CDB3A53B618142988A1D93D9F5D5FC8343D24B8E`; emit summary
  `A53F1C08C060AB4E02B714A98F9BB370054677C3AE86ED40DE87DB7E84FF933B`.
- `git diff --check` passed. No full xUnit suite, commit, push, version/config change or
  performance claim is made.
