# Experiment 0120: night9 compJoin + festB combined integration and full gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night9

- Status: **Accepted combined gate.** Authoritative clean round `artifacts/night/night9/runs/r9` exited 0 on clean HEAD `1dc4dfaec2148e9cb64913efd55a38adb1d72c05` against adjacent night8 `artifacts/night/night8/runs/r8` AOT `18CDB7C14B60B077EB72BA0FCFA388412916F77AE403640AC304FA0D3C33E0D1` (19,583,488 B). Starting HEAD was `91a8efb` (night8 final docs).
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Inputs, baselines, probes and outputs stay under `artifacts/night/night9/`; night1-night8 and sibling trees were read-only.
- Scope: compJoin prepared same-generation graph reuse plus demand-gated real-LSP query capture/accounting, and festB conditional tuple-rest recursion stability with cache-key identity correction. hostIncB/raceB and joinedB behavior remain present.
- Boundaries: no subagent, cross-thread message, goal, network, cleanup/deletion, old-evidence rewrite, sibling write, push, release, version change, deployment change or project special case; source/doc edits used `apply_patch`; builds/tests used offline package source and single-node MSBuild `-m:1 -nr:false`.

## Commits and candidates

- `6da1d32` `feat: integrate compJoin prepared graph reuse and demand-gated query capture` — 12 files, +1322/-135; source Experiment 0118. Preserves moduleA resolution mode, hostIncB `applyCommandLine`, joinedB graph capture and hostD/Watch behavior.
- `8c54d63` `feat: integrate festB tuple-rest recursion stability and cache identity fix` — 5 files, +267/-22 including new `ConditionalTupleRestRecursionRegressionTests.cs`; source Experiment 0119. The narrow type-fest stability fix and cache-key identity fix are integrated together with invalid-rest diagnostics preserved.
- `1dc4dfa` `docs: record Experiments 0118-0119 night9 candidates` — renumbered experiments and index. Follow-up docs commit records this Experiment 0120 and night9 results (no source change).

## compJoin independent verification

- Focused new features **5/5**, TRX `runs/targeted-compJoin/trx/compJoin-focused.trx` SHA-256 `89C157C8C6BFB9DAE84569196A54F664ED023FF24F882E8D8E761CB14823F484`.
- Integrated relevant cohort **194/194**, TRX `runs/targeted-compJoin/trx/compJoin-integrated-cohort.trx` SHA-256 `01950D1E0B07BE577B5672376E6F92BDDD4AAD5D105C97548914B4221C22BF03`.
- Fresh `StageCountProbe` output `compJoin/outputs/stage-count/stage-count-candidate.json` SHA-256 `C037085FCB8510997D3C9C8C7A6D0730147196D128C3A27EAD7978A1FC70128F` (pre-change baseline preserved under `compJoin/baselines/stage-count-prechange.json` SHA-256 `26522878568EA1393EAB32180C853825FBADB68100203CA6C616F1188BCC84E9`): no-query broken diagnostics-only raw `ModuleGraph/ModuleBind/BundledLibraryLoad/SemanticCheckEntry/TopLevelStatements` **8/28/10/1/0**; demand-merged immediate completion **8/28/10/3/2** with diagnostic semantic entries **1**; repeated completion on same snapshot **0/0/0/0/0**; restore control **8/28/10/2**; warmup diagnostic graph **8**. `graphGateHit=true`, `queryRegisteredBeforeRelease=true`, two diagnostic notifications before merged completion and zero after repeat, labels `active,id,name`, exact `TS1003` range 13:8-13:9.
- Fresh WarmLab on candidate `tscs-lsp` and pinned Go (`compJoin/warmlab/`, inputs/outputs/baselines separated): `two-module` PASS; `connected` scenario validation **13/13** and cold controls **8/8**, including parse-error `FullRebuild/GraphCaptureUnsupported:1 checked=5 entries=4` and recovery `SessionIneligible` entries 5; `components` validation **14/14** and cold controls **10/10**, including parse-error `checked=4 entries=3` and local reuse recovery. Summary SHA-256: connected `8F3A6C8789F33E361C510C676CCC303378E88815EE2FAB245FDE0D4FAA67B268`, components `47CA6EE9515138E258C9CEA90C282F0D10E502378375E7D58C29CD9FF11A2F9A`, two-module `95C8BADB978345DE47B6BE720B39F5C2049BA2F906A9B0D3E2050E9A8CE2E0E1`.
- Observer 320-step suites with seed `20261230`: default `semantic-suite` **6 scenarios / 345 generations / 3,477 assertions**, checked 2,814, skipped 1,015, fallbacks 170, report `compJoin/outputs/observer/semantic-suite-320/outputs/report.json` SHA-256 `633FB5ECC339490F2AD39D80790BE28E5A40780F2600CD5DF92F021CA28F1B0F`; local `semantic-local-suite` **7 / 351 / 3,544**, checked 1,898, skipped 2,626, fallbacks 102, report SHA-256 `28374DB8252BB6C70DE7BFB449AFAF68CB35DD4D793E669167A95BE2A8EACDC1`.
- Memory/error-recovery boundary `compJoin/outputs/memory-boundary/report.json` SHA-256 `F98DE32BAB2CC61054805850542D6A2DEF7E7ECE778AEDD3A30C6AD1B29BC100`: 12 warmup + 96 stress generations, 12/12 cold parity, 27 prepared analyses, 81 no-query generations, synthetic OOM recovered as parse-errors, syntax cache cleared after OOM/dispose, **0/167** weak references alive after generation/session disposal and GC, heap delta -0.073 MiB (16 MiB bound). This demonstrates no cross-generation semantic/checker/syntax-cache sharing.

## festB independent verification

- New regression class **6/6**, TRX `runs/targeted-festB/trx/festB-new-class.trx` SHA-256 `0D2682CF8D88CDAC99E3D17CFA446FF53452E2FE107311F697935A840387DD7C`; related conditional/tuple/deferred/mapped cohort **307/307**, TRX `runs/targeted-festB/trx/festB-related.trx` SHA-256 `CD8F938DA2C5E21F915ADE8F391FB03EECE3DBC6B0812999F7ACB893118D35F6`.
- Restricted-process AOT smoke `festB/outputs/restricted-smoke-r9-aot/comparison.json` SHA-256 `87F947190F58286FC482D287BD892A823211D99D99AF01992726FB8F8A13FEC9`: Windows Job Object attached for both candidate and Go, process/job limits 1 GiB/1.5 GiB for full type-fest and 512 MiB/768 MiB for single-file cases; **8/8** normalized stdout and exit codes exact to pinned Go. Full type-fest completes **exit 2 in 0.59 s**, no timeout/OOM, emitting the 3 expected diagnostics. The 6-line recursive tuple-rest counterexample (`minimal-generic-rest.d.ts`) exits **0**; normal cache-pollution error `04-narrowed-cache-collision.d.ts` still emits the unique **`TS2370 (4,6)`**; `06-depth-leak-guard` retains exact `TS2574` + `TS2370`; invalid-rest diagnostics retain all three `TS2574` positions; constrained/normal controls exit 0.
- Apphost restricted run `restricted-smoke-r9c/comparison.json` SHA-256 `5A1DD0674806286A47C273DF16EAAD33455AC284984A0C8DF6515EBDC7E1B4B3` also passed 8/8 before the final AOT rerun. Earlier harness attempts `restricted-smoke-r9/` (nullable annotation compile error) and `restricted-smoke-r9b/` (null empty-stdout handling) are retained unchanged.
- Residual documented boundary `40-narrowed-deep-params-rest.d.ts` remains unchanged and is not broadened by this integration.

## Combined full gate (`runs/r9`)

- Clean offline single-node Release solution build: exit 0, clean worktree at `1dc4dfa`.
- Serial full xUnit: **4,452/4,452** passed, 0 failed/error/timeout/skipped, outcome `Completed`; TRX SHA-256 `DDCBED3EFB0CC1BE1B921A14CABC209F9BB63C927773AC03487CB40298D57EB3`.
- IncrementalTargeted: **62/62**, TRX SHA-256 `2BF73192FE505DAD925E3BF01DBC0AFDE28AEE588FC8EA20B969AFE5881794CE`.
- Native AOT: `artifacts/night/night9/runs/r9/publish/win-x64-aot-r9/tscs.exe`, SHA-256 `1E86171FFC6029F7F947399B00A0444D6A1AE2BACF0F1192133EA11F73BCE095`, **19,774,976 B**, Version 0.4.0; delta vs night8 **+191,488 B (+0.978%)**.
- Probes: matrix 9/9 night8-exact (8/9 Go-exact, unchanged known `file-order` residual), emit 3/3 night8-exact, alias 6/6 equivalent/outputs/inputs match. Comparison SHA-256: matrix `DD742D24B1983DA72206967F607BDB874FF343D56B349B5C809BC9941EA356B8`, emit `059F79C99F11B06775347DCD6381E97CC4321EA7711BF9B19E39196A53369361`, alias `6B44C17C826C185727A45C128731C64E589F93670734DB82F54A17A4B1E320F5`.
- TypeNeg: 60 cases, Go-exact **45**, night8 exact **60/60**, 0 added/removed/regressed; `type-neg/gate.json` SHA-256 `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- HostSmokes: LSP and Watch passed; `smokes/summary.json` SHA-256 `6482F10989A7281BF32A3055B7F52A3C6B38EBEEBD3B14F4377E3805EAE0827C`.

## blind105, official949, R6 and final audits

- blind105: **65 pass / 24 fail / 16 skip**, candidate/oracle/status **105/105 identical** to night8, stdout exact Go 88, 0 changed; strict audit SHA-256 `A556F90A4C53599808CC6CCEC6A85B2455CF7EB201F210E4F00EAD35ED3B853D`. Prior night8 blind gate accepted via its strict branch (`strict=True improvement=False`).
- official949: **754 pass / 65 fail / 130 skip**, candidate full projection/stdout/diagnostics/status **949/949 identical**, oracle **949/949 identical**, stdout exact Go **949/949**, 0 changed; strict audit SHA-256 `DAF8E96ACA601FE8B75DAB36440773A512158F10A933F099E2ECC7B653B6D0A9`.
- R6 default check/emit: Vue **42->42**, Hono **53->53**, routing-controllers **0->0**, ts-essentials **0->0**, 0 added/changed/removed; v3 `comparisons/r6-check-emit-vs-night8-v3-full.json` SHA-256 `F9660F6BC80D33604CCB24066E50F9CEF94C643CF8ED45C9D883386184EFACC1`; direct-Go audit SHA-256 `9E13BA86DF33D4941F4C23DAA5068B735F50A361DC8753EFB203C195315CD7D0`: **922/922** byte-identical (461 JS + 461 maps), 0 missing/extra/changed/regressed.
- Round summary `audits/round-audit-summary.json` SHA-256 `7E84027849C1B618B88ED2BFB5B6BE23E4A2334004A954B76A7D1ABA19044E89`: all gates true. Adjacent audit `audits/adjacent-round-audit.json` SHA-256 `ADE5B5A13D3E19355EAB22DAE84933896582EFB06BE93EBE91D1BE69B7167539`: **26/26** checks passed, 0 failed; frozen evidence manifest **12/12** and isolated input manifest **212/212** verified.
- `git diff --check` from starting `91a8efb` through final documentation HEAD is 0.

## Remaining

- Residuals unchanged: official949 65 oracle-versus-frozen discrepancies, R6 Vue 42 / Hono 53, frozen105 24 fail / 16 skip. festB residual simplified probe `40-narrowed-deep-params-rest.d.ts` (Go 0 / tscs TS2370) remains outside this target.
- Experimental CLI watch `--incremental-local` remains a review-stage tscs switch with no emit/`.tsbuildinfo`; no new formal performance claim. raceB persistent Watch still relies on native watcher notifications after startup revalidation.
- No push, release, version/deployment change, network access, cleanup/deletion, subagent, cross-thread message or goal was performed.
