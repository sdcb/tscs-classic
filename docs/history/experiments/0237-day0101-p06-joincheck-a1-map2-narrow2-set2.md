# Experiment 0237: day0101 joinCheck audit of a1 + map2 + narrow2 + set2

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0217; it is assigned anchor Experiment 0237 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), tscs 060 night / `p06-joinCheck`.
- Status: **Candidate combined and audited; merge HOLD for the combined tree.**
  The product changes pass the selected targeted cohorts and the 105 / TypeNeg / 949 / R6 /
  922 gates, and both blind improvements compose exactly. However, a broader superset run
  of the narrow predicate/namespace class selection exposes **3 existing
  ContextualMembersWave4Tests failures**: those tests still assert TS2339 while the combined
  candidate and pinned Go both emit TS2551 for `string.toFixed` spelling suggestions.
  Existing tests were not edited or weakened. No commit, merge, push, release, tag,
  deployment, configuration, version change, full xUnit run, network access, or performance
  claim was made.
- Provenance: working tree HEAD `af31149` (a1 product gate `ea42004` plus Experiment 0216's
  docs record) on baseline `30e7774`; pinned Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Independent evidence is under `artifacts/night/joinCheck/`, with probes split into
  `inputs/`, `baselines/`, and `outputs/`; shared day11 inputs and fixed-Go evidence were
  read only by absolute path.

## Exact product overlay

- `map2` (`../p06-map`, uncommitted on `30e7774`): migrated its final StringMapping,
  generic intersection, relation, diagnostic, and type-flag source changes plus its
  4-Fact `StringMappingPatternRegressionTests`.
- `narrow2` (`../p06-narrow`, uncommitted on `30e7774`): migrated its final TS2349,
  property-spelling, UTF-8 candidate-length, declaration-order, and helper changes plus
  its 3-Fact `NarrowFromAnyTypePredicateRegressionTests`.
- `set2` (`../p06-set`, uncommitted on `30e7774`): migrated its final unique-symbol
  widening/assertion exception, String apparent-property relation, and wrapper-property
  changes plus its 7-Fact `CollectionConstructorInferenceRegressionTests`.
- Combined source/test files (current hashes abbreviated):

| File | SHA-256 |
| --- | --- |
| `Checker.Flow.cs` | `AC04C0FDD1B8…BC60C7` |
| `Checker.Helpers.cs` | `D0DFAAC61718…C4540E` |
| `Checker.cs` | `D287ABC783DD…077074` |
| `DeferredTypes.cs` | `E6C91CE171AE…B8ED64` |
| `NoInferType.cs` | `53784A067344…36E4F6` |
| `TemplateLiteralType.cs` | `B434C3678CE1…769F47` |
| `TsType.cs` | `231F7DD7F512…A6F92D` |
| `TypeFlags.cs` | `FA32F89A3DD1…289F7B` |
| `TypeResolver.cs` | `5F3D17B8A0BA…8C26E4` |
| `StringMappingPatternRegressionTests.cs` | `25E5E8741326…C8FF0C` |
| `NarrowFromAnyTypePredicateRegressionTests.cs` | `FCACE03D6F99…A643FB` |
| `CollectionConstructorInferenceRegressionTests.cs` | `06C39B3DB77F…895D5C` |

- The three new test files are byte-identical to their read-only sibling originals;
  all 14 new Facts are present. The overlay changes no algorithm beyond the exact three
  sibling diffs and adds no fixture or display special case.

## Build, targeted tests, and merge blocker

- Offline single-node Release restore/build (`-m:1 -nr:false`, shared compilation/build
  servers disabled): both exited 0. Independent Native AOT: **19,954,688 bytes**,
  SHA-256 `6AAAD80D00122746565568EC07B1FF2EC252F1A23C88058A2DBA29FBA4435BEF`,
  reporting `Version 0.5.0` (`runs/g1/build/solution/metadata.json`,
  `runs/g1/build/aot/metadata.json`).
- Passing serial targeted cohorts (`targeted/*/metadata.json`): combined new Facts
  **14/14**, map-related **31/31**, narrow main cohort **165/165**, set-related **27/27**;
  0 failed and 0 skipped in each.
- **Extra broader audit / merge blocker:** `targeted/narrow-predicate-namespace/` ran the
  superset of the narrow predicate/namespace class list and completed **242/245**, with
  3 failures in `ContextualMembersWave4Tests` (`RejectsInvalidCallbackBodyAfterNamespaceForwardReference`,
  `RejectsMemberAccessOnIncorrectGetterCallbackElement`, `RejectsInvalidMemberOnNormalizedArrayElement`):
  each expects TS2339 but receives TS2551. A fixed-Go regression probe at
  `inputs/regression-probes/contextual-members/` confirms Go emits TS2551 with
  `Did you mean 'fixed'?` for all three locations; the candidate matches TS2551, line, and
  column. The getter case additionally prints a redundant continuation line, and the
  namespace-forward case retains the pre-existing omitted TS2448/TS2454 pair. These are
  recorded as residuals; the three stale TS2339 assertions remain a merge hold under the
  no-test-weakening rule.

## Strict gates (`audits/*.json`, `runs/g1/`)

- **Blind105:** **76 pass / 13 fail / 16 skip** (105 total), **83/89 executed raw stdout
  exact** with both fields present and ordinal/case-sensitive comparison, 6 executed
  mismatches, 16 double-missing skips excluded, 0 one-sided or missing fields
  (`audits/blind105-strict-interaction.json`, SHA-256
  `907E027E6470B338E6ED06124C77F7C57FE7A425E4ADDF23D30DD348802C02F5`).
  Compared with anchor `74/15/16` raw `81/89`, exactly two cases change fail→pass:
  `blind13x6/types/stringmappingoverpatternliterals-02a172cf` (map2) and
  `blind13x6/control-flow/narrowfromanywithtypepredicate-01b9c2b1` (narrow2).
  A five-way matrix over anchor/map2/narrow2/set2/joinCheck shows the combined status
  changes equal the sibling union exactly; set2 changes no blind case, and both gained
  cases are raw stdout exact.
- **Official949:** **754 pass / 65 fail / 130 skip**, **819/819 executed raw stdout
  exact**, 0 missing/one-sided fields, **0 changed cases** vs anchor
  (`audits/official949-strict.json`, SHA-256
  `80EED43B43AF73573675A5529D7A29F4722B0742D23C84CFE90C0935A2BBDCE2`).
- **TypeNeg60:** **49/60** Go-exact diagnostic keys, **60/60** identical diagnostic
  projections to anchor (`+0/-0`), raw stdout exact Go **5/60** and anchor reference
  **60/60**, 0 skipped (`audits/type-neg-strict.json`, SHA-256
  `F3EDB8B7000E97E274725AD83374AAD84AE9511261E6D4E71AB42BF4D5AA75C5`).
- **R6 check/emit:** both variants completed without timeout; Vue **31**, Hono **38**,
  routing-controllers **0**, ts-essentials **0**. Candidate check/emit stdout hashes and
  all disk checks match per project. Versus `scopePatchD g1`, exactly the 3 intended
  diagnostics are removed and 0 added in both variants: Vue
  `cacheStatic.ts(410,31)`, Vue `utils.ts(381,49)`, Hono `node.ts(15,33)`
  (`comparisons/r6-diagnostics-diff.json`, SHA-256
  `C2D0D9F54AA95BDAF41D2973305796DFA843C29548C6430E56CC8DD7C9B90736`).
  The strict check/emit comparison report naturally has baseline-equality false for
  Vue/Hono because of those intended removals; its disk and artifact checks are true
  (`comparisons/r6-check-emit-vs-day11.json`, SHA-256
  `F085872EA888F39238181F6E63679A0AE3C220CBD185EB0FE4B83F34EA0065D9`).
- **Direct-Go R6 artifacts:** **922/922 byte-identical** (461 JS + 461 maps), 0
  missing/extra/changed from baseline, 0 regressions
  (`comparisons/r6-artifacts-direct-go.json`, SHA-256
  `0A053D45992A2430582FE7D3BA8BB0F42C8D32FEDC663C0973B453D37A81E57E`).

## Cross-feature type-inference probes

Six independent probes live under `inputs/probes/` and `inputs/probes-extra/`; fixed-Go
baselines are under `baselines/probes*/` and candidate outputs under `outputs/probes*/`.
All six have equal exit codes and equal diagnostic file/line/column/code key sets; four
have exact LF-normalized stdout (`audits/probes-summary.json`, SHA-256
`EE2395CA26C4973B10594429589299F24FCF174A4C51D63DDEB9729A2010399F`).

- `custom-lib-noLib` (custom `noLib` declaration + merged `String`/`Object`):
  exact stdout **3/3 diagnostics**; custom wrapper relation positives stay clean and the
  custom string/missing-property suggestion matches Go.
- `global-string-object-augmentation`: exact stdout **3/3 diagnostics**; global
  `String`/`Object` augmentation interacts cleanly with apparent-property relations and
  property lookup.
- `as-const-unique-symbol`: same **3/3 diagnostic keys** (TS2322 at 4/19, TS1355 at 16,
  including `as const`, `satisfies`, parentheses, angle assertions, contextual/tuple/generic
  cases); normalized stdout differs only by the known `unique symbol` vs `typeof s` display.
- `intersection-keys-stringmapping`: same **4/4 diagnostic keys** for
  `Uppercase<T & U>`, template `id-${Uppercase<T>}`, generic `keyof` intersection, and
  literal mapped intersection; normalized stdout differs only by known constraint-chain
  elaboration/alias display.
- `callable-object-audit` and `callable-object-narrow-audit`: exact stdout; no false TS2349
  for callable interfaces/intersections, overloads, callable unions, constructor+call
  objects, `Callable & Object`, generic callable constraints, optional calls, or a
  type-guard-narrowed callable object; non-callable `{}`/shaped calls report exactly one
  TS2349 at the Go positions.

## Rejected / diagnostic-only records and merge recommendation

- The copied frozen blind engine attempt at `runs/g1/blind-13x6/` exited 2 immediately
  because `eng/conformance.ps1` refuses a dirty worktree; it produced no semantic case
  results. Accepted results come from the direct frozen runner at
  `runs/g1/blind-13x6-direct/`; both runs remain preserved.
- The strict baseline comparison tool returned exit 1 for R6 because strict equality to
  day11 is false by the three intended diagnostic removals; the report and independent
  diagnostics-diff audit are retained, with 0 unintended additions/regressions.
- **Recommendation:** do **not** merge the combined tree as-is while the three existing
  xUnit assertions fail. `map2` and `set2` are individually well-supported by their
  focused cohorts and gates; `narrow2` is semantically aligned with pinned Go on the
  three failing cases but needs a separately authorized test-alignment change (plus review
  of the residual formatting/TS2448/TS2454 probe) before it can join main without a red
  suite. After that follow-up, rerun the affected tests and the compact gates before
  merging all three items together.
- Remaining residuals: blind105 13 fail / 16 skip and 6 raw mismatches; official949 65
  fail / 130 skip; TypeNeg 49/60; R6 Vue 31 / Hono 38; known StringMapping constraint-chain
  and unique-symbol display differences; the 3 stale xUnit expectations; no full xUnit and
  no performance claim.
