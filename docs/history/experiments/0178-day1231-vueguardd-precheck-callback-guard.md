# Experiment 0178: day1231 vueGuardD conservative precheck and callback accounting guard

- Date: 2026-12-31 (Asia/Shanghai), day1231 / vueGuardD.
- Migration note: migrated into anchor history from read-only sibling `d31-vueFuzzD`; renumbered from 0152 to 0178; original sibling evidence paths remain read-only provenance.
- Status: **Accepted independent delta** — removes the newly admitted ambient shadow and
  the real Vue API-break double-check while preserving all five Vue reuse updates and the
  unchanged Hono six-generation control. No candidate commit, push, release, deployment,
  network, full-xUnit, version/tag change, or performance claim.
- Base candidate: latest `../d31-vuePath` vueBday, source+test diff SHA-256
  `b336aa4c209712490d297915c8a1d7bd2961edababee09746ce2bff9f8d879cb` (4 Core files plus
  tests), rechecked unchanged during this run. The independent delta is confined to
  `src/TypeScriptCS.Core/Session/IncrementalSemanticSession.cs` (+201/-7 relative to that
  base); the other three Core files remain byte-identical to vueBday. Fixed oracle:
  typescript-go `89d5d5b2849a0db0957065889ca58536fa6d2e4a`, main-tree `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/vueGuardD/` with separate `inputs/`,
  `observations/`, `build/`, and per-run `baselines/`/`outputs/`. Prior `artifacts/night/vueFuzzD/`
  evidence is read-only comparison input.

## Delta

1. **Query-sensitive leaf surface precheck.** `ReadIdentifierSurface` now records plain
   identifiers, bigint literals, and query-sensitive keywords (for example `function`,
   `yield`, `async`, `await`, `bigint`, `readonly`, `new`, `type`, `import`) instead of only
   plain identifiers. Primitive/literal/control keywords remain neutral so Vue body edits,
   Hono's boolean-literal/control-flow body edit, and JoinedB's `number`/`string` recovery
   keep their reuse. Generator/async keyword edits fail closed before the first checker.
2. **Pre-active pinned-subset library guard.** When pinned closure mode would compile a
   source subset without local reuse and at least one source is skipped, a changed query
   surface fails closed; otherwise the active subset's prior module-query attribution is
   reconstructed and must match the prior full loaded-library sequence before entering the
   checker. This removes the ambient source-import shadow, cyclic-node/export-type shadows,
   and the first invalid selective check without changing the callback observer.
3. **Residual-cycle unresolved ambient guard.** A residual local-reuse candidate whose
   changed module has an unresolved non-Node ambient edge (the custom pinned ambient case)
   falls back before active checking; Node `node:*` ambient consumers and source
   augmentations keep their existing incremental behavior.
4. **Full pinned-program checkpoint accounting.** When a non-local-reuse pinned update
   compiles every snapshot module and every source module is active, the complete first
   compile is accepted even when project checkpoints include pinned declaration checks not
   present in `activePaths`. Actual observer callbacks, stats, diagnostics, library order,
   and all subsequent guards remain unchanged; only the duplicate full fallback is avoided.

## Results

- **Counterexample matrix** (`inputs/matrix-guard-r4`, `observations/matrix-guard-r4`):
  7 cases / 37 generations, all `diagnosticsEqual`, `librariesEqual`,
  `initialLibrariesEqual` true and **shadow 0** (summary SHA-256
  `c4f0f05ea7139ff75a3cd7825557643bdeda80a4e43fb2d83405312a8aa7f917`). Prior vueBday
  matrix-r5 had 34 total extra callbacks (ambient source import 48 vs 39, generator 13 vs
  11, async 18 vs 13, arrow plain-return 44 vs 34, export alias 36 vs 34, cycle node/self
  34 vs 31). All are now single-pass cold-equivalent 39/11/13/34/34/31/31.
- **Real Vue five reuse updates** (`observations/vue-guard-r3`, summary SHA-256
  `100f67068ca7e993d446e199c875af991e07c9fdf964143742cb5d91a8e529df`): baseline 163;
  updates `1/13/14`, `1/13/14`, `1/27/28`, `1/27/28`, `1/13/14` (total 14/14/28/28/14),
  shadow 0, 123 reused sources and 42 diagnostics each, initial/full 36-library order exact.
  The five reuse gains are unchanged from vueBday.
- **Hono six-generation control** (`observations/hono-guard-r3`, summary SHA-256
  `68727061b62cc0674533d4550134dc41e72e2dd723704a931af16c66d997f3b3`): callbacks
  `204, 63, 32, 12, 203, 203`; diagnostics `45, 45, 45, 45, 46, 45`; shadow 0; full and
  initial library order exact. Reuse of 1 source on the last two updates is preserved.
- **Real Vue API break/recovery** (`observations/vue-api-guard-r2`, gen-00..02):
  baseline 42 diagnostics / 163 callbacks; `makeMap` arrow return `string->number` break
  produces 59 diagnostics with `actual=stats=cold=163`, shadow 0; restore returns 42
  diagnostics with `actual=stats=cold=163`, shadow 0; both library orders exact. Prior
  vueBday ran 326 callbacks and shadow +163 on each generation. Stopped after this first
  pair to stay in budget; matrix carries arrow/export-type and ambient re-export coverage.
- **Targeted cohort**: final `observations/targeted-guard-r2/targeted-guard-r2.trx`
  SHA-256 `089a56ee7165a89a1f0c212c849bee777af50d4a68176b0f5c083eac152e70fb`, **91/91**
  passed (same five targeted classes). No full xUnit run.
- **AOT and r6**: `build/aot-publish/tscs.exe` 19,873,792 B, SHA-256
  `302720c3bd48e141be971913650d44dccce631886960b131b1931650b8a25acf`; final Core assembly
  SHA-256 `1cded88c8d02994d0c6284518135d2ff282f4b13d57ba1f798e5b91279fde021`; probe
  `VueFuzzProbe/Program.cs` SHA-256 `63163f9318eeb90d6ef38b1733eda48c7e168f25e1e35d6aa0126ee4b3d3abc7`.
  R6 check/emit candidate stdout remains byte-identical to the night14 r14 baseline for all
  eight project/variant comparisons (Vue `de0b8bb110cd...` 42, Hono `d8b54c7ddded...` 45,
  routing-controllers/ts-essentials empty sha 0); `run-summary.json` SHA-256
  `c004493a06a9f6780db1a4bb963a6a44efa158faba8ec79e4d9a65980ae48776`. Direct-Go emit audit
  (`observations/r6-go/comparisons/emit-direct-go-audit.json`, SHA-256
  `9c27a3093cca74e37cf9543db0c7a0cea64c0f1a29a218d6ab20e74e454b73d3`) is **922/922**
  byte-identical, 0 missing/extra/changed.

## Rejected / superseded iterations

- `matrix-guard-r1` eliminated all shadows except custom ambient source-import +9 because
  residual-cycle local reuse bypassed the unresolved-edge safety check used by ordinary
  local reuse; fixed with a non-Node unresolved ambient guard.
- `matrix-guard-r2` treated all changed keywords as query-sensitive and pre-failed a
  covers-all active compile too broadly. Rejected because it regressed Hono g3 from
  `1/11/12` to `157/47/204` and broke 9 targeted Facts (module/source augmentation,
  nested ambient re-export, residual-cycle node-probe/closure tests). Retained in
  `observations/hono-guard-r1`, `matrix-guard-r1/r2`, and `targeted-guard-r1`.
- Final form neutralizes primitive/literal/control keywords, restricts unresolved-edge
  precheck to non-Node custom ambient specifiers, and accepts the complete pinned program
  pass through exact checkpoint accounting instead of a broad pre-fallback.
- Partial/interrupted Vue runs `vue-guard-r2` and `vue-api-guard-r1` were stopped while the
  precheck was refined and are retained untouched; authoritative runs are `vue-guard-r3`
  and `vue-api-guard-r2`.

## Remaining boundaries

- No warm/cold diagnostic or loaded-library-order mismatch was observed in 37 final matrix
  generations, Vue six-generation, Hono six-generation, or real Vue API break/recovery.
- The subset library-sequence guard assumes prior attribution is available and query
  surface is a conservative proxy; any uncovered checker-demand change still hits the
  existing post-check attribution/closure guards and falls back safely, potentially with
  shadow. No callback observer or safety guard was removed or weakened.
- Only one real Vue API break/recovery pair was run after the fix; later API pairs and
  host/LSP/formal performance gates were not run. Candidate `../d31-vuePath` remained
  read-only; only this tree's delta and ignored vueGuardD evidence were produced.
