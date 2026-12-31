# Experiment 0163: day1231 recursive heritage review follow-up

Date: 2026-12-31 (Asia/Shanghai), day1231 / zRelB

- Status: **Accepted follow-up; supersedes the interim implementation in Experiment 0162.**
  The prior evidence under `artifacts/night/zRelD/` is preserved unchanged. New inputs,
  baselines, outputs, scripts, and audit results are isolated under `artifacts/night/zRelB/`.
- Provenance: pinned typescript-go checkout
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle executable SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  The follow-up keeps the existing unresolved-indexed-heritage provenance and adds pinned-Go
  links for `resolveBaseTypesOfInterface` / `reportCircularBaseType` (`TS2310`) and
  `checkInterfaceDeclaration` (`TS2499`).

## Review counterexample verification

The independent review reported that wrapping `bad-output.ts` in `namespace N { ... }`
would make the interim candidate miss both recursive `TS2430` diagnostics. Both exact
variants were executed (`bad-output-namespace.ts` indented and
`bad-output-namespace-raw.ts` wrapped without reindentation). The measurement does **not**
reproduce the stated omission:

- Fixed Go: exit `2`, with both `TS2430` diagnostics at reduced lines `(34,11)` and
  `(38,11)` for the raw wrapper.
- Interim candidate and clean-HEAD baseline: both still contain those two `TS2430`
  diagnostics, but also emit an extra `TS2344` at the recursive type alias.
- Wrapping the valid `min-v4` positive case in the same namespace exposed the real
  namespace defect: Go exits `0`, while both clean HEAD and the interim candidate exit `2`
  with a false `TS2344`.

The follow-up therefore does not implement a premise-only retry patch around a nonexistent
missing-`TS2430` result. It fixes the measured namespace constraint error and the other
regressions confirmed by focused differential.

## Confirmed interim regressions and rejected approaches

The broader interim rule that treated every `resolvedBase is DeferredType` as provisional was
rejected after differential exposed swallowed diagnostics:

- `generic-keyof.ts`, `generic-mapped-member.ts`, and `conditional-mismatch.ts`: Go reports
  `TS2312` at the heritage expression; the interim candidate exits `0`.
- `circular-heritage.ts`, `self-heritage.ts`, `namespace-circular.ts`, `generic-cycle.ts`,
  and `three-cycle.ts`: Go reports `TS2310`; the interim candidate exits `0` for mutual
  cycles (clean HEAD emitted a partial wrong `TS2430`).
- `constraint-provisional-unrelated.ts`: Go reports `TS2741` for missing `z`; the interim
  candidate exits `0` because a transient `_zod` member hid the unrelated constraint
  failure.
- Simply suppressing a provisional-member `TS2344` was also rejected because it swallowed
  that missing-`z` diagnostic. The accepted design queues a bounded replay of the type
  argument constraint after recursive resolution completes.
- `circular-alias.ts` must retain only the two `TS2456` type-alias diagnostics; an
  intermediate draft also emitted a spurious heritage `TS2312`, so circular alias heritage
  is now skipped after `TS2456`.

## Accepted implementation

- `TypeResolver.ResolveInterfaceMembers` now marks heritage provisional only when the
  unresolved deferred base is an indexed access over a type alias/object whose resolution is
  actively in progress. Other persistent deferred heritage reports `TS2312`; raw indexed
  heritage syntax reports `TS2499`; circular alias references do not add `TS2312`.
- `TypeResolver.CheckTypeArgumentConstraints` records a deduplicated pending replay when a
  constraint check encounters a provisional argument, constraint, or provisional member
  relation. A reported failure cancels replay for that node. `Checker.Check` flushes the
  queue once after statement checking, removing the node from the completed set only for
  that replay; a replayed-node set prevents loops, and a still-provisional member failure on
  replay fails closed instead of being swallowed.
- `Checker.CheckInterfaceDeclarationHeritage` re-reads a provisional member table once after
  the resolving call unwinds. A persistent cycle is reported once as `TS2310` and returns,
  avoiding an unbounded retry loop or a silent skip. A `DeferredType` base is skipped in the
  assignability pass because its diagnostic is emitted by the resolver.
- Regression coverage in `InterfaceHeritageAssignabilityWaveTests` now includes top-level
  and namespace positive/negative recursive indexed heritage, deferred constraint replay
  (`TS2741`), non-object deferred heritage (`TS2312`/`TS2499`), circular interface heritage
  (`TS2310`), and circular alias suppression (`TS2456` only).

## Focused differential and validation

- `artifacts/night/zRelB/runs/focused-diff-final.json` (SHA-256
  `23B150558A42E585F8798B249FB28F9C328F8E822E2F2A3F99D1B358A8F64C05`) records Go,
  clean-HEAD baseline, previous-interim-fix baseline, and final fixed outputs for **37**
  cases. Final normalized diagnostic equality is **36/37**; clean HEAD was **12/37** and
  the interim fix **14/37**.
- Representative improvements: `repro-namespace` Go `0` / HEAD `TS2344` / interim `TS2344`
  / final `0`; `bad-output-namespace-raw` final exactly matches Go's two `TS2430` with no
  extra `TS2344`; deferred generic heritage and circular heritage now exactly match Go's
  `TS2312` and `TS2310`; missing-`z` constraint replay exactly matches Go's `TS2741`.
- The only remaining focused mismatch is the pre-existing `bad-missing-key.ts` code/position
  difference (Go `TS2339` at the indexed property access vs C# `TS2312` at the heritage
  expression). `bad-zod.ts` now matches Go exactly, including its constraint `TS2344`.
- Targeted xUnit cohort: **66/66 passed**, TRX
  `artifacts/night/zRelB/runs/xunit/targeted-final.trx`, SHA-256
  `8E1F8FED3F77BA83EC59EB2A6CB4CB954B0BE5DDDC312577CC4F0D93F88FE888`.
- Semantic bundle/smoke class: **5/5 passed**, TRX
  `artifacts/night/zRelB/runs/xunit/semantic-smoke.trx`, SHA-256
  `EDFAD6CF5C5CDEE173A063FA87C3A31E42DCB3B610C582F88416C833B5F2636D`.
- Complete host smokes (LSP and Watch, offline serial builds): both exited `0` with success
  markers; final summary `artifacts/night/zRelB/runs/smokes-final/smokes/summary.json`,
  SHA-256 `EDB72777A018367E2D05F5DA3139CD23C2DFF518ED1F176640A2B77E798832FA`.
- Final R6 gate after targeted/smoke pass: check candidate diagnostics Vue **42**, Hono
  **45**, routing-controllers **0**, ts-essentials **0**; emit **922/922** files (**461** JS
  + **461** maps); audit `artifacts/night/zRelB/runs/r6-audit-final.json`, SHA-256
  `27B0256C17A423DBC850F8D26527F9E9AF22609C2E2A0ACA740B8C734E272D49`, reports
  `directGoByteExact=true` and `zeroChangedVsNight14=true`.
- Final offline serial Release build (`-m:1 -nr:false`): **0 warnings / 0 errors**.
  `TypeScriptCS.Core.dll` SHA-256
  `A8E80B0A4767CA00B1F367207E0ECC68E725334CC5E45FF2327E65C7844798AA`; final `tscs.dll`
  `7FA67A83AD94B75073EB8A84401AA3778D29E565E38E96D77D50C226C136637F`; apphost
  `D6C8764EF4315DC697B3CC9966257B4BDA2A2906AB39D1B9671604766182A4DD`.
  Archived clean-HEAD baseline `tscs.dll` is
  `C7A40D9D0EF136A16A6AD099021D76CB4523577584D7654505835FAE37319287`; prior interim
  fix `tscs.dll` is `AC54F78EC328948622E8E196684D1DDE021CE42A8FD8F4C7D6B3E1C8E1DC34A9`.

## Remaining

The `bad-missing-key.ts` diagnostic code/position residual remains outside this patch. No
full Zod project or full xUnit was run, so end-to-end Zod parity is not claimed. No
performance claim is made. No network, sub-agent, cross-thread message, goal, push, release,
version/tag, deployment, or cleanup action was performed.
