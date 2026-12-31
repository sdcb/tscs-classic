# Experiment 0242: night0101 zBench2 zRetain diagnostic observation and raw-record audit

> Anchor chronology note: this record was originally written in a sibling worktree as Experiment 0233; it is assigned anchor Experiment 0242 to avoid number conflicts. Sibling-local `p06-zRetain` Experiment 0217 has no separate anchor number: its carried data and evidence are covered by this anchor Experiment 0242 audit, while anchor Experiment 0217 is `p06-inc`. Other sibling-local references retained in quoted history remain historical.

- Date: 2027-01-01 (Asia/Shanghai), 060 night shift / `zBench2`.
- Status: **Documentation-only independent audit of read-only sibling evidence; descriptive
  diagnostic observation PASS with `formalClaim=false`.** The candidate is the **uncommitted
  experimental zRetain AOT**, with no combined acceptance. No product source, test, build,
  configuration, old evidence, version, tag, release, or deployment change was made, and no
  performance claim is made.
- Evidence location: read-only sibling `p06-zBench/artifacts/night/zBench2/`. The payload,
  frozen inputs, control records, raw per-invocation outputs, result archive, and derived
  report remain separate there. This record only audits and indexes them.
- Provenance: pinned read-only Go source commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and the fixed oracle `tsgo.exe`,
  29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.

## Evidence integrity and independent recomputation

- The unpacked payload was `pack-build-r1/payload/`: unpacks to 187 verified files
  (`p06-zBench2-payload.zip` 25,951,447 B, SHA-256
  `249C751D7C6CF2FE5701DE230D95523EFD49FE9C5D850A7D053D6EDB11196D3F`).
- The result archive `p06-zBench/artifacts/night/zBench2/remote-results/p06-zBench2-results.zip` is 194,120 B, SHA-256
  `7B416FADBBBB4899034E926C3B21AA1D5F948A3202E279F73738D515E12EF8DE`.
  Its 358 entries are the 357 entries in `results-manifest.json` plus the manifest itself.
  Recomputing every entry, extracted file, size, and SHA-256 found **358/358** matches and
  zero manifest, archive/extract, or digest differences. Postcheck also confirms the earlier
  zBench result archive remained unchanged at
  `DC11D07ED9CFAB4C5589E833A90AA79FE9E890E02D96E5910200F3121660571E`.
- The archive contains **66** `result.json` files and **264** stdout/stderr text files
  (raw and LF-normalized). Recomputation found zero discrepancies in tool identity, input
  snapshots, exit code, diagnostics, stderr, raw/LF output hashes, limits, Job attachment,
  or peak fields.

## Exact build identities

| Arm | Source identity | Native AOT bytes | SHA-256 |
| --- | --- | ---: | --- |
| a1 baseline | commit `ea420044aed853b618a55614702e564ebdb39c9d` | 19,942,912 | `311EE63A8B43E55C5391CA1D0A3F4A8F1C32421DBEFC33D4B18F661053712277` |
| zRetain diagnostic candidate | uncommitted delta on commit `af311492c53122dc8b8a61450cd734fa7a1ff9c6` | 19,946,496 | `F61193B487D42F3F1FB2973BBC31682771EEC40ED6919DD5BD07B50D69C46B49` |
| fixed Go | commit `89d5d5b2849a0db0957065889ca58536fa6d2e4a` | 29,468,672 | `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` |

The zRetain source identity is bound to four dirty Core files; the read-only worktree was
re-hashed and matched both the pack protocol and the bound sibling-local `p06-zRetain` 0217 record:

| File | Bytes | SHA-256 |
| --- | ---: | --- |
| `BundledLibraryLoader.cs` | 74,395 | `A89595E9091C23D827E612EE0804FA85DFB8492881626250448658ABF76203DA` |
| `DeferredTypes.cs` | 175,245 | `9F822363147F3D8EECBD1DED891E1B48A924FC7E10CA40451E1A675FC988DFE4` |
| `TsType.cs` | 838,440 | `918EC7A9886938BA2041F2F62AB51888D67E87ADA2677977A81D4EE4F47E3665` |
| `TypeResolver.cs` | 886,477 | `A92236412E9777B4AAF3756B6ED6F366C3C6510ADA26D12E82E83B65C1D6AD89` |

The recorded `git diff --no-ext-diff -- src` text hash was reproduced as
`8D0F288181537C0712D367BDADAF0790BF50DDD1EA52BCA4B3BE7CA5A246F38D`. The candidate
binary hash was independently recomputed from both the payload copy and the retained zRetain
AOT artifact, and the bound sibling-local `p06-zRetain` 0217 record hash was reproduced as
`7B9369F2F03308C33550D308D1F7A6B2033E202907DD65AF5A16F4F763FA1B71`.

## Frozen inputs and correctness gates

| Input | Files | Bytes | Aggregate digest | Invocations |
| --- | ---: | ---: | --- | ---: |
| `v4-classic-outer` | 90 | 856,776 | `987E48CD29A3E3ABEC6FE32D3DCDD4E9F14184577BF168A72587DB516D639516` | 33 |
| `classic-plus-coerce-types-only` | 91 | 857,134 | `8A1B420E74885B4BF83BF6643522D20F0F65C2B83C53354C917E9CED69F978F7` | 33 |

- The two inputs and protocol are the same frozen pair and 3+8 rotation used by zBench:
  33 invocations per case and **66/66** total.
- All 66 invocations exited **2** with **2** diagnostics and empty stderr; before/after input
  snapshots matched, Job attachment and both 1,536 MiB limits were active, and there were no
  timeouts, memory-limit failures, or retries.
- a1 and zRetain raw stdout were identical (CRLF SHA-256
  `9856587D2119D96574B1862E9E10160A881DEEE233CCB71E839C11B3EA651F02`), while fixed Go
  emitted LF (raw SHA-256
  `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66`). All arms and
  inputs matched at LF-normalized SHA-256
  `5BCB77CEE37DDAF8C2D5A04065857A4F0695B13737D5CF5C1D9A57F53B2C9C66`.

## Serial protocol, elapsed time, and noise

- Preregistration preceded sampling. One Worker ran serially with per-round rotation, process
  and Job limits of 1,536 MiB each, a 40 s timeout, and zero retries. Worker exit was 0 after
  **497,266.593 ms**.
- No launch-failure record was produced: this round completed as one successful 66-call run.
  Quiet-gate maxima were 7% before launch, 12% across the 16 measured-round checkpoints, 8%
  after exit, and 8% at the independent final check (threshold 20%, three CPU samples per
  check); target process count was 0 throughout.

## Observed elapsed time and peak memory (n=8 measured rounds per arm)

| Input | Arm | Elapsed p50 ms (min–max) | Process peak p50 MiB (min–max) | Job peak p50 MiB (min–max) |
| --- | --- | ---: | ---: | ---: |
| `v4-classic-outer` | a1 baseline | 9776.231 (9487.477–9988.142) | 1146.918 (1145.523–1148.773) | 1148.062 (1146.672–1149.910) |
| `v4-classic-outer` | zRetain | 8792.855 (8681.505–9024.598) | 819.977 (817.879–821.582) | 821.117 (819.012–822.723) |
| `v4-classic-outer` | fixed Go | 253.688 (238.786–268.934) | 160.072 (159.094–162.844) | 161.229 (160.223–163.988) |
| `classic-plus-coerce-types-only` | a1 baseline | 9339.939 (9232.557–9851.724) | 1105.900 (1105.621–1107.062) | 1107.037 (1106.754–1108.195) |
| `classic-plus-coerce-types-only` | zRetain | 8639.613 (8526.216–8893.651) | 785.670 (783.816–787.523) | 786.814 (784.957–788.672) |
| `classic-plus-coerce-types-only` | fixed Go | 233.144 (221.825–248.864) | 165.545 (160.453–165.910) | 166.688 (161.609–167.062) |

## Paired observations

| Input | zRetain−a1 p50 ms [min, max] | zRetain/a1 p50 (range) | neg/zero/pos | zRetain−Go p50 ms | a1−Go p50 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| `v4-classic-outer` | -1039.301 [-1260.923, -599.496] | 0.8937 (0.8738–0.9377) | 8/0/0 | 8538.2290 | 9527.1095 |
| `classic-plus-coerce-types-only` | -694.592 [-1281.992, -338.906] | 0.9260 (0.8699–0.9633) | 8/0/0 | 8406.2450 | 9098.1410 |

The paired timing values are descriptive observations from eight rounds per input. They do
not constitute a speed claim, statistical significance, cross-version ordering, or an overall
throughput conclusion.

## zRetain data carried from sibling-local p06-zRetain Experiment 0217 (covered by anchor Experiment 0242)

The bound sibling-local `p06-zRetain` Experiment 0217 record (not anchor Experiment 0217, which is `p06-inc`; its evidence is audited here under anchor Experiment 0242) reports the following same-candidate data. The CoreCLR table
is the earlier live-heap diagnostic on `classic-plus-coerce-types-only` (91 files,
857,134 B, digest
`8A1B420E74885B4BF83BF6643522D20F0F65C2B83C53354C917E9CED69F978F7`) under 1,536 MiB
process+Job and 40 s; it is distinct from the zBench2 AOT observations above.

| CoreCLR diagnostic stage | Job peak bytes | Delta vs a1 |
| --- | ---: | ---: |
| a1 plain baseline | 1,160,585,216 | — |
| query-event dedupe | 990,474,240 | -170,110,976 (-14.66%) |
| + direct environment allocation + substituter scratch cleanup | 857,202,688 | -303,382,528 (-26.14%) |
| + closure-free lazy-branch substitution (final candidate) | 845,733,888 | -314,851,328 (-27.13%) |
| rejected environment-wrapper experiment | 996,003,840 | retained and rejected |

The earlier use of a diagnostic dump as the a1 CoreCLR baseline was corrected in sibling-local `p06-zRetain` 0217 (covered by anchor 0242) to the
plain `coreclr-a1-plain` value above; both original records remain preserved.

The bounded AOT Zod9 run used the same candidate binary and the same 1,536 MiB process+Job /
40 s envelope:

| AOT Zod9 case | a1 Job peak bytes | zRetain Job peak bytes |
| --- | ---: | ---: |
| `classic-plus-coerce` | 1,186,865,152 | 863,125,504 |
| `classic-plus-coerce-number` | 1,154,101,248 | 819,757,056 |
| `classic-plus-coerce-string` | 1,124,577,280 | 823,205,888 |
| `classic-plus-coerce-types-only` | 1,161,134,080 | 823,574,528 |
| `classic-plus-compat` | 1,144,434,688 | 815,165,440 |
| `negative-interface-lazy3` | 7,213,056 | 7,184,384 |
| `usage-classic-minimal` | 1,216,692,224 | 877,502,464 |
| `v4-classic-outer` | 1,206,153,216 | 863,399,936 |
| `v4-classic-schemas` | 1,142,784,000 | 809,168,896 |

- The Zod9 maximum Job peak was **877,502,464 B** vs a1 **1,216,692,224 B**
  (-339,189,760 B, -27.9%). All **9/9** bounded cases passed inputs-unchanged, Job attachment,
  Go-matching exit/diagnostics, and LF-normalized stdout checks. Raw stdout remained
  **0/9 exact** only because candidate output used CRLF and Go used LF; the v1 per-case files
  remain authoritative and the v2 summary preserves correction of the aggregate-peak helper.
- Directed xUnit was **195/195 passed, 0 skipped, 0 failed**. **Full serial xUnit was not
  run**, and the candidate remained uncommitted with no combined acceptance.
- The sibling-local `p06-zRetain` Experiment 0217 record (mapped to this anchor Experiment 0242 audit, not anchor Experiment 0217 / `p06-inc`) also records a same-source sibling standard-R6 audit: Vue **33**, Hono
  **39**, routing-controllers **0**, ts-essentials **0**; **922/922** emitted artifacts
  byte-identical; all 32 oracle/candidate stdout/stderr files matched the reference; and
  **416/416** product/build files were hash-identical. That used regular 90 s / 2,048 MiB
  and Hono 180 s / 1,536 MiB process budgets (Job 4,096/3,072 MiB). The earlier strict
  1,536 MiB / 40 s Vue timeout record remains preserved and is not this standard-R6 gate.
- **zBench2 did not rerun R6 check/emit or its 922-byte artifact comparison.** The standard-R6
  statement above is prior same-source evidence bound to the sibling-local `p06-zRetain` 0217 record (covered by anchor 0242), not a new result of
  this two-input sampling round.

## Boundaries

- zRetain is an uncommitted diagnostic candidate. Its data are bound to the four source-file
  hashes, diff-text hash, record hash, and AOT SHA-256 above; it is not a merged, released, or
  combined-gate-accepted build.
- The new sampling covers only two frozen Zod inputs, eight measured rounds per arm, one
  dedicated host, and the stated envelope. It supplies no statistical-significance claim,
  no cross-version ordering against zBench or any other candidate, and no overall speed
  conclusion.
- Other inputs, emit/LSP/watch behavior, build and recovery cost, and full xUnit remain
  outside this round. All raw evidence and the rejected wrapper experiment stay preserved.
