# Experiment 0115: opt-in CLI watch `--noEmit` semantic-local diagnostics prototype

Date: 2026-12-31 (Asia/Shanghai), night 1231 / hostInc + hostIncB
- Night8 migration: **Accepted and integrated as `1479a13`.** Source evidence remains read-only under `../n31-hostInc/artifacts/night/{hostInc,hostIncB}/`; fresh night8 AOT re-run evidence is under `artifacts/night/night8/hostIncB/`; combined acceptance is Experiment 0117.

- Status: **Accepted review-fixed experimental candidate; integrated as `1479a13` (initial hostInc
  round was HOLDed; hostIncB review fix accepted).** The exact gate `tscs --watch --noEmit --incremental-local` runs the already validated
  `SemanticIncrementalSession` plus local-reuse planner in-process. hostIncB moved its validation
  before all early exits, added experimental help/documentation/usage, and re-ran AOT and smoke
  checks. This remains an explicit tscs experiment, not tsc `--incremental` compatibility and
  not a default CLI path. The tsc-compatible `--incremental` / `--tsBuildInfoFile` names remain
  unsupported (`TS5023`), and the experiment creates no `.tsbuildinfo` or emit output.
- Worktree: `n31-hostInc` on `night/n31-hostInc`, starting from clean HEAD
  `4cb98847206a8ec6112f151749fd00f9a6fe9e70` (CLI `--watch` and joinedB already merged).
- Pins: Go `C:/Users/sdfly/source/repos/typescript-go` at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- No network, subagent, cross-thread message, goal, cleanup/deletion of existing results,
  commit, push, release, version, deployment or formal performance claim.

## Review history

The independent review of the initial hostInc candidate reproduced a new parse-order regression:
`--incremental-local --version`, `--watch --incremental-local --version`,
`--incremental-local --help`, and `--watch --incremental-local --help` returned `0` on the
pre-review AOT because the gate ran after `--version`/`--help`. The same-environment baseline and
pinned Go returned `TS5023` with exit `1`. The initial `"all out-of-scope combinations rejected"`
claim was therefore incomplete and is superseded by the hostIncB fix below; the hostInc evidence
is preserved read-only.

## Contract boundary

TypeScript's `--incremental` is a persistent incremental-build option and is not the same contract
as in-memory semantic-diagnostic reuse. This experiment therefore does not reuse that name. It
exposes the existing experimental Watch/LSP switch `--incremental-local`, and only when all three
CLI conditions hold:

1. `--watch` is true;
2. `--noEmit` is explicitly true on the CLI;
3. `--incremental-local` is present.

Any occurrence of `--incremental-local` without all three conditions returns the pre-existing
`error TS5023: Unknown compiler option '--incremental-local'.` immediately after command-line
parsing, before project/source mix, `--composite`, `--version`, or `--help` early exits and
before Watch option validation. Flag order is irrelevant; when the gate passes, the existing
early-exit/conflict precedence remains. `--noEmit` is still merged into the project options
before semantic validation and across refresh/fallback.
The experimental path is diagnostics-only, uses one project, writes no emit and no persistent
build state, and leaves the ordinary CLI and default `tscs --watch` path untouched.

The oracle confirms the separate tsc contract: with `incremental: true`,
`tsBuildInfoFile: "custom.tsbuildinfo"`, and `noEmit: true` in `tsconfig.json`, pinned Go creates
`custom.tsbuildinfo` on an ordinary `--noEmit` run, while it rejects `--incremental-local`
(`TS5023`). tscs baseline and prototype both preserve the pre-existing tscs behavior for those
tsconfig keys (they do not create a build-info file). The prototype must not silently turn that
existing gap into a different incremental-build contract; formal promotion still requires a
separate explicit design for tsc `incremental`/`.tsbuildinfo` compatibility.

## Minimal implementation

- `src/TypeScriptCS.Core/Session/IncrementalSemanticSession.cs`: accepts an optional
  `applyCommandLine` callback and constructs its syntax/snapshot session with it. This keeps the
  CLI's `NoEmit=true` merge identical in baseline, incremental, and fallback snapshots.
- `tools/Watch/Program.cs`: allows the trusted project-option callback in the existing
  incremental Watch loop and forwards it to every `SemanticIncrementalSession` creation site.
- `tools/Watch/WatchIncremental.cs`: forwards the callback into the initial exception/cancel
  fallback `ProjectSnapshot` so a fallback cannot drop the CLI `--noEmit` override.
- `src/TypeScriptCS.Cli/Program.cs`: parses `--incremental-local`, validates the exact
  `--watch --noEmit` gate immediately after parsing (before early exits), delegates accepted
  combinations to the existing standalone Watch incremental loop, and advertises the mode in
  experimental help as `Experimental tscs mode` with `Requires --watch --noEmit; not tsc
  --incremental; no .tsbuildinfo`.
- `README.md` and `docs/developer-guide.md`: add clearly labeled review-stage experimental
  usage for the exact three-option combination, including fail-closed/no-emit/no-build-info
  limits and rejection precedence. Default watch and ordinary CLI behavior remain unchanged;
  all added documentation is explicitly labeled review-stage experimental.
- `tests/TypeScriptCS.Tests/CliWatchIntegrationTests.cs`: adds the exact-context guard checks,
  early-exit/order/explicit-boolean regressions, and real process coverage for local reuse,
  diagnostic error/recovery, file-create/delete full fallback and recovery, no-output/no-
  `.tsbuildinfo` assertions, and `NoEmit` merge coverage.

The implementation reuses the already validated `SemanticIncrementalSession`,
`WatchIncrementalRunner`, local-reuse planner, joinedB library-order guard, watcher, Ctrl+C
handler, and incremental fallback loop. No new diagnostic algorithm, persistent cache, or emit
path was added.

## Initial hostInc round (superseded by HOLD review)

This round established the main in-process path and 90-test cohort, but did not cover the
help/version early-exit bypass. Its artifact paths remain under `artifacts/night/hostInc/`.

All builds/tests were offline, directed, single-node (`-m:1 -nr:false`) against the local NuGet
cache; no full xUnit suite was run.

- Single-node Release test-project build: **0 warnings / 0 errors**.
- Targeted xUnit cohort: **90/90 passed**, TRX
  `artifacts/night/hostInc/outputs/trx/targeted-cohort.trx` SHA-256
  `643AFF1463CFB3AD592B0DF10A52F72D277507B998185502AE227AE09420BC23`:
  - CLI watch integration **7/7** (including the new semantic-local process Fact);
  - ordinary CLI regression `CliAud0065RegressionTests` **13/13** invocations;
  - real stdio LSP incremental diagnostics **9/9** and incremental text sync **4/4**;
  - standalone Watch incremental **6/6**, safe emit **11/11**, follow-up **7/7**,
    `HostSyntaxReuseTests` **6/6**;
  - selective-diagnostics core local reuse **26/26** and joinedB regression **1/1**.
- Same-environment Native AOT (Windows x64, offline NuGet source): local baseline
  **18,844,160 B**, SHA-256
  `080270519C4B3FA1D20DEC1AA4C64E1397109ABDAE51CB5D7D68F47040D18E79`; final prototype
  **19,565,568 B**, SHA-256
  `8D22ED43F5387DA9DC12ED1713F0E6D8F95A44A2F232AD60684539C7B1057E37`; delta
  **+721,408 B (+3.828%)**. Both are below **20,000,000 B**, and the delta is below the
  provisional **5%** experiment budget. The authoritative night5 `runs/r5b` AOT had the same
  **18,844,160 B** size (`084960DA…3E062D`); the local rebuild hash differs while preserving that
  size, so this report compares only same-layout size/hash metadata and makes no reproducibility
  or timing claim.
(Local AOT is under `artifacts/night/hostInc/outputs/publish-baseline/tscs.exe` and
`publish-candidate-final/tscs.exe`.)

### Real AOT behavior probes

- Experimental 6-snapshot Ctrl+C probe (`probe-candidate-final-experimental/`): baseline checked
  **4 / skipped 0**; stable export implementation edit checked **1 / skipped 3** with
  `localReuseApplied=true` and no fallback; an unrelated type error produced `TS2322` with
  `exit=2`; restore returned `exit=0`; adding a file fell back to `FullRebuild`
  (`PlannerFullRebuild:1`, `FileCreated:1`, `ModuleAdded:1`) and a later delete fell back again
  (`FileDeleted:1`, `ModuleRemoved:1`); final Ctrl+C returned **0** with
  `=== watch stopped snapshots=6 ===`, empty stderr, no `out/`, no `.tsbuildinfo`, no `TS5096`.
  Diagnostic text matched the default candidate.
- Default candidate vs baseline (`probe-candidate-final-default/` and
  `probe-baseline-default-final/`): both 6-snapshot runs printed byte-identical stdout SHA-256
  `2093D2E9BE61AC468B1E737BFE521D380685393E9AD7265DE2AA62BD84351D44`, identical diagnostics,
  exit codes, empty stderr, no output and no build-info file.
- Initial failing snapshot + Ctrl+C (`probe-candidate-final-experimental-initial-error/`):
  experimental, default candidate, and baseline all returned **2** with
  `=== watch stopped snapshots=1 ===`; default candidate/baseline stdout was byte-identical
  (`BA09DA303080C76907B3CEDAC31D6DC0370D9630DFC06B0EAAAF869C08337968`), and experimental
  diagnostics matched the default diagnostic text.
- Contract/path/conflict probe (`outputs/contract-probes-final/contract-probes.json`): a project
  path with spaces and a custom config file passed; candidate/baseline ordinary CLI was equal;
  `--help` was byte-identical and omitted `--incremental-local`; oracle created
  `custom.tsbuildinfo` while baseline/candidate/experimental did not; all out-of-scope and
  `--incremental`/`--tsBuildInfoFile` rejections in that probe stayed `TS5023`/`TS6370`, but the
  probe omitted help/version early exits (fixed and re-measured in hostIncB below).

## hostIncB review fix and verification

- Pre-fix AOT counterexamples were reproduced and frozen in
  `artifacts/night/hostIncB/outputs/arg-order-review-2/arg-order-probe.json`: the pre-review
  candidate returned `0` for the four help/version combinations above, while the baseline and
  pinned Go returned `TS5023`/exit `1`; the input project hashes were unchanged.
- Fix: `src/TypeScriptCS.Cli/Program.cs` validates the exact gate immediately after
  `CommandLineOptions.TryParse` and before project/source, composite, version, and help exits.
  Invalid flag positions/booleans/early exits now return `TS5023`; exact-combination
  `--version`/`--help` still follows normal early-exit behavior regardless of flag order.
  Default help gains exactly two experimental lines; normalized candidate help equals baseline
  help byte-for-byte.
- Targeted xUnit after the fix: **91/91 passed**, TRX
  `artifacts/night/hostIncB/outputs/trx/targeted-cohort-review.trx` SHA-256
  `1A730FABDB8870A711F8373F15B43309B4FDC7E27F1CA281C79B70067C6638D7`;
  `CliWatchIntegrationTests` is
  **8/8** (new gate/order/explicit-boolean Fact plus the process-local-reuse Fact), with the
  original LSP/CLI/Watch/core cohort unchanged.
- Full Watch smoke (`tools/Watch/test-watch-smoke.ps1`): **WATCH_SMOKE_PASS**, including
  modify/fix/create/delete/rename/config, recursion/guards, Ctrl+C and burst memory checks;
  log `artifacts/night/hostIncB/outputs/watch-smoke-review.log`. LSP full smoke also passed
  (`artifacts/night/hostIncB/outputs/lsp-smoke-review.log`).
- Same-environment Native AOT: baseline **18,844,160 B** (`08027051…D18E79`); pre-review
  candidate **19,565,568 B** (`8D22ED43…1057E37`); fixed candidate **19,566,080 B**, SHA-256
  `FD03816A58CAAE4947C162F3C1C7300742451109BCDA377EA5B60D00E1DCA67E`. Fixed delta vs baseline
  is **+721,920 B (+3.831%)**, and **+512 B** vs pre-review; still below the provisional 20 MB
  and 5% experiment budgets.
- Real AOT argument matrix (`arg-order-review-2/`): all 14 invalid/precedence cases return
  `TS5023`/exit `1` on candidate and baseline (Go also reports its own `TS6230` alongside
  `TS5023` for `--composite true` cases, in argument order); valid exact version/help orders,
  explicit `true`/repeated `--noEmit` cases, and `TS5042`/`TS6230`/`TS6370` post-gate cases pass.
- Real AOT rebuild probe (`rebuild-watch-review-2/`): editing extended `base.json`
  (`strict:false→true→false`) triggers `FullRebuild` + `TS7006` then clean recovery, keeps the
  CLI `--noEmit` override (`no TS5096`), and produces no stale diagnostics; nested file
  add/delete triggers `FullRebuild` with module count `3→2`; an existing `out/stale.ts` containing
  a deliberate TS2322 is excluded from the 2-module baseline, `out/` stays unchanged, and the
  run publishes exactly 5 snapshots with a 900 ms quiet tail (no self-loop), no `.tsbuildinfo`.
- Real AOT 6-snapshot, default, initial-error Ctrl+C, contract/path probes were re-run under
  `artifacts/night/hostIncB/outputs/`: default candidate/baseline stdout remains byte-identical
  (`2093D2E9…84351D44`), initial-error exit remains `2` and stdout byte-identical
  (`BA09DA30…837968`), experimental exit remains `0` after recovery and `2` on initial error.

## hostIncB evidence layout and retained failures

New independent evidence is under `artifacts/night/hostIncB/{inputs,baselines,outputs,scripts}`;
`baselines/` holds the untouched baseline and pre-review candidate binaries, `inputs/` holds
clean/rebuild/initial-error fixtures, and `outputs/` holds the fixed AOT and all raw logs.
Failed harness attempts (`arg-order-review/`, `rebuild-watch-review/`, `contract-probes-review/`)
are preserved rather than deleted. All original `artifacts/night/hostInc/` files remain untouched.

## Evidence layout and retained failures

Initial hostInc evidence is under `artifacts/night/hostInc/` with separated
`inputs/`, `baselines/`, `outputs/` and `scripts/`; see its `README.md` and `summary.json`.
The failed early probe attempt (`outputs/probe-candidate-experimental/`, caused by a fixture
module-count expectation typo in the probe harness) and the earlier candidate AOT build were
preserved rather than deleted. An accidental no-flag ordinary CLI invocation also left an `out/`
directory inside `inputs/minimal-watch/`; that directory was left untouched as provenance and a
fresh immutable `inputs/minimal-watch-clean/` fixture was used for all final probes.

## Remaining boundaries

- The experimental help, README and developer-guide usage are now review-stage documentation,
  not a merged/mainline promise. Promotion still needs separate review; default CLI behavior
  and formal tsc incremental compatibility are unchanged.
- tsc `incremental` / `tsBuildInfoFile` persistence remains outside tscs; the prototype keeps
  those CLI flags rejected and does not write build-info state. The pre-existing gap where
  tsconfig `incremental` keys are ignored is preserved and must be resolved separately before
  formal compatibility claims.
- Reuse stays fail-closed and narrow: config diagnostics, declaration/composite/emit-coupled or
  otherwise unsupported projects, global/type-directive surfaces, parse/recovery, file
  add/delete and other planner boundaries can fall back to a full rebuild; only one tsconfig
  project is supported and no emit or persistent cache is available.
- Windows x64 AOT was exercised; Linux/macOS AOT, full xUnit, formal performance sampling and
  release packaging were not run. This is a functional and size-budget result, not a performance
  claim.


