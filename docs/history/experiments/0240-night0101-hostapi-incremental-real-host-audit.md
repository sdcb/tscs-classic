# Experiment 0240: night0101 hostApi real-process incremental watch/LSP audit

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0232; it is assigned anchor Experiment 0240 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `hostApi`.
- Status: **Accepted independent host-validation record (no product change).** Based on a3
  product HEAD `9d9aff546b440d421dc0b1c5550eddfc64a4067a`. Only ignored evidence under
  `artifacts/night/hostApi/` and this history record/index row were written. The tracked
  worktree was clean before and after. No product, test, configuration, or version change
  was made; no push, release, tag, deployment, network access, r6, full xUnit run, or
  performance claim was made.
- Provenance: pinned `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed main-tree `tsgo.exe` 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. The Go checkout
  was clean and read-only. CLI and LSP were restored from the local SDK NuGet cache and built
  offline and serially with `-m:1 -nr:false`, shared compilation/build servers disabled, and
  `NuGetAudit=false`: managed `tscs.dll` 45,568 B `005B86A0...D3752C`, `tscs-lsp.dll`
  118,272 B `AD4AB630...59C078`; the CLI reports `Version 0.5.0`. Full hashes, commands,
  and status are in `provenance/provenance.json` and `build/metadata.json`.

## Evidence layout and method

- `inputs/`: immutable generation snapshots. `baselines/`: Go-cold and tscs-cold raw
  stdout/stderr bytes, decoded text, exit codes, and parsed diagnostics per generation.
  `outputs/watch-r2/`: accepted real CLI watch workspaces, raw stdout/stderr, and summaries.
  `outputs/lsp/`: accepted real stdio LSP workspaces, transcripts, stderr telemetry, and
  summaries. `targeted-tests/`: five-Fact TRX and logs. `summary.json`: consolidated checks.
- Cold command for every snapshot was `--noEmit -p tsconfig.json` from the snapshot itself,
  using the fixed `tsgo.exe` and the freshly built `tscs.exe`. There were **30 executed
  generation pairs, 60 cold invocations, 0 skips**. All 30 exits, stderr-empty states, parsed
  diagnostics, and LF-normalized stdout pairs matched. Raw stdout bytes matched **20/30**
  pairs: all 20 clean pairs were empty; all 10 diagnostic-bearing pairs differed only by
  tscs CRLF versus Go LF and matched exactly after newline normalization. No cold input tree
  changed.
- CLI watch used the real command `tscs --watch --noEmit --incremental-local -p tsconfig.json`
  in copied warm workspaces, changed one source file on disk per generation, captured each
  snapshot header/diagnostic block, and stopped with `CTRL_BREAK_EVENT`.
- LSP used the real `tscs-lsp --incremental-local` process over Content-Length stdio JSON-RPC,
  `didOpen`/whole-document `didChange`, published diagnostics, stderr `incremental:`
  telemetry, then `shutdown` and `exit`.

## Real-host results

- **watch-core (5 generations, 4248ff5 watch sequence).** Baseline was 5 checked/0 skipped.
  Stable body edit checked 1/skipped 4; exported value type break checked 2/skipped 3 and
  published `src/stable/consumer.ts(2,47) TS2345`; value recovery checked 2/skipped 3 and
  returned clean; the final stable body edit checked 1/skipped 4. Generations 2-5 all reported
  `decision=Incremental, observed=true, localReuseApplied=true, fallbacks=none` (entries
  1, 2, 2, 1 respectively).
- **narrow-scope (8 generations, API/consumer fixture).** Unreferenced export signature
  change and its body error/revert each checked only `src/api.ts` (checked 1/skipped 3,
  `localReuseApplied=true`), exposing `src/api.ts(1,49) TS2322` while broken and clean on
  recovery. Direct referenced API break/recovery checked 2/skipped 2 and produced/recovered
  `src/consumer.ts(2,14) TS2322`. A private consumer-only variable error with unchanged
  exported signatures checked 1/skipped 3 and produced `src/consumer.ts(2,7) TS2322`; its
  recovery cleared the error. Every generation was `Incremental` with `observed=true` and
  `localReuseApplied=true`.
- **reexport-fallback (3 generations).** Changing `api.ts` behind the inferred alias and
  explicit re-export took `decision=FullRebuild, checked=7, skipped=0,
  localReuseApplied=false` with all 7 entries observed. It reported both
  `src/top-reexport.ts(2,14) TS2322` and `src/top-value.ts(2,14) TS2322`; restoring the API
  returned clean under the same conservative full scope. This matches the conservative
  fallback contract.
- **lsp-core (6 generations, 4248ff5 LSP sequence).** Baseline 5/0; local body edit 1/4;
  value break 2/3 with `src/stable/consumer.ts(2,38) TS2345`; consumer edit 1/4 and clean;
  value revert 2/3 with `src/stable/consumer.ts(2,14) TS2322`; consumer recovery 1/4 and
  clean. Each generation emitted exactly one stderr telemetry line and every post-baseline
  line had `decision=Incremental, observed=true, localReuseApplied=true`.
- **lsp narrow-scope and reexport-fallback.** The same 8- and 3-generation fixtures were sent
  as LSP overlays. They reproduced the CLI decisions, checked/skipped/entries counts,
  `localReuseApplied`, and diagnostics exactly at every generation; each generation emitted
  exactly one telemetry line.
- **Supplementary api-scope fallback.** A richer fixture containing `String(...)` in a
  downstream API conservatively returned `FullRebuild, checked=4, localReuseApplied=false,
  fallbacks=LoadedLibraryClosureChanged:1` for the three unreferenced-export edits. Its later
  direct API and private-consumer edits still narrowed to 2/2 and 1/3 with
  `localReuseApplied=true`. This is a valid fail-closed boundary, not a failed narrow case;
  `narrow-scope` is the fixture that exercises the intended narrow reuse path.
- **Parity and exit hygiene.** Every accepted warm generation matched both Go-cold and
  tscs-cold diagnostics (path, 1-based line/column, severity, code, message). All seven
  accepted processes exited 0: four watch sessions printed their exact stopped marker with
  `stderr` empty, three LSP sessions completed `shutdown`/`exit` with no non-telemetry
  stderr or `Compilation failed`. No PID remained alive, no extra workspace file appeared,
  and workspace contents were byte-equal to the final watch inputs or unchanged LSP initial
  inputs; no JS or `.tsbuildinfo` residue was observed.

## Audit of the four expectations in 4248ff5

- `git show 4248ff5` changes only two test files and replaces exactly four
  `localReuseApplied=false` assertions with `true`: two watch snapshots (export-type error
  and recovery) and two LSP generations (export break and revert to number). No product code
  changed in that commit. Its full diff is preserved at
  `artifacts/night/hostApi/provenance/commit-4248ff5.diff`.
- In current code, `IncrementalSemanticSession` sets `localReuseApplied` from
  `localReuse is not null`, not merely from mode enablement. The accepted bounded API-change
  scope makes that candidate non-null for these direct-export edits, narrowing to 2 checked
  modules and reusing the other 3. Both hosts independently reported `checked=2, skipped=3,
  entries=2, observed=true, localReuseApplied=true` while publishing the exact cold
  diagnostic and then clearing it on recovery. Re-export rejection instead produced
  `FullRebuild`/`false`. Therefore **all four expectations are reasonable** and reflect real
  applied reuse.
- Targeted xUnit filter (five Facts only, no full suite): **5/5 passed, 0 failed, 0 skipped**.
  It covered both 4248ff5 host tests plus unreferenced/direct API scope, stable export
  implementation, and inferred/re-export conservative fallback. Evidence:
  `targeted-tests/summary.json` and its TRX.

## Rejected attempt, references, and remaining boundaries

- Rejected harness `watch-r1` used buffered pipe reads and failed to observe snapshot 1
  before its timeout; the exception path terminated the child during cleanup. It is excluded
  from every product total and preserved under `outputs/watch/rejected-r1.md` plus its
  untouched partial workspace. Accepted evidence is the separate `watch-r2` run.
- Read-only references: the present `day11` tree contains host-smoke scripts/runs (used to
  confirm the offline single-node invocation pattern), `scopePatchD/runs/g1` still records
  922 direct-Go artifacts all matching, and `scope-audit-v2` exists. The specifically named
  `day11/门禁` subdirectory was absent in the present read-only layout, so no claim depends
  on it. None of these reference trees was modified.
- Remaining observability notes: re-export fallback is visible through
  `FullRebuild`/`localReuseApplied=false`/checked scope, while `fallbacks=none` and
  `planFallbacks=none` do not name the rejection cause. Also, an unreferenced export edit is
  not guaranteed narrow reuse when active loaded-library closure changes
  (`LoadedLibraryClosureChanged`); fail-closed full rebuilding is correct and was observed in
  the supplementary fixture.
- No performance inference is made. r6 check/emit, the 922-byte comparison, the full 4,624
  test suite, and the supplied frozen-corpus baselines were not rerun in this round: r6 was
  explicitly exempted and this record validates only the exercised host paths.
