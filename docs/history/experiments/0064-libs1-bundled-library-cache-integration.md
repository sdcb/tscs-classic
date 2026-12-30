# Experiment 0064: libs1 bundled library index cache integration

Date: 2026-12-30 (Asia/Shanghai)

- Worktree / branch: `tscs-day-integrate-1230` on `day/integrate-1230`.
- Starting base: `9e63ae8` (int6 final, Experiments 0062–0063). Pinned Go
  `../typescript-go` at `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; oracle
  `../tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only source: `../tscs-day-lspcost-1230` dirty `libs1` slice. Migrated exactly with
  `apply_patch`: `src/TypeScriptCS.Core/Semantic/BundledLibraryLoader.cs`,
  `src/TypeScriptCS.Core/Semantic/BundledLibraryCatalog.cs` and new
  `tests/TypeScriptCS.Tests/BundledLibraryIndexCacheTests.cs` (8 Facts), all byte-identical
  to the sibling. The temporary `tools/LspCostProbe/` was not migrated.
- Commit: `9971015` (`feat: cache bundled library declaration indexes across loaders`,
  3 files, +764/-61).
- Status: **Accepted**. No new regression and no fix/revert required. No push, release,
  version, deployment, network or performance claim is part of this record.

## Integrated behavior

- `BundledLibraryCatalog` is a process-bounded cache for the immutable declaration-index
  portion of embedded bundled libraries. Entries contain only strings, immutable arrays,
  frozen maps and reference text derived from the fixed embedded resource snapshot; they
  retain no loaders, checkers, symbols, types, diagnostics or semantic program contexts.
- The shared production catalog (`BundledLibraryCatalog.Shared`) caches per-file text,
  reference-library edges and declaration names, plus frozen closure plans (enabled file
  list, text table and declaration index). Plans are keyed by ordered library roots and
  bounded to 64 entries with FIFO eviction; held plans remain immutable after eviction.
- `BundledLibraryLoader` accepts an optional isolated catalog (production defaults to
  `Shared`), resolves its own plan via `Interlocked.CompareExchange`, uses the catalog's
  empty plan for `NoLib`, and keeps all symbols, merged types and program contexts fresh
  per loader/checker. Concurrent loaders therefore share read-only index work while
  preserving semantic isolation.
- `CreateSnapshot` copies caller-supplied bytes into an owned dictionary so later caller
  buffer mutation cannot alter cached content. Tests use isolated snapshots with identical
  file names and different bytes to prove no cross-catalog contamination.

## Verification

- Offline single-node Release solution build (`-m:1 -nr:false`, shared compilation and
  build servers disabled): 0 warnings / 0 errors (55.63 s).
- Targeted `BundledLibraryIndexCacheTests` + incremental combo cohort: **24/24** passed
  (8 cache facts + 5 cold differential + 5 real LSP incremental + 6 host syntax reuse).
  The cache facts cover reused closure/index with fresh symbols, distinct target/root
  ordering plans, caller/snapshot buffer isolation, additional reference roots, missing
  roots/unresolved references, bounded eviction, 24/32 concurrent loader isolation, and
  real ES2015/ES2017 cross-config + 8-thread compiles preserving diagnostics and loaded
  library order.
- Observer 320-step cold differential (`semantic-suite --long-steps 320 --seed 20261230`):
  6 scenarios / 345 generations / **2,787/2,787** assertions passed, skipped 1,015,
  checked 2,814, fallbacks 170.
- Original LSP smoke: **8/8 groups** PASS; completion **23** checks PASS;
  signatureHelp **20** checks PASS; CLI/LSP defaults unchanged.
- Final complete round `artifacts/day/int7/runs/round-int7` against int6/r2 exited 0 on
  every stage:
  - Full serial xUnit: **4,260/4,260** passed (TRX SHA-256
    `19C02838148C6A7E9E4EDFFE03F5499C1D48D5E11325118E70FC745374C0BE2E`);
    incremental targeted host cohort **56/56**.
  - Native AOT: `0B4EDFA52ACF68C3F0C540735C2CB834FDD2BF6AD596DBC559B5A197AA2A39E7`,
    17,882,112 B, Version 0.4.0.
  - Probes: matrix 9/9, emit 3/3, alias 6/6 equivalent with inputs unchanged.
  - TypeNeg 60: **45/60** candidate Go-exact, **60/60** candidate int6-exact, 0 added /
    0 removed.
  - Frozen 105: **61/28/16**, 105/105 projections identical to int6/r2.
  - Official 949: **749/70/130**, 949/949 complete projections identical to int6/r2,
    944 stdout exact fixed Go.
  - r6 check/emit: Vue **53**, Hono **67**, routing-controllers **0**, ts-essentials **0**;
    authoritative full-stdout v3 `noNewRegressions=true`; direct-Go **922/922** artifacts
    byte-identical (461 JS + 461 maps), 0 changed or regressed vs int6/r2.
  - Host smokes LSP/Watch PASS; independent audits PASS
    (`audits/round-audit-summary.json` all gates true).
- `git diff --check 9e63ae8..HEAD` exits 0.

## Boundaries

The cache is bounded per process (64 closure plans) and intentionally holds only immutable
resource-derived index data; each checker/session still owns its symbol and type graph.
`NoLib`, unresolved references and missing roots keep their existing behavior. No formal
performance claim is made; the temporary LSP cost probe is outside the product tree.

## Evidence

- Ignored int7 evidence: `artifacts/day/int7/` with `baseline/`, `inputs/`, `scripts/`,
  `runs/targeted-build/`, `runs/targeted-tests/libs1-incremental/`,
  `runs/lsp-protocol/`, `observer/semantic-320/` and `runs/round-int7/`.
- Final hashes: `artifacts/day/int7/baseline/evidence-sha256.json` and
  `baseline/sibling-source-hashes.json`.
