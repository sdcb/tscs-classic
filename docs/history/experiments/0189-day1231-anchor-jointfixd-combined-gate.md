# Experiment 0189: day1231 anchor jointFixD combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Local acceptance PASS — awaiting independent review/user confirmation.** Clean
  code/document HEAD `b772a73cfbce3d92e052f212091c0c3b52233edb` passed the complete serial gate
  in `artifacts/night/day9/runs/g0` against read-only day8 `runs/g0` (`4755b07`). No push,
  release, tag, version, deployment or performance claim was made.
- Post-gate style follow-up `4cd305d` removes one EOF blank line in the migrated Vue test that
  `git diff --check` flagged; no code or test logic changed.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Split migration: jointFixD final tree was the authority and only its delta over day7 was
  taken. Commit `872e0d6` integrates **expect** hidden-diagnostic/computed-key changes and its
  Vue regression Facts; commit `2bc31bf` integrates **blind** blindPairD changes, its two
  regression test classes and the TS2315 test correction. NegBday was not repeated; day8's
  lazy interface resolver (`Symbols.cs`, `TsType.cs`) was preserved. `b772a73` migrates the
  jointD preflight and jointFixD correction/difference records as 0187–0188.
- TS2314/TS2315 conflict: the old heritage test now asserts the exact ordered three-line Go
  output (TS2304 / TS2315 / TS2739, exit 2); a separate TS2314 negative retains
  `class Generic<T> {} / class MissingArgument extends Generic {}` and its Go-exact TS2314
  message. No assertion was weakened.

## Targeted verification

- Combined targeted classes (`BlindEndD`, `BlindNextD`, `VueTs2578HiddenDiagnostics`,
  `ClassHeritageAssignabilityWaveTests`, `NegativeD1231` and lazy resolver Facts) passed
  **49/49**.
- Standalone preflight Blind105 matched the expected **73 pass / 16 fail / 16 skip**,
  raw stdout exact **80/89**; independent target audit passed exactly four changes: three
  fail→pass (`classabstractimportinstantiation`, `parsergenericsintypecontexts2`,
  `tsxintrinsicattributeerrors`, each raw stdout identical to Go at same exit) and one
  fail→fail fidelity change (`mergesymbolreexportedtypealiasinstantiation`, candidate codes
  `2305,2314,2314`→`2305,2315,2315`, still non-exact vs Go).

## Authoritative combined gate `runs/g0`

- Day9 baseline pins SHA-256
  `6FC35270491CD88987CAD7DD2A9311617E2ACC48677F97048160F585476CE161`; input manifest
  `2614C51EA23B682AEB090A36BA2CD155E7B5C75CEDAD3A049A5E63BD7768EB0F`; read-only day8 g0
  evidence manifest `EDE4E965354BA02573B58BE0FB3E4EF000F23043B400B5EF313A1CEF8F458DA5`
  (41 files). Script validation `runs/v01` parsed 0 errors, static pass, forbidden hits 0,
  guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, shared compilation/build servers disabled,
  offline NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `b772a73`.
- Single serial full xUnit **4,586/4,586** (`full.trx` SHA-256
  `BED49B3138347BEF2120DD09AB1D30588EF755CE68C5048E19A4ECDE8EF2BC2B`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,939,840 B**, SHA-256
  `70AD50A06B7223A99690C5031CF85E3CE6F35DD7F06FCD7A82EF7EBC4E3B9953`, reports
  `Version 0.5.0` (local rebuild, not a GitHub release attachment).
- Probes: matrix 9/9 day8-g0-identical, emit 3/3 identical, alias 6/6 equivalent; SHA-256s
  `286226A832B733E58AB69F43D2AA59CEC4ADBFEFED959E0166684A29EE1024BF`,
  `B87967858F9BE7EAA147312E86ED3C6C8626EABE297A934EBCC85AFACAF483E8`, and
  `45A32BCFF42917D4D001C1170AF5147626AEBE82FFFE1FC9AB867ACC31116339`.
- TypeNeg strictly unchanged: **49/60**, candidate vs day8 g0 **60/60**, +0/-0 diagnostics,
  0 exact regressions; gate SHA-256
  `892C16613EE8699B52099095F126CF02B67F6215517196A934CBB7D1500E6A30`.
- Blind105: **73 pass / 16 fail / 16 skip**, candidate full projection **101/105**, oracle
  **105/105**, status identical **102/105**, changed **4**, added/removed IDs 0; raw stdout
  exact **80/89** (9 mismatches, 16 skipped excluded, 0 one-sided). Main audit SHA-256
  `C662A2942507B36B8CC3535A9BEFEE0DC5C9311BA0CC906A24A5B71F71BE4022`; independent target
  audit SHA-256 `13D97E2556B52EC26C930F1164D55C8E343D27B19F6B61A52AFEB22086870575`.
- Official949 strictly identical: **754 pass / 65 fail / 130 skip**, candidate projection
  **949/949**, changed/improved 0, raw stdout exact **819/819**; audit SHA-256
  `60CFD0289C550779FA37C46911FD8977E94A63244DFFF5B081894127D2653114`.
- R6 check/emit: Vue **41→33**, Hono **40→39**, routing-controllers **0**, ts-essentials **0**.
  Both variants remove exactly **8 Vue** diagnostics (6 TS2578 unused directives + 2
  TS18046) and **1 Hono** TS2352, with 0 added and 0 changed. Independent target audit
  SHA-256 `2BB2441D4693D2DD9B7297AA6F733BEA9891DB24E7DBAC5D253E46A7759B4184`; full-stdout
  v3 SHA-256 `626E3285917139503F58B777FF37D5506BE89E5C71C470EB498F1D8862A2A474`;
  direct-Go **922/922** byte-identical artifacts (461 JS + 461 maps), zero changed/regressed
  (audit SHA-256 `9107C905EFA89B44919176F58913456D58E2A4C2210DBF412A6EC93DD74D44D0`).
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `941CB177823D7CBE46A465138C7E151EF62DF011F9EA1B8AF35BE57A1CC659AA`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `ACDFD6B56C3533CE8EE6AF7ECC744F40CA1DC924E63E3C27BEDABA5A83526E61`; round summary SHA-256
  `69F06518519093E3D783B3175641E31F7AEEEDA531462406E79C0A74A9698EDF`; run log SHA-256
  `4349FEC34B5A4CF2927DA9B959A772783D0D84737B8AD5D6638E9796AF539924`, exit **0**.

## Zod, real Vue/Hono/API and directive stripping

- Final AOT under **1536 MiB process + 1536 MiB Job / 40 s** passed all six Zod cases
  (`v4-classic-outer`, `classic-plus-coerce`, `classic-plus-coerce-types-only`,
  `classic-plus-coerce-string`, `classic-plus-coerce-number`, `classic-plus-compat`), original
  `classic/schemas.ts`, and `negative-interface-lazy3` (ordinary generic inheritance): all
  eight exit-matched Go and normalized stdout exact, inputs unchanged, Job attached, no
  timeout/OOM. Audit SHA-256
  `CA2BC791F58493638B6E46EF6399A489709266140243354CF69ECBADFE1D855B`.
- Vue six-generation (`observations/vue-6gen`): five `Incremental/local` reuses, callbacks
  **14/14/28/28/14**, shadow **0**, diagnostics **33** every generation, 123 reused sources,
  cold/warm/library equality; summary SHA-256
  `AF0D66E516FE50512CD267AB00E6E8182E1F5BFE8F8618BC64DD72AFD8D16B10`.
- Vue API break/recovery (`observations/vue-api-break-recovery`): diagnostics
  **33, 50, 33, 141, 33, 37, 33**; every update uses one conservative **163** callbacks
  (actual=stats=cold), shadow **0**, diagnostics/library equality; summary SHA-256
  `E832371BA8DD3ED7DA091F81F4932F80F9F758BA49ABAC1FEEDDC7C13E45DF53`.
- Invalidation matrix **7 shapes / 37 generations**: diagnostics, library order and initial
  library checks equal, shadow 0; summary SHA-256
  `DB15ABCC2D84E763C8D72BB0F98A9FD7F655D0BC7DC1C85826910A5D5454AF2E`.
- Directive stripping on a private copy of the Vue project (`inputs/vue-stripped`, six
  former unused directives removed): fixed Go reports **7 real diagnostics**; candidate
  reports those same 7 at exact locations/codes plus its known 33 baseline residuals
  (total 40), exit 2. Six Go blocks are verbatim-identical; `useModel.ts(111,3)` TS7053
  retains the known display wording `Ref<any, any>` vs Go `Ref<any, unknown>`. Audit SHA-256
  `58A918C258371003F93325EBFF029C1E840DFB11A293D675519DF0D93D0C8CF3`.
  The original 40 s Vue-stripped attempt timed out and is preserved as diagnostic evidence;
  the diagnostic comparison completed in 41.5 s under the same 1536 MiB limits and 120 s
  timeout, without changing any Zod 40 s gate. No timing or performance claim is made.
- Observer rebuilt against Core SHA-256
  `39085B0350C10131FAAFDE89CE23FCEDA63DBEEC2ED2101D1A094B593A420AE6` (0 warnings/errors):
  default 320 **6/345/3,477** (report SHA-256
  `33CDB21818C194FF4624DBBF916F46FF75504ED95C680A8CA1DB045B5284AF74`); local **7/351/3,544**
  (report SHA-256
  `83BFB3CD2281AFCAA35596DDAAD24640187BD6E4E04FCBCFBAAC3BB8D7C4BF39`).
- Hono six-generation **6/6 PASS**, diagnostics `39,39,39,39,40,39`, 47-library order equal,
  cold callbacks 204 each, warm `204→63→32→12→203→203`, consistency true; report SHA-256
  `1EBCF0EE96C2182A8CDDAD689C9B283715EACB3F7252F45FB13630489B24339E`.

## Residuals / confirmation state

- No new regression was observed and no rollback patch was needed. Residuals remain: TypeNeg
  49/60, Blind105 16 fail / 16 skip (9 raw mismatches), Official949 65, R6 Vue 33 / Hono 39,
  `file-order`, known wording differences, and outer-entry Zod memory boundary history.
- Independent review is still in progress; this commit is local acceptance evidence only and
  awaits user confirmation before any further integration or release action.
