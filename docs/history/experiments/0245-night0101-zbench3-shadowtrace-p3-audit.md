# Experiment 0245: night0101 zBench3 dedicated-host Zod observation and shadowTrace P3 boundary audit

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0243; it is assigned anchor Experiment 0245 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `rcEvidence`.
- Status: **Documentation-only independent audit of read-only sibling evidence; descriptive
  observation PASS with `formalClaim=false`.** No product source, test, build, configuration,
  version, tag, release, deployment, or old evidence was changed, and no build or test was run
  by this audit. No performance claim is made.
- Evidence locations, read only and strictly limited to the two paths named by the task:
  sibling `p06-zBench/artifacts/night/zBench3/` (payload, frozen inputs, control records, raw
  invocations, result archive, and derived report kept separate) and sibling
  `p06-a4Ready/artifacts/night/shadowTrace/` (harness, inputs, build identities, baselines,
  per-generation outputs, audit matrix, and logs kept separate). This record only audits and
  indexes them. Earlier `zBench` and `zBench2` audits remain Experiments 0241 and 0242.
- Baseline context recorded by `zBench3` protocol (not rerun here): `30e7774` full gate with
  4,624 xUnit tests, blind105 **74/15/16** raw **81/89**, official949 **754/65/130** raw
  **819/819**, TypeNeg **49/60**, and 922/922 direct-Go R6 artifacts. The wave baseline context
  also supplies R6 Vue **33**, Hono **39**, and zero for the other two R6 projects.
- Fixed Go provenance: pinned commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and `tsgo.exe`, 29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## zBench3 evidence integrity and independent recomputation

- The unpacked payload `pack-build-r1/payload/` matches `manifest.json`: **187/187** listed
  files, 71,291,531 B total, and `p06-zBench3-payload.zip` is 26,013,720 B with SHA-256
  `E48AF96DEE5140FF73AC7B7662525BC58EA2AC7C5A5267EA070EC6FFAE573DF3`. The zip has 188
  entries: the 187 listed files plus `manifest.json`. Every listed size and SHA-256 matches both
  the unpacked file and zip member. The manifest hash
  `37FCCFB2474253F777407300205AD94E3CA5AEDD79AE104A73EF198B3C1946A9` matches the pack
  summary, and the protocol hash
  `9E9D1F62456DFB6B41D2BAFBC11A3099A4C790DE73175B76CC934F7A200A524A` matches the
  preregistration record.
- The result archive `remote-results/p06-zBench3-results.zip` is 195,490 B with SHA-256
  `8444DF7F76C9B5B3275CBB41FA1EFC1ACBCAD2D5F68737BE934BA6A1078F62CD`. It has **358**
  entries: the 357 files in `results-manifest.json` plus the manifest itself. Independent
  recomputation found **357/357** archive members and **357/357** extracted files matching every
  manifest size and SHA-256; the extracted manifest hash
  `BCAA4CDE9F0217A62D9F6AFB0BFA9E848B72C72E020E974A05E4ECD90372F3D2` matches
  `remote-finalize.json`.
- Extracted evidence contains **66** `result.json` files and **264** raw/LF-normalized
  stdout/stderr text files. The 66 unique execution slots are exactly 18 warmups plus 48
  measured invocations (two inputs x 11 rounds x three arms), with no skip records. Recomputing
  every text file hash, normalizing CRLF/CR to LF, and re-deriving recorded raw/LF hashes found
  zero discrepancies in tool identity, input snapshots, exit code, diagnostics, stderr, raw or
  normalized stdout hash, resource limits, Job attachment, or peak fields.
- All **66/66** executed invocations exited **2** with **2** diagnostics and empty stderr.
  Every before/after input snapshot was identical. Every invocation attached to the Job with
  both 1,536 MiB limits active and a 40 s timeout; timeouts, memory-limit flags, retries, and
  peak-query errors were all zero. Worker exit was 0 after **506,811.074 ms** (506.811 s).
- Excluding skips (there are none), LF-normalized stdout was exact to fixed Go for **66/66**
  executed invocations: candidate **22/22**, baseline **22/22**, and Go **22/22**. Candidate and
  baseline raw stdout used CRLF, SHA-256
  `9856587D2119D96574B1862E9E10160A881DEEE233CCB71E839C11B3EA651F02`, while Go raw stdout
  used LF, SHA-256
  `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66`. Raw candidate-vs-Go
  stdout exact was therefore **0/22** (baseline also `0/22`), while LF-normalized candidate-vs-Go
  was **22/22** (baseline also `22/22`). The preregistered gate required LF-normalized equality
  and treated raw stdout exactness as optional, so this does not contradict PASS.

## Exact zBench3 build identities

| Arm | Source identity | Native AOT bytes | SHA-256 |
| --- | --- | ---: | --- |
| baseline | commit `30e7774afaab44d46b64dcc9c80e2310b5642513` | 19,961,856 | `4B534F077424106CA4EBB751A8467ADF56D5EEC20A5120AA4CAA5CDED10BC0C2` |
| a5Prep preflight candidate (non-release) | HEAD `490d8abf7b9af4d235575e1c32c1845279243611` plus 9 uncommitted Core files; `src` diff SHA-256 `3875590525384F8D88BBDE3994BCD30E4EE65BBEA1C2293BC7DEA8C453C6DDE9` | 20,044,800 | `19D9DFA954ECA728334D27ABE1F47B76BEEAD2189B255F0DD1EA4A8FB2193E2A` |
| fixed Go | commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a` | 29,468,672 | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` |

The three executable hashes and sizes were recomputed from `pack-build-r1/payload/tool/` and
matched all 66 raw result records. The a5Prep candidate is explicitly an **unmerged preflight
AOT diagnostic binary, not a release binary**, and has status
`unmerged-preflight-diagnostic-only`. Its protocol `sourceStatus` has 15 rows: the 9 dirty
Core files covered by the `src` diff plus one modified and five untracked test files. The
protocol `sourceFiles` table binds these 9 Core files:

| Core source file | Bytes | Recorded SHA-256 |
| --- | ---: | --- |
| `BundledLibraryLoader.cs` | 78,788 | `041B227E02BEE38EA5EF058F53C6E7D9DE8DEA90E7CE40F00F8FF6E0BE610CEF` |
| `Checker.Classes.cs` | 501,165 | `7733C0390A4D58222C8174CCF8C8F2B6CA970C584515E65B8CBDA9F8434C941B` |
| `Checker.cs` | 1,600,435 | `ECF3B41403EC778B2E7A8976EF6B34683E13A9567BB496B9E4172637A5E09579` |
| `Checker.Flow.cs` | 434,584 | `80316641A2E25334A6FEBF992786F6152B624E25267F5AC7E16EFB43CA8CF032` |
| `Checker.Helpers.cs` | 607,891 | `366FD564DE68CE5CCA1436E9DCAAF8F319B95BA2A4A41CFC1791DC29A1BB5EFB` |
| `DeferredTypes.cs` | 175,515 | `A373F4961AD57D49D04FB73C855DC179CCB3492A8E54AE72A7F6E34647A97EB8` |
| `Symbols.cs` | 122,621 | `A1323954AA832C4C9F86A6F37FCEDFEEC23E9DDCED3192C7A74D063A4FEA510A` |
| `TsType.cs` | 851,271 | `DE4294B0AF73E11BE0380FA5133695353FFD353DB7FAF3524184F63A715B2856` |
| `TypeResolver.cs` | 924,162 | `763F5E7ED2A73B04EBABB96BC7AF12B35B3D163EB860590358693C78C391C11C` |

The protocol and `report-data.json` consistently record the original sibling a5Prep record as
local Experiment 0232, record SHA-256
`DEFB6C46B5CC0D3F62B4688D30A64AEFC5B97C887C34D742AE0CF01C4C64FD0A`, and source snapshot
SHA-256 `C8873165D419CF568EE05C0152D0CE7FE538C0495FD1A58A6C9A8CF503D5B42E`; that record
was migrated into the anchor tree as Experiment 0233. These source/record values are recorded
bindings inside `zBench3`; this audit did not read outside the two authorized evidence paths
to re-hash their originals.

## Frozen inputs, protocol, noise, and retention

| Input | Files | Bytes | Aggregate digest | Invocations |
| --- | ---: | ---: | --- | ---: |
| `v4-classic-outer` | 90 | 856,776 | `987E48CD29A3E3ABEC6FE32D3DCDD4E9F14184577BF168A72587DB516D639516` | 33 |
| `classic-plus-coerce-types-only` | 91 | 857,134 | `8A1B420E74885B4BF83BF6643522D20F0F65C2B83C53354C917E9CED69F978F7` | 33 |

- The round ran on the dedicated AMD Ryzen 9 5950X host (32 logical processors, Windows NT
  10.0.26100, pwsh 7.6.11), with one serial Worker, no parallel load, and no retries. The two
  frozen inputs reuse the 3-warmup + 8-measured paired protocol with rotated three-arm order.
- Preregistration at `2026-12-31T20:32:35.9583421Z` preceded the first captured result at
  `2026-12-31T20:32:53.6275062Z`; the last result was at `2026-12-31T20:41:04.0881165Z`.
  Quiet-gate threshold was 20% over three samples: maximum CPU was 6% pre-launch, 10% across
  all 16 measured-round checkpoints, 9% post-exit, and 8% at the separate final check; target
  process count was 0 at every checkpoint.
- `remote-postcheck.json` records parent entries **110 -> 111**, with no missing original
  entries and only `p06-zBench3` added; residual target processes were 0. It records the old
  zBench and zBench2 archives unchanged at
  `DC11D07ED9CFAB4C5589E833A90AA79FE9E890E02D96E5910200F3121660571E` and
  `7B416FADBBBB4899034E926C3B21AA1D5F948A3202E279F73738D515E12EF8DE`.

## Descriptive elapsed-time and peak-memory observations

These are descriptive p50 (min-max) values from eight measured rounds per arm on one dedicated
host and two frozen inputs, not a performance or statistical-significance conclusion.

| Input | Arm | Elapsed p50 ms (min-max) | Process peak p50 MiB (min-max) | Job peak p50 MiB (min-max) |
| --- | --- | ---: | ---: | ---: |
| `v4-classic-outer` | `30e7774` AOT | 10123.559 (9940.980-10473.498) | 1148.166 (1146.004-1152.938) | 1149.307 (1147.145-1154.082) |
| `v4-classic-outer` | a5Prep preflight AOT (non-release) | 8851.452 (8754.341-8997.983) | 824.889 (822.723-826.434) | 826.029 (823.855-827.582) |
| `v4-classic-outer` | fixed Go | 250.224 (238.605-275.844) | 161.967 (158.910-162.801) | 163.119 (160.062-163.945) |
| `classic-plus-coerce-types-only` | `30e7774` AOT | 9675.912 (9575.762-9876.281) | 1108.193 (1106.141-1111.109) | 1109.332 (1107.281-1112.246) |
| `classic-plus-coerce-types-only` | a5Prep preflight AOT (non-release) | 8723.894 (8567.314-9157.679) | 791.900 (791.605-795.598) | 793.045 (792.746-796.730) |
| `classic-plus-coerce-types-only` | fixed Go | 225.368 (209.996-242.561) | 164.279 (160.801-166.266) | 165.426 (161.941-167.414) |

| Input | Candidate-baseline p50 ms [min, max] | Candidate/baseline p50 (range) | neg/zero/pos | Candidate-Go p50 ms | Baseline-Go p50 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| `v4-classic-outer` | -1307.6315 [-1712.702, -959.129] | 0.871016 (0.836473-0.903674) | 8/0/0 | 8609.278 | 9870.726 |
| `classic-plus-coerce-types-only` | -966.0155 [-1164.174, -525.029] | 0.900423 (0.882124-0.945777) | 8/0/0 | 8494.0495 | 9458.602 |

The signs describe only candidate-minus-baseline within these eight ordered pairs. The values
do not establish speed, significance, cross-version ordering, release readiness, or behavior on
another input or workload, and must not be used in forum or promotional speed claims.

## shadowTrace: existing P3 boundary on closure-change fallback

- The read-only fixture `p06-set-mod` has two modules: unchanged `probe.ts` exercises `new
  Set(s)` and `Box<T>(Iterable<T>)`, while the sequence edits an unrelated export in `other.ts`.
  All five variants report `FullRebuild` with `LoadedLibraryClosureChanged:1`. Independent
  recomputation from the per-generation outputs and fresh cold baselines reproduced all 15
  sequence rows in `audits/repro-matrix.json` with zero discrepancies. Of the 20 observer
  stdout logs, 30 `seq ...` lines cover those 15 rows (two generations each) with zero `skip`
  tokens. The remaining five logs preserve a rejected first `plain-other-api` control attempt
  for every variant: each printed `error: The path is empty. (Parameter 'path')`. That rejected
  attempt is excluded from the matrix and remains unchanged; the corrected
  `plain-other-api-v2` ES5 control succeeded for all five variants as listed below.
- All five variants used the same observer source SHA-256
  `7839FB602A6905C05A62140FE6E9113432E364A6924E50879857165A5CE7E1F1`; each run summary's
  Core/probe assembly hashes matched the actual release build files, and each Core DLL hash
  matched `repro-matrix.json`:

| Variant | `TypeScriptCS.Core.dll` SHA-256 | `other.ts` fallback: actual / stats=cold (P/B/T) | shadow P/B/T | touch `probe.ts` (decision actual/shadow) | plain ES5 control (decision actual/shadow) |
| --- | --- | --- | --- | --- | --- |
| `30e7774` | `AD8C3DAE45EA3351259D7D24E730C47C3AAC8F4B9FF4EFB0493D37DD0B437E23` | `[3,8,11] / [2,8,10]` | `1/0/1` | Incremental `9/0` | Incremental `1/0` |
| `af31149` | `EB2AC7A84F33DD184D20AADA24E947198FBAEFAE43BD39C3CBE30AFA2B691D69` | `[3,8,11] / [2,8,10]` | `1/0/1` | Incremental `9/0` | Incremental `1/0` |
| `5559385` | `61B9A9555299FB16AC6625811CE7E38ABC0ECD35190DD991D19F936CEE2DEAA1` | `[3,8,11] / [2,8,10]` | `1/0/1` | Incremental `9/0` | Incremental `1/0` |
| `490d8ab` | `6C682B2B5B3A07DE1AB771058B359BC2AB38825DEDEA51E4C9E74697204A7CDD` | `[3,15,18] / [2,15,17]` | `1/0/1` | Incremental `16/0` | Incremental `1/0` |
| `current-combo` (`490d8ab + all4`) | `4AF58C1CC7476443F037D6264BC0B34D5561689A1BF5091A6480160B914F15C4` | `[3,15,18] / [2,15,17]` | `1/0/1` | Incremental `16/0` | Incremental `1/0` |

- **Mechanism:** the active-subset attempt counts one project check, then detects changed
  loaded-library closure and enters `FullRebuild`. Actual telemetry includes that discarded
  check plus the final two-project rebuild (`3 = 1 + 2`), whereas stats and the fresh cold
  baseline both report project 2; bundled-library counts stay unchanged (`8 -> 8` for the first
  three variants, `15 -> 15` for `490d8ab` and `current-combo`). Hence
  `shadowProject=1`, `shadowBundledLibrary=0`, `shadowTotal=1` on all five variants.
- **Pre-existing, not introduced by a4/all4 or a5Prep:** `30e7774` already has the exact
  `1/0/1` residual. Source snapshots bind `IncrementalSemanticSession.cs` to Git blob
  `dd7c4cc67260c3cdbaec4d015d73da069221cbad` at `30e7774` and
  `d9c73d557ffc22281a624bd7d788e0bdeff431bd` at `af31149`/`5559385`/`490d8ab` (the same blob
  is recorded for `current-combo`). Diffing the `30e7774` and `490d8ab` snapshots shows only two
  property renames (`FileSystemDiagnostics.NotCapturedQueryCount` to `NotCapturedQueryCount` at
  lines 1076 and 1541); both fallback detail sites at lines 1121 and 1150 are identical. The
  matrix attributes the fallback source to `4f9e37e`/`a43da6f`; this audit verified from the
  retained snapshots that it is already present at `30e7774`.
- **Correctness and priority:** every generation has `diagnosticsEqual=true`,
  `librariesEqual=true`, and `initialLibrariesEqual=true`; for the closure-change case,
  stats equal fresh cold and loaded/initial library lists match. Fixed Go is 0 before and after
  the edit (exit 0, empty stdout/stderr). The two diagnostics at `30e7774`/`af31149`/`5559385`
  are the known `Set(s)` TS2345+TS2769 false positives removed by `490d8ab`; they are
  independent of `shadowTotal=1`. This is classified **P3 (low)**: a pre-existing checker/
  telemetry accounting residual on a correctness-preserving fallback path, with no diagnostic
  or library-order divergence. If checker-callback conservation becomes a strict CI invariant,
  it can be reconsidered as P2; it does not justify rolling back a4/all4.
- **Required extra boundary check:** whenever a library-closure change triggers this fallback,
  auditors must also check the existing P3 boundary rather than judging the candidate from
  `shadowTotal` alone. Compare against `30e7774`, reconcile the one discarded active-subset
  project check in actual telemetry against stats/fresh-cold, and independently verify equal
  diagnostics, library lists, and initial libraries. A fallback run that satisfies those
  equalities retains the known P3 count residual; any diagnostic, library-order, or warm/cold
  mismatch falls outside that boundary and requires separate investigation.

## Boundaries

- This record is documentation-only: no build, xUnit, R6 check/emit, 922-byte artifact
  comparison, LSP/watch run, profiling sample, or performance measurement was executed here.
  `zBench3` itself ran only the two-input dedicated-host observation; it did not rerun official
  949, full xUnit, or R6 check/emit/922-byte comparison.
- The a5Prep preflight figures recorded in the pack protocol are context for the uncommitted
  candidate only. They do not constitute a rerun or combined acceptance in this round, and the
  candidate remains a non-release, unmerged diagnostic binary.
- `shadowTrace` records `productChanges=false` and `r6Rerun=false`. Its P3 finding applies to
  the preserved `p06-set-mod` fixture and closure-change fallback path; it is not a general
  throughput claim or a reason to alter or roll back the a4/all4 combination.
- No result here should be promoted as a forum announcement, a general speed result, a
  statistical-significance result, or a cross-input/cross-version ordering claim.
