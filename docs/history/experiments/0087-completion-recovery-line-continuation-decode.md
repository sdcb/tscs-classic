# Experiment 0087: completion query-recovery line-continuation empty-key decode

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night3

- Status: **Accepted final compC candidate; integrated into n31-integrate as `03d3f7f`.** This is the night3 renumbering of source compA Experiment 0081. It preserves the review HOLD, the LF/CRLF/getter escaped-empty-key counterexample and the decoded-literal fix.
- Source provenance: read-only `../n31-compA/docs/history/experiments/0081-completion-recovery-line-continuation-decode.md` and read-only compC evidence under `../n31-compA/artifacts/night/compC/`. Those files were not modified.
- Night3 integration: `03d3f7f` makes `TypeResolver.UnquotePropertyName` internal static and reuses it in `Checker.MayDeclareEmptyPrototypeMember` for direct string/template literal names; the conditional user-declaration scan, cached per-checker result and Go CallableFunction/NewableFunction precedence are preserved. `ProjectAnalysisCoreQueryTests.cs` adds the line-continuation Fact covering LF, CRLF and getter forms and retains all prior empty-key Facts (**27/27**).
- Independent night3 verification: offline single-node Release build 0 warnings / 0 errors; core query **27/27** TRX `artifacts/night/night3/runs/targeted-compC/core-query-27/core-query.trx` SHA-256 `718A55E493F025D7E71990F25F04693231D1047AA801AF682A10E15CBB6600A9`; LSP incremental **9/9** TRX SHA-256 `87EB56529E68D6CC143FD0645FBA0649229BE4E8018AD1D244462BC862CCBECF`; WarmLab/default functional checks **6/6 PASS** (self-test **26/26**, two-module plain/local, connected/components cold controls, timeout cleanup) SHA-256 `7D8EEF2C7480EE429C9B359A8F0A9C1D9FA1AFEE1262E6D06C5C5416BB577E0B` under `artifacts/night/night3/runs/targeted-compC/`.
- Boundaries: dev-host timing is attribution only; no formal performance claim. Combined full correctness gate is recorded in Experiment 0089.

## Retained source record (read-only provenance)

Date: 2026-12-30 (Asia/Shanghai)

- Worktree: `n31-compA` on `night/n31-compA`, continuing uncommitted compA/compB work from
  `9e032c3e547948f8b0c65ef8a324b553076e8e4c`; pinned Go `../typescript-go`
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` and read-only main-tree `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5` confirmed unchanged.
- Status: **compB review HOLD reproduced and corrected local candidate (uncommitted).** The 0079 and
  0080 records and all compA/compB evidence remain untouched and are superseded only for this
  decoded-literal guard detail. No full xUnit, formal timing, commit, push, release/version or
  deployment change; no network/subagent/goal/cleanup action.

## Review counterexample and oracle

The compB AST guard checked `LiteralNameSyntax.Value.Length == 2` for direct string member names.
That raw token length misses escaped empty strings created by a backslash immediately followed by an
actual line terminator (LF gives token length 4; CRLF gives 5). Fixed Go decodes the line continuation
to `""` in the scanner and binds the property under the empty name; tscs semantic resolution uses
`JsStringLiteralDecoder` for the same decode.

Independent compC fixture `object-line-continuation-lf` contains:

```ts
interface Object {
    "\
": { zed: number };
}
interface Shape {}
declare const shape: Shape;
const recovered = shape.;
recovered.;
```

Fixed Go LSP returns `zed` for the second member completion. The compB candidate returned no labels
(`LocalScopeUnsupported` gap, syntax diagnostics `{1003:2}`); after the fix the compC candidate
again returns `zed` with identical public diagnostics. The regression test also materializes CRLF
line continuation and a `get` accessor using the same escaped empty key.

## Minimal correction

`TypeResolver.UnquotePropertyName` is made `internal static` and reused by
`Checker.MayDeclareEmptyPrototypeMember` for direct `LiteralNameSyntax` string/template names, so the
guard tests the decoded value rather than raw token length. Computed literal names already used
`LiteralExpressionSyntax.CookedValue`. The conditional fast path, user-module/ambient-module/global
augmentation scan, cached result and Go CallableFunction/NewableFunction precedence are otherwise
unchanged. Own properties, mapped types, getters, cross-file declarations and ordinary non-recovery
compilation paths are not altered.

Dev-host timing check (3 warmup + 30 measured; not formal): `account.;` analysis P50 **0.6689 ms**
with labels `active,id,name` and `{1003:1}`; clean `account.name;` control 0.6800 ms. The original
compA baseline reference remains 8.5255 ms, confirming the old fast-path benefit was retained after
checking escaped decoded names.

## Verification

- Offline single-node Release build (`-m:1 -nr:false`, shared compilation disabled): 0 warnings /
  0 errors.
- `ProjectAnalysisCoreQueryTests`: **27/27** passed
  (`artifacts/night/compC/outputs/trx/core-query-compC-targeted.trx`); all 26 prior Facts retained
  plus one line-continuation Fact covering LF, CRLF and getter forms.
- Real stdio LSP incremental/local-reuse targeted tests: **4/4** passed
  (`artifacts/night/compC/outputs/trx/lsp-incremental-compC-targeted.trx`).
- Completion protocol regression: **23/23** PASS (`lsp-completion-compC.json`).
- Full `tools/Lsp/test-lsp-smoke.ps1 -Configuration Release -NoBuild`: all **8/8 smoke groups PASS**
  (`lsp-smoke-compC.log`).
- WarmLab self-test: complete valid JSON **11/11** (`warmlab-selftest-compC-final.json`, 1,749 B).
- WarmLab functional differential against fixed Go (`--rounds 3 --warmup-rounds 1 --server-order go-first`):
  `warmlab-inc-3p1-go-first-compC` and `warmlab-local-3p1-go-first-compC` both **PASS**, one PID
  per server, 4/4 health checks, 3/3 measured + 1 warmup, 0 critical, 38 informational,
  0 server errors/timeouts, range sync `syncKind=2`, 40 `didChange` per client.

## Evidence

Separated under `artifacts/night/compC/` with `inputs/QueryProbe`, `inputs/GoLspProbe.py`,
`inputs/fixtures`, `inputs/TimingProbe`, `outputs/` and `baselines/`; no compA/compB file modified.

| Evidence (under `artifacts/night/compC/`) | SHA-256 |
| --- | --- |
| `outputs/review-candidate-object-line-continuation-lf.json` | `D9E5BB464607432989182E2687D54CE8857607C009732996C1F9599DD364D8AE` |
| `outputs/review-fixed-object-line-continuation-lf.json` | `A2BAA1F35D166E9DE8F2EB5632AD7EF41A31D84AEDCEF5E86BEE4C14F0235325` |
| `baselines/review-go-object-line-continuation-lf.json` | `FF67957C6A10457B2DCFAE6C2906EA4976EF9BAF8B8177954A094E6F36887C2B` |
| `outputs/timing-fixed-broken.json` | `C8C2B668F8965D4AEEF68B7FE46616DEBA86A71C6F2A70F376F3A04932CB6FCA` |
| `outputs/timing-fixed-clean.json` | `9A82ECB28F5CE464452C656CE23AC14987A10073F339FAD99AD459863D95E489` |
| `outputs/trx/core-query-compC-targeted.trx` | `6461BE262408633BC73D21402FA76CC5A591AC14DC7EF276041045A9571D01E2` |
| `outputs/trx/lsp-incremental-compC-targeted.trx` | `3E3FDE6B615985585C59BB14C81F342E9FC86CF6F01DD67CD8F50812E39D2E84` |
| `outputs/lsp-completion-compC.json` | `FB46BE783A8176B4EAF6888366421DBA9FAB33F6FB0A22F03E70FDBB2B28268F` |
| `outputs/lsp-smoke-compC.log` | `75B484AEF06BC338A0D90F6F956C814F9F6905088037AAD985865674DBBC097E` |
| `outputs/warmlab-selftest-compC-final.json` | `1B7C2DD62FD1D031BE736E4D7B3080E9B023D343FABEE557931BB96142A53B5E` |
| `outputs/warmlab-inc-3p1-go-first-compC/summary.json` | `CA78CD49B928A103724A12D7B1562EAB44565443AF2D2D3D5E9AABAEBCA8A3FA` |
| `outputs/warmlab-local-3p1-go-first-compC/summary.json` | `F7818E3CC78678DB6BC0CE54442559945A9E4CAD9B17911AD30A930E8874E848` |

## Boundaries

The fix is scoped to decoding direct literal prototype member names while deciding whether the
query-recovery fast path is safe. Other unproven user computed keys still conservatively take the
full lookup path. Development timings are not paired formal measurements; full correctness gating on
a quiet dedicated host remains required before integration or any performance claim.
