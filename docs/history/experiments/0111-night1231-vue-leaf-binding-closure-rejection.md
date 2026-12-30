# Experiment 0111: vueLeaf binding-phase library closure rejection (retained HOLD record)

Date: 2026-12-31 (Asia/Shanghai), night 1231 / night7

- Status: **Rejected/HOLD record preserved; no vueLeaf code or Vue real-source checker skip was integrated.** This is the night7 renumbering of read-only source vueInc Experiment 0087. It records the rejected active-library-order subsequence hypothesis and proof that satisfying it would require prohibited old-library preload, plus all retained diagnosis/counterexample evidence under `../n31-vueInc/artifacts/night/vueLeaf/`.
- Source provenance: `../n31-vueInc/docs/history/experiments/0087-night1231-vue-leaf-binding-closure-rejection.md` and recovery manifest/patch under `../n31-vueInc/artifacts/night/vueLeaf/inputs/vueIncB-recovery/`; not modified.
- Night7 disposition: the vueLeaf rejection record is retained in full. The attempted vueIncB integration was separately withdrawn as Experiment 0110; final night7 product contains moduleA only, with no vueLeaf/preload changes and no audit relaxation.

## Retained source record (read-only provenance)

Date: 2026-12-31 (Asia/Shanghai; night1231 vueLeaf)

- Worktree / branch: `n31-vueInc` on `night/n31-vueInc`, starting from the exact
  uncommitted `vueIncB` state (Experiment 0086), HEAD `d1deb05`.
- Fixed Go oracle checked read-only: `89d5d5b2849a0db0957065889ca58536fa6d2e4a`;
  `tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Independent evidence root: `artifacts/night/vueLeaf/`; prior `artifacts/night/vueInc/`,
  `artifacts/night/vueIncB/` and sibling evidence were read-only.
- No network, subagent, cross-thread message, goal, cleanup, old-evidence rewrite, commit,
  push, release, version, deployment config, project special case, old-library preload,
  full xUnit, or performance claim.

## Recoverable vueIncB boundary

Before any experiment, the exact `vueIncB` worktree was preserved under
`inputs/vueIncB-recovery/`:

- `manifest.json` SHA-256
  `8F6E6C73D3FCFBAA1156E45F1E484DC03F7F83AE6233F9330B7E7DFE26157A5A`
  records path, size and SHA-256 for all 21 modified/untracked files (source, tests,
  tools and docs).
- `product.patch` SHA-256
  `C77DBD5345BA732B5482562347D868C05F24DCC5B3450ED319AC7E7ED0E32192`
  contains the full binary-safe `src/`, `tests/`, `tools/` diff against HEAD,
  including new test files. `git apply --check --reverse` succeeded before the experiment.
- After the experiment was rejected, all experimental source edits were reversed with
  `apply_patch`; every product/test/tool file hash was verified against the manifest, and
  Core + IncrementalObserver rebuilt with 0 warnings / 0 errors. Only the historical index
  and this new Experiment 0087 document are added on top of the restored `vueIncB` product.

## Rejected hypothesis: binding-phase query trace proof without preload

The experiment instrumented binding-phase library queries on `ModuleBinder.BindModules`:

1. libraries loaded during binding were attributed to the module whose binding operation
   issued `TryGetValue` / `TryGetType` / `GetNamespaceScope`;
2. baseline attribution stored ordered per-module binding query keys, unattributed
   program-level query keys, and full module order;
3. an active subset compile was accepted only if every compiled module's binding-query key
   sequence matched the previous full compile, program-level query keys matched, module
   order was identical and active loaded libraries formed an **order-preserving subsequence**
   of the reconstructed full sequence;
4. no previous library list was loaded into the compiler; the reconstructor only compared
   attribution and required the actual active sequence to stay ordered relative to the full
   sequence.

Real Vue falsified the last condition. The binding query trace proof passed, but the active
library load order was not a subsequence of the full order. The module's own binding/check
queries occur after skipped modules' earlier full-program loads, so omitting those modules
changes the first library loaded and therefore the merged-interface order seen by the active
check:

- `vue-cssvars-2gen-diagnose`: active **13** libraries start
  `lib.dom.d.ts, lib.es5.d.ts, lib.es2015.symbol.wellknown.d.ts, ...`;
  full **36** start
  `lib.es5.d.ts, lib.es2015.core.d.ts, lib.es2015.symbol.wellknown.d.ts, lib.dom.d.ts, ...`.
  `lib.dom` at full index 3 is followed by `lib.es5` at full index 0, so the active
  sequence is not an order-preserving subsequence.
- `vue-featureflags-2gen-trial1`: active **34** starts
  `lib.dom.d.ts, lib.es5.d.ts, ...`; full **36** starts
  `lib.es5.d.ts, lib.es2015.core.d.ts, ...`; same non-subsequence rejection.

Satisfying this check would require loading skipped modules' current libraries in the full
order before checking the active subset. That is exactly the old-library preload mechanism
the task prohibits (and leafA previously exposed as shrink omission), so the experiment did
not implement or accept it. Without a canonical library-order design independent of module
subset or a stronger per-module merge dependency proof, checking active modules under a
different load order cannot be proven diagnostic-equivalent.

## Multi-generation and counterexample evidence (rejected experimental build)

- Real Vue 6 generations (`observations/vue-6gen-trial1/outputs/summary.md`, SHA-256
  `BCD7590152F56D9FF8B92ABA0C7840557C99D78A88D11A35DCDAA9E014D3B0E0`): **60/60 PASS**,
  exact cold/warm 45 diagnostics each generation. Decisions `Baseline:1, Incremental:2,
  FullRebuild:3`; the two existing `makeMap` generations remain 124 checked / 135 skipped;
  all three `cssVars` attempts fail closed with
  `LoadedLibraryClosureChanged: active compilation loaded-library sequence is not an
  order-preserving subsequence of the proven full sequence`.
- `vue-cssvars-2gen-diagnose` (`outputs/summary.md`, SHA-256
  `295B3C3BF87C136452A7181E6A1E7ECC86B8839C328425BEA65D7443911708AA`): **20/20 PASS**,
  generation 1 full rebuild with detailed active 13 / full 36 mismatch.
- `vue-featureflags-2gen-trial1` (`outputs/summary.md`, SHA-256
  `660E69967124807533FD9B5E31461E7893762976F5CEA70A5135BD8991C3F8FB`): **20/20 PASS**,
  generation 1 full rebuild with active 34 / full 36 mismatch.
- `experimental-order-change` (`outputs/summary.md`, SHA-256
  `7843FC51129CB6331E512E436C2AED6A1FB7C367540A136B8416109A1DC7A1CF`): **20/20 PASS**;
  same 8 libraries reordered triggers `LoadedLibraryClosureChanged` while a skipped module
  has library queries.
- `experimental-library-growth` (`outputs/summary.md`, SHA-256
  `AF274B35CF1E010B560251E21F53B2559F832E5E4FADF99CE9A1B22B39A1476F`): **20/20 PASS**;
  adding `IteratorYieldResult` demand while skipped `ReadonlyMap` queries remain triggers
  `LoadedLibraryClosureChanged`.
- `experimental-library-shrink` (`outputs/summary.md`, SHA-256
  `305632AD66D79F246BAFB35599CDCA6F641DF1627B091DBD17538914F8F41751`): **30/30 PASS**;
  loaded libraries `8 → 8 → 0`, both local-reuse generations check 3 / skip 2. This confirms
  the rejection was specific to unreconstructable order equivalence, not a blanket block on
  safe shrink with no skipped queries.
- Rejected experimental targeted cohort:
  `observations/targeted-trial1/vueLeaf-targeted-trial1.trx` SHA-256
  `126FF7CC556EBAC55531DDE55D48F20E4845BDCB841A4EC2957A92256E8DF55C`
  (**93/93**); this proves the experiment compiled and did not break existing guards before
  restoration, but is not product evidence because the experiment was rejected and reverted.

## Outcome

**HOLD / rejected.** No Vue real-source checker skip was delivered. Product source was
restored exactly to Experiment 0086 `vueIncB`; prior `vueIncB` Hono 6-generation,
Vue 6-generation declaration-reuse, 320-step smoke and counterexample evidence remain valid
against those exact restored hashes. The independent rejection evidence and recovery patch
are retained under `artifacts/night/vueLeaf/`.
