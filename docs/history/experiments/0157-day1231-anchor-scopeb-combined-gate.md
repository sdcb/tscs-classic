# Experiment 0157: day1231 anchor scopeB combined full gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean HEAD
  `78fc694198c0a49b8574b8a2fffe23284d66dc06` passed the complete serial gate in
  `artifacts/night/day3/runs/e0` against read-only day2 `runs/d0` (`d0e9328`). The single
  item commit is `78fc694` (scopeB, Experiments 0155–0156).
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. No subagents,
  cross-thread messages, goals, network, cleanup/deletion of prior evidence, push, release,
  version/tag, deployment or weakened tests.

## Migration and isolated baseline

- ScopeB migrated the exact final `d31-honoName` candidate (named function-expression
  self-binding, namespace-local heritage resolution, full namespace lookup-chain push/pop,
  bundled `<bundled>/` prefix fix) and 11-Fact test. Merged `Checker.cs` differs from the
  sibling only by the already-integrated blindB evolving-any hunks; DeferredTypes,
  TypeResolver and test match byte-for-byte. Rejected/historical evidence remains in
  Experiments 0155–0156.
- `artifacts/night/day3/` separates 212 frozen inputs plus scopeB/honoName probe inputs,
  baseline pins/manifests, `runs/e0/`, fresh `observer/` and fresh `joinedC/`. Baseline pins
  SHA-256 `BA5421D6134F4B092B5B328B7C3556CB9178173003B678A1531415CBD0223F35`; input manifest
  `EABFF2AD18B476A2A18C47780EFDDCF1DDDA006FED2C5556F1A17428B276AC3A`; read-only day2-d0
  evidence manifest `564E35EEC90FF43DD785774E7E11DF24ECB6AA242F6AF9DB5C868F1A8803353C`.
- Script validation on `runs/v01`: parse errors 0, static pass, forbidden hits 0, guards
  **15/15**, host DryRun pass; full DryRun `runs/dry0` exited 0.

## Authoritative combined run `runs/e0`

- Single-node Release build (`-m:1 -nr:false`, no shared compilation/build servers, offline
  NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `78fc694`.
- Single serial full xUnit **4,515/4,515** (`full.trx` SHA-256
  `7FC62C3300D0DE5F5A6B0C1DA6D705A4A048F8DB5B1D11F7291D846B51AC7E5E`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/e0/publish/win-x64-aot-e0/tscs.exe`: **19,867,136 B**, SHA-256
  `03D726668EE37F025347F32B83F74C0B58CC948F09AB309CA510AA292BD5B0AD`, reports
  `Version 0.5.0`. This is a locally rebuilt gate executable hash, not a GitHub attachment.
- Probes: matrix **9/9** d0-identical (8/9 Go-exact with unchanged legacy `file-order`),
  emit **3/3** d0-identical, alias **6/6** equivalent. TypeNeg **45/60** Go-exact and
  **60/60** d0-exact, changed/improved/regressed **0**; gate SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- Blind105 is strictly identical to day2 d0: candidate/oracle/status projections **105/105**,
  changed **0**, added/removed **0**; statuses **69 pass / 20 fail / 16 skip**, executed
  non-skip **89**, raw stdout exact Go **76/89** (13 mismatches, 16 double-missing skips
  excluded, 0 one-sided missing); strict 20 failures/16 skips retained. Audit SHA-256
  `557AA0D257604DFFEA88ACE3747EAE1A49E4C69D9129E41845DC8AB26BADE033`.
- Official949 is strictly identical to d0: **754 pass / 65 fail / 130 skip**, candidate/oracle
  projections **949/949**, changed/improved **0**; raw stdout exact Go **819/819** (130 skipped
  excluded); audit SHA-256
  `E60D56067B2BA3A87230DD2846428801FB34F404C0688A752F95C1782295714F`.
- R6 check/emit: strict v2 exit 0; Hono **45→40**, Vue **42→42**, routing-controllers **0→0**,
  ts-essentials **0→0**; Hono check and emit each removed exactly **5** diagnostics and had
  added/changed **0**, while every other project was unchanged; emit artifacts and inputs
  identical. Authoritative v3 SHA-256
  `B46AF3938B99F9419564BC68A587BC1D1EC165B931D532E1B7D1751DF4AB1729`; independent five-target
  audit SHA-256
  `EA68382DD85F38F4A3B0A8873AE2367770A732FCE6FA0CB05A8DF6EE8F1D22BB` verified the exact
  removed set (`proxyCallback` ×2, `HTMLAttributes` ×2, `method-not-allowed` TS2367 ×1).
  Direct-Go **922/922** artifacts byte-identical (461 JS + 461 maps), zero changed/regressed vs
  d0; audit SHA-256
  `7F5FE992F0FC0E6B8AE3F9026A90C785C287E376EEF05BD5C28C1E5C2FA8CD9F`.
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `E8C4AFB0DC41225E7198EEC6A0193D3AFDFE652BA185F5ABF4181A55B394A0A9`). Combined adjacent
  audit **33/33**, failed 0, including 212/212 inputs, 41/41 d0 evidence files, strict blind
  parity, official/TypeNeg no-regression and R6 exact-target audit; audit SHA-256
  `A2C70A3ADA4B0977236189B759684AC7787744B9DE5755EFB283364E1F576D24`; round summary SHA-256
  `422277B0931D5980675B6523B65682EF8188DB5B9F15103A057F74EC060EF412`.

## Targeted/probe evidence and observer/Hono

- ScopeB targeted cohort **155/155** (`scopeB-targeted.trx` SHA-256
  `57C016D687815E710CAFBD65E75D5853BFC618A61A05A6114A1E02645717B862`). Independent 22-case
  fixed-Go/day2-baseline/candidate matrix (`scopeB-matrix-v2.json` SHA-256
  `0CDB1F88750B053E36A1EB1F968798F5A044D691207FBA94A36B6777B7CCAEAA`): all **15/15**
  cross-file ambient/heritage cases are baseline-identical; named visibility diagnostics drop
  `scope-function-name` 13→1, `scope-leak-negative` 2→1, `reduced-hono-name` 4→0,
  `reduced-hono-visibility` 3→1; historical Go residuals (Array-index TS2322 gap, generator
  extra diagnostics, spelling/formatting differences, `hono-reduced-full` TS2454) remain
  baseline-equal and unchanged.
- Fresh observer and joinedC builds against integrated Core DLL SHA-256
  `EEBC4894312BFC80A33C42F890F8E2D6E2CA060111680C76B3E7D32950B6CBCB` passed 0 warnings /
  0 errors. 320-step default **6/345/3,477** (report SHA-256
  `CC964056D0F2405D46FCAF4B8C38A635B94D970BFD8B2050EAA9C454B1EFDCF8`); local
  **7/351/3,544** (report SHA-256
  `0A6A13F395157E0A9FE2257AD75F6E241F22FDCA754DDC43449AB02A55B14A48`).
- Hono six-generation: **6/6 PASS**, warm/cold diagnostics `40, 40, 40, 40, 41, 40`, 47-library
  order equal in all six generations, checker callbacks consistent with sequence
  `204→63→32→12→203→203`; report SHA-256
  `132F427A91277933B5AE49C40B27CB7686E22F968AF3670289C4918151566750`.
- Read-only day2 d0 evidence remained unchanged: executable `DFF752A0…89F5C6BE`, round summary
  `77C379E1…599B88C1`, adjacent audit v2 `B6184CAD…4130ABD7`.

## Rejected/hold and residuals

- Rejected iterations and review counterexamples remain in Experiments 0155–0156; the
  `merged-array` counterexample already passed, and no product regression or rollback was
  needed. The reported historical Array-index/genuine-negative differences were not widened.
- Official949 and TypeNeg produced no changes/improvements; both were checked strictly against
  day2 d0 and fixed Go, with no new regression admitted.
- Residuals: R6 retains Vue **42** and Hono **40** vs fixed Go 0, official949 retains 65, blind105
  retains 20 failures / 16 skips (13 executed raw mismatches), TypeNeg 45/60, legacy
  `file-order`, and the historical scopeB residuals above. No performance claim is made.
