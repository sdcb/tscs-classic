# Experiment 0117: night8 raceB + hostIncB combined integration and full gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night8

- Status: **Accepted combined gate.** Authoritative clean round `artifacts/night/night8/runs/r8` exited 0 on clean HEAD `c70ed73bcf3fff333f75234ebb4d9b0b931c2d2a` against adjacent night7 `artifacts/night/night7/runs/r7b` (AOT `33F0744286AFBB327CC4497288E33D37C74E9877285D97B252B761B98F191373`). Starting HEAD was `518420f` (night7 final docs).
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Ignored inputs, baseline pins, scripts and outputs stay under `artifacts/night/night8/`; night1-night7 and all sibling trees were read-only.
- Scope: raceB Watch root/owned-output missed-event fixes, hostIncB explicit experimental CLI `--watch --noEmit --incremental-local` mode, and historical evidence2 rollup (five Hono scenarios plus paired cold/local reanalysis). No candidate required rollback; no test or audit was weakened.
- Boundaries: no subagent, cross-thread message, goal, network, cleanup/deletion, old-evidence rewrite, sibling write, push, release, version change, deployment change or project special case; source/doc edits used `apply_patch`; builds/tests used single-node MSBuild `-m:1 -nr:false` and offline package source.

## Commits and candidate records

- `57912b3` `feat: integrate raceB watch observation revalidation` — 3 files, +443/-31: `tools/Watch/Program.cs`, `WatchFollowupRegressionTests.cs`, `CliWatchIntegrationTests.cs`. Includes Experiments 0113 (root capture-to-watch and idle-timeout revalidation, atomic waiter cleanup) and 0114 (owned-output overlap quiescence with reparse/loop guards).
- `1479a13` `feat: integrate hostIncB experimental CLI watch semantic-local mode` — 7 files, +288/-36: immediate post-parse exact-three-option gate before help/version exits, `applyCommandLine` propagation through `SemanticIncrementalSession` and incremental fallback snapshots, experimental help/README/developer-guide usage, and process/gate regressions (Experiment 0115).
- `c70ed73` `docs: record Experiments 0113-0116 night8 candidates` — renumbered source experiments and index; Experiment 0116 preserves the historical evidence rollup/documentation only.
- Follow-up documentation commit records this Experiment 0117 and the night8 results (no source change).

## Directed verification

- raceB Watch cohort: **44/44**, TRX `runs/targeted-raceB/trx/raceB-watch-cohort.trx` SHA-256 `F678488F99D3ACC7C6120CDB7952C0679AA811D0C945188610D9F5596B9E4621`.
- Fresh deterministic raceB probes under `artifacts/night/night8/raceB/` (summary SHA-256 `F6780494E405A8757C88355F200521BA8204DBD349C7CB65F85112FB7DAB2AC3`): overlap rebind baseline candidate-prefix **0/6** vs fixed candidate **6/6**, producing both `src/gen/a.js` and `src/gen/gen/b.js` with empty stderr; root rebind baseline **6/6** and fixed **6/6**; 700 ms idle window unchanged.
- hostIncB merged cohort: **96/96**, TRX `runs/targeted-hostIncB/trx/hostIncB-cohort.trx` SHA-256 `560173E7E220202A2392533F796380A2E9AFFFEF305A6F6727A3F64FF77E8DC4` (CLI watch gate/process, ordinary CLI, LSP incremental, standalone Watch modes, local-reuse core and joinedB regression).
- Historical evidenceN/evidence2 copies under `artifacts/night/night8/evidenceN/` and `artifacts/night/night8/evidence2/` each verify their `SHA256SUMS.txt` with 0 mismatches; no product code derives from this historical record.

## Combined full gate (`runs/r8`)

- Clean offline single-node Release solution build: exit 0, clean worktree at `c70ed73`.
- Serial full xUnit: **4,441/4,441** passed, 0 failed/error/timeout/skipped, outcome `Completed`; TRX SHA-256 `57506BE123708A7600FECDEB8494565A848F3F62BA5EA685E34C8473321F8BBB`.
- IncrementalTargeted: **60/60** (night7 56 plus four raceB WatchFollowup Facts in this filter), TRX SHA-256 `0E711BAF015223C38A81739AE070B61E730B01A857726EC1C31BB61FB501F34E`.
- Native AOT: `artifacts/night/night8/runs/r8/publish/win-x64-aot-r8/tscs.exe`, SHA-256 `18CDB7C14B60B077EB72BA0FCFA388412916F77AE403640AC304FA0D3C33E0D1`, **19,583,488 B**, Version 0.4.0. Delta vs night7 r7b (18,859,008 B): **+724,480 B (+3.842%)**, below the provisional 20,000,000 B / 5% experiment budgets.
- Probes: matrix **9/9** night7-exact (8/9 Go-exact with unchanged known `file-order` residual), emit **3/3** night7-exact (unchanged known Go declaration-emit differences), alias **6/6** equivalent/outputs match/inputs unchanged. Comparison SHA-256: matrix `095304A9C6AE5E016400C03B3B2A49C35B2BF087E133771890359B6B412E4168`, emit `83725CD595727F48F242E9B68A01E6EB58D64785CAAFD9E5A5D2B7C9F46E8529`, alias `AB83A392E0D6168210E5E77309AE246A0D23B73D8B0546B5F22527B92864C0F9`.
- TypeNeg: 60 cases, Go-exact **45**, night7 reference-exact **60/60**, 0 added/removed/regressed; `type-neg/gate.json` SHA-256 `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- HostSmokes: LSP and Watch passed; `smokes/summary.json` SHA-256 `D1AA1E1B40981F69D1AA44541A13A02EEDE2E56BCF4553E8C8CDDA4BCE151E11`.
- `git diff --check` from starting `518420f` through final documentation HEAD is 0.

## blind105 and official949 strict parity

- blind105: **65 pass / 24 fail / 16 skip**, candidate full projections **105/105 identical** to night7, oracle **105/105 identical**, status **105/105 identical**, stdout exact Go **88/105**, 0 changed. `audits/blind105-per-case-audit-v2.json` SHA-256 `C1DC00106B3670AD82D3F629468833C6DC918983EEDBF11D8B04AEB585857C60`.
- Previous-round blind state was adapted before the gate: night7 r7b strict blind report is intentionally non-identical to night6 (4 verified improvements) and is accepted only through its verified `blind105-four-case-improvement-audit.json`; adjacent audit records `previousBlind105GatePassed passed=True strict=False improvement=True status=65/24/16`. Current night8 strict blind parity is **105/105 identical** to night7.
- official949: **754 pass / 65 fail / 130 skip**, candidate full projection/stdout/diagnostics/status **949/949 identical** to night7, oracle **949/949 identical**, stdout exact Go **949/949**, 0 changed. `audits/official949-per-case-diagnostics-v2.json` SHA-256 `B70ED6CAA46481E0C786C68DC618223CA42933B90BD2747EDFB4C8F7B6F8866E`.
- No frozen manifest, oracle, official manifest/baseline, expected result or old strict audit report was edited.

## R6, audits and historical docs

- R6 default check/emit: Vue **42->42**, Hono **53->53**, routing-controllers **0->0**, ts-essentials **0->0**; each project 0 added / 0 changed / 0 removed; inputs identical.
- Authoritative v3 `comparisons/r6-check-emit-vs-night7-v3-full.json` SHA-256 `A0D5775E6DA78E3F355AC9783E23DC9C17ECD8DDB6A8F18C2078608275A2C03F`: anchors clean, completed, inputs identical, no added diagnostics, artifacts identical, `noNewRegressions=true`.
- Direct-Go audit `audits/r6-artifacts-direct-go-v2.json` SHA-256 `2B52BFC94E4BD56598E5C266A160917830573066278DB019D56C75171B2A6D66`: **922/922** byte-identical (**461/461 JS + 461/461 maps**), 0 missing/extra/changed/regressed.
- Round summary `audits/round-audit-summary.json` SHA-256 `B24001B7F9C64CE979B781FFAE4F1F8EF04F5BF5775D621BDA08423685B0110C`: all gates true. Adjacent audit `audits/adjacent-round-audit.json` SHA-256 `CC1DFAA28D30E83FAAA3D50D150A2F5902C871C8540CB008FBE7C0EB29572DD7`: **26/26** checks passed, 0 failed; frozen previous evidence **12/12** files and isolated input manifest **212/212** files verified with 0 mismatches.
- Experiment 0116 preserves the evidence2 historical record only: five Hono scenarios x (3 warmup + 15 measured) = 90/90 correctness/integrity pairs, 75 measured pairs, 15 warmup pairs; three safe-leaf/stable update scenarios are descriptive reductions, while `api-invalidation` and `api-recovery` are negative latency results; `formalClaim=false`.

## hostIncB formal AOT re-run on `r8`

- Independent evidence root `artifacts/night/night8/hostIncB/outputs/`, summary `hostIncB-r8-summary.json` SHA-256 `8F6C88852AFAC84B22BA6AD3C591FD1572C1D54EDDD5B946F3D8D1E9615E6009`; candidate `r8` AOT vs current-mainline night7 r7b AOT; oracle pinned.
- Real-console CLI Watch probes all passed: default noEmit Ctrl+C exit 0 (6 snapshots, stdout SHA `2093D2E9…84351D44`), experimental local reuse Ctrl+C exit 0 (checked 1 / skipped 3, add/delete full fallbacks, no out/tsbuildinfo/TS5096), default and experimental initial-error Ctrl+C exit 2 (default stdout SHA `BA09DA30…837968`). Probe JSON SHA-256: default `EF5673D3C0A2BED0898F604E0CF8EA71B52B2282C39D08F66638508CDA3A5337`, experimental `DFF32A6688E37E8734AFD7C94244D5A8474CE6EDF3091388460EDF9446DEAC6A`, initial-error default `6DAAA1AA87CFD6512AB2EDB2836ECCAC253301E0881B80885A24A0DC2A618712`, initial-error experimental `447ECE4C8D854D71720D4A73FFC283496C9880FDD8C07BD40AF6E0466730D718`.
- Default emit Watch probe on clean `emit-watch` fixture passed with real Ctrl+C exit 0 and wrote `out/other/a.js`, `out/other/b.js`, `out/other/added.js` (stale retained after source delete), `out/stable/consumer.js`, `out/stable/value.js`; no `.tsbuildinfo`, no TS5096. Result `probe-candidate-default-emit-r8/probe-result.json` SHA-256 `7EF14A954149D11CAA85D46C9B1C0B59A8B954FB274D8EA109212D55D91D1A60`. The earlier fixture attempt `probe-candidate-default-emit/` is retained: `minimal-watch` intentionally has `noEmit` assumptions (`allowImportingTsExtensions`, no `rootDir`), so the emit run correctly reported TS5096/TS5011 until a valid emit fixture was used.
- Config-switch/rebuild probe passed (`rebuild-watch-r8/probe-result.json` SHA-256 `19E1ACA7E8CB6F89277C4567900A02029224D3255270E63E47AEE1C0FE7DA8AE`): extended `base.json` strict toggle triggers FullRebuild TS7006 then clean recovery while preserving `--noEmit` (no TS5096); nested add/delete falls back; existing `out/stale.ts` remains excluded and byte-unchanged with exactly 5 snapshots (no loop); no `.tsbuildinfo`.
- Contract/path probe passed (`contract-probes-r8/contract-probes.json` SHA-256 `92B9118FEC4983BAAA28BB9F8464A0CBF42F28B7B806ED663E0427BE95719536`): ordinary CLI stdout/files equal to night7 baseline; custom config path with spaces ready; fixed Go creates `custom.tsbuildinfo` while baseline and candidate ordinary/watch do not; `--incremental`/`--tsBuildInfoFile` and out-of-scope `--incremental-local` remain rejected.
- Argument-order/help probe passed (`arg-order-r8/arg-order-probe.json` SHA-256 `CA1B42C900B010D192053D4B1E5E4575B5C7E1A2F3DBC494F8CFC09DD071EE05`): 24 matrix entries pass, pre-review bypasses reproduced only on preserved pre-review binary, invalid/early-exit cases return TS5023/exit 1, exact valid version/help/order combinations pass, baseline/candidate help differs only by the two experimental lines, input hashes unchanged.
- Packaging/temp install: `packages/Sdcb.TypeScriptCS.Cli.0.4.0.nupkg` **3,125,717 B**, SHA-256 `5A94A39B9CE7B33CB09F05545BCC6E9481D9A811D91B9AB3288A31121B80CADF`, 14 entries including `tools/net11.0/any/TypeScriptCS.Watch.Core.dll` and `DotnetToolSettings.xml`, no standalone `tscs-watch`. Offline local install into `installed-tool/` passed; installed `tscs.exe` reports Version 0.4.0, help contains the two experimental lines, invalid `--incremental-local --version` returns TS5023/1, ordinary compile emits four JS files, and installed experimental Watch Ctrl+C probe passed (`installed-summary.json` SHA-256 `385BB4C31BE89D063EABCF3157AB78B1B626D88FCF13F2ABFF7C1079D0E26F46`).
- Standalone tool modes remain present: standalone `tscs-watch --help` exit 0 advertises `--incremental` and `--incremental-local`; Watch/LSP incremental and safe-emit Facts passed in the 96 cohort and HostSmokes Watch/LSP smoke passed.

## Remaining

- `--incremental-local` remains a review-stage explicit tscs experiment, not tsc `--incremental`; no emit or `.tsbuildinfo` is written on that path, and promotion remains separate.
- raceB persistent watch (`idleExitMs=0`) still relies on native FileSystemWatcher notifications after startup/coverage revalidation; forced mid-run handle loss is recovered at the next idle boundary when idle exit is enabled. No periodic polling was added.
- Residuals unchanged: frozen105 **24 fail / 16 skip**, official949 **65** oracle-versus-frozen-baseline discrepancies, R6 Vue **42** / Hono **53**; no new regression, timeout, quarantine or formal performance claim.
