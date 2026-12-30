# Experiment 0140: night13 vueProof ambient eligibility and closure precheck

- **Night13 migration:** docs-only diagnostic proof / HOLD research renumbered from 0129 to 0140; no product or test source change was integrated from vueProof; source evidence remains read-only under `../n31-vueProof/artifacts/night/vueProof/`; combined gate is Experiment 0141.
- Date: 2026-12-31 (Asia/Shanghai), night 1231 / vueProof.
- Status: **Diagnostic proof / HOLD — no product or test source change.** This experiment
  determines whether a conservative gate can prevent known invalid semantic reuse before any
  `Checker.Check()` callback. It delivers no Vue source skip and no performance claim.
- Worktree: `n31-vueProof` on `night/n31-vueProof`, starting HEAD
  `d83e061d0042891535741791ae7cf7021e452567` (clean; mainline with libC).
- Fixed oracle rechecked read-only: `C:/Users/sdfly/source/repos/typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; main-tree
  `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
- Read-only inputs: sibling `../n31-vueNext/artifacts/night/vueNext/` (especially
  `comparison-baseline-vs-libC.json`, `libC-vue`, `libC-hono`, and `IncrementalVueProbe`),
  Experiments 0109–0111, and historical `../n31-vueInc/artifacts/night/{vueIncB,vueLeaf}/`
  selected outputs. No sibling or old evidence path was written.
- Independent ignored evidence root: `artifacts/night/vueProof/` with immutable fixture inputs
  under `inputs/sources/`, diagnostic probe source under `probes/VueProofProbe/`, cold
  baselines under `observations/run-r5/baselines/`, and probe outputs under
  `observations/run-r5/outputs/`. Earlier probe iterations `run-r1`–`run-r4` are retained
  untouched; `run-r5` is the final evidence set (r3 stopped on a probe-only concurrent
  dictionary bug, fixed with `ConcurrentDictionary` without changing product code).
- Constraints observed: no product source/test edit, no rejected vueInc/vueIncB/vueLeaf source
  merge, no old-library preload, no audit relaxation, no network, no subagent/cross-thread
  message/goal, no cleanup/deletion, no commit/push/release/version/deployment change, no full
  xUnit, and no performance claim. Offline builds used `-m:1 -nr:false` (0 warnings / 0 errors).

## Current mainline boundary after libC

`libC` canonicalized semantic library merging by pinned-Go priority in
`BundledLibraryLoader.GetLoadedLibrariesInGoPriorityOrder()`. It did **not** change three
facts that control this investigation:

1. `LoadedLibraryFiles` / `InitialLoadedLibraryFiles` remain physical load order, not canonical
   priority order. The probe baseline `binding-closure` begins
   `lib.es2015.collection.d.ts, lib.es2015.iterable.d.ts, ...` although semantic merging sorts
   by Go priority.
2. `SemanticIncrementalSession.TryUpdateLoadedLibraryAttribution` still compares
   `InitialLoadedLibraryFiles` by exact sequence first (`binding-phase loaded-library closure
   changed`) and then compares the reconstructed full sequence.
3. Eligibility is still evaluated before planning/compilation, but current source-level ambient
   admission only covers `node:` when `types` explicitly contains `node` (plus declaration-file
   bare static edges). It does not admit the Vue-shaped unresolved `estree-walker` edge. The
   read-only `../n31-vueNext` `libC-vue` run already establishes that all six Vue generations
   therefore return `SessionIneligible:1`, with 0 source reuse, 0 declaration reuse, and 0
   saved callbacks; that baseline comparison was not repeated.

The independent probe's `ambient-current` fixture reproduces the exact eligibility shape in
miniature: a script `.d.ts` declares `declare module "missing-package"`, source
`src/use-ambient.ts` has an unresolved static `import-value` edge for that specifier, current
eligibility is **false** with
`unresolved-or-dynamic-edge:...use-ambient.ts`, and an update is `SessionIneligible` with
external callbacks equal to stats. The `node-ambient-control` fixture (bare `node:probe`
declared in the pinned `@types/node` stub, `types:["node"]`) is eligible **true**.

## Independent probe results (run-r5)

Probe: `artifacts/night/vueProof/probes/VueProofProbe/Program.cs`; Core assembly SHA-256
`d3a96189cc86c34d919494710100ce9a1f2419a0a57074f19c353ff319ade1d5`; probe assembly SHA-256
`3c17b7df59b0424a6fb2f9e6188a2bd1a818293b89244b0d79e2408ae84d13f5`; probe source
SHA-256 `c2cbdd2c2c12472097f8267859af8cb523be0760f9fff18d38f8ca91850b3ef1`; probe project
SHA-256 `5ef2ae28299c19386320d44354918d7c49738f0cd5de3ddac9b6af36ad1db68d`.
The probe records an outer `CompilationFileSystem` observer across both any active attempt and
its fallback, plus the session's reported stats. `shadow = actual - stats` is exactly the
invalid-reuse work performed before fallback.

| Fixture / update | Decision / fallback | Baseline P/B/T | Actual P/B/T | Stats P/B/T | Shadow P/B/T |
| --- | --- | ---: | ---: | ---: | ---: |
| `closure-shadow`: edit `src/a.ts` value | `FullRebuild / LoadedLibraryClosureChanged` | 2/8/10 | 3/8/11 | 2/8/10 | **+1/0/+1** |
| `binding-closure`: edit `src/extra.ts` body | `FullRebuild / LoadedLibraryClosureChanged` | 4/8/12 | 6/15/21 | 4/8/12 | **+2/7/+9** |
| `ambient-current`: edit `src/leaf.ts` | `FullRebuild / SessionIneligible` | 2/8/10 | 2/8/10 | 2/8/10 | 0/0/0 |

Here P = project `SemanticCheckEntry`, B = bundled-library
`BundledLibrarySemanticCheckEntry`, T = total. The two closure fixtures isolate the two
different ways a post-hoc closure fallback shadows work.

### 1. Binding-phase mismatch requires bundled checker callbacks to observe

`binding-closure` has two disconnected acyclic components. `changed.ts` imports
`./dep` with local alias `Map`; `extra.ts` imports `./dep-extra` with local alias `Promise`.
Baseline binds all four modules and loads 8 libraries during binding. Editing only the body of
`extra.ts` selects `{dep-extra.ts, extra.ts}` as the active component; the true active
binding closure loads 7 libraries, omitting `lib.es2015.collection.d.ts`.

The probe ran the existing internal `Compiler.CompileProjectSelective(activeSubset, emptySet)`,
which binds every module in the active subset and skips the entire project checker loop:

- checkpoint histogram: `ModuleGraph=8`, `ModuleParse=2`, `ModuleBind=28`,
  `BundledLibraryLoad=48`, `BundledLibrarySemanticCheckEntry=7`;
- project callbacks: **0**; bundled-library callbacks: **7**; total: **7**;
- predicted initial closure: 7 libraries vs baseline 8 (`initialClosureMatchesBaseline=false`),
  loaded closure 7 vs 8 (`loadedClosureMatchesBaseline=false`).

This is structural, not incidental. `ModuleBinder` performs direct library presence queries in
import binding (`ModuleBinder.cs` around lines 4208, 6208, 6231).
`BundledLibraryLoader.EnsureCandidatesLoaded` calls `LoadLibraryFile`, and `LoadLibraryFile`
constructs a `Checker` and executes `checker.Check()` inside
`UseBundledLibrarySemanticCheck()` (around lines 1586–1636). Therefore an exact
binding-phase closure cannot be observed before bundled-library checker callbacks; obtaining it
already executes those callbacks.

This directly explains the historical vueIncB counterexample (Experiment 0110): on Vue
fallback generations 1/2/5, cold/expected and internal stats were 163 callbacks
(127 project + 36 bundled), while actual warm callbacks were 177 (128 project + 49 bundled),
shadow **+1 project / +13 bundled / +14 total**. Experiment 0111 measured the Vue cssVars
active library sequence at 13 libraries versus 36 for the full compile; each of those 13
loaded files runs `Checker.Check()`, matching the +13 bundled shadow. The active subset had to
bind and load its libraries to discover the binding closure mismatch; a post-bind gate would
still pay those 13 bundled callbacks and could remove at most the 1 project callback
(177→176, still unequal to 163). It would not satisfy the strict
`checkerCallbacksConsistent` acceptance condition.

### 2. A binding-only precheck also misses checker-phase closure changes

`closure-shadow` has no binding-phase library loads: baseline
`InitialLoadedLibraryFiles=[]`, while eight libraries load during checking. After editing
`a.ts`, the bind-only active preflight (
`artifacts/.../outputs/closure-shadow-preflight.json`) records
**0 project / 0 bundled / 0 total callbacks**, initial closure `[]` equal to baseline initial,
and loaded closure `[]` vs baseline 8. It cannot decide invalid reuse before checking because
the library demand comes from the skipped module's checking surface (`Map`), not binding.

The normal session therefore enters the active project check, performs 1 project callback, and
only then returns `LoadedLibraryClosureChanged: active subset loaded-library closure changed`
before running the clean full fallback. This is why the existing post-check full closure guard
must remain even if a binding-phase precheck is added.

## Proof and minimal regression-testable safe subset

Let:

- `E(v)` be the current pure graph/config/syntax eligibility predicate (no active compile);
- `C_bind(A)` be the physical library-load sequence produced while binding active subset `A`;
- `C_check(A)` be additional library loads produced by active project checkers.

The probe proves `C_bind(A)` is not currently a pure pre-check function, and `C_check(A)`
cannot be bounded by `E(v)` or by `C_bind(A)`. A universal gate that decides arbitrary closure
invalidity before any checker callback would need a new static model of both binder and checker
library demand; none exists at HEAD.

The smallest useful **early-reject** subset that is testable without changing reuse semantics
is a syntax-only binding-closure precheck `G_bind`, executed after active/compilation path
selection and before `SnapshotProjectCloner.CloneSubset` / any `CompileProject*` call:

1. Compute `omitted = nextSnapshot.ModulePaths - compilationPaths` (not `skippedPaths`:
   pinned declarations may be skipped from checking but still remain in `compilationPaths` and
   still bind).
2. Reject with the existing `LoadedLibraryClosureChanged` fallback (new detail code, no new
   enum required) if any `omitted` module contains an import, import-equals, or re-export
   declaration that could enter the import-binding helpers. The binder queries
   `Libraries.TryGetValue(localName)` for default/named import bindings; conservatively treating
   every import-like form as a possible library query is safe and cheap, and an unclassified
   form fails closed.
3. For modules remaining in `compilationPaths`, compare the ordered import/import-equals/
   re-export binding surface (at minimum default/named local names, with all other forms retained
   conservatively) against the previous generation's parsed syntax. Reject if changed.
4. If neither condition rejects, proceed with the existing active compile and keep every
   existing guard, especially the post-check `InitialLoadedLibraryFiles` reconstruction and
   `TryUpdateLoadedLibraryAttribution`. `G_bind` only rejects; it never certifies reuse.

Soundness boundary for `G_bind`: the direct binding-phase library-query call sites in
`ModuleBinder` must remain exhausted by the import-binding scan. If a future binder path calls
`Libraries.TryGetValue`/`TryGetType`/`GetNamespaceScope` outside those helpers, `G_bind` must
fail closed until extended. A changed module's global/program-namespace surface must remain
covered by the existing pinned/global guards.

Expected effect and limits:

- On `binding-closure`, `changed.ts` is omitted and has named import binding `Map`; `G_bind`
  rejects before binding. The clean full fallback should have actual = stats = cold = 12
  callbacks, removing all 9 shadow callbacks.
- On historical vueIncB fallback generations 1/2/5, omitted source modules have import
  bindings, so `G_bind` can convert the 177-callback attempt into a 163-callback clean fallback
  (zero shadow) **if** the scan covers every omitted module. It does not turn those generations
  into incremental reuse.
- On `closure-shadow`, no omitted module has an import binding (`Map` is only referenced in a
  type annotation), so `G_bind` passes and the existing post-check guard still incurs 1 project
  shadow callback. `G_bind` is not a general zero-callback closure proof.
- On `makeMap` (historical vueIncB), all 124 real source modules were checked and only 135
  declarations were marked reused while callbacks stayed 163; `G_bind` gives no source-skip
  benefit. Under `skipLibCheck`, those declarations already produced no project checker entry
  in the cold compile.

## Concrete next-stage path, cost, and vetoes

Recommended path if work continues: implement only `G_bind` as a pure early reject, with no
ambient eligibility change and no reuse admission change. Add focused Facts asserting: (a) the
`binding-closure` shape rejects before active compile with observed callbacks equal to cold;
(b) an import change in an active module rejects early; (c) pinned declaration-only reuse is
not rejected merely because declarations are in `skippedPaths`; (d) `closure-shadow` remains
caught by the existing post-check guard (documenting the 1-callback boundary); and (e) `E(v)`
still rejects `ambient-current` while admitting `node-ambient-control`.

Estimated implementation cost: **2 product files + 1 targeted test file, roughly 200–300 LOC,
about 0.5 engineer-day** (`IncrementalSemanticSession.cs` call site, pure helper in
`IncrementalDependencyPlan.cs` or a small sibling file, focused Facts/probe glue). No new
compiler phase, no store/API changes, no AOT/host change.

Do not pursue a post-bind hook as the primary fix: 2–3 product files plus tests, about 1–2
days, but the `binding-closure` probe proves it still pays 7 bundled callbacks (and historical
Vue would still pay ~13); it cannot satisfy before-any-checker acceptance.

Do not re-enable vueIncB/ambient admission yet. Its observed incremental generations (Vue
`makeMap`) skip only declarations, not real source, and save zero checker callbacks; its
fallback generations have the 14-callback shadow above. Any future ambient admission needs a
separate pure static proof for both `C_bind` and `C_check`, which is not delivered here.

Veto conditions:

1. Reject any claimed precheck that executes `BundledLibraryLoader.LoadLibraryFile` or any
   project/bundled `Checker.Check()` before its gate decision.
2. Reject any admission of unresolved edges beyond exact stationary script/global pinned
   ambient declarations or the existing explicit `types:["node"]` `node:` rule; relative,
   dynamic, wildcard, external-module augmentation, and undeclared bare edges stay fail-closed.
3. Reject any plan that omits a module with binder import-binding library-query potential or
   changes an active module's import-binding surface unless a stronger proof is supplied.
4. Reject any fallback acceptance where external actual callbacks differ from cold/stats
   (the historical 177 vs 163 condition). Do not weaken `checkerCallbacksConsistent`.
5. Reject any use of old-library preload or subsequence-only loaded-sequence proof
   (Experiments 0109/0111); libC canonicalizes semantic merge order, not physical load order.
6. Reject any performance or real-source-skip claim for declaration-only reuse. Vue `makeMap`
   is 124 real source files checked / 135 declaration files reused / 0 callbacks saved.

## Evidence hashes

- Final summary: `artifacts/night/vueProof/observations/run-r5/outputs/summary.json`,
  SHA-256 `8e6bb4ed11b550653d7434690f62cf938ab48bc2dfdd6abd1b470440812c52c2`.
- Evidence manifest (29 files: 19 input + 10 evidence),
  `artifacts/night/vueProof/observations/run-r5/outputs/evidence-manifest.json`, SHA-256
  `fb78e5be526a2e8850f59cf9c2d1d8514a2baccdcc1404525b56d76bae67f920`.
- Closure update: `closure-shadow.json` `950877b826e1411306d260849402c46f993885a3670a72c8ebb719cdf02e3994`;
  preflight `closure-shadow-preflight.json`
  `84d4e26e7d3346834190f78d20e753dd261647ff968a9c4de256ab3eaa6f6d73`.
- Binding closure update: `binding-closure.json`
  `dccbb266a84d2f837511128862699ada641560fdd6fe1e1a6acbf6f3c4b101b4`;
  preflight `binding-closure-preflight.json`
  `ff08385f146cc5fdf8d2143715d24f3bc3d87f5fd1fdb368219519060e1c3eab`.
- Ambient fixture update: `ambient-current.json`
  `4c0ccc7a261eaf11268bfa505d1d86eff8e2d7ae0b43a6a6cee83f65fd10fbcb`.

## Remaining boundaries

- No product/test source changed; this is a proof and independent probe record only.
- No full xUnit, AOT, LSP/Watch host gate, real Vue rerun, Go oracle run, or formal performance
  sample was performed. All prior evidence and rejected source remain untouched.
- The probe uses the existing internal selective-compile API as a bind-only diagnostic; it
  does not claim that API is a production preflight interface.
