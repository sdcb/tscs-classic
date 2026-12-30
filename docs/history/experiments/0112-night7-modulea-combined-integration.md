# Experiment 0112: night7 moduleA integration, isolated vueIncB and combined gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night7

- Status: **Accepted combined gate for moduleA only.** Authoritative clean round `artifacts/night/night7/runs/r7b` exited 0 on clean HEAD `ed1035f1a1521cc3aea1d4374d05647272ee4bdd` against adjacent night6 `artifacts/night/night6/runs/r6` (AOT `2633D6C4B80273A7DCDC70ADE899C0A663A16212855FAEF697CD4C50351BAF72`). The first full round `runs/r7` failed only the adjacent audit compatibility check for the night6 five-case improvement report and is retained unchanged; no evidence was overwritten.
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Starting HEAD `b72d898` (night6 final); isolated ignored root `artifacts/night/night7/` with separate `inputs/`, `baseline/`, and `runs/`.
- Product disposition: moduleA is integrated; vueIncB was attempted, real multi-generation acceptance exposed an unresolved Vue Checker callback mismatch, and the exact source/tool/test delta was reverted and preserved as a recoverable patch. vueLeaf remains rejected/HOLD per Experiment 0111.
- Boundaries: no subagent, cross-thread message, goal, network, cleanup/deletion, old-evidence rewrite, sibling-tree write, push, release, version change, deployment-config change or project-name special case; all tracked edits used `apply_patch`, and all builds/tests used single-node MSBuild `-m:1 -nr:false`.

## Commits

- `bfcb0ea` `feat: integrate moduleA resolution-mode declaration member resolution` — exact moduleA delta: `Compilation.cs`, `ModuleGraph.cs`, `ModuleBinder.cs`, new `NodeNextResolutionModeMemberResolutionTests.cs` (+360/-3, 13 Facts). Targeted moduleA/related cohort **111/111**, TRX `artifacts/night/night7/runs/targeted-moduleA/trx/moduleA-targeted.trx` SHA-256 `2C23CB999657E1F85008E685C8F8A3E3725F7975DEF42DEDEF541772DAED8247`.
- `9f90c18` `feat: integrate vueIncB ambient unresolved and path accounting` — exact joinedB-to-vueIncB delta from read-only `../n31-vueInc`: four Core/tool files plus two new test files (9 files, +732/-61). Targeted cohort **93/93**, TRX `artifacts/night/night7/runs/targeted-vueIncB/trx/vueIncB-targeted.trx` SHA-256 `01F93361F3C36D9E97BCFCE1BDAB581B69856E9BD5BDF788BC5FC58288582441`.
- `79e3e86` `revert: isolate vueIncB after real checker callback mismatch` — exact inverse of `9f90c18`; final tracked source/tests/tools equal `bfcb0ea` (moduleA only). Recovery patch `artifacts/night/night7/vueIncB-recovery/0001-feat-integrate-vueIncB-ambient-unresolved-and-path-a.patch`, 63,670 bytes, SHA-256 `169317E2CBDB1F9D2B56D2842781C5367C8BCC092C2F4BCBD8E56BFCB8F1F364`.
- `ed1035f` `docs: record Experiments 0108-0111 night7 moduleA and isolated vueIncB` — renumbered moduleA/vueInc/vueIncB/vueLeaf provenance. Follow-up documentation commit records this Experiment 0112 and the combined gate (no source change).

## vueIncB isolation evidence

- Real joinedC acceptance used the staged `tools/IncrementalObserver` and real Vue/Hono r6 projects with cold/warm diagnostics, loaded-library order and real Checker callbacks. Output is retained at `artifacts/night/night7/joinedC/hono6-vue6/` (summary SHA-256 `2B5805EA9056806D3B15C5D211A7AC52E6A323FA3CCE702C9313730BD14C72C3`, `passed=false`).
- Hono **6/6** generations passed: 53/53 diagnostics, 47-library order equal, Checker callbacks consistent each generation (204, 63, 32, 12, 203, 203), including local reuse and end-to-end cycle fallbacks.
- Vue **3/6** generations passed (generations 0, 3, 4); generations 1, 2 and 5 with decision `FullRebuild` and `LoadedLibraryClosureChanged` had equal cold/warm 42 diagnostics and equal 36-library order, but `checkerCallbacksConsistent=false`: expected/cold/stats total **163** (project 127 + bundled 36) versus actual warm callbacks **177** (project 128 + bundled 49). No tolerance or audit was weakened.
- Because the real Checker path was not equivalent, vueIncB was isolated before the combined gate. `runs/targeted-vueIncB` and the failed joinedC output are retained only as troubleshooting evidence, not as accepted product evidence.

## Combined full gate (`runs/r7b`)

- Clean offline single-node Release build: exit 0, clean worktree at `ed1035f`; frozen runner hash verified/restored by the gate.
- Serial full xUnit: **4,434/4,434** passed, 0 failed/error/timeout/skipped, outcome `Completed`; TRX SHA-256 `B08BEFDD0BD9E758A1BFCBB4DAF89B0270A3EAF1915E7A1EAAC80531C2FB5FE0`.
- IncrementalTargeted: **56/56**, TRX SHA-256 `97EB1C4E1D3C8C6A2B647713F42EFF613AE39869792E7BC8D8685C27BF9FB3C4`.
- Native AOT: `artifacts/night/night7/runs/r7b/publish/win-x64-aot-r7b/tscs.exe`, SHA-256 `33F0744286AFBB327CC4497288E33D37C74E9877285D97B252B761B98F191373`, **18,859,008 B**, Version 0.4.0. The failed `r7` build produced a distinct output hash `A8F281A368B82F4AD2094C5F9AD71B6B29F545D09E0B4ECDD346D7B3E2F0A166`; final evidence binds only `r7b`.
- Probes: matrix 9/9 night6-exact (8/9 Go-exact with unchanged known `file-order` residual), emit 3/3 night6-exact (unchanged known Go declaration-emit differences), alias 6/6 equivalent with outputs matching and inputs unchanged. Comparisons: matrix SHA-256 `64002BA07F357969DA53F68714DB9193E60A4E6A5F15AC538E56E32C97296D73`, emit `5DD348F6F91052BA5807B793C165AA701B686057EC7323558DC27FF17874BDC2`, alias `406B4602F75584AE9DCD3E98E4F9B9C84A6BD1CCAA68CE4FBBA088080AF63876`.
- TypeNeg: 60 cases, Go-exact **45**, night6 reference-exact **60/60**, 0 added/removed/regressed; `type-neg/gate.json` SHA-256 `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- HostSmokes: LSP and Watch passed; `smokes/summary.json` SHA-256 `80BCB8DD7FCA2D665253A0FF794352B4C7349446E66CBE9776B4961839993893`.
- `git diff --check b72d898..HEAD` is 0 after the documentation commit, including removal of the pre-existing trailing blank-space line in Experiment 0109.

## blind105 four-case acceptance

- Result vs night6: **61 pass / 28 fail / 16 skip → 65 pass / 24 fail / 16 skip**; candidate projections: 101 identical / 4 changed / 0 added / 0 removed; oracle projections: 105/105 identical; stdout exact Go **84→88**; full candidate projection exact Go **88/105**.
- The old strict audit is retained unchanged and deliberately exits **1**: `audits/blind105-per-case-audit-v2.json` SHA-256 `28BD5B345370F8EF2A4A2245C5FA8BC4B964D4174F40C89B72F9DC7804AF58A0`, `allPerCaseIdentical=false`, 101 candidate/status identical, 105 oracle identical, 4 changed. Strict process logs are under `logs/subprocesses/audit-blind105.strict.*`.
- New independent per-case audit `audit-blind105-four-case-improvements.ps1` passes: `audits/blind105-four-case-improvement-audit.json` SHA-256 `795D3912AEAD9E773D84D2DFC776160D72F79FA6B877E12AA5EBC3F5E838F259`, `improvedCaseCount=4`, `unchangedCaseCount=101`, `baselineStdoutExactMatchesOracle=84`, `currentStdoutExactMatchesOracle=88`, `currentFullProjectionMatchesOracle=88`, all other 101 cases and all stable official source/expected/config fields identical, all 105 oracle projections identical to night6.
- The only four changes are `blind13x6/nodenext/nodemodulesimportmodedeclarationemit1-1398504a` under `module=node16`, `node18`, `node20`, `nodenext`; each is fail→pass with candidate full projection/exit/stdout/stdout-hash/stderr/diagnostics/artifacts exact to fixed Go. Candidate stdout SHA-256 is `7DAFEC2893AA287574E433BE354F42539D0715541017652CBE14B6F99BB1E8B4` for `node16` and `59A33434AE87242DD3183ED43DE0DF18A8DE3792E5858F3E0CC27029A97B92B9` for `node18/node20/nodenext` (baseline had `394AD49E…93E` / `E7988252…CEE` and failed `candidate-diagnostics-match-oracle`).

## official949 adjacent parity

- Official949 has **0 changed cases** relative to night6 across all ten suites: `754 pass / 65 fail / 130 skip`, candidate full projection/stdout/diagnostics/status **949/949 identical**, oracle projections **949/949 identical**, stdout exact fixed Go **949/949**.
- Strict `audit-official949-diagnostics.ps1` passed unchanged; `audits/official949-per-case-diagnostics-v2.json` SHA-256 `7CB494C6686A36EC3E484A58031C72898A04FC9FEAC98C5D8D2B7E6409C4B6FD`. In addition to the old strict branch, adjacent audit accepts the night6 round only through its verified `official949-five-case-improvement-audit.json` (5 improved, 944 unchanged, 949 stdout exact Go), while requiring night7 itself to be strictly 949/949 identical to night6. No official baseline or expected result was edited.

## R6 four-project and 922-artifact gate

- Default check and emit residual diagnostics: Vue **42→42**, Hono **53→53**, routing-controllers **0→0**, ts-essentials **0→0**; each project check/emit **0 added / 0 changed / 0 removed**, immutable inputs identical, binary unchanged during run.
- Authoritative full-stdout v3 comparison `comparisons/r6-check-emit-vs-night6-v3-full.json` SHA-256 `DA3D8AB6445B18B7A45E4BA6FC8DEE645DE9DB91CCAA209C26E3340A94374C6D`: anchors clean, projects completed, inputs identical, no added diagnostics, artifacts identical, `noNewRegressions=true`.
- Direct-Go audit `audits/r6-artifacts-direct-go-v2.json` SHA-256 `2B73018CF10D78936C260D583020E2EBC76966FB20D17B79D0C21A10979E0214`: **922/922** artifacts byte-identical to fixed Go (**461/461 JS + 461/461 maps**), 0 missing/extra/changed/regressed.

## Audits and retained failure

- Round summary `audits/round-audit-summary.json` SHA-256 `CAFFDB87AF0624CADEEB75C77B4843F427BB8ED596043498F3E9E93EA44170C5`: all gates true, blind strict exit 1 recorded with independent four-case audit passed, official strict parity true with 949 stdout exact Go and statuses 754/65/130, R6 true, TypeNeg/incremental/HostSmokes/adjacent true.
- Adjacent audit `audits/adjacent-round-audit.json` SHA-256 `568931716E52F285FD0C1ED01D088DB1D11A86E57AB1BD86E4088E4E2154B1CE`: **25/25** checks passed, 0 failed; explicit frozen evidence manifest verified **12/12** files with 0 mismatches and isolated input manifest **238/238** files with 0 mismatches.
- `runs/r7` is preserved as the first full attempt: all builds/tests/comparisons passed, but adjacent audit check `previousOfficial949GatePassed` rejected night6 because its stored strict official audit correctly showed 5 documented improvements over night5 and `allCandidateFullProjectionsIdentical=false`. Adding the verified previous-round improvement compatibility branch fixed the audit without changing product or any recorded result; read-only rechecks are preserved under `runs/r7-audit-recheck-02` and `runs/r7-audit-recheck-03`, followed by the fresh complete `runs/r7b` PASS.

## Remaining

- vueIncB is not in the final product. The unresolved Vue warm Checker callback closure mismatch (177 vs 163 on FullRebuild generations 1/2/5) requires a separate fix before re-integration; recovery patch and failed real evidence are retained.
- vueLeaf remains HOLD/rejected (no old-library preload or Vue real-source checker skip).
- Frozen105 still retains **24 fail / 16 skip**; official949 retains the unchanged **65** oracle-versus-frozen-baseline discrepancies; R6 retains Vue **42** and Hono **53** diagnostics. These are unchanged residuals, not new regressions.
- No formal performance claim, push, release, version change, deployment change or cleanup/deletion was performed.
