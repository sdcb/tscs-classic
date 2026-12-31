# Experiment 0202: day1231 hostNewD day9 real Vue CLI watch and stdio LSP

- Date: 2026-12-31 (Asia/Shanghai), day1231 / hostNewD.
- Migration/audit note: documentation-only record of read-only sibling `d31-hostNewD`
  evidence under `artifacts/night/hostNewD/`; no product, test or evidence file was
  changed by this audit.
- Status: **Functional real-host verification PASS (`noPerformanceClaim=true`).** The
  clean day9 product matched cold and reference states across six generations in real
  CLI cold/watch and stdio LSP cold/warm sessions.

## Actual version

- Product: clean day9 HEAD `b772a73cfbce3d92e052f212091c0c3b52233edb`; recorded separately
  from day8 `4755b07` in Experiment 0201.
- Pinned oracle: `typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Day9 build: AOT `tscs.exe` `BED4C0D7A2973E8961967206494C86B79B25F71BE3CC0E27A4B73013773D2419`
  (`19,939,840` B); `tscs-lsp.exe`
  `72390CF013D1FE10429983CF2FCA7C5222769FF30157C061A6D2F0D0E54E56C6`; `tscs-lsp.dll`
  `F3BDE412F7094CA9E4723A89EF08DD1E0552FF0CF4F4C4903A514B9ED89F873E`; Core DLL
  `90AF5D98A0D9DAF36B79AF86EEC603CF3E41A3927D287B83B9574B552E2140E7`.

## Inputs

- Independent pristine Vue R6 copy: 615 files, `9,386,658` B, canonical tree SHA-256
  `1556CF7DC5078DDAA5403EEE39FDC800203502EA6BB98B99065F5454D390FFDC`;
  `stages-day9.json` SHA-256
  `BE28FD63D0465DEAF432963EDD7BEE66217A180A695F7730A57DEA4826CE4F8E`.
- Six generations: pristine; stable edit/restore of `cssVars.ts`; API-break/restore of
  `makeMap.ts`; second stable edit of `cssVars.ts`.
- Reference comparison is the read-only day7 `hostDayD` baseline
  `41,41,41,58,41,41`, expecting exactly eight removed diagnostics per generation with
  zero added or changed.

## Verified result

- CLI cold: six independent runs exited `2`, with diagnostics
  `33,33,33,50,33,33`, empty stderr, relative in-workspace paths, no writes or forbidden
  outputs, and all PIDs dead after exit.
- CLI real watch: six snapshots; cold/warm full diagnostic blocks and per-point
  comparison matched `6/6`; telemetry matched the six-generation plan. Ctrl+C helper
  returned `sent`; watch exited `2` with its `snapshots=6` marker, stable quiet tail and
  dead PID, with no extra snapshot or forbidden artifact. Final file difference was only
  the expected `cssVars.ts` v2.
- stdio LSP cold: six sessions used sync kind `1`, produced diagnostics
  `33,33,33,50,33,33`, returned null on shutdown, exited `0`, closed without forced
  cleanup and wrote no files.
- LSP warm: sync kind `2`; all six generations matched cold state counts. Generation 3
  API break added `17` and removed `0`; close/reopen and watched-file notifications
  reproduced matching effective-diagnostic states of `50` (after closing `makeMap`),
  `0` (last document closed), `33` (reopened), `50` (watched-file break notification)
  and `33` (restored), equal to the cold and reference states. All `11/11` PID
  checkpoints were alive, final shutdown returned null,
  exit was `0` without forced cleanup, PID was dead, `12` incremental stderr lines had no
  extras, and the workspace was restored unchanged.
- All four host modes removed the same eight diagnostics versus day7, checked by
  path/line/column/code/message (plus LSP ranges), with `added=0` and `changed=0`: six
  TS2578 and two TS18046 in
  `packages/reactivity/src/arrayInstrumentations.ts:326:3`,
  `:334:20`, `:351:18`, and
  `packages/runtime-core/src/compat/global.ts:394:5`, `:409:5`,
  `packages/runtime-core/src/component.ts:1053:13`,
  `packages/runtime-core/src/components/Suspense.ts:564:5`,
  `packages/runtime-core/src/helpers/useModel.ts:111:3`.
- Key evidence under `artifacts/night/hostNewD/`: `outputs/summary-r1.json` (SHA-256
  `8B3529A4ADE51DD29AA40E8B7FEC22ECA0261D4F8C450255592DC048E13C3233`),
  `reference/comparison-r1.json` (`643F3CBC7C1FA0FB47DD9958D736F30DA7A3A5BDD65DB4F86AA551BD3844B592`),
  `outputs/cli-watch-r1/result.json` (`033C8B018940101531ED808BEA2F04DD43E7776904B367327F48A8D46DDB2A54`)
  and `outputs/lsp-warm-r1/result.json`
  (`F05BFDC2004B1AD0EB99504AC44362442607FABE903D8D3624A25014A8893A38`).

## Boundaries

- This is functional host evidence; timing and process counts do not support a
  performance claim.
- The record covers the fixed six-generation Vue scenario and does not assert global
  residual diagnostic parity with Go or coverage beyond the watched inputs.
- Per task, r6 check/emit, the 922-artifact comparison and full xUnit were not rerun; no
  product, test, version, tag or deployment change was made.
