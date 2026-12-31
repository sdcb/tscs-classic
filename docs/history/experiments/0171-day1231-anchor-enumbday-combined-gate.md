# Experiment 0171: day1231 anchor enumBday combined gate

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor integration.
- Status: **Accepted combined gate** — clean code HEAD
  `70a1b5293017e2c3f22e00ccbf051066dae163f1` passed the complete serial gate in
  `artifacts/night/day5/runs/g0` against read-only day4 `runs/f0` (`72ccb99`). The integrated
  commit contains enumMap/enumBday source, tests, and staged records 0169–0170; final
  documentation is recorded separately. No subagents, cross-thread messages, goals, network,
  cleanup/deletion of prior evidence, push, release, version/tag, deployment or weakened tests.
- Provenance: pinned `typescript-go` clean at
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` 29,468,672 B SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Migration: `../d31-enumMap` uncommitted enumMap (Experiment 0169) and enumBday final
  (Experiment 0170) source, test, and records were migrated precisely as `70a1b52`. Enum
  identity/mapped-key foundation and the enum-member evaluator/finite mapped-key correction
  are both retained; rejected enumMap iterations remain recorded in 0169. No other sibling is
  copied and no historical evidence is rewritten.

## Targeted validation and isolated Zod stability

- enumBday Facts **13/13**; mapped/enum adjacent cohort **105/105**; `FullyQualifiedName~Enum`
  cohort **147/147**. The ten enumBday/HOLD probes matched Go exit codes **10/10** and
  diagnostic locations/codes **10/10** (4/10 normalized stdout exact; the six differences are
  retained enum-alias display wording). The original blind target moved from baseline exit 2
  with 153 B output to exit 0 with empty output, byte-identical to Go.
- Independently reran all nine isolated counterexamples on the enumBday source under **1536 MiB
  process + 1536 MiB Job Object limits and 40 s wall timeout**. Every case attached the Job,
  left inputs unchanged, timed out/memory-exceeded zero, and exited matching Go:
  - Full Zod v4 `classic/schemas.ts`: Go **2**, candidate **2**, **2/2 exact blocks**,
    normalized stdout exact (`runs/v4-classic-schemas.json`; observed candidate 15,614.6 ms,
    peak Job 1,215,184,896 B, observation only).
  - Reductions `sel-v4-pipe` and `reduce-v4-1848`: Go 6 / candidate 6 each, **6/6
    locations**, **5/6 exact blocks** each; only the known
    `classic/schemas.ts(90,15)` TS2552-vs-TS2304 wording difference remains.
  - Generic overload collision Go 2 / candidate 2 (**2/2 locations+codes**; elaboration
    differs) and 30-direction matrix Go 27 / candidate 27 (**27/27 locations+codes**).
  - Recursive heritage positive Go 0 / candidate 0 exact empty stdout; negative Go 2 /
    candidate 2 **2/2 exact blocks**; identity stress 5/5 exact; safety counterexamples 7/7
    locations+codes (6/7 exact messages).
  - Per-diagnostic audit `runs/diagnostic-audit.json` SHA-256
    `0423F11B7437B247285DD0ED7DBCFCEC38DEBF71BACE9C85125F6A9A567A912F`.
- Boundary: this verifies the isolated full `classic/schemas.ts` output and reductions. It does
  **not** claim all Zod configurations or outer CLI entry points passed; the separate outer
  entry OOM remains open.

## Authoritative combined gate `runs/g0`

- Day5 baseline pins SHA-256
  `1D76971C2275506DC952A5E18AC5061A314EE25E4CCF3414065BC1A9831ACF28`; input manifest
  `BEF8D4911D50F9647B9CA561812ED0EC85759F94C691B71ABC65CE435F3C36E2`; read-only day4 f0
  evidence manifest `38F0D999FD40ACFCD76F7914DB1DCD68C2ABEDD34304899B79EA1E25E34A471D`
  (41 files). Script validation `runs/v01` parsed 0 errors, static pass, forbidden hits 0,
  guards 15/15, host DryRun pass; full DryRun `runs/dry0` exited 0.
- Single-node Release build (`-m:1 -nr:false`, no shared compilation/build servers, offline
  NuGet source) exited 0 with 0 warnings / 0 errors and clean worktree at `70a1b52`.
- Single serial full xUnit **4,540/4,540** (`full.trx` SHA-256
  `28EE203A60E813CD7D6E767C7B5DD382638C0939E7F806218E5F5579DB4017AE`);
  IncrementalTargeted **63/63**.
- Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: **19,895,808 B**, SHA-256
  `6FDE0AC7BEEFA4CBBDAC9DC471B4266A71CDC504BBC48C9FB90E4948FCE39099`, reports
  `Version 0.5.0` (local rebuild hash, not a GitHub release attachment).
- Probes: matrix 9/9 day4-f0-identical (8/9 Go-exact with legacy `file-order`), emit 3/3
  day4-f0-identical, alias 6/6 equivalent; comparison SHA-256s
  `1C3BC30A1EBBC5EC08896A3684C0836DD8407C03D8D4996BB7592502C78CCC1F`,
  `E450C3BF3CA7867E1ED79F5EAAFFF1D3D39DE231CC70E44AB664C26D7ADF87FE`, and
  `C75B50EA2CA49A859B2B71EE5B5B9790FC3CE8E7D627C1F40F1C45C46AF4E12C`. TypeNeg
  **45/60** Go-exact and **60/60** day4-f0-exact, changed/added/removed **0**; gate SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- Blind105: only `blind13x6/mapped/numericenummappedtype-034a94f1` changed, fail→pass with
  exit 0 and empty stdout equal to Go. Statuses **70 pass / 19 fail / 16 skip**; candidate
  projection **104/105** identical, oracle **105/105**, status identical **104/105**, changed
  **1**; raw stdout exact Go **77/89** (12 executed mismatches, 16 double-missing skips
  excluded, 0 one-sided); all 19 failures and 16 skips remain strict. Per-case audit SHA-256
  `2A4AE35CBE521AA1A4D55037C22868BA36466DDCC8195526C9F4B256A3D4D08E`; independent target
  audit SHA-256 `DE47E1961A545483C47CAD9E933EB3A66E8841D2352D872F6902C03C8BEA45C5`.
- Official949: **754 pass / 65 fail / 130 skip**, candidate projection **949/949** and oracle
  **949/949**, changed/improved **0**, raw stdout exact Go **819/819** (130 skipped excluded);
  audit SHA-256 `1AB3B171BA9DFF43658DE558BE76565D436E7185310C453E1345BE6ECE7E7101`.
- R6 check/emit: Hono **40** unchanged, Vue **42→41**, routing-controllers **0**, ts-essentials
  **0**. Both check and emit remove exactly one diagnostic and add/change zero:
  `packages/runtime-core/src/errorHandling.ts(49,3): error TS2353: Object literal may only specify known properties, and '[ErrorCodes.SETUP_FUNCTION]' does not exist in type 'Record<ErrorTypes, string>'.`
  The integrated Facts retain duplicate enum/mapped-property merges, computed enum values,
  and cross-enum/namespace member references; generic-overload and recursive-heritage
  counterexamples remain verified. Strict v2 exit 0, full-stdout v3
  `noNewRegressions=true`, `allArtifactsIdentical=true` (SHA-256
  `6A0A62371EACC72B60BB352568D65D58BD38C1C43C01083AAF93A187CCCEBCD2`); direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps) and zero changed/regressed vs f0
  (audit SHA-256 `6F5062D677B4D0817C6C3C69418FEEE5045A3E5E1A3F70E0537D133499E7E3D1`); independent
  enumBday target audit SHA-256
  `B3BC453F22F8F98263C3E836A792680BF01CE49F62E378E0EFA6802F9B8EC56B`.
- LSP/Watch host smokes passed (`smokes/summary.json` SHA-256
  `AF4179537098929025BC78E2C2E844841085EC67B22AF570C0AF182FD44DB298`). Combined adjacent
  audit **33/33**, failed 0; audit SHA-256
  `1BAF84027A08DAF3DA24C25E566EE4540D1D041CFA3BB8595B38403F5244D9A2`; round summary SHA-256
  `BA09653965B2B83AB4CDD1CF4AAC5BF79A392122CE100EF48F2FA249CD2FFDAE`; run log SHA-256
  `DDD9EF600C7D5F47CFF57704EB4D53828374261BD64771D0323EEA6A44B0C5C8`, exit **0**.

## Fresh observer/Hono and read-only evidence

- Observer and Hono acceptance helper were rebuilt against integrated Core DLL SHA-256
  `88EFEECBF25631783661F54C4CDD58B8E09653B1CA0FC695E9ACA02E1463DBA8` with 0 warnings/errors.
  Default 320-step suite **6/345/3,477** (report SHA-256
  `E05DD3CEBF6C255E2D23D816EFFC0CEF9A899200A8349E61ED3A0C8EB46E7B53`); local suite
  **7/351/3,544** (report SHA-256
  `7DBCF6F43F196C9B3223B0872DE9F788CDD50349E065FC0FFE6164F290EDFC49`).
- Hono six-generation: **6/6 PASS**, warm/cold diagnostics `40, 40, 40, 40, 41, 40`, 47-library
  order equal all six, cold checker callbacks 204 each and warm callbacks
  `204→63→32→12→203→203`, callback consistency true all six; report SHA-256
  `05CB4FE1EE108E4A1D8349280C0EF97245EB25F1789CB74FFF0095B93E48576C`.
- Read-only day4 f0 hashes unchanged: executable `C488B633…06D454D99`, round summary
  `D5A86868…F7F6D809F35BE`, adjacent audit `DE26367D…7B5447C3F5`; evidence manifest passed
  all 41 pins and the combined audit reverified the 212-file input manifest.

## Residuals

- No new regression was observed in blind105/official949/R6/TypeNeg/observer, so no rollback
  patch was required. Historical residuals remain: official949 65, R6 Vue 41 / Hono 40,
  blind105 19 failures / 16 skips (12 executed raw mismatches), TypeNeg 45/60, legacy
  `file-order`, the known reduction wording, overload elaboration wording, and the focused
  historical key-missing probe difference. Outer-entry Zod OOM remains open; only the bounded
  isolated full `classic/schemas.ts` and the eight companion cases above are verified here.
  No performance claim is made.
