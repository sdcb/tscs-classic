# Experiment 0122: night10 speedB safe integration and full gate

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night10

- Status: **Accepted combined gate.** Authoritative clean round `artifacts/night/night10/runs/r10` exited 0 on clean HEAD `a837c755399df97e694fbc5f4b8db89ec99e9389` against adjacent night9 `artifacts/night/night9/runs/r9` AOT `1E86171FFC6029F7F947399B00A0444D6A1AE2BACF0F1192133EA11F73BCE095` (19,774,976 B). Starting HEAD was `dd1150c` (night9 final docs).
- Provenance: fixed Go `C:/Users/sdfly/source/repos/typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Inputs, measurements, Hono joinedC and round evidence remain under `artifacts/night/night10/`.
- Scope: only the final speedB `IFileSystem.cs` safe per-logical-flow read consolidation and `SessionBoundaryEdgeProbes.cs` two inheritance Facts were migrated from `../n31-cliA`; compJoin `QueryIndexRecovery`/`UseQueryIndexRecovery`/`SemanticCheckEntryCounter` changes were preserved. Experiment 0079 was already integrated in night1 and was not re-migrated; rejected 0082 is retained only as a rejection summary; no other cliA source file was copied.
- Boundaries: no subagent, cross-thread message, goal, network, cleanup/deletion, old-evidence rewrite, sibling write, push, release, version change, deployment change or project special case; edits used `apply_patch`; builds/tests used offline package source and single-node MSBuild `-m:1 -nr:false`.

## Commit and safety boundary

- `572efb7` `feat: integrate speedB safe ExecutionContext file system read consolidation` — 2 files, +176/-18. `SessionBoundaryEdgeProbes.cs` is byte-identical to cliA final; `IFileSystem.cs` equals cliA final plus the later mainline compJoin additions.
- 0082 global `_ambientScopeCount`/`_syntaxCacheScopeCount == 0` shortcuts remain rejected after inherited ExecutionContext counterexamples: actual `(False,False,False,False,0,0)` vs expected `(True,True,True,True,2,2)`, and unrelated-scope release changed inherited state. The withdrawn 2710/1458/1478 AsyncLocal-read claim is not used. Only seven file APIs reading `State.Value` once per call and `CheckSemanticCheckEntry` gating `BundledLibrarySemanticCheckDepth.Value` on current ambient state remain; `CheckCancellation` keeps observer→token order and all checkpoint sites/strides are unchanged.
- `a837c75` docs for Experiment 0121/index. Follow-up docs commit records Experiment 0122 and final results (no source change).

## Independent execution-context and measurement evidence

- ExecutionContext/cancellation/file-read/checkpoint-observer boundary cohort **44/44**, TRX `runs/targeted-speedB/trx/speedB-boundary-cohort.trx` SHA-256 `F72323834DC8D47C176FBD69DE47615D117B5EA88613177BFF6ACB638C7446AD`; host boundaries **26/26**, TRX `speedB-host-boundaries.trx` SHA-256 `48FE3E610639B73563A3969CD66E2A579C226F03B100A99EADFD882013764172`; original cliA allocation/emit/compilation cohorts **93/93**, TRX `speedB-original-clia-cohorts.trx` SHA-256 `A2ED287156D1482EE52B7A0B6B8FDA6BD3F42EEAE0D529DFDCAE4F5A4217CE9E`.
- Isolated deterministic measurement under `artifacts/night/night10/measurement/` (`summary.json` SHA-256 `7F7899A4D8A18E5EDD35023AB460C09CBAE4C56535EC2ACA729A7D2C0207F559`): checkpoint counts remain exactly **2708 / 1330 / 1348** for `huge-file` / `medium` / `declarations`; file API calls are **29 / 91 / 91** in the deeper night10 path (source cliA path reported 27 / 90 / 91, difference from ancestor probe depth), giving safe consolidated reads **30 / 155 / 156**. This is a deterministic contract-count measurement, not a timing or formal performance claim.
- Final-source 320-step observer: default report SHA-256 `97B2C39C13D90EE28CC3BF6F09DABFD10B1DBEF8A56788429BA6B7816F4615A9` — **6 scenarios / 345 generations / 3,477 assertions**, checked 2,814 / skipped 1,015 / fallbacks 170; local report SHA-256 `94791AF88AEDF77323FBECAC006325919FDB3036EFB93154883848E8D2D693FD` — **7 / 351 / 3,544**, checked 1,898 / skipped 2,626 / fallbacks 102. Both match night9 exactly.
- Real Hono joinedC (`compJoin/joinedC/`, summary SHA-256 `34087CF376B6566DDAED98C333EC0C8D1E155EB0C2ACB9542EC0FF88D5843D7A`, report SHA-256 `E4FC2B735A9FEDF302FD3CF0E74060BB90884C45079575C00A90673ED2DCF9C2`): **6/6** generations PASS, diagnostics 53/53 for generations 0/1/2/3/5 and 54/54 for generation 4, 47-library order equal each generation, real Checker callbacks **204→63→32→12→203→203** exactly equal to session stats and night7 Hono baseline. No new speedB risk was found; no rollback or recovery patch was needed.

## Authoritative full gate (`runs/r10`)

- Clean offline single-node Release solution build exit 0 at `a837c75`; `git diff --check dd1150c..HEAD` is 0.
- Serial full xUnit: **4,454/4,454**, 0 failed/error/timeout/skipped, outcome `Completed`; TRX SHA-256 `62703C65095098D37DB82C5415D10F975F427C59171FE8443878550CD635B1A0`; IncrementalTargeted **62/62**, TRX SHA-256 `36FD7E3806FB6517828F46826F5DCC308A1D5942663F6E3C34C6B3AF6067DAC6`.
- Native AOT `runs/r10/publish/win-x64-aot-r10/tscs.exe`, SHA-256 `1C37579AC29E864C36977F7352ECF9A7B70AB837C097F74BCB2BAD2324042839`, **19,774,976 B**, Version 0.4.0 (same byte size as night9; output hash differs).
- Probes matrix 9/9, emit 3/3, alias 6/6 night9-exact/equal: comparison SHA-256 matrix `DEB626AD0DA1E4074B5A627D755E3CF5B059EA8D3610B6E195B75CA85AF1EE4C`, emit `82950C5E5ED4A2FBC5E33F5227940F66176B0C2A5812B9E05E0D8712B4AC3A35`, alias `62CC24E69F916E52D3701DD7C6E7A352DE9741BFD9C411B502BCCAB7CBE29550`.
- TypeNeg: 60 cases, Go-exact **45**, night9-exact **60/60**, gate SHA-256 `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`; HostSmokes LSP+Watch PASS, summary SHA-256 `E3631D804D582047308EB42535CBF077BCB0B3DA9696CE05833ECEEDFBC90677`.
- blind105 **65/24/16**, candidate/oracle/status **105/105 identical** to night9, stdout exact Go 88, 0 changed; audit SHA-256 `A39A817E83765F3D4E9658FF4217D9E1C1B79829FAC27F8AC9BB14C38C0442BF`.
- official949 **754/65/130**, candidate full projection/stdout/diagnostics/status and oracle **949/949 identical**, stdout exact Go **949/949**, 0 changed; audit SHA-256 `E6FA838AA98BCF3F45909AE11AC20898C5FF4E2CB92A5E9CB09B231AF7E593D7`.
- R6 Vue **42->42**, Hono **53->53**, routing 0, ts-essentials 0, 0 added/changed/removed; v3 SHA-256 `AE30411392EE065A814CD5639A4192629D53137C9E32BC42135675656F9BE798`; direct-Go **922/922** byte-identical (461 JS + 461 maps), audit SHA-256 `A4B51EEDEE7DE3ADAD5C0C8719E1F136F86CE488D21CE18BE47E0AD12DCB01AF`.
- Round summary SHA-256 `DAC5822CA7FA144F6D0ADA9D568A0B9D820090784AA39CB20EA501C1054D844C`; adjacent audit SHA-256 `D33E568D1B7538BB1A04EF90EF53A447021D304BC6D92D3C98CBE0D82CB977CD` — **26/26** checks passed, frozen evidence **12/12**, input manifest **212/212**, previous night9 strict gates accepted directly.

## Remaining

- Residuals unchanged: official949 65 oracle-vs-frozen discrepancies, R6 Vue 42 / Hono 53, frozen105 24 fail / 16 skip; no new regression, timeout, quarantine or rollback. 0082 stays rejected, and speedB remains a deterministic-read optimization without a formal timing claim. No push, release, version/deployment change, network, cleanup/deletion, subagent, cross-thread message or goal was performed.
