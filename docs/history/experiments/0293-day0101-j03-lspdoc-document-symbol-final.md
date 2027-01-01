# Experiment 0293: day0101 j03-lspdoc documentSymbol final review follow-up

> Integration provenance (2027-01-01): migrated from the `j03-lspdoc` uncommitted final series; originally Experiment 0264 on that branch, renumbered to 0293. Combined integration is Experiment 0294.

- Date: 2027-01-01 (Asia/Shanghai), 元旦 `j03-lspdoc` final follow-up.
- Status: **Accepted targeted fixes after independent review reproduction.** Work remained
  on `holiday/j03-lspdoc` at base HEAD `8063c537cab38528f1698d00873fd29648dcb7ce`.
  Experiment 0292 and prior `artifacts/jan/docSym/` evidence were preserved unchanged.
  No commit, push, tag, release, version change, AOT, full-suite run, performance
  sampling, network access, GPU use, or configuration change occurred.
- Provenance: fixed Go HEAD `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed
  `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen
  `rc6-g2` `tscs.exe` SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02` read-only.
  Final candidate bindings: `TypeScriptCS.Core.dll` SHA-256
  `FBA2AFC7451086D350E9CAC12E4DB108DA82403DC0F57FE4EDD9584BE0DC4C35` and
  `tscs-lsp.dll` SHA-256
  `CA4E273CC8E8A54E267E3DF45F3B141175899C575B62B99C019359C9BE6A0841`.

## Review reproduction against fixed oracle and pre-fix candidate

All probes ran from isolated inputs under `artifacts/jan/docSymFinal/inputs/`, with oracle,
pre-fix candidate, and final candidate outputs in separate directories. Each probe process
was assigned to a Windows Job with a 2 GiB process/job memory limit, 30 s overall timeout,
bounded 16 MiB frames, and 16 KiB stderr capture.

| Review point | Actual fixed oracle vs pre-fix candidate | Outcome |
| --- | --- | --- |
| String/module display names | Confirmed: pre-fix emitted source forms such as `'m'` and `names/'x'`; fixed Go emits decoded/re-escaped forms such as `"m"` and `names/"x"`. `display-names` had 20 normalized differences and `display-extra` had 16. | Fixed using pinned `internal/ls/symbols.go getTextOfName` plus `internal/printer/utilities.go escapeStringWorker` rules, including quotes, backslashes, control escapes, NUL-before-digit, template literal, and raw non-ASCII/emoji handling. |
| Assignment RHS anonymous function/class naming | **Not reproduced (static misjudgment):** fixed Go and pre-fix candidate both emit `f` for `f = () => ...`, `g` for `g = function () ...`, `explicit` for the named function, `C` for `C = class ...`, `prop` for `obj.prop = () => ...`, and `<function>` for the parenthesized `paren = (() => ...)`. The 23-symbol assignment response JSON was byte-identical before and after. | No product change; permanent test locks the measured oracle behavior. |
| Class heritage expressions | Confirmed: fixed Go visits `HeritageClauses` before members and emits `D/make() callback` + `inner`, `E/make() callback` + `innerFn`, `H/<class>` + `x`, and `G/make() callback` + `innerDefault`; pre-fix candidate omitted all 8 heritage symbols (36 flattened differences). | Fixed by traversing class heritage expressions before members in `AddClassSymbol` for declarations and class expressions. |
| Array binding elision | Matrix extension found a direct defect: `[firstItem, , thirdItem]` produced an extra `,` variable symbol; fixed Go skips the nameless element while retaining `firstItem` and `thirdItem`. | Fixed by skipping the parser's synthetic comma-named binding element. |
| Incomplete initializer ranges | Matrix extension found direct range loss: `const broken = (` ended at the name in pre-fix candidate but fixed Go includes `(`; the same held for `value = (` and `{ value = ( }`. | Fixed narrowly in the extractor range helper for variable, property, and binding initializers; compiler parser spans were not refactored. |

## Accepted variant matrix and final verification

- Offline single-node build through the cross-process build slot:
  `dotnet build tools/Lsp/TypeScriptCS.Lsp.csproj -c Release --no-restore -m:1 -nr:false`:
  **0 warnings, 0 errors**.
- Variant/probe matrix report `artifacts/jan/docSymFinal/reports/matrix-report.json`
  SHA-256 `6132E32D1A8A5C20DC28E2691199B11C0EE18342465E1A087D21025A0885D868`:
  **10/10 files, 180/180 symbols**, final candidate semantic and raw JSON output
  byte-identical to fixed oracle. Six pre-fix files with differences were repaired; the
  assignment RHS file remained identical; two new syntax files and the original main
  (29 symbols) and edge (41 symbols) fixtures stayed exact.
  - `display-names`: 20 -> 0 differences, 17 symbols; final SHA-256
    `c584d8077df95bf4bc06ddc6de4c9324078631e831b051babc594f39da846202`.
  - `assignment-rhs`: 0 -> 0 differences, 23 symbols; shared SHA-256
    `6908f97079d1c29c8a9bb7da8aa754f50298deca3d0f65f6ebceedbdeacb1ef6`.
  - `class-heritage`: 36 -> 0 differences, 25 symbols; final SHA-256
    `66db00874c11f6a85f2bef75231cc2b9eaaffd1b1b99e5231823a30da00e9bf5`.
  - `aliases-order`: 9 -> 0 differences, 24 symbols; final SHA-256
    `4eaab21e0caef36b793de718cb40d9bf8b9ed84fe47e2c34f358bcd6d23aa071`.
  - `syntax-edge` / `syntax-property`: 2 -> 0 differences each; final SHA-256
    `40d214477c566e4e7eef77fe7bd805d9ce4cd90f3fc944a8ea3a1756448c274c` /
    `4bdf8f28c3b9692d4b22df7c238a227f36a4598d9e71d65dfe14550b8dc5b481`.
  - `display-extra`: 16 -> 0 differences, 9 symbols; final SHA-256
    `09a96dfdcf8532ff16b29c50367e3d93efc86286a323234ca648559eba4e58f1`.
  - `syntax-binding`: 0 differences, 2 symbols; final SHA-256
    `1961e642018b16aa17dc7c8ae00111a804f81e7a0b93e8ea9801405811789a67`.
- Final targeted xUnit with TRX (wrapped by the build-slot helper, single node):
  **51/51 passed**, 0 failed, 0 skipped. TRX:
  `artifacts/jan/docSymFinal/reports/trx/docSymFinal.trx` SHA-256
  `D112E3017DE32AAA8EC4EBD1D88187E232E0B6B237387D3983B62823C85F411A`.
  New permanent assertions cover display names, alias/order, class heritage, assignment
  RHS measured behavior, elided bindings, and incomplete variable/property ranges.
- Real JSON-RPC stdio regression `tools/Lsp/test-lsp-document-symbol.ps1`: **15/15 checks
  PASS**; report `artifacts/jan/docSymFinal/reports/stdio-report.json` SHA-256
  `2B0417218AA01D063DE9CE1BB73F2816F48CB15FA625DC22598FD2A871FC9A98`.
- `git diff --check`: clean.

## Rejected experiments and retained boundaries

- Rejected changing assignment RHS naming to `<function>` as suggested by static review;
  actual fixed oracle and pre-fix candidate outputs were byte-identical and said otherwise.
- Rejected a naive global quote replacement for display names; decoded/re-escaped oracle
  matrix cases include embedded quotes, backslashes, newlines, tabs, NUL before digits, emoji,
  single-quoted ambient modules, computed strings, numeric keys, and no-substitution templates.
- Rejected changing compiler parser spans for incomplete syntax; the narrow extractor range
  helper covers the observed variable/property/binding open-delimiter cases without a
  compiler-wide refactor.
- Retained previous scope limits: JSDoc typedef/callback tags, JS expando/CommonJS assignment
  merging, and supplemental projections were not added. Full xUnit, AOT, frozen
  blind105/official949/TypeNeg/Vue/Hono/1,104-artifact gates, and performance sampling were
  not rerun; no performance claim is made and all frozen baselines remain unchanged.
