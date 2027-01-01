# Experiment 0277: day0101 incFinal host re-export revalidation and variant matrix

> Integration provenance (2027-01-01): migrated from the `j03-inc` uncommitted final series; originally Experiment 0250 on that branch, renumbered to 0277. Combined integration is Experiment 0282.

- Date: 2027-01-01 (Asia/Shanghai), branch holiday/j03-inc, HEAD 8500b3e021f7e068ec5b1127d7c3413a3f1f6fd8.
- Status: **Accepted uncommitted follow-up to 0276** after independent review HOLD.
  Experiment 0276 is retained unchanged; this record adds real host evidence, a
  permanent positive/negative matrix, and explicit old-boundary observations.
- No product source change was needed in incFinal:
  IncrementalApiChangeScope.cs SHA-256 remains
  184D54C96C4FB68B53C99280A915BFBBC470DE15F137FE42ED78293031264350. Only permanent
  targeted tests, evidence, and history were supplemented. No commit, push, tag,
  version/config change, AOT, full xUnit, corpus rerun, or performance claim.

## Review gap and actual reproduction

- The review found no new semantic regression but held INC-REEXPORT because 0276 had
  not run real tscs-watch --incremental-local and tscs-lsp --incremental-local and did
  not separately cover import attributes, unresolved edges, dynamic imports, or
  generated-library variants.
- Fixture inputs were isolated under artifacts/jan/incFinal/inputs/pure-explicit-chain:
  six project modules (api, explicit alias barrel, explicit mid barrel, terminal leaf,
  hashed-alias direct consumer, unrelated stable-name consumer) over five generations:
  baseline, coerce signature break, restore, stable signature break, restore.
- Fixed provenance was hash-checked in the runner: Go oracle 28FF1FEF62635E80...36E5;
  frozen 0.6.0 CLI FE7002D0753E420C...0431DC02; read-only old host checkpoint LSP
  62E9A162FE3F5129...; candidate CLI BF01AF5144185266...E00C7D; candidate LSP
  2C02C599EF62CF31...6620.
- Cold reproduction: Go, frozen baseline CLI, and candidate CLI all match per generation
  on exit code, diagnostics, and LF-normalized stdout (g0/g2/g4 clean exit 0; g1 two
  TS2322; g3 one TS2322). Raw stdout differs only by newline style on diagnostic
  generations; no skipped cases are involved in this custom fixture.
- Real watch reproduction: frozen baseline reports Baseline then four FullRebuild
  snapshots with checked=6, skipped=0, localReuseApplied=false. Candidate reports
  Baseline then Incremental 5/1, 5/1, 3/3, 3/3 checked/skipped with
  localReuseApplied=true, fallbacks=none, planFallbacks=none, entries equal to checked,
  clean exit, empty stderr, and final workspace equal to input.
- Real stdio LSP reproduction: baseline reports the same four FullRebuild 6/0 snapshots;
  candidate reports the same four Incremental 5/1, 5/1, 3/3, 3/3 snapshots with
  localReuseApplied=true, clean shutdown exit 0, no non-telemetry stderr, initial
  workspace unchanged, and normalized open-file diagnostics matching Go and fresh
  candidate cold compilation on every generation.
- Runner checks: 29/29 passed in artifacts/jan/incFinal/candidate-r2/host-repro-summary.json
  (SHA-256 DD1C4219DC370555645E101F33A5B84E7F3258D6F90DA1FF4A0DF209D8A2FB60).
  Baseline and candidate outputs are isolated under baselines-r2/ and candidate-r2/.

## Permanent positive and negative matrix

- SemanticIncrementalLocalReuseTests additions:
  - Explicit re-export order/display/alias Theory: renamed mixed-case source display
    paths and subdirectories; reordered export declarations/specifier aliases; shorthand
    export plus separate alias declarations. Each asserts exact checked/skipped,
    observer/checker entries, no fallback, break/restore diagnostics, and cold parity.
  - Counterexample Theory additions: import attributes; unresolved re-export edge;
    dynamic import. Import attributes remain conservative full rebuild. Unresolved and
    dynamic edges are already rejected at incremental session eligibility before local
    reuse; permanent assertions now pin baseline-ineligible, SessionIneligible fallback,
    checked=4/skipped=0, localReuseApplied=false, and cold parity.
- Final targeted verification:
  - Offline single-node Release build with -m:1 -nr:false, shared compilation off:
    0 warnings, 0 errors.
  - LocalReuse class: 53/53 passed, 0 failed, 0 skipped (was 47/47 in 0276; six new
    theory cases).
  - Four-class incremental cohort (LocalReuse, Session, DependencyPlan, JoinedB):
    109/109 passed, 0 failed, 0 skipped. TRX SHA-256
    D86FDB9858A9B6189C84EB8A66675B6FE77089D5FA52D728EEDB4B05B1B86F4F.
  - Existing bundled-generated-library closure test remains passing inside both counts.

## Rejected attempts and retained old boundaries

- Rejected the hypothesis that explicit re-export propagation itself caused a new
  regression: both real hosts moved exactly from the old FullRebuild boundary to the
  expected narrow Incremental sets, with cold parity.
- Rejected r1 host harness invocation that passed --watch to the standalone
  tools/Watch executable (unrecognized argument before snapshot 1). Its preserved
  artifacts under artifacts/jan/incFinal/baselines and candidate are harness evidence
  only; r2 uses the CLI tscs.exe --watch entry point and passed all checks.
- The synthetic generated-library variant using a missing triple-slash reference path
  hits a pre-existing baseline construction InvalidOperationException
  (Snapshot file metadata missing for tsconfig.json::reference-directives) inside
  unchanged IncrementalSemanticSession.BuildDiagnosticCache, before any api edit or
  planner call. It was removed from the passing permanent Theory and recorded as an
  out-of-scope old boundary; no speculative fix was made.
- No source changes were made for speculative refactors. Remaining unverified areas are
  full xUnit, AOT, frozen corpus counts, and performance; frozen v0.6.0 counts remain
  untouched reference facts.

## Evidence map

- artifacts/jan/incFinal/README.md
- artifacts/jan/incFinal/inputs/pure-explicit-chain/g0..g4
- artifacts/jan/incFinal/baselines-r2 and candidate-r2 (host, cold, diagnostics)
- artifacts/jan/incFinal/candidate-r2/host-repro-summary.json and candidate/manifest.md
- artifacts/jan/incFinal/candidate/tests/local-cohort.trx
- artifacts/jan/incFinal/baselines/generated-library-old-boundary.md
