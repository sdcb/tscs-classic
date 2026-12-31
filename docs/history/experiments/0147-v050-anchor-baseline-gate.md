# Experiment 0147: v0.5.0 anchor baseline full gate and corrected stdout-exact audit

- Date: 2026-12-31 (Asia/Shanghai), day 1231 / anchor.
- Status: **Accepted reusable baseline gate** — clean `v0.5.0` HEAD
  `72f6fe787ae566251707f9b1b1e8b2cb8f143c2a` passed the complete serial gate in
  `artifacts/night/anchor/runs/a0` against the frozen night14 `runs/r14` adjacent round.
  This record adds no compiler or test source change; it establishes the post-bump baseline,
  fixes the audit tooling's stdout-exact accounting, and records the fresh evidence.
- Fixed oracle: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a` (clean); fixed `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`. Frozen adjacent r14
  AOT SHA-256: `DBEFAB72D26966AAF1567BA8AB02FE5E1D081933321C286FD303DD6ED28BDEA7`,
  19,859,968 B, reports `Version 0.4.0` (pre-bump).
- Only ignored evidence and public documentation were authored in `d31-anchor`. Sibling trees
  and old evidence were read-only. No subagents, cross-thread messages, goals, network,
  cleanup/deletion of prior evidence, push, release, version/tag, deployment or weakened test
  changes were made.

## Reusable anchor gate

- `artifacts/night/anchor/` separates `inputs/` (212 frozen inputs), `baseline/` (`pins.json`,
  input manifest, 41-file frozen-r14 evidence manifest), `scripts/`, `runs/a0/`, `observer/` and
  `joinedC/`. Baseline pins SHA-256
  `7D458D65ECCBDED0AF2F1D988B60153F2B4244278435966A5FD6C3FA743DF699`; input manifest SHA-256
  `F99FA097A1F39C42214967566953A76B9E6E0832EBA4367082397C46E44D40C4`; frozen-r14 evidence
  manifest SHA-256
  `72BB2882E1F8C4D4D763918FFF7A3416D71FA33511C1BBA12B707580B648325F`.
- The active preparation script is `scripts/prepare-anchor.ps1`; the copied night14
  `prepare-inputs.ps1` is retained read-only as provenance. `run-full-gates.ps1` defaults to
  `night14-r14` / frozen `runs/r14` and the v0.5.0 protocol hash. `validate-orchestration.ps1` on
  `runs/v02` reported parse errors 0, static pass, forbidden hits 0, guards **15/15**, host
  DryRun pass; `run-full-gates.ps1 -RoundRoot ...\runs\dry0 -Stages All -DryRun` exited 0.
- All builds/tests used single-node MSBuild (`-m:1 -nr:false`, no shared compilation/build
  servers) and the offline NuGet source. `runs/a0` is the authoritative run; its round log
  SHA-256 is `4EC7BC58318091C73C8B51A11F195C90AAF6B23C03723CAB5AA659915C00FFF5`.

## Double-missing stdout accounting correction

- The copied night14 audits converted a missing or null `standardOutput` to an empty string,
  so skipped cases with both candidate and oracle fields missing compared equal and were added
  to raw stdout-exact totals. The corrected `audit-blind105.ps1`,
  `audit-official949-diagnostics.ps1`, and independent `audit-anchor-round.ps1` test field
  presence on the owning run object, classify `skip` separately, exclude double-missing skips,
  reject one-sided and executed double-missing stdout, and compare raw strings with ordinal,
  case-sensitive equality.
- Recomputing the frozen r14 per-case files with the corrected rule gives blind105 **73/89**
  executed raw stdout exact (16 mismatches; 16 double-missing skips excluded from 105 total) and
  official949 **819/819** executed raw stdout exact (0 mismatches; 130 double-missing skips
  excluded from 949 total). The old flat `89`/`949` labels are retained only as superseded
  historical audit fields and are not raw exact counts. Strict adjacent projection identity
  (`105/105`, `949/949`) and direct-Go artifact identity (`922/922`) remain separate checks.
- Targeted recomputation artifacts under `runs/smoke-audit/` reproduce **73/89** and
  **819/819** before the full run; the self-audit negative fixture correctly fails the old flat
  fields, version and head checks.

## Authoritative clean gate `runs/a0`

- Release solution build exit 0, 0 warnings / 0 errors, clean worktree at
  `72f6fe7`; single serial full xUnit **4,487/4,487** (`full.trx` SHA-256
  `451805AE60C80848D039CE99C310C2430B0DAD1DE7978B6EEC18E1CBDE58A702`);
  IncrementalTargeted **62/62** (`metadata.json` SHA-256
  `042FD01BBFC146A086B757844ADA360B8DB191109E47A929BACD38FF342A8D55`).
- Native AOT `runs/a0/publish/win-x64-aot-a0/tscs.exe`: **19,859,968 B**, SHA-256
  `0501AA2A57A2D95AA1986CFBC326D159FC5F446F305D62C1FE6159195862B5FF`, reports
  `Version 0.5.0`. Probes: matrix **9/9** r14-identical (8/9 Go-exact with unchanged
  `file-order` residual), emit **3/3** r14-identical, alias **6/6** equivalent. TypeNeg
  **45/60** Go-exact and **60/60** r14-exact; `type-neg/gate.json` SHA-256
  `1502966271086EC54CF91A80096735C1EEAE012A85F6CC3D8896113A92F8427D`.
- Blind105: strict adjacent candidate projection **105/105**, changed 0, statuses
  **66 pass / 23 fail / 16 skip**; executed non-skip **89**, raw stdout exact Go **73/89**
  (16 mismatches, 0 one-sided missing, 16 double-missing skips excluded); audit SHA-256
  `B8B6FB1C56FD80EF99CA9A4B681242775FC46AB2055343CD91BE5EC92810A30D`.
- Official949: strict adjacent projection **949/949 identical**, changed 0, statuses
  **754 pass / 65 fail / 130 skip**; executed non-skip **819**, raw stdout exact Go **819/819**
  (0 mismatches, 0 one-sided missing, 130 double-missing skips excluded); audit SHA-256
  `F7BD3C0FCFCEA23FA3F26E67F9E85E668371F57D650114836F5A23EF6AB8AFCA`.
- R6 four projects: strict v2 exit 0; check/emit Hono **45**, Vue **42**,
  routing-controllers **0**, ts-essentials **0**, added/changed/removed 0; authoritative v3
  `noNewRegressions=true`, artifact identity retained (SHA-256
  `73AEA37EABE5EFE819FC19E212176D0001728071C459321E2A44034AE0552EDE`); direct-Go
  **922/922** byte-identical artifacts (461 JS + 461 maps), zero regressions vs r14; audit
  SHA-256 `BCAFB63C52DA0E5EF88339185801B6CA81C1D034B2A104B4F7506BF32A0EF483`.
- LSP and Watch host smokes passed (`smokes/summary.json` SHA-256
  `EE7063CADB0AABD5ED2805784BE021B461302AA531FE2FEF5F836716E07ECACC`). Full adjacent audit
  **31/31**, failed 0, including 212/212 isolated inputs and 41/41 frozen-r14 evidence files;
  audit SHA-256 `82479E0114C64853E45B040E564DBBA0BD64520AE009B450614052642C4511C3`;
  round summary SHA-256 `3E88BF289C3986AA78FA41CBB38FAF7505667414AC0C3BA24CA5CA8C5F696BE2`.

## Fresh 320-step and Hono acceptance

- Observer and joinedC helper were rebuilt offline against integrated Core DLL SHA-256
  `F74B03E9FC8ED47BDB03E02EE66C2287F6A9129A7B5BD257647EC82922C55599`.
- 320-step default: **6 scenarios / 345 generations / 3,477/3,477 assertions**, failed 0,
  checked 2,814, skipped 1,015, fallbacks 170, `formalPerformanceClaim=false`; report SHA-256
  `A956CB206E29F0DBE5E8AF30F26407696CD8D863782B0A913B48BFDD30F141F3`.
- 320-step local: **7 scenarios / 351 generations / 3,544/3,544 assertions**, failed 0,
  checked 1,898, skipped 2,626, fallbacks 102, `formalPerformanceClaim=false`; report SHA-256
  `CA7374B155DB7FFF769F7F388A7C274CA02FA53C8363901EAC2208B9D167CEFE`.
- Hono six-generation: **6/6 PASS**, warm/cold diagnostic counts
  `45, 45, 45, 45, 46, 45`, 47-library order equal in every generation,
  checker callbacks consistent with sequence `204→63→32→12→203→203`; report SHA-256
  `B3269ACBD4F2307A9C122393F1B2D4E7D942072F51D7B0C54494EFF07CA76032`.

## Rejected/hold and residuals

- No product experiment was rejected in this anchor task. The two flat historical stdout-exact
  labels were rejected as raw totals by the corrected audit and retained only as superseded
  provenance; one-sided or executed double-missing stdout is rejected fail-closed.
- Residuals are unchanged: official949 65 Go/frozen discrepancies, R6 Vue 42 / Hono 45,
  blind105 23 failures / 16 skips, TypeNeg 45/60, and the legacy `file-order` probe. This is a
  correctness baseline only; no formal performance claim, speedup or post-v0.5.0 performance
  gate is asserted.
