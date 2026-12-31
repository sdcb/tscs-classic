# Experiment 0151: day1231 blindFix evolving-any, branded typeof narrowing and decorator context

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted base layer of the migrated blindB candidate** — renumbered from the
  read-only `d31-blindFix` uncommitted record 0147. The candidate's review fixes are Experiment
  0152; both layers are required because blindB builds directly on this change. Combined gate
  evidence is in Experiment 0154.
- Provenance: pinned `typescript-go` `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (TypeScript
  submodule `5848bc5157b22ff7f4e3369f4645a514a433b15f`), shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: six fixes/tests in the combined candidate; no version, tag, release, deployment,
  network, subagent, goal, cross-thread or weakened-test change. No performance claim.

## Selected base fixes

1. **Gate evolving-any on `noImplicitAny`** (`Checker.cs`): pinned Go selects evolving `auto`
   type only under `noImplicitAny`; with `strict: false` and `strictNullChecks: true`, top-level
   and local uninitialized/nullish bindings remain ordinary `any`. This removes the eight false
   TS18048 diagnostics in blind case `controlflowcaching`.
2. **Preserve branded primitive intersections during `typeof` narrowing** (`Checker.Flow.cs`):
   port pinned-Go `narrowTypeByTypeFacts`, `getIntersectionTypeFacts` and negation behavior;
   primitive intersections ignore object brand constituents, function equality is an OR fact,
   remaining typeof equality/negation facts are AND facts, and type parameters follow their
   constraint/unknown facts. Template literal types count as string values.
3. **Contextually type decorator expressions with the effective decorator signature**
   (`Checker.Decorators.cs`): pinned Go `getContextualTypeForDecorator` uses the effective
   decorator call signature; `CheckDecoratorApplication` now builds that callable function type
   from effective arguments and expected return type and checks the expression with context.
   Wrong returns/explicit parameter types, bad bodies and TS7006 outside decorator context remain.

Not selected: `mapped/numericEnumMappedType` remains an exit-code mismatch (candidate TS2322
exit 2 vs Go exit 0); no enum semantics were guessed.

## Rejected/intermediate iterations retained

- A first design that only checked whether any intersection constituent matched `typeof` was
  rejected because impossible `string & number` and disjoint constrained intersections must
  narrow to `never` in both equality and negation branches.
- The first targeted TRX retained a failure because two hand-counted expected line numbers were
  off by one; after correcting only expected positions, the fresh sibling TRX passed 6/6. The
  first raw probe capture also retained CRLF-vs-LF false comparisons; the normalized v2 matrix
  passed 8/8 exact exit/stdout/stderr against Go.
- Sibling evidence under `artifacts/night/blindFix/` (raw runs, rejected TRX, normalized matrix)
  remains read-only and unmodified.

## Integration verification in this tree

- Exact migrated source hashes: `Checker.Decorators.cs`
  `1F1D689B40CAB5BA5C9DBA84C33BD479252BBDE16DD5683B8B267FC8DF6F9B05`; `Checker.Flow.cs`
  `4F78C26E42A6D0FB3671FA8B1A0A61A8D2BE8107F1FEF9E3E87554ADAD70E676`; `Checker.cs`
  `6A8C028DD1C418A106F7DCA59C8C979EA70922A53DFB6B582D9081E18BD0BB1D`. Tests
  `BlindFix1231RegressionTests.cs`
  `D6B875F4CD598A36CD6BA695E507407B42005C4B84BB51EE876BED202AE5D71C` and
  `BlindB1231RegressionTests.cs`
  `0CB5193E3C57AA7405983837FA0D316BCE5A1993D7580B39A05A3CE2D0C8A84B` match the read-only
  sibling byte-for-byte.
- Offline single-node Release build (`-m:1 -nr:false`, no shared compilation) passed
  0 warnings / 0 errors. Targeted xUnit **44/44** passed across the two new classes and the
  flow/decorator/evolving-any adjacent cohorts; TRX SHA-256
  `F47F8701BD61FD7C5420A6BE9D34F7BDA22D1C3BA062F68EAB7F0AA599905B26`.
- This tree's outputs are under `artifacts/night/day2/runs/t-blindB/`; inputs and fixed-Go
  probes are under `artifacts/night/day2/inputs/`; the combined adjacent gate is Experiment
  0154.

## Remaining

The base alone fixed the three original blind repros in the sibling, but independent review
found union-constrained and legacy-class-decorator counterexamples; these are retained and
fixed in Experiment 0152. `numericEnumMappedType`, official949 residuals and the
`file-order` probe remain outside this round.
