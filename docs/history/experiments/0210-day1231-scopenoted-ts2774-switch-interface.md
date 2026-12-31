# Experiment 0210: day1231 scopeNoteD actual TS2774 switch/interface scope counterexamples

- Date: 2026-12-31 (Asia/Shanghai), day1231 / scopeNoteD.
- Status: **Documentation-only actual-probe record.** No product, test, source, version, tag, deployment, or existing evidence was changed. No rebuild, full xUnit, R6 check/emit, 922-artifact run, or performance claim was made.
- Provenance: pinned Go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed shared `tsgo.exe` 29,468,672 B, SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Candidate binaries were existing day8/day10/day11 AOT `runs/g0` executables, all reporting Version 0.5.0: day8 19,914,240 B `51A00AF9…C2C3F3`, day10 19,958,272 B `11977D18…C2B07F05`, day11 19,960,832 B `EC38B5E6…D9B712FCD`.
- Invocation for every case/tool: `<exe> --strict --noEmit <absolute input path>`. Inputs, fixed-Go baseline, and candidate outputs were written under the new ignored `artifacts/night/scopeNoteD/` tree with separate `inputs/`, `baseline/go/`, and `outputs/day8|day10|day11/` directories; `baseline/pins.txt` records executable sizes/hashes.

## Counterexamples

`inputs/case1-switch-alias.ts` (114 B, SHA-256 `6744EA1810BED79DE8EE8D538EF70EDC0589BE9969785BA1FB50E089F497D61E`):

```ts
declare const f: () => void;
if (f) {
  switch (0) {
    case 0:
      type Unused = typeof f;
      break;
  }
}
```

`inputs/case2-block-interface.ts` (75 B, SHA-256 `FBAD67E421DDE696D800116248F523394D8C877F26F6475C0CB13824503D2CD4`):

```ts
declare const f: () => void;
if (f) {
  interface Unused { x: typeof f }
}
```

## Actual results

| Case | Fixed Go | day8 AOT | day10 AOT | day11 AOT |
| --- | --- | --- | --- | --- |
| `case1-switch-alias` | exit **0**, stdout 0 B, stderr 0 B | exit **0**, stdout 0 B, stderr 0 B | exit **2**, TS2774 at `(2,5)`, stdout 188 B, stderr 0 B | exit **2**, TS2774 at `(2,5)`, stdout 188 B, stderr 0 B |
| `case2-block-interface` | exit **0**, stdout 0 B, stderr 0 B | exit **0**, stdout 0 B, stderr 0 B | exit **2**, TS2774 at `(2,5)`, stdout 191 B, stderr 0 B | exit **2**, TS2774 at `(2,5)`, stdout 191 B, stderr 0 B |

- Exact day10/day11 diagnostic lines (raw files use CRLF):

```text
artifacts/night/scopeNoteD/inputs/case1-switch-alias.ts(2,5): error TS2774: This condition will always return true since this function is always defined. Did you mean to call it instead?
artifacts/night/scopeNoteD/inputs/case2-block-interface.ts(2,5): error TS2774: This condition will always return true since this function is always defined. Did you mean to call it instead?
```

- Raw stdout SHA-256: case1 day10/day11 are byte-identical at `990A9DADF2EC4C030F877FA349FFEF1E2BDCC299535CD382AA3F6C7849F8509A` (188 B); case2 day10/day11 are byte-identical at `B31D02719CAC5E24C89A9774BC45019AED277969615D881DE1BC82B901C1E2B8` (191 B). Go and day8 stdout for both cases are empty (`E3B0C442…B855`). Every stderr is empty; exit-code files record `0\n` or `2\n`.
- **Scope finding:** for these two probes, day10 and day11 newly over-report TS2774 relative to day8 and fixed Go; day10→day11 is unchanged, including byte-identical raw stdout. This is a probe-local regression boundary, not a claim about all TS2774 inputs or full-gate changes.

## Scope and traversal boundary

- Fixed Go reports no TS2774 because `isSymbolUsedInConditionBody` recursively traverses the whole true-branch AST and finds the same-symbol `typeof f`; both switch-case type aliases and block-scoped interface members are valid implicit/declaration scopes in the true branch.
- In candidate `Checker.Jumps.cs`, `switch` pushes only `_localScopes` and no `_localTypeScopes`. The `case` type alias is therefore absent from `Checker.cs` `ResolveConditionBranchTypeAliases`, which inspects `_localTypeScopes.Peek()` and handles only `TypeAliasSymbol`; the alias is not resolved/recorded as a reference that suppresses the condition diagnostic. The related block-interface case is outside that helper's `TypeAliasSymbol` handling even though Go's AST traversal also recognizes the same-symbol `typeof f` inside an interface member.
- These are source-reading and actual-execution boundaries only. No product fix was attempted in this documentation round; the notes neither relax the existing strict tests nor reclassify the day10/day11 full-gate residuals.
