# Experiment 0290: day0101 fp1 independent R2 flow/traverse contextual-return fix

> Integration provenance (2027-01-01): migrated from the `j03-fp` uncommitted final series; originally Experiment 0263 on that branch, renumbered to 0290. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai).
- Scope: independent R2 fix in the `j03-fp` worktree only; no commit, AOT, full-suite run, gate weakening, baseline/test weakening, or performance claim.
- Provenance: pinned typescript-go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen 0.6.0 AOT SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.

## Root cause and accepted fix

In generic call argument inference, the eager pass that binds later context-independent arguments could re-check a nested generic call returning a function without its contextual signature. For `flow(ioT(f), ioMap(optionT(SK)))`, the contextual return correctly provisionally bound `C=IO<Option<RNEA<B>>>`, but the eager pass then checked `ioMap(optionT(SK))` context-free and overwrote the flow accumulator/result parameters with `unknown`, causing `RNEA<unknown>` and rejecting generic `SK`.

Accepted minimal change in `src/TypeScriptCS.Core/Semantic/Checker.cs`: skip later pre-inference arguments that are themselves generic functions returning functions, using the existing `IsGenericFunctionReturningFunctionCall` predicate with pinned TypeScript-Go `isGenericFunctionReturningFunction / CheckModeSkipGenericFunctions` provenance. Real independent trailing arguments used by reduce/memo remain on the eager path.

Permanent regression tests added in `tests/TypeScriptCS.Tests/FpTsFlowContextWaveTests.cs`: one positive contextual flow inference and one negative mismatched-result rejection.

## Rejected hypotheses and retained evidence

- Letting contextual-return inference replace `selectedTypeArguments` in `CheckArgumentsWithContext` had no effect because ordinary overload preselection intentionally does not return a seeded mapping; reverted in full.
- Allowing `TryCreateContextualCallReturnType` to retain a fully resolved function context had no effect on the failing path; reverted in full.
- Red and rejected TRX files are retained under `artifacts/jan/fp1/trx/`; invalid replay attempts remain under `artifacts/jan/fp1/runs/r1`–`r4`; the valid unified replay is `runs/r5`.

## Verification

- Offline single-node Release builds (`-m:1 -nr:false`, shared compilation disabled) passed 0 warnings / 0 errors. Candidate CLI assembly SHA-256: `298557031B418CAA23E944EC6734F11778A797878BEAC3C4EE2C0B072CEE8A42`.
- Targeted xUnit/TRX: focused flow + reduce/memo **10/10** (`fp1-focused.trx`); broader FpTs/Reduce/Memo/GenericInference/ContextualFlow filter **55/55** (`fp1-targeted.trx`), 0 skipped. No full-suite claim.
- 37 probe groups replayed against fixed Go, frozen 0.6.0 and the source-built candidate. All 37 oracle cases have 0 diagnostics. Exactly one group changes: `p07_flow_traverse_sk` **2→0** diagnostics; the other 36 are unchanged. Input tree digest is unchanged.
- Positive/negative regression: positive oracle/frozen/candidate **0/2/0** with empty raw stdout matching oracle; negative **1/2/1** TS2322, so the invalid case remains rejected, with raw diagnostic display still different from Go.
- Frozen fp-ts check/emit replayed on an isolated copy of the frozen input. Oracle/frozen stdout hashes match the expand1 baseline. Check/emit diagnostic counts are oracle **5**, frozen **57**, candidate **34** (exit 2).
- Top-level diagnostic delta vs frozen: 24 removed, 1 reworded/re-added, net **−23**. All 22 R2 flow/traverse diagnostics are eliminated across nine modules; `EitherT.ts:522:13` TS2345 also disappears; `EitherT.ts:520:11` remains TS2322 with its message refined from `HKT<M, unknown>` to `HKT<M, Either<E, A>>`. Remaining 29 extras are R1 16, R3 6, R4 2, R5 5.
- Candidate and oracle emit trees both contain **123** files and are byte-identical: missing 0, extra 0, changed 0, common tree SHA-256 `42CD0A9C3914ED14773C4674331228511FF0B22736B4F23A69941AEBD5EF5105`. Frozen emit is also 123/123 byte-identical to oracle.
- Isolated input and work-input digests (excluding generated out) are unchanged. Full stdout/stderr, emit hash diffs, TRX hashes and evidence hashes are under `artifacts/jan/fp1/` (`hashes.json`, `REPORT.md`, `runs/r5/`).

## Limits

Only R2 is addressed; fp-ts retains 29 extra diagnostics. The negative control preserves rejection semantically rather than byte-identical diagnostic formatting. Global blind105/official949/TypeNeg/Vue/Hono gates were not rerun because no full gate or AOT build was authorized in this round; no performance result is claimed.
