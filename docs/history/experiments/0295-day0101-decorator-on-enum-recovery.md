# Experiment 0295: day0101 decorator-on-enum recovery and dual-stage diagnostics

> Integration provenance (2027-01-01): migrated from `j03-deco` uncommitted final change; originally Experiment 0263 on that branch, renumbered to 0295. Combined integration is Experiment 0316.

- Date: 2027-01-01 (Asia/Shanghai). Base HEAD: `8063c537cab38528f1698d00873fd29648dcb7ce` (`holiday/j03-deco`).
- Status: **Accepted local parser fix for the old blind105 `decoratoronenum2` case.** The work is isolated to this tree; no commit, push, tag, release, version, configuration, network, GPU, AOT, full xUnit, full blind105/official949, or performance run was performed.

## Accepted change

The pinned Go oracle restores an invalid decorator inside an enum through `PCEnumMembers` list recovery rather than a bespoke enum loop. `src/TypeScriptCS.Core/Syntax/Parser.cs` now:

- pushes `ParsingContext.EnumMembers` and uses the existing `IsListElement`, `IsListTerminator`, and `AbortParsingListOrMoveToNextToken` machinery;
- reports `TS1132: Enum member expected.` from the enum list recovery path and leaves a decorator-leading `@` to the enclosing statement list;
- reports `TS1357` with the current token span and uses `_current.FullStart` for zero-consumption recovery, matching pinned Go `parseDelimitedList(PCEnumMembers)`;
- reports the missing-declaration path as `TS1146: Declaration expected.` at the zero-width `_current.FullStart` span, matching pinned Go `parseDeclarationWorker` instead of the previous `TS1003` at `_current.Start`.

New permanent tests are in `tests/TypeScriptCS.Tests/EnumDecoratorRecoveryRegressionTests.cs`: two positive controls and seven negative/recovery cases covering the frozen case, decorator after a comma, decorator-only enum, decorator after an existing member, missing comma merged recovery, top-level decorator without declaration, valid initialized enum, and a valid decorated class.

## Verification

- Offline restore used only the local SDK NuGet feed; all heavy dotnet commands ran in this tree root through the mandated `Invoke-JanBuild` cross-process slot wrapper with `-m:1 -nr:false -p:UseSharedCompilation=false`.
- Offline Release CLI build: **0 warnings, 0 errors**. Candidate artifacts: `tscs.exe` SHA-256 `F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0` (74,240 B); `tscs.dll` SHA-256 `7EC684D9FF2B52D09C3D0829E937E42496491C8EDD166A1EB0298ADDE86945BA`; `TypeScriptCS.Core.dll` SHA-256 `08C0A1FECCEBEBC75A51C50CC4168B789BA3A3943456EF3210ECB550E9E4B234`.
- Pinned Go executable SHA-256: `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; pinned checkout `89d5d5b2849a0db0957065889ca58536fa6d2e4a`.
- Permanent targeted xUnit: **9/9** passed, 0 failed, 0 skipped; `artifacts/jan/dec/targeted/enum-decorator-targeted.trx` SHA-256 `DA2D77C5F208328DA97D8E84618DD93D809047836636D549396099124E69BFA1`.
- Adjacent parser/decorator/enum/recovery cohort: **59/59** passed, 0 failed, 0 skipped; `artifacts/jan/dec/targeted/adjacent-parser-enum.trx` SHA-256 `28A354791673DE98B8B47849602C2A3066F587B9E268C4C04EDA9FB428EA7D45`.
- Bounded CLI differential probe (`artifacts/jan/dec/run-bounded-probes.ps1`): 12 cases x 2 binaries = 24 processes, each under a Windows Job with 2 GiB process/job memory limit, 15 s timeout, and 64 KiB bounded stdout/stderr capture. Result: 0 timeouts, 0 truncations, **12/12** exit-code, empty-stderr, and harness-normalized raw stdout exact; JSON evidence is `artifacts/jan/dec/probe/probe-results.json`.

## Frozen oracle output and dual-stage diagnostics

For the frozen byte-identical 61 B input, pinned Go exits 2 and writes three parse-stage lines:

```
decoratorOnEnum2.ts(4,5): error TS1132: Enum member expected.
decoratorOnEnum2.ts(4,9): error TS1146: Declaration expected.
decoratorOnEnum2.ts(5,1): error TS1128: Declaration or statement expected.
```

The repaired local candidate emits the same three diagnostics after harness normalization: 199 chars with LF, ordinal-equal to pinned Go. Direct redirected Windows stdout is 202 B because .NET writes three CRLF endings while Go writes LF. This is not a diagnostic difference: `tools/Harness/Program.cs:1202` normalizes CRLF to LF, and the frozen `rc6-g2` raw candidate log likewise contains CRLF while its JSON `standardOutput` is normalized. The two empty-output positive cases are raw-byte exact as well.

The official errors baseline has a fourth diagnostic, `TS2304: Cannot find name 'A'.` at 4,10, from the semantic phase. Pinned Go CLI `GetDiagnosticsOfAnyProgram` returns after syntactic diagnostics are non-empty, so the Go executable intentionally emits only the three parse-phase lines; the local compiler's blocking-syntax gate follows the same CLI behavior. The official baseline was not modified and no `TS2304` was fabricated in the parser.

## Rejected / deferred

- Rejected injecting or hard-coding `TS2304`, or bypassing the syntax gate to chase the fourth official baseline line: it would diverge from pinned Go CLI raw behavior and mask a compiler-policy difference in the stale baseline.
- Rejected changing CLI output newlines or harness normalization: CRLF is the existing Windows .NET CLI convention, matches frozen `rc6-g2` raw logs, and the harness already compares normalized stdout.
- Rejected changing only `Declaration expected.` from `TS1003` to `TS1146`: without `PCEnumMembers` list recovery, the frozen input still emits the wrong `TS1003/TS1357` pair and swallows the decorator.
- Deferred: full xUnit, full blind105/official949, TypeNeg, Vue, Hono, extended artifacts, AOT, and performance sampling are outside this task's prohibition/allowed scope. Frozen rc6-g2 remains the only AOT and full-gate evidence; no new full-gate or performance claim is made.
