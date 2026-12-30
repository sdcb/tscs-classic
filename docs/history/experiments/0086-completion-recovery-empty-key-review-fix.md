# Experiment 0086: completion query-recovery empty-key review, counterexample and conditional fast path

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night3

- Status: **Accepted corrected conditional fast path; integrated into n31-integrate as part of compC `03d3f7f`.** This is the night3 renumbering of source compA Experiment 0080. It preserves the review counterexample, the rejected merged-symbol detector and the AST-only user-declaration scan that became the final compC guard.
- Source provenance: read-only `../n31-compA/docs/history/experiments/0080-completion-recovery-empty-key-review-fix.md`, with read-only compA/compB evidence under `../n31-compA/artifacts/night/{compA,compB}/` (including independent compB probes and Go baselines). Those files were not modified.
- Night3 integration: `03d3f7f` adds the six-Fact completion recovery cohort in `ProjectAnalysisCoreQueryTests.cs`, including empty Object member/getter/computed/inherited/mapped/cross-file/global-augmentation and CallableFunction/NewableFunction coverage. Final TypeResolver-decode follow-up is Experiment 0087.
- Independent night3 verification: offline single-node Release build 0 warnings / 0 errors; targeted core **27/27** TRX SHA-256 `718A55E493F025D7E71990F25F04693231D1047AA801AF682A10E15CBB6600A9`; LSP incremental **9/9** TRX SHA-256 `87EB56529E68D6CC143FD0645FBA0649229BE4E8018AD1D244462BC862CCBECF`; WarmLab/default functional checks **6/6 PASS** (self-test **26/26**) SHA-256 `7D8EEF2C7480EE429C9B359A8F0A9C1D9FA1AFEE1262E6D06C5C5416BB577E0B` under `artifacts/night/night3/runs/targeted-compC/`.
- Boundaries: development timings are not paired formal measurements; combined full correctness gate is recorded in Experiment 0089.

## Retained source record (read-only provenance)

Date: 2026-12-30 (Asia/Shanghai)

- Worktree: `n31-compA` on branch `night/n31-compA`, starting clean at
  `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; this is a compB follow-up to the uncommitted
  compA Experiment 0079. Pinned oracle remains `../typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean) and read-only main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`, 29,468,672 B.
- Status: **0079 first-round candidate held by independent review; corrected local candidate
  accepted in this record (uncommitted).** The 0079 record and compA evidence were preserved
  unchanged as the rejected first-round attribution/evidence; this record supersedes its
  unconditional empty-name fast path.
- Scope: no network, subagent, goal, cleanup/deletion, commit, push, release/version/deployment
  change, full xUnit or formal performance claim. Development-host timings are diagnostic only.

## Independent review counterexample

Review established the pinned Go contract: even when parser recovery yields an empty right-hand
name, `getPropertyOfTypeEx(..., "")` still searches own members, `CallableFunction`/
`NewableFunction`, `Function`, and `Object` (including inherited getters and computed keys); only
after the property lookup fails does Go suppress the TS2339 report because `right.Text() == ""`.
The compA fast path skipped prototype lookup for every query-recovery empty name, so a valid user
global empty-string member disappeared and downstream completions lost its type.

Independent compB probes (`artifacts/night/compB/inputs/QueryProbe` and
`GoLspCompletionProbe.py`) tested the minimal counterexample and variants against fixed Go and the
pre-0079 source. All Go baselines complete `recovered.;` with label `zed`; all 11 scenarios in the
corrected candidate now also return `zed`:

| Scenario | Go | compA candidate | pre-0079 baseline | corrected candidate |
| --- | --- | --- | --- | --- |
| `Object` direct `""` | `zed` | empty | `zed` | `zed` |
| `Object` getter `get ""` | `zed` | empty | `zed` | `zed` |
| `Object` computed `[EMPTY]` | `zed` | empty | `zed` | `zed` |
| `Object extends EmptyBase` | `zed` | empty | `zed` | `zed` |
| `Shape` own getter | `zed` | `zed` | `zed` | `zed` |
| mapped own `""` | `zed` | `zed` | `zed` | `zed` |
| callable `Object` + `Function` extension | `zed` | empty (skipped ObjectType fallback) | `zed` | `zed` |
| `CallableFunction` extension | `zed` | empty | empty (pre-existing gap) | `zed` |
| `NewableFunction` extension | `zed` | empty | empty (pre-existing gap) | `zed` |
| cross-script `globals.d.ts` `Object` extension | `zed` | empty | `zed` | `zed` |
| external module `declare global { interface Object }` | `zed` | empty | not probed | `zed` |

The last two CallableFunction/NewableFunction rows were a pre-existing tscs gap surfaced by the
review contract, not introduced by 0079; the corrected query-recovery path now matches Go there as
well. Public diagnostics remain syntax-only (`{1003:2}` for the paired incomplete accesses), as
expected from query-recovery diagnostic truncation.

## Correction and rejected first detector

The corrected `Checker.ResolvePropertyAccess` fast path is enabled only when **no user declaration
in the program's modules/ambient modules can supply an empty-string member on `Object`, `Function`,
`CallableFunction` or `NewableFunction`**. The check walks top-level script/global interfaces and
`declare global` blocks, recognizes string/template empty literals, getters/setters, computed
literal empty keys, conservatively treats unresolved user computed keys and user heritage clauses
as potential empty keys, and caches the result per checker. It does not consult/merge bundled
library type symbols on the fast path. Own properties, index signatures, mapped types and all
non-recovery property access remain on their existing paths.

An intermediate corrected attempt scanned merged `InterfaceSymbol.AllDeclarations` after calling
`BundledLibraryLoader.TryGetType`; it restored counterexample correctness but kept the WarmLab
broken fixture at **7.5258 ms** P50 because that lookup still triggered library merge/resolution.
That attempt was rejected. The final AST-only user-declaration scan restores the fast path:

| Dev-host probe (3 warmup + 30 measured) | P50 | Labels / diagnostics |
| --- | ---: | --- |
| compA baseline `account.;` reference (unchanged compA evidence) | 8.5255 ms | `active,id,name` / `{1003:1}` |
| rejected merged-symbol detector (`timing-fixed-broken.json`) | 7.5258 ms | `active,id,name` / `{1003:1}` |
| final AST scan fast path (`timing-fixed-broken-v2.json`) | 0.7340 ms | `active,id,name` / `{1003:1}` |
| final clean control (`timing-fixed-clean-v2.json`) | 0.6817 ms | `active,id,name` / `{}` |

The source comment records Go provenance (`getPropertyOfTypeEx` checks
`CallableFunction`/`NewableFunction` before `Object`, then caller suppresses only the final missing
diagnostic for empty text). No cross-snapshot syntax/binder/checker reuse was introduced.

## Verification

- Offline single-node Release builds (`-m:1 -nr:false`, shared compilation disabled): 0 warnings /
  0 errors for tests, probes and final WarmLab build.
- `ProjectAnalysisCoreQueryTests`: **26/26** passed (`artifacts/night/compB/outputs/trx/core-query-compB-targeted.trx`),
  retaining the compA completeness/generation/cold/concurrency/cancellation Facts and adding
  positive regression coverage for empty Object property/getter/computed/inherited/mapped/own
  paths, Function/CallableFunction/NewableFunction extensions, cross-script declarations and
  external-module `declare global` augmentation.
- Real stdio LSP incremental/local-reuse targeted tests: **4/4** passed
  (`artifacts/night/compB/outputs/trx/lsp-incremental-compB-targeted.trx`).
- Completion protocol regression: **23/23** checks PASS (`lsp-completion-compB.json`).
- Full `tools/Lsp/test-lsp-smoke.ps1 -Configuration Release -NoBuild`: all 8 smoke PASS groups
  (`lsp-smoke-compB.log`), including hover, Core queries, lifecycle, cancellation, EOF/truncated
  frames and stdio overlay diagnostics.
- WarmLab self-test: **11/11** valid complete JSON (`warmlab-selftest-compB-final.json`, 1,749 B).
  The earlier compA `warmlab-selftest-r2.json` was confirmed truncated by an early-stopping
  PowerShell pipeline; it remains untouched as old evidence and is not relied on here.
- WarmLab functional differential `--rounds 3 --warmup-rounds 1 --server-order go-first` against
  fixed Go: `warmlab-inc-3p1-go-first-compB` and `warmlab-local-3p1-go-first-compB` both **PASS**,
  one PID/server, 4/4 health checks, 3/3 measured + 1 warmup, 0 critical, 38 informational,
  0 server errors/timeouts, range sync `syncKind=2`, 40 `didChange` per client.

## Evidence

Independently separated under `artifacts/night/compB/` (`inputs/` query/timing probes and fixtures,
`outputs/` candidate/prepatch/final/Go-comparison JSON, TRX, LSP reports/logs, WarmLab product
output/differential, `baselines/` fixed Go LSP and prepatch reference outputs); compA evidence was
not modified.

| Evidence (under `artifacts/night/compB/`) | SHA-256 |
| --- | --- |
| `outputs/review-candidate-object-empty-property.json` | `39CE097AE12AA9AA2C240521824E95ECFC9998B625387C4B4BB1D5354B93DC6E` |
| `baselines/review-prepatch-object-empty-property.json` | `715491A8EA00941F73614A76B4BAA306F3E4BF72C17AB7A61767D504971F82C5` |
| `outputs/review-final-object-empty-property.json` | `715491A8EA00941F73614A76B4BAA306F3E4BF72C17AB7A61767D504971F82C5` |
| `baselines/review-go-object-empty-property.json` | `76D00DBF1998925774118E6A2238F05CFEEA894D0FEEE833A4D40153EBD3E6CE` |
| `outputs/review-final-object-empty-getter.json` | `A24CAB6FBB25E93EA314EA11F1D810B5F4B3B03C604DA2916A1F80F818E282C3` |
| `outputs/review-final-object-computed-empty.json` | `6BC7220CC4291300885B89BD16B41511104F1050EF756FAFE5161ECA3C136BE1` |
| `outputs/review-final-object-inherited-empty.json` | `D818C3B2192A15D7D3D5EC9B90848F195EC95C024FA87143A0C50ECD04FA7E6C` |
| `outputs/review-final-callable-object-empty.json` | `1A779AEA88FB65CCF1CB8D2DBEEB511B2868F343E0C832C01FE032B4A7C5BE19` |
| `outputs/review-final-object-declare-global-module.json` | `29CE5AD1D5BB4957229281783950E874BAC4424071BC538D6F204050FD738064` |
| `outputs/timing-fixed-broken.json` (rejected detector) | `B60053DD4FDE71AC1915F571A764BB3D40CCF82C3F25E40DCE8BAB3C56451B47` |
| `outputs/timing-fixed-broken-v2.json` (final) | `037DAA113867EE38F4C3D2D0877265D19A818D44438AAC407308BD1C1EA8B277` |
| `outputs/trx/core-query-compB-targeted.trx` | `9511E15F8F4868CF66A73492C3FF843C7A0BEDC1A06E22207A4008220CFEF569` |
| `outputs/trx/lsp-incremental-compB-targeted.trx` | `581459A3F400716CDDC769F9CE4BE3F636C3C8F194137AB1A3530EEFC168ACFF` |
| `outputs/lsp-smoke-compB.log` | `75B484AEF06BC338A0D90F6F956C814F9F6905088037AAD985865674DBBC097E` |
| `outputs/warmlab-selftest-compB-final.json` | `1B7C2DD62FD1D031BE736E4D7B3080E9B023D343FABEE557931BB96142A53B5E` |
| `outputs/warmlab-inc-3p1-go-first-compB/summary.json` | `DD6E8032F5CAB937833957F452DB855B623559386B639C5204A67521E692BAC2` |
| `outputs/warmlab-local-3p1-go-first-compB/summary.json` | `7BF0767E1B194A22CB2BB93883F3BF6F669BF62AD2D38F7A691E62E4AC5FE30F` |

## Boundaries

The quick check covers custom empty keys on the four global callable/object prototype interfaces
from user modules and ambient modules; bundled library declarations are trusted as fixed program
inputs and are not scanned on the fast path. User computed keys whose emptiness cannot be proven
statically conservatively take the full lookup path. Development timings are not paired formal
measurements; the normal full correctness gate on a quiet dedicated host remains required before
integration or any performance claim. No full xUnit, commit, push, release, version or deployment
change was performed.
