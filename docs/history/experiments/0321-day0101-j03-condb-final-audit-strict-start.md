# Experiment 0321: day0101 j03-condB final audit follow-up and strict-start Job probe
> Integration provenance (2027-01-01): migrated from `j03-condB` uncommitted final change; originally Experiment 0318 on that branch, renumbered to 0321. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-condB⟧ / coBFinal follow-up.
- Status: **Accepted focused follow-up.** The previous product repair is retained; the
  evidence harness startup-order defect was fixed and all accepted probes were rerun, and
  permanent positive/negative cycle-guard tests were added. Version remains **0.6.0**.
  No commit, push, tag, release, AOT, full xUnit, full blind105/official949/TypeNeg gate,
  performance sample, or performance claim was made.
- Provenance verified read-only: pinned Go HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a⟧, fixed Go SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5⟧, frozen
  rc6-g2 AOT SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02⟧.
- Base remains a4 `92b9714588f69970d4bdbbd5e77e0471d6c8595a⟧ with product provenance
  from `b7c1ad1f4805f39fd3b19c43850dcf0693a9ebba⟧. Experiment 0317 and all old
  `artifacts/jan/coB/⟧ evidence were preserved.

## Audit finding confirmed

The prior probe harness in `artifacts/jan/coB/scripts/run-bounded-probe.ps1⟧ called
`Process.Start()⟧ at line 127 and only called `TryAttachDetailed⟧ at line 142. That
leaves a real race before Job attachment: a fast child or an early allocation can execute
before the 1 GiB process / 2 GiB Job limits exist. The audit HOLD on the harness was
therefore confirmed by source inspection and not treated as a false positive.

The new isolated harness is under `artifacts/jan/coBFinal/scripts/⟧:

- `JanSuspendedProcess.cs⟧ calls Win32 `CreateProcessW⟧ with
  `CREATE_SUSPENDED | CREATE_NO_WINDOW⟧, creates inheritable stdout/stderr pipes, and
  keeps stdin on NUL.
- `run-bounded-probe.ps1⟧ attaches the existing `ProcessTreeJob⟧ limits first, calls
  `IsProcessInJob⟧ on the suspended process and requires true, then calls
  `ResumeThread⟧ and requires previous suspend count **1**.
- Every result records `createdSuspended=true⟧,
  `jobObservedBeforeResume=true⟧, `primaryThreadPreviousSuspendCount=1⟧, and
  `resumedAfterJobAttach=true⟧, plus bounded-capture flags, limit values, peak memory,
  and hashes of the executable, `tscs.dll⟧, `TypeScriptCS.Core.dll⟧, and the whole
  executable-directory manifest.
- A startup canary (`selftest-startup-memory-limit-r2⟧) under 256 MiB process / 512 MiB
  Job limits attempted a 360 MiB allocation and observed `System.OutOfMemoryException⟧
  with all strict-attach fields true, confirming the limit is active from process resume.
  The Go `--version⟧ self-test also recorded all strict-attach fields true.

## Permanent positive/negative cycle-guard tests

Added `tests/TypeScriptCS.Tests/ConditionalVarianceFallbackCycleRegressionTests.cs⟧.
It constructs two mutually recursive generic object instantiations (`CycleA<T>⟧ and
`CycleB<T>⟧) whose parsed declarations contain a template-literal member
(`unresolved: ${T}`), forcing declaration-variance inference to fail and enter the
occurrence fallback where the guard lives. The fabricated instances contain matching
`value: T⟧ and cross-linked `a/b⟧ properties:

- **Positive path:** compatible string/string arguments terminate and are assignable.
- **Negative path:** string/number arguments terminate, are not assignable, and report
  TS2322. Without the active-symbol guard this constructed cycle repeatedly re-enters
  `TryInferArgumentVarianceByOccurrences⟧ through the two symbols.

The migrated b7 regression tests (Git blob
`56f19de77fd6c20a4da1e05e812b77cf2d6d9306⟧) remain intact and cover aliased
no-spin/false-TS2589 paths, the genuine same-key TS2589 loop, both `keyof⟧ cast
directions, and the merged-library `Object.keys⟧ message/order contract.

## Verification (clean final artifact)

Offline single-node Release builds/tests used only the local package cache with
`-m:1 -nr:false⟧, shared compilation/build servers disabled, and `NuGetAudit=false⟧:
**0 warnings / 0 errors**. The accepted artifact under
`artifacts/jan/coBFinal/candidates/final-clean/⟧ is bound by:

- `tscs.exe⟧ SHA-256
  `F479211D7775E635E8692D9E955DEDC738D17AEA7B0CB180B43F639415277FD2⟧;
- `tscs.dll⟧ SHA-256
  `47927353643C22DD8540E0475849E575D6C25A0307FBDD3074A6423D3BA906B8⟧;
- `TypeScriptCS.Core.dll⟧ SHA-256
  `EC6934D7EC76FCC3B7C631BFB67CACD1C4D2BAA55B1C89B85780D906037D95A7⟧;
- executable-directory manifest SHA-256
  `4D101E6E3250A11C6C43AA316840C508F3786DB73DDB856B917FBC40D6DC4C23⟧.

Temporary diagnostic-trace builds (under `candidates/final-r2/⟧ and trace labels) were
used only to locate the Vue fallback and are **rejected as evidence**; the accepted clean
rerun has stderr empty and the hash above. Targeted xUnit, each wrapped by the cross-process
build permit:

- `ConditionalVarianceFallbackCycleRegressionTests⟧: **2/2 passed**, TRX
  `artifacts/jan/coBFinal/test-results/conditional-variance-cycle-clean.trx⟧
  (4,651 bytes, SHA-256
  `C3C34C107EF2895F861C7CB92605C589DCFC1E6A9BF2D4D8FEB0A79962EC2132⟧).
- `ConditionalNoSpinRegressionTests⟧: **5/5 passed**, TRX
  `artifacts/jan/coBFinal/test-results/conditional-nospin-clean.trx⟧
  (8,704 bytes, SHA-256
  `BAC0632675B8590B460E2E771A66472106D40E179B379C3C3BA86B801F7F9FE6⟧).
- Core adjacent cohort: **928/928 passed**, TRX
  `artifacts/jan/coBFinal/test-results/core-adjacent-clean.trx⟧
  (1,344,562 bytes, SHA-256
  `A18C53D56CCABF8D2FC9558C96EA27429CF7026DCE114C9840E7AC8C6CC749B5⟧).

Bounded executable probes with the strict-start harness (100 s Vue / 15 s reduced;
1,024 MiB process / 2,048 MiB Job; 256 KiB per-stream capture):

- **Vue:** final-clean exit 2, 5,874 stdout bytes, **17** diagnostics, empty stderr,
  no timeout/memory/truncation, raw stdout SHA-256
  `93065E18D44CBC97FE796E1EFD83D01FC6FF891DAD716AA6A32EE26177ABC4B5⟧, identical
  to a4 baseline; fixed Go exit 0 with empty stdout/stderr.
- **Old blind target** `conditionaltypedoesntspinforever-0a30a6a0⟧: final-clean
  12 diagnostics, zero TS2589, normalized SHA-256
  `2F4896DD93D118BA5220227D90DC59B3AC3359B50CED0010290EA38F6EA9995C⟧, matching Go;
  a4 had 14 diagnostics including five TS2589.
- **Four real replays** (no-spin, same-key loop, aliased keyof both directions,
  Object.keys): final-clean normalized outputs match Go for all four; the loop retains
  one TS2589 and no-spin/keyof become clean, while a4 has the old false TS2589/TS2352
  residuals and Object.keys wording difference.

## Variant matrix and residual boundaries

All matrix probes were rerun with the strict-start harness. Results (Go / a4 /
final-clean) are in `artifacts/jan/coBFinal/reports/verification-summary.json⟧:

- **Alias positive/negative:** alias no-spin is clean final and Go (a4 false TS2589);
  alias loop retains one TS2589 in Go/a4/final; true branch selects {} cleanly in all;
  false branch with a genuinely recursive alias retains the Go TS2589.
- **Display/source name and order:** conditional alias mismatch matches Go/a4/final;
  merged-library `Object.keys⟧ later-group wording matches Go (a4 differs); user
  overload declaration order remains clean in all.
- **Old boundary, recorded only:** Go and final agree on every matrix case except
  `m09-display-alias-name⟧ (`Box<string>⟧ to `Box<number>⟧). Go omits the
  intermediate line "Types of property 'value' are incompatible.", while a4 and final
  both include it (a4 and final normalized SHA-256 both
  `37DD15F662AE...⟧). This is pre-existing at a4 and outside the b7/cycle-guard delta;
  no code was changed for it.
- **Rejected probe input:** the first m03/m04 draft named a local alias `Pick⟧, colliding
  with the bundled library generic; Go emitted TS2300/TS2314 while the candidate did not.
  This was rejected as an invalid focus probe (not a new b7 regression), renamed
  `Choose⟧, and rerun; original rejected probe outputs were preserved under
  `artifacts/jan/coBFinal/probes/matrix-m03-*⟧ and `matrix-m04-*⟧ recursion/version
  labels were never reused.

Consolidated evidence: `artifacts/jan/coBFinal/reports/verification-summary.json⟧,
SHA-256
`7CDCAD31CF4FB4741D72A8F73CC4D4A5D124EB7142348309209FB0A3C265404D⟧.

## Limits

This closes the strict-start evidence defect and the dedicated cycle-guard test coverage
gap. It does not establish new full blind105/official949/R6/TypeNeg totals, Hono full
replays, AOT, or performance claims; those remain outside the authorized focused scope.
