# Experiment 0241: night0101 zBench dedicated-host Zod observation and raw-record audit

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0232; it is assigned anchor Experiment 0241 to avoid number conflicts. Sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `zBench`.
- Status: **Documentation-only independent audit of read-only sibling evidence; descriptive
  observation PASS with `formalClaim=false`.** No product source, test, build, configuration,
  old evidence, version, tag, release, or deployment change was made, and no performance claim
  is made.
- Evidence location: read-only sibling `p06-zBench/artifacts/night/zBench/`. The payload,
  frozen inputs, control records, raw per-invocation outputs, result archive, and derived
  report remain separate there. This record only audits and indexes them.
- Wave baseline context supplied with the task (not rerun by this audit): baseline
  `30e7774`, 4,624 xUnit tests, blind105 **74/15/16** raw **81/89**, official949
  **754/65/130** raw **819/819**, TypeNeg **49/60**, R6 Vue **33**, Hono **39**, and
  zero for the other two R6 projects.
- Provenance: pinned read-only Go source commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and fixed main-tree oracle `tsgo.exe`,
  29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Evidence integrity and independent recomputation

- The unpacked payload was `pack-build-r2/payload/`: unpacks to 187 verified files
  (`p06-zBench-payload.zip` 25,959,067 B, SHA-256
  `FFCAE1B29711CD6D220FD93A4CC0E9322FE806FD0406DF24EE8AA6B0804B2A05`).
- The result archive `remote-results/p06-zBench-results.zip` is 193,283 B, SHA-256
  `DC11D07ED9CFAB4C5589E833A90AA79FE9E890E02D96E5910200F3121660571E`.
  Its 359 entries are the 358 entries in `results-manifest.json` plus the manifest itself.
  Recomputing every entry, extracted file, size, and SHA-256 found **359/359** matches and
  zero manifest, archive/extract, or digest differences.
- The archive contains **66** `result.json` files and **264** associated stdout/stderr
  text files (raw and LF-normalized for each invocation). Recomputation from those raw files
  found zero discrepancies in tool identity, input snapshots, exit code, diagnostics, stderr,
  raw output hash, LF-normalized output hash, resource limits, Job attachment, or peak fields.

## Exact build identities

| Arm | Source identity | Native AOT bytes | SHA-256 |
| --- | --- | ---: | --- |
| baseline | commit `30e7774afaab44d46b64dcc9c80e2310b5642513` | 19,961,856 | `4B534F077424106CA4EBB751A8467ADF56D5EEC20A5120AA4CAA5CDED10BC0C2` |
| candidate | commit `ea420044aed853b618a55614702e564ebdb39c9d` | 19,942,912 | `311EE63A8B43E55C5391CA1D0A3F4A8F1C32421DBEFC33D4B18F661053712277` |
| fixed Go | commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a` | 29,468,672 | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` |

The hashes and byte counts above were recomputed from the three payload executables and
match every one of the 66 raw result records.

## Frozen inputs and correctness gates

| Input | Files | Bytes | Aggregate digest | Invocations |
| --- | ---: | ---: | --- | ---: |
| `v4-classic-outer` | 90 | 856,776 | `987E48CD29A3E3ABEC6FE32D3DCDD4E9F14184577BF168A72587DB516D639516` | 33 |
| `classic-plus-coerce-types-only` | 91 | 857,134 | `8A1B420E74885B4BF83BF6643522D20F0F65C2B83C53354C917E9CED69F978F7` | 33 |

- Each case had three warmups and eight measured rounds with all three arms, giving
  33 invocations per case and **66/66** total.
- All 66 invocations exited **2** with **2** diagnostics and empty stderr; every before/after
  input snapshot was identical, every Job attached with the two 1,536 MiB limits active, and
  no invocation timed out, exceeded a memory limit, or was retried.
- Baseline and candidate raw stdout were identical (CRLF SHA-256
  `9856587D2119D96574B1862E9E10160A881DEEE233CCB71E839C11B3EA651F02`), while fixed Go
  emitted LF (raw SHA-256
  `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66`). All three arms
  and both inputs matched at LF-normalized SHA-256
  `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66`.

## Serial protocol, elapsed time, noise, and launch failure

- Preregistration preceded sampling. One Worker ran serially: for each case, 3 warmups plus
  8 measured paired rounds; each measured round ran baseline, candidate, and Go once in a
  rotated order. Process and Job limits were each 1,536 MiB, timeout was 40 s, retries were 0,
  and resource peaks completed without query errors.
- Worker exit was 0 after **532,587.226 ms**. Quiet-gate maxima were 7% before launch, 10%
  across the 16 measured-round checkpoints, 8% after exit, and 6% at the independent final
  check (threshold 20%, three CPU samples per check); target process count was 0 throughout.
- **Launch attempt 1 failed before any compiler invocation:** the preserved
  `launch-failure-r1.json` observed no status, exit, failure, or evidence file (0 evidence
  files) and no live prescribed process. Attempt 2 used a persistent launcher session in the
  same preregistered root and completed the 66 calls above. Attempt 1 remains preserved and
  the preregistration remained the pre-sampling authority.

## Observed elapsed time and peak memory (n=8 measured rounds per arm)

| Input | Arm | Elapsed p50 ms (min–max) | Process peak p50 MiB (min–max) | Job peak p50 MiB (min–max) |
| --- | --- | ---: | ---: | ---: |
| `v4-classic-outer` | baseline | 10111.290 (9986.388–10462.656) | 1147.645 (1146.906–1151.449) | 1148.785 (1148.055–1152.598) |
| `v4-classic-outer` | candidate | 9929.156 (9723.985–9992.201) | 1148.270 (1145.887–1149.332) | 1149.418 (1147.020–1150.480) |
| `v4-classic-outer` | fixed Go | 251.020 (237.799–273.764) | 161.307 (159.168–163.277) | 162.449 (160.316–164.418) |
| `classic-plus-coerce-types-only` | baseline | 9878.443 (9716.241–10177.026) | 1110.070 (1105.082–1111.852) | 1111.264 (1106.219–1112.984) |
| `classic-plus-coerce-types-only` | candidate | 9740.851 (9370.234–9948.933) | 1106.340 (1105.387–1107.742) | 1107.477 (1106.531–1108.879) |
| `classic-plus-coerce-types-only` | fixed Go | 228.337 (223.409–244.694) | 164.580 (162.551–166.066) | 165.729 (163.672–167.234) |

## Paired observations

| Input | Candidate−baseline p50 ms [min, max] | Candidate/baseline p50 (range) | neg/zero/pos | Candidate−Go p50 ms | Baseline−Go p50 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| `v4-classic-outer` | -268.459 [-470.455, -124.024] | 0.9732 (0.9550–0.9877) | 8/0/0 | 9684.9465 | 9854.8545 |
| `classic-plus-coerce-types-only` | -112.6295 [-806.792, 166.043] | 0.9885 (0.9207–1.0171) | 6/0/2 | 9504.9545 | 9642.4620 |

The sign counts describe the candidate−baseline paired difference only. These are
descriptive values from eight ordered rounds on two frozen inputs, with three arms in every
round; they are not a speed, significance, cross-version, or general-throughput conclusion.

## Boundaries

- This record is restricted to the two frozen Zod inputs and the dedicated-host observation
  above. It does not establish performance, statistical significance, overall speed,
  cross-version ordering, or another workload's behavior.
- The batch itself ran no xUnit, R6 check/emit, 922-byte artifact comparison, LSP/watch,
  build-cost, or recovery-cost gate. The supplied wave baseline context is retained for
  chronology and was not re-executed here.
- Failed launch attempt 1, the successful attempt 2, all raw invocation outputs, and the
  derived report remain separate and unchanged; rejected attempts were not erased or
  rewritten.
