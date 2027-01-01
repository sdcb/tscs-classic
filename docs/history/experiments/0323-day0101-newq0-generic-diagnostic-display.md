# Experiment 0323: day0101 newq0 generic diagnostic display root cause
> Integration provenance (2027-01-01): migrated from `j03-newqa` uncommitted final change; originally Experiment 0263 on that branch, renumbered to 0323. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai), `j03-newqa` focused correctness round.
- Status: **Accepted local focused fix.** Version remains **0.6.0**. No commit, push,
  tag, release, AOT publish, full-suite run, or performance claim was made.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`, oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen
  rc6-g2 reference SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` were retained.

## Accepted change

The first new100 failure cluster combined generic class accessibility messages and generic
instantiation-expression assertion chains. The accepted fix addresses the shared display
and relation-reporting causes without changing relation success/failure or expected gates:

1. **Declared class type parameters survive substitution.** `ClassSymbol.Type` now builds the
   declared display name with its type parameters (`D<T>`), so substitution rewrites that name
   to the instantiated arguments (`D<string>`) instead of retaining a bare `D`. TS2341/TS2445
   member-access diagnostics use the declaration display helper and report `D<T>` as the pinned
   checker does.
2. **Instantiated callable/constructable objects regain structural display.** Rebuilding an
   instantiation-expression type clears the pre-instantiation `typeof X` short name while
   retaining an explicit alias. Anonymous class-constructor objects render as
   `{ new (...): Instance; prototype: ErasedInstance; }`; erased prototype arguments use `any`.
3. **Alias policy matches the pinned checker.** Type-query aliases (for example
   `type BA<T> = typeof Box<T>`) do not hide the anonymous constructor object, while non-query
   aliases such as the `Wat<T>` intersection remain visible. Existing display recursion guards
   are kept for recursive structural types and recursive aliases.
4. **Target-intersection comparable chains report the failing constituent.** The target
   intersection path reports the outer relation against the failing constituent and then nests
   the relation chain, producing the oracle's `Wat<number>` → constructor object →
   `Class<number>/Class<string>` → `number/string` elaboration.

## Rejected intermediates

- **Declaration-name-only patch:** replacing `declaringClass.Name` fixed `D<T>` for TS2341/TS2445
  but left the alias assertion at three lines with bare `Class/Class`. Rejected as incomplete.
- **Name clearing without generic type-parameter display:** clearing the rebuilt object name
  while class instances still displayed bare names produced `Class` instead of
  `Class<number>/Class<string>`. Rejected.
- **Keeping type-query alias display:** allowing `KeepsAliasDisplayName` to apply to type queries
  printed `BA<number>/BA<string>` instead of the oracle's anonymous constructor objects.
  Rejected; generic and non-generic type-query aliases now keep structural display while
  `Wat<T>` intersection aliases remain intact.
- **Structural name clearing without constructor-object formatting:** clearing the name alone
  produced `new () => Box<number>` rather than the oracle's constructor-object member syntax.
  Rejected in favor of the guarded class-constructor view with its erased prototype member.

## Verification

- Offline local-cache restore and single-node MSBuild (`-m:1 -nr:false`) built the
  framework-dependent CLI with 0 warnings and 0 errors.
- Permanent xUnit file `GenericDiagnosticDisplayRegressionTests`: **6/6 passed** (TRX SHA-256
  `4C4A1D3567491A28B86A5F8171D6556F4A03237FE751B3818B040AEA6D3ED6F3`). It covers generic
  private/protected display, non-generic positive control, type-query constructor-object
  display, exact `Wat<number>` nested comparable chain, matching-alias positive controls, and
  recursive alias termination.
- Focused neighbor xUnit set (alias cycles, mapper instantiation, recursive instantiation
  cycles, excessive-depth conditional aliases, exploratory class diagnostics, comparable
  relation assertion gates): **35/35 passed** (TRX SHA-256
  `CAC922CDFAB4D47B3BA7510699A580DC1133D91440A3A9F2CC336125AA8ABC13`).
- Isolated new100 replay on the built framework-dependent `tscs.exe` (not AOT):
  **70 pass / 26 fail / 4 skip**, up from a2 **68/28/4**. Only the two target cluster cases
  changed (`aliasinstantiationexpressiongenericintersectionnocrash2-0164d408` and
  `constructorparameterproperties-02a7e3b4`), both fail→pass; zero candidate regressions.
  Executed non-skip raw stdout, stdout+stderr pair, and parsed diagnostics each matched oracle
  **72/96**; exit code matched **86/96**. The 4 `custom-lib-fixture` skips and 2 oracle-baseline-only
  failures remain unchanged. Replay results SHA-256
  `6D35865BFFF4F2C8CD3EC7BDC7C4AFD98A86DDFF76C8FCDC35944F6332FA7C2F`.
- Final local artifacts: framework CLI `tscs.exe` SHA-256
  `F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0`; CLI `tscs.dll`
  `A75A8672E67414C712DAB84443709E6F1E4861EB7A92BF1352D0D2358655588E`; core
  `TypeScriptCS.Core.dll` `DA33EF2FC379DC826EEFEB9AEE5005D409CB915BDFBDC5709A7A0C4DD48235B8`.

## Residuals and limits

- No AOT publish, full xUnit, blind105, official949, or performance sampling was run; the
  existing frozen gates were not weakened or modified.
- The new100 replay uses the framework-dependent build and isolated ignored evidence; AOT
  equivalence remains a later integration-gate task.
- The other 24 real new100 diagnostic differences (plus 2 oracle-baseline-only failures and 4
  skips) remain outside this focused fix.
