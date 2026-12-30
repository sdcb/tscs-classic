# Experiment 0139: night13 deltaEdge — third-party AsyncLocal callback ordering counterexample and 0138 HOLD

- **Night13 migration:** docs-only HOLD/rejection record renumbered from 0130 to 0139; source references below to 0129/0130 mean migrated Experiments 0138/0139; the saved ThreadStatic mirror patch is evidence only and must never be integrated; source artifacts remain read-only under `../n31-cliDelta/artifacts/night/deltaEdge/`; combined gate is Experiment 0141.
Date: 2026-12-31 (Asia/Shanghai)

- Worktree: `C:\Users\sdfly\tscs-workspaces\n31-cliDelta` on `night/n31-cliDelta`,
  starting HEAD `d83e061`. Fixed oracle unchanged and verified read-only: Go
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and main-tree `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Status: **HOLD confirmed counterexample.** The 0129 `ThreadStatic` mirror candidate is
  withdrawn. Product and test changes were reverted with `apply_patch`; the saved patch is
  retained only as evidence. No repair was attempted after confirmation.
- No subagent, cross-thread message, goal, network, commit, push, release, version, deployment,
  cleanup, deletion, old-evidence rewrite or full xUnit run occurred.

## Counterexample

Probe `artifacts/night/deltaEdge/scripts/AsyncLocalOrderingProbe` registers a third-party
`AsyncLocal<int>` with a value-changed callback **before** `CompilationFileSystem` is initialized,
assigns it non-null value `1`, then creates two captured contexts:

- context A: third-party value `10`, `CompilationFileSystem` state with virtual `fsA` and a
  non-canceled token;
- context B: third-party value `20`, state with virtual `fsB`; in the canceled scenario B's token
  is canceled, while in the non-canceled scenario both tokens are non-canceled;
- base context: third-party value `30`, no compilation ambient state (physical filesystem).

Nested `ExecutionContext.Run` calls switch the same thread through
`base -> A -> B -> A -> B -> A -> base` (six transitions). The third-party callback records
`CompilationFileSystem.Current` (authoritative `AsyncLocal` read), `CompilationFileSystem.CancellationToken`,
`CompilationFileSystem.CheckCancellation`, and `CompilationFileSystem.FileExists` (the candidate's
mirror reads). Every observation is inside `try/catch` for `OperationCanceledException` and general
exceptions; no exception escapes the callback, avoiding `FailFast`. Virtual filesystem hits are
identified by per-instance counters and raw calls are retained.

The runtime invokes the earlier-registered third-party callback before the candidate's `State`
change handler updates `t_currentState`. Thus `Current` observes the target context while
`FileExists` and `CheckCancellation` observe the previous context's mirror.

| Scenario | Parent (no mirror) divergence | Candidate (mirror) divergence | Parent JSON SHA-256 | Candidate JSON SHA-256 |
| --- | --- | --- | --- | --- |
| `noncanceled` | `false`; FS/cancel/file-cancel mismatches `0/0/0` | `true`; **6/0/0** | `9DD395FCF948D315AE6706470095C7A384481BEC6069D04A749B822A06921FF6` | `6DE147FF98DE496131D4F6CD78A4846BA23BABCC82E082DAA740757070FD33C0` |
| `canceled` | `false`; `0/0/0` | `true`; **4/4/4** | `B301EC2D22B6F58CD78DB8AB0CA5E685EE02AF00E345ED7AAC600BA9E3C82DB6` | `8F5910760B6416EC5BD1C245E0DD2995FBF68B1F5A5E6D0E4C121CA3BF0D4722` |

Parent and candidate each ran in four fresh processes per scenario; every process produced the
same JSON SHA-256. A final parent rebuild after restoring source produced the same hashes again.

Representative non-canceled candidate callbacks:

| Transition | `Current` / authoritative token | `FileExists` accessed | Match |
| --- | --- | --- | --- |
| base → A (`30→10`) | `A` / not canceled | physical/none (mirror still null) | no |
| A → B (`10→20`) | `B` / not canceled | **A** (stale virtual filesystem) | no |
| B → A (`20→10`) | `A` / not canceled | **B** | no |
| A → B (`10→20`) | `B` / not canceled | **A** | no |
| B → A (`20→10`) | `A` / not canceled | **B** | no |
| A → base (`10→30`) | physical/none / not canceled | **A** | no |

In the canceled scenario, `B` transitions had authoritative `B` canceled while the stale `A`
mirror made `CheckCancellation` return and `FileExists` access `fsA` as `True`; reverse transitions
had authoritative `A` non-canceled while stale `B` mirror made both checks report `Canceled`.
The parent produced no mismatches in either scenario because both public accessors read the same
authoritative `AsyncLocal` value.

## HOLD actions and evidence

- Candidate product/test patch saved before revert:
  `artifacts/night/deltaEdge/hold/candidate-product-test.patch` 8,074 B SHA-256
  `0F8943235509A7939126F39798DAEE5EA7DD6155A5F74BFE896B822C5484DF02`.
- `src/TypeScriptCS.Core/Session/IFileSystem.cs` and
  `tests/TypeScriptCS.Tests/SessionBoundaryEdgeProbes.cs` are back at parent HEAD;
  `git diff --exit-code -- src tests` returned 0. Experiment 0129's candidate must not be
  integrated or treated as safe; its document and prior evidence are preserved unchanged as the
  historical candidate record.
- Final probe was rebuilt from restored parent source with offline single-node Release MSBuild
  (`-m:1 -nr:false -p:UseSharedCompilation=false`): 0 warnings / 0 errors. No full xUnit run and no
  timing or performance claim.
- Evidence index:
  - `artifacts/night/deltaEdge/evidence/summary.json` SHA-256
    `9919C10338BDB90D7804167CB140C03B9470A52BBD86FF02EE1DB59F125AA7D4`
  - Parent authoritative records: `baselines/parent-v2/{noncanceled,canceled}-run{0..3}.json`
    and final rebuild `baselines/parent-final/{noncanceled,canceled}.json`.
  - Candidate authoritative records: `outputs/candidate-v2/{noncanceled,canceled}-run{0..3}.json`.
  - Probe program SHA-256
    `EB61CDFA69979F14B61001C2668EA6E99A0FBE07CA36B53C187E308AAEBF233D`;
    input description SHA-256
    `7735A98C2B82CEA69645A73FDC1977A6582502D77A84497A0BE5E49FE8AC8BC1`.
  - The initial `baselines/parent/` and `outputs/candidate/` runs remain as instrument v1 raw
    records. The probe's v1 aggregate classifier compared raw `Physical` against normalized
    `Physical/None` for the parent base transition; v2 fixes only that probe aggregation and is
    authoritative. No candidate product behavior changed between v1 and v2.

## Remaining

The counterexample is sufficient to reject the `ThreadStatic` mirror under the required
third-party `AsyncLocal` callback contract; no further repair or retry was attempted. The
long-pair dawn3→night11 compile-regression signal remains separately unresolved and unmeasured here.
