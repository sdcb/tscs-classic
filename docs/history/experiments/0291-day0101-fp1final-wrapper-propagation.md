# Experiment 0291: day0101 fp1Final wrapper propagation fix and bounded variant matrix

> Integration provenance (2027-01-01): migrated from the `j03-fp` uncommitted final series; originally Experiment 0264 on that branch, renumbered to 0291. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai).
- Scope: follow-up to Experiment 0290 in the `j03-fp` worktree only; retain prior evidence and fix confirmed direct R2 wrapper gap; no commit, AOT, full-suite run, baseline/test weakening, or performance claim.
- Provenance: pinned typescript-go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed Go SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen 0.6.0 AOT SHA-256 `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`.

## Confirmed defect and accepted change

Independent pre-fix replay confirmed that Experiment 0290's skip guard covered only a bare call after parenthesis removal. With fixed Go accepting and frozen 0.6.0 plus pre-fix candidate failing: conditional wrapper was oracle/frozen/pre **0/3/3**; logical binary **0/2/2**; object literal with function property first/last **0/2/2**. Array wrapper and `as` assertion were already **0/0/0** and required no change.

Accepted minimal change in `src/TypeScriptCS.Core/Semantic/Checker.cs`: replace the bare-call predicate with the existing `ContainsSkippedGenericFunctionCall(deferredExpression)`, preserving pinned TypeScript-Go `CheckModeSkipGenericFunctions` propagation through conditionals, binaries, object/array literals, and assertions.

Three permanent Facts were added to `tests/TypeScriptCS.Tests/FpTsFlowContextWaveTests.cs`: conditional+logical positive, object property order positive (fn first/last), and conditional negative control.

## Rejected or out-of-scope boundaries

- Array wrapper and `as` assertion were empirically already passing on frozen baseline, so no speculative code change was made for them.
- Reversed-order `flowRev` is rejected by fixed Go (1 TS2345), accepted by frozen 0.6.0 (0), and rejected by both pre-fix and post-fix candidates (2 diagnostics). It is an existing oracle-rejected boundary unchanged by this fix and was recorded without widening scope.
- Negative controls preserve TS2322 rejection but their raw display text is not byte-identical to Go.

## Verification

- Offline Release builds and targeted tests ran at repository root through `BuildSlot.ps1` `Invoke-JanBuild` (single node, no node reuse, shared compilation disabled, no nested slot use).
- TRX: focused **5/5** (`fp1Final-focused.trx`, 0 skipped); targeted FpTs/Reduce/Memo/GenericInference/ContextualFlow **58/58** (`fp1Final-targeted.trx`, 0 skipped). No full-suite claim.
- Post-fix variant matrix: conditional **3→0**, logical **2→0**, object fn-first **2→0**, object fn-last **2→0**, all raw stdout identical to fixed Go; conditional negative **3→1** TS2322. Bare/parenthesized/type-alias/callee-alias/inline-display positive controls remain 0 and raw-identical to Go.
- 37 probe target replay: oracle all 0; only `p07_flow_traverse_sk` changes vs frozen **2→0**; all 37 candidate stdout hashes match the prior accepted fp1 candidate and input digests are unchanged.
- Frozen fp-ts check/emit replay: oracle **5**, frozen **57**, candidate **34**, all exit 2; candidate stdout hashes match prior accepted fp1 run; work input digests unchanged. Emit candidate vs oracle **123/123** files byte-identical (missing 0, extra 0, changed 0, common tree SHA-256 `42CD0A9C3914ED14773C4674331228511FF0B22736B4F23A69941AEBD5EF5105`); frozen emit also 123/123 identical to oracle.
- Bounded batch audit: 123 process records attached to Windows Job Objects with 1 GiB process / 2 GiB job caps, strict per-run timeouts, and 4 MiB per-stream file caps; no timeout, memory-limit, output-cap, or attach violation. Complete stdout/stderr, process metadata, variant comparison, target comparison, emit manifests and TRX hashes are under `artifacts/jan/fp1Final/`.
- Final candidate binding: entry `tscs.dll` SHA-256 `298557031B418CAA23E944EC6734F11778A797878BEAC3C4EE2C0B072CEE8A42`; logic-bearing `TypeScriptCS.Core.dll` SHA-256 `A4931BDA25F96456E107965BF848AC3140ACAA1A5BE201BE0112C04C07909EDB`; Checker SHA-256 `9357DEFCC0B10CBD03187B9EFDC396E614B675F78C360341B352FFB6CDB310B4`; candidate diff SHA-256 `69A6DDA7FC106F807FC6C0023A3D4DE80E7D30BBF5A3532BD1A405E84AB19B70`.

## Limits

Only the confirmed R2 wrapper gap was fixed. fp-ts retains 29 extras from R1/R3/R4/R5. No full gate, AOT or performance sampling was run; prior global gate counts are neither modified nor re-claimed here.
