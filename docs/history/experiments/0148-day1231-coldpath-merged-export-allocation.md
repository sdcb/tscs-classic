# Experiment 0148: day1231 coldPath merged-export allocation

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted allocation candidate integrated** from the read-only `d31-coldPath`
  uncommitted delta at base `72f6fe787ae566251707f9b1b1e8b2cb8f143c2a` (`v0.5.0` preview).
  Product source and test match that sibling byte-for-byte; this record is renumbered from the
  sibling's conflicting 0147. Combined cross-item validation is recorded in Experiment 0150.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Scope: only the merged-export allocation change and its regression tests; no version, tag,
  release, deployment, network, subagent, goal or cross-thread change. No wall-clock timing or
  formal performance claim is made.

## Prior evidence and excluded route

- The sibling candidate preserved read-only Experiments 0137–0139 and rejected the
  `ThreadStatic` ambient mirror and global active-scope shortcut; neither route is revived.
- No `CompilationFileSystem`, cancellation checkpoint, observer or file-system code changed.
- The `0.5.0` version was confirmed against the read-only release candidate tree and left
  unchanged.

## Attribution and change

Managed-allocation event sampling on baseline fixtures identified repeated `ModuleBinder`
export-group allocations. `CheckMergedValueExportConsistency` previously allocated a
`Dictionary<string, List<MergedExportDeclaration>>`; each unique exported name allocated a
list and capacity-four backing array although most names have one declaration.

- `src/TypeScriptCS.Core/Semantic/ModuleBinder.cs`: add private
  `MergedExportDeclarationGroup`, storing the first declaration inline and allocating the growth
  list only on the second declaration. Indexed access preserves declaration order and every
  subsequent merged-export check; pinned-Go provenance comments remain unchanged.
- `tests/TypeScriptCS.Tests/ModuleBindingAllocationRegressionTests.cs`: cover 64 unique
  exported interface/const pairs, plus a merged group growing past four declarations (five
  exported overloads plus a local namespace yielding six TS2395 diagnostics).
- No cache, static state, cancellation path, observer or I/O was introduced.

## Corrected/rejected iterations retained

- The first inline-group implementation initialized the growth list with both first and second
  declarations. `HeldoutV7MergedExportConsistencyTests` caught the duplicate first entry (zero
  TS2395 diagnostics), and the growth test failed too. The corrected list stores only the
  second and later declarations.
- An initial fixture omitted `export default`, causing ambient implicit-export rules to produce
  no mismatch; `export default merged` was added. The sibling's rejected TRX files
  (`module-binder-targeted.trx`, `module-binder-targeted-v2.trx`) and pre-correction outputs are
  retained there as non-authoritative evidence.
- An intermediate allocation-summary calculator rounded `3 / 2` with `[int]` and selected the
  upper sample; raw allocation JSON was unchanged. The corrected calculator and clean summary
  are authoritative in the sibling evidence.

## Deterministic allocation result

The independent probe measured fresh processes with `DOTNET_PROCESSOR_COUNT=1`, no timestamp
sampling and `GC.GetAllocatedBytesForCurrentThread` around cold
`Compiler.CompileProject` (project loading excluded). Inputs and baselines were separated in the
sibling; three baseline and three candidate processes were run per workload/mode.

| Workload / mode | Baseline median | Candidate median | Median delta | Delta % |
| --- | ---: | ---: | ---: | ---: |
| `medium/noemit` | 13,437,032 | 13,254,248 | -182,784 | -1.360% |
| `medium/emit` | 14,572,976 | 14,386,208 | -186,768 | -1.282% |
| `declarations/noemit` | 13,540,680 | 13,357,600 | -183,080 | -1.352% |
| `declarations/emit` | 14,262,240 | 14,076,640 | -185,600 | -1.301% |
| `huge-file/noemit` | 61,206,704 | 59,785,312 | -1,421,392 | -2.322% |
| `huge-file/emit` | 70,818,664 | 69,400,592 | -1,418,072 | -2.002% |

This is a deterministic managed-allocation reduction, not a timing claim. The original
allocation summary SHA-256 is
`8A28DD850E21376F226175ADCAF3182AC06531AFD84732DB27B36FFEE829BA93`.

## Integration verification in this tree

- Exact migration hashes: `ModuleBinder.cs` SHA-256
  `75241C434F386D0033DD87B7A7D6511A4859C90D412E5DC0956B1C31F37B8D5A`; new test SHA-256
  `32D96046D9C92571FBDAED08BABD54EA9A596176A4FB4E006EAD62743C430028` (both equal to the
  read-only sibling).
- Offline single-node Release builds (`-m:1 -nr:false -p:UseSharedCompilation=false`) passed
  with 0 warnings / 0 errors for the test project and CLI.
- Targeted xUnit migration cohort **11/11** PASS (`ModuleBindingAllocationRegressionTests` 2,
  `HeldoutV7MergedExportConsistencyTests` 2,
  `AuditWaveRegressionTests.NamespaceExportConsistencyAndAugmentationRulesMatchOracle` 1,
  `SymbolMergeAlignmentWave10Tests` 6). TRX SHA-256
  `6C30F6522F5E22C8E2731119B420F8085225ADA69C7381B0F6FF8679BD8654D1`.
- Independent oracle/adjacent order probe under `artifacts/night/day1/`:
  `duplicate-overloads.ts` (five overloads + two local namespaces, seven TS2395 diagnostics)
  and `enum-namespace-order.ts` (interleaved exported namespace, local namespace, exported
  enum, local namespace, four TS2395 diagnostics in source order) both match pinned-Go and
  baseline `a0` exactly; probe SHA-256
  `AD1B7D47B7502750B7386A63C7F203FA4AF8D66B088D5E48202E913151172A1D`.
- The probe also retains `duplicate-interface.ts` as a pre-existing boundary: baseline `a0`
  and this candidate both report no diagnostics while pinned Go reports four TS2451 errors.
  This is unchanged from `a0`, is not introduced by the allocation change, and was not used as
  an acceptance claim.
- Original allocation/profile and local R6 evidence remain read-only in the sibling's
  `artifacts/night/coldPath/`; this tree's targeted outputs are under
  `artifacts/night/day1/runs/t-cold/`, separate from `artifacts/night/day1/inputs/` and
  baseline `artifacts/night/anchor/runs/a0/`.

## Remaining

No quiet-host formal timing run was performed and no speedup is claimed. Remaining residuals
are unchanged: the known `duplicate-interface` boundary, Vue/Hono diagnostic residuals,
other sampled allocation sites in type resolver/parser stacks, and the historical rejected
routes retained above. Full combined evidence is in Experiment 0150.
