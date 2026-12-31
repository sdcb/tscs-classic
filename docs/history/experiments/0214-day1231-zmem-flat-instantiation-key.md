# Experiment 0214: day1231 zMem allocation-free flat instantiation key writer

Date: 2026-12-31 (Asia/Shanghai), day1231 / zMem.

- Status: **Accepted candidate migrated into `p06-anchor`.** The exact `Symbols.cs` change and
  three new identity-key tests were migrated from read-only `p06-zMem`, renumbered from the
  conflicting sibling 0212 number; targeted verification was rerun in this tree before the item
  commit and the combined full gate is Experiment 0216. No push, release, tag, version change,
  deployment, or performance claim was made.
- Provenance: pinned typescript-go commit
  89d5d5b2849a0db0957065889ca58536fa6d2e4a; fixed shared tsgo.exe 29,468,672 B,
  SHA-256 28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5.
  Shared frozen Zod inputs were read only through absolute paths and digest-verified before
  and after every run. Independent baselines, candidate outputs, traces, logs, and summaries
  remain separated under artifacts/night/zMem/.

## Allocation diagnosis

- Unmodified baseline classic-plus-coerce-types-only, CoreCLR under 1536 MiB process +
  1536 MiB Job limits and 40 s: dotnet-trace gc-verbose sampling showed large sampled
  allocations in System.String, System.Char[], StringBuilder/LINQ key-construction
  objects, and generic substitution objects (TsProperty, ObjectType, TsType[]).
- A temporary, environment-gated allocation probe (removed before the final build) measured
  **5,661,685,344 B** total allocation. Instantiation-key construction alone allocated
  **1,218,099,696 B** (21.5%): 327,856 generated key strings, 64,461,235 key chars, 328,169
  computed type parts, 37,312,058 part chars, and 574,232 fixed-thread-cache hits. The
  member-substitution resolver visited 6,036 properties, cloned 2,897 properties into 264
  arrays, reused 3,139 properties, and accounted for 51,712,016 B inside its resolver.
- After the flat writer, the same probe measured **4,712,056,192 B** total allocation and
  **268,918,160 B** on the key path: **949,181,536 B** less key allocation (77.9%) with
  identical key counts, character totals, member-clone counts, and object-clone counts.
  Evidence: diagnostics/probe-classic-types-only.json,
  diagnostics/probe-candidateA-classic-types-only.json,
  diagnostics/alloc-by-type-baseline.json, and diagnostics/alloc-by-type-candidateA.json.

## Product change

- Semantic/Symbols.cs replaces recursive Select/string.Join/StringBuilder intermediate key
  formatting with a stack-first, ArrayPool<char>-backed InstantiationKeyTextBuilder and
  direct recursive appenders.
- The emitted canonical key text, length prefixes, separators, cycle/depth markers,
  parameter/definition identity projections, tuple optional/rest/readonly/declared markers,
  and all other discriminators are unchanged. Dictionary equality still compares the full
  canonical key string; no hash-only equality was introduced (the hash-key equality idea in
  Experiment 0158 remains rejected). No relation decision or public cache contract changed.
- A temporary verifier compared every newly written key against the retained legacy
  formatter on the real Zod reduce-v4-1848 input and full
  classic-plus-coerce-types-only input and reported zero mismatches before it was removed.
  The retained `diagnostics/key-format-equivalence.json` is only verifier process metadata
  (exit code, timeout/memory flags, Job attachment, peak memory, empty stderr); it does not
  itself present a machine-readable zero-mismatch result. The zero-mismatch statement is
  supported by the recorded verifier report above and the permanent exact-format and
  identity regression tests below, not by treating this metadata JSON as a comparison result.
- ZodInstantiationKeyWriterTests adds three facts: exact nested readonly/optional/rest
  tuple-array format, distinct same-named parameter identities, and a negative compile test
  proving tuple modifier differences cannot alias cached instantiations.

## Verification

- Offline single-node Release build/publish (-m:1 -nr:false) completed with 0 warnings and
  0 errors. Targeted tests: **23/23 passed**, 0 failed, 0 skipped
  (runs/targeted/zMem-targeted.trx, SHA-256
  46CAB5AFA64387F0A02AAC907161F874D0B2A11C694B3E03694095F749A7FD6A).
- Final Native AOT tscs.exe: **19,955,200 B**, SHA-256
  4E127ACFE7EB1F56A0E0AD26F4FD7EFB94E0BE1652306E1C9A53FB631D4D5861.
- Seven full real Zod inputs (the six shared heapExactD inputs plus scope-audit-v2
  v4-classic-schemas) were run serially under **1536 MiB process + 1536 MiB Job Object
  limits and a 40 s timeout**. Every run attached the Job, kept memory limits active, left
  its input digest unchanged, exited 2 with 2 diagnostics, and matched fixed-Go stdout after
  LF/CRLF normalization (raw byte-exact **0/7**, normalized **7/7**; candidate emits CRLF
  while Go emits LF). Excluding skips: **executed 7/7, skipped 0**.

  | Case | Elapsed ms | Peak process bytes |
  | --- | ---: | ---: |
  | classic-plus-coerce-types-only | 24,739.9 | 1,158,631,424 |
  | classic-plus-coerce | 30,249.6 | 1,189,773,312 |
  | classic-plus-coerce-string | 18,166.8 | 1,121,042,432 |
  | classic-plus-coerce-number | 18,831.8 | 1,152,491,520 |
  | classic-plus-compat | 16,831.8 | 1,137,520,640 |
  | v4-classic-outer | 25,798.5 | 1,202,782,208 |
  | v4-classic-schemas | 19,030.3 | 1,137,721,344 |

  Evidence: runs/aot-v2/summary.json (SHA-256
  D3C2F2ED03B6FB60103EA299DBA9081A4B189B09D7E7D402F03C5DF5199143BA),
  runs/aot-v2-v4-schemas-3/summary.json (SHA-256
  2BDB70B395B63BC69FD784D14D0B718A6BAC2B55EEB45E5C7462D4AE028C85F7), and per-case
  baseline/output directories.
- R6 default check completed in 178,191 ms and emit in 215,596 ms without timeout:
  Vue **33**, Hono **39**, routing-controllers **0**, ts-essentials **0** candidate
  diagnostics, with 0 missing diagnostics. Four-project check/emit output is equivalent to
  read-only reference g1 (runs/comparisons/r6-vs-g1.json, SHA-256
  DE0995BC88EEF225ABDB8BD753E0899B827527F583564D9655FF2208D52ABC49).
- Direct-Go R6 artifact audit: **922/922** byte-identical artifacts (**461** JS + **461**
  maps), 0 missing, 0 extra, 0 changed from the read-only day11 baseline
  (runs/r6-artifacts-direct-go.json, SHA-256
  F0D0B38E1A35C85E42E0E949979719968D1B4978B4B048F43B3F6685BBA26988).

## Rejected stages and remaining boundaries

- The initial AOT publish attempt failed before native linking because link.exe was not on
  PATH; its log and partial output are retained. Re-running through the installed Visual
  Studio vcvars64 environment with a trimmed PATH succeeded and produced the final binary.
- Two retained v4-classic-schemas harness attempts preceded the final run: the first hit
  PowerShell's automatic input variable and invoked both tools without the project working
  directory; the second ran correctly but its ad-hoc regex undercounted diagnostic lines.
  Fresh final evidence under aot-v2-v4-schemas-3 records the verified 2-diagnostic result.
- No semantic source experiment was rejected in this round; the historical hash-only key
  equality approach remains rejected and was not reused.
- Member-clone allocation was measured but not changed in this reversible candidate. The
  residual CRLF output difference, existing R6 Vue/Hono diagnostic residuals, full
  conformance cohorts, full xUnit, and compact token-key research remain open. No
  performance claim is made.
