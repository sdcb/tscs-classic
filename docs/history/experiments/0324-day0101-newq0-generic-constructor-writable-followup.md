# Experiment 0324: day0101 newq0 generic constructor writable follow-up
> Integration provenance (2027-01-01): migrated from `j03-newqa` uncommitted final change; originally Experiment 0264 on that branch, renumbered to 0324. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai), `j03-newqa` review-correction round.
- Status: **Accepted follow-up correction to Experiment 0323.** Version remains **0.6.0**.
  No commit, push, tag, release, AOT publish, full-suite run, or performance claim was made.
- Provenance: fixed Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, fixed TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`, oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, and frozen
  rc6-g2 reference SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` were retained.
  Experiment 0323 remains in history; this follow-up records the regression its limited
  neighbor set missed.

## Confirmed regression and independent reproduction

The review's constructor-readonly finding is a real regression, not a static false positive:

```ts
class Box<T> {
  readonly value: T;
  constructor(value: T) {
    this.value = value;
  }
}
```

- Fixed Go: exit 0, no diagnostics. a2 AOT: exit 0, no diagnostics. Pre-fix 0263 candidate:
  `case.ts(4,10): error TS2540: Cannot assign to 'value' because it is a read-only property.`
- Cause: 0263 changed `ClassSymbol.Type` display name from `Box` to `Box<T>`. The constructor
  writable-property collector still passed `thisType.Name` into `_types.TryGetValue` and the
  source declaration lookup, so `Box<T>` missed both the symbol table key `Box` and the
  declaration-name fallback, returning no writable set.
- Accepted fix: resolve the declaration through `ObjectType.GenericSymbol` when it is a
  `ClassSymbol`, then `ClassExpressionSymbol`, and retain the old name-based fallback only when
  neither symbol is present. This restores constructor writes for generic declarations while
  preserving the 0263 diagnostic-display gains.

The separate 0263 test expectation flagged by review was also independently reproduced:

- Fixed Go and the 0263 candidate both report `within class 'Base<T>' and its subclasses`
  for the protected generic base access; a2 reported the older `Base` display. The permanent
  test `RouterSelfConstraintProtectedAccessRegressionTests` still expected `Base` and was
  updated to the pinned-Go `Base<T>` result without weakening assertions.

## Permanent controls and verification

- Added a permanent positive/negative generic constructor fact in
  `GenericDiagnosticDisplayRegressionTests`: legal readonly assignment in the constructor is
  accepted; the same readonly property assigned outside the constructor still reports TS2540.
  Existing `ConstructorOverloadResolutionRegressionTests` and `ThisRelationWave11Tests` were
  included in the focused regression run to cover overloaded and polymorphic-this constructors.
- Offline local-cache, single-node MSBuild (`-m:1 -nr:false`) through the required
  `BuildSlot.ps1` wrapper built the framework-dependent CLI and tests with 0 warnings/errors.
- Regression xUnit group (new display tests, constructor-overload, `this` relation, and router
  protected-access tests): **29/29 passed**. TRX SHA-256
  `28359333087EAF222E31DD64F5A32D0978DB2C4893FBD3B1BD566931F801F34B`.
- Neighbor xUnit group (alias cycles, mapper instantiation, recursive instantiation cycles,
  excessive-depth aliases, exploratory class diagnostics, comparable assertion chain,
  CMDK generic, and baseline-wave tests): **52/52 passed**. TRX SHA-256
  `00A64608C9F6C7112DDEE08D5DB24D0116D7D19C302569DDE774AF7BACF1BF14`.
- Isolated new100 replay on the rebuilt framework-dependent candidate: **70 pass / 26 fail /
  4 skip**; executed non-skip raw stdout, stdout+stderr pair, and parsed diagnostics each
  matched oracle **72/96**, exit code **86/96**. Candidate output is identical to the 0263
  `gen` replay on every executed case; against a2 only the same two target cases changed
  fail→pass. Original gains and zero new100 regressions are retained. Results SHA-256
  `11BD11C6CBC87D83D5684BAD3EC1706F5C5A1C5E6F7148BD288705C84B07EA32`.
- Rebuilt core `TypeScriptCS.Core.dll` SHA-256
  `4F245C5633AAB9E388A2E05F983AD48993DDE87E9FF49C7F6789EA5CADA580A6`; CLI wrapper
  `tscs.exe` remains `F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0`.

## Rejected alternatives

- Leaving the 0263 constructor-writable lookup untouched and accepting the new TS2540 was
  rejected: both fixed Go and a2 accept the legal constructor assignment.
- Changing the router test or candidate back to `Base` was rejected: fixed Go reports
  `Base<T>`; the stale test expectation, not the 0263 display, was wrong.

## Limits

- Only offline framework-dependent builds, targeted xUnit, and the isolated new100 replay were
  run through the required build-slot wrapper. No AOT, full xUnit, blind105, official949, or
  performance measurement was performed, and frozen gates were not modified.
