# Experiment 0227: day0101 p06-defaults C2 default-parameter typing and initialization

- Date: 2027-01-01 (Asia/Shanghai), night060 / p06-defaults.
- Status: **Accepted draft revision migrated as part of the cumulative def2 patch into `p06-anchor`.** Its captured-module `let` rule was superseded by Experiment 0228; both records and the cumulative source/test patch were applied together, targeted verification was rerun before the item commit, and the combined gate is Experiment 0231 (independent a3 evidence under `artifacts/night/a3/`). No push, release, tag, version change, deployment change, configuration change, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`,
  29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Frozen conformance execution used the shared read-only runner SHA-256
  `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`.
  Inputs, fixed-Go baselines, candidate outputs, logs, and comparisons are
  separated in the original sibling under `artifacts/night/defaults/`; independent a3 evidence is under `artifacts/night/a3/`.

## Scope and diagnostic clusters

The frozen Hono inventory in
`docs/history/experiments/0218-day1231-p06vue-string-union-plus.md`
assigns H08, H23, H24, and H38 to C2. The four diagnostics split into three
separate mechanisms rather than one suppression rule:

| ID | Frozen diagnostic | Mechanism |
|---|---|---|
| H08 | `helper/ssg/ssg.ts:319` TS2322 | Default initializer needs the declared parameter type as contextual type |
| H23 | `middleware/secure-headers/secure-headers.ts:333` TS18048 | Optional indexed-access parameter type must be materialized before undefined removal |
| H24 | `middleware/secure-headers/secure-headers.ts:337` TS18048 | Same optional indexed-access undefined-removal path as H23 |
| H38 | `utils/mime.ts:8` TS2454 | Non-IIFE parameter initializer is a deferred function control-flow container |

## Product change

- **H08 contextual initialization.** `Checker.CheckParameterInitializerExpression`
  now accepts an optional contextual type and checks an explicitly annotated
  default initializer with that annotation propagated and contextual mismatch
  reporting disabled; the existing `CheckParameterInitializerAssignable` pass
  still reports the single parameter-level TS2322. This mirrors pinned
  `internal/checker/checker.go` `getContextualTypeForVariableLikeDeclaration`
  and lets `new Set()` in a `Set<string>` default infer `Set<string>` rather
  than `Set<unknown>`. Wrong explicit generics still report TS2322.
- **H23/H24 undefined removal.** `ResolveFunctionBodyParameterType` now
  materializes the declared and initializer types before
  `ContainsUndefinedInUnion`. An indexed optional property such as
  `SecureHeadersOptions["reportingEndpoints"]` therefore resolves to its
  `T[] | undefined` union before the Go `removeOptionalityFromDeclaredType`
  decision. Initializers that can be `undefined` (literal, nullable variable,
  or asserted union) retain the undefined member and still report TS18048.
- **H38 deferred default-initializer flow.** A new
  `_deferredParameterInitializerDepth` marks parameter initializers of
  non-IIFE arrows, functions, and methods as deferred function control-flow
  containers. `IsBlockScopedUsedBeforeDeclaration` treats later outer
  declarations as deferred, while `IsBenignUnassigned` suppresses captured
  outer bindings unless Go's `isMutableLocalVariableDeclaration` rules classify
  them as an unexported, uninitialized module-local `let` without an assignment.
  Direct top-level reads before a later `const` still report TS2448 and TS2454,
  and captured unassigned module `let` bindings still report TS2454.
- `DefaultParameterContextualAndCapturedFlowRegressionTests` adds six
  permanent positive/negative tests: contextual initialization and wrong
  explicit generic, indexed optional default with nullable negative controls,
  and later module `const` defaults with the direct top-level TS2448+TS2454
  negative control. No library, version, configuration, or existing test
  expectation was changed.

## Independent fixed-Go probes and candidate baseline

Seven probes were written before the source edit under
`artifacts/night/defaults/inputs/probes/`; fixed-Go outputs are under
`baselines/go-probes/`, pre-fix AOT outputs under `outputs/g0-probes/`, and
final AOT outputs under `outputs/g1-probes/`.

| Probe | Fixed Go | g0 candidate | g1 candidate |
|---|---|---|---|
| `c2-contextual-positive.ts` | exit 0 | TS2322 `Set<unknown>` | exit 0 |
| `c2-contextual-negative.ts` | TS2322 `Set<number>` | exact Go stdout | exact Go stdout |
| `c2-undefined-positive.ts` | exit 0 | TS18048 | exit 0 |
| `c2-undefined-negative.ts` | 3 x TS18048 | exact Go stdout | exact Go stdout |
| `c2-later-const-positive.ts` | exit 0 | TS2454 + TS2448 + TS2454 | exit 0 |
| `c2-later-const-negative.ts` | TS2448 + TS2454 | exact Go stdout | exact Go stdout |
| `c2-captured-let-negative.ts` (exploratory) | exit 0 | TS2454 | exit 0 |

Final `g1` matches Go on **7/7** exit codes and **7/7** LF-normalized stdouts;
the three diagnosed stdout streams retain the known Go LF versus candidate
CRLF raw-byte difference, and the four empty streams are raw identical.

Two additional contextual-negative controls were run under `inputs/controls/`.
`set-wrong-argument.ts` (`Set<string> = new Set([1])`) matches Go diagnostic
content and exit code after LF normalization and is unchanged from `g0` to
`g1`. `object-literal-wrong-property.ts` keeps a pre-existing candidate
location/message difference (candidate reports the whole-object TS2322 at the
parameter, Go reports the property TS2322 at the literal); its `g0` and `g1`
stdout bytes are identical, so this round introduced no new error. Baselines
and outputs are under `baselines/go-controls/`, `outputs/g0-controls/`, and
`outputs/g1-controls/`.

The last probe name was an initial hypothesis rejected by the oracle: an
exported module `let` is not a mutable local under pinned Go's
`isMutableLocalVariableDeclaration`, so Go returns exit 0. The input and both
baselines were retained unchanged; the final flow rule aligns the candidate
with that observed Go behavior instead of preserving the pre-fix TS2454.

## Verification

- Offline single-node tests (`-m:1 -nr:false`, shared compilation disabled):
  new class **6/6 passed**, 0 failed, 0 skipped; targeted default/captured/top-level
  neighborhood **32/32 passed** (`outputs/tests-g1/targeted-2.log` and
  `targeted-neighborhood.log`). The initial pre-fix log
  `runs/g0/test-red/test.log` recorded 4 failures: the three target-positive
  paths plus one test assertion that expected a single-line message while the
  already-correct negative diagnostic had Go's two-line elaboration. The test
  assertion was updated to check both lines before the source edit; the old
  log was retained unchanged.
- Pre-fix Native AOT `runs/g0/publish/win-x64-aot-g0/tscs.exe`: 19,961,856 B,
  SHA-256 `0A628463D92DE8935B7E6753210B8CACF37F4C0854E5955520B07300479D4271`.
- Final Native AOT `runs/g1/publish/win-x64-aot-g1/tscs.exe`: 19,962,368 B,
  SHA-256 `8E017116AAD890610DC12AD6E7A5087EA30D27EBDE20A3E3F03697634705FAA4`,
  reporting `Version 0.5.0`.
- TypeNeg: **49/60** strict Go diagnostic-key matches, **60/60** candidate
  diagnostics identical to day11, 0 added, 0 removed, no skips
  (`runs/g1/type-neg/summary.json`).
- Blind105: **74 pass / 15 fail / 16 skip**; raw stdout exact **81/89**
  executed non-skip cases (8 mismatches, 16 double-missing skips excluded,
  0 one-sided missing); all **105/105** candidate per-case projections
  identical to day11, with 0 added/removed cases (`runs/g1/audits/blind105.json`).
- Official949: **754 pass / 65 fail / 130 skip**; raw stdout exact **819/819**
  executed non-skip cases (0 mismatches, 130 double-missing skips excluded,
  0 one-sided missing); all **949/949** candidate per-case projections
  identical to day11 (`runs/g1/audits/official949-diagnostics.json`).
- R6 default check and emit completed without timeout: Vue **33**, Hono
  **39 -> 35**, routing-controllers **0**, ts-essentials **0**. Check and emit
  stdout match per project. Strict block-level comparison against day11
  confirms check and emit each remove exactly four diagnostic blocks and add
  zero blocks: H08 TS2322 `ssg.ts(319,3)` (header plus one elaboration line),
  H23 TS18048 `secure-headers.ts(333,10)`, H24 TS18048
  `secure-headers.ts(337,10)`, and H38 TS2454 `mime.ts(8,35)`. Every other
  project/variant has 0 removed and 0 added blocks
  (`runs/g1/audits/defaults-round-v2.json`).
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS +
  **461** maps), 0 missing, 0 extra, 0 changed from day11, 0 regressions
  (`runs/g1/audits/r6-artifacts.json`).

## Rejected or superseded tooling stages and remaining boundaries

- The first `audit-defaults-round.ps1` invocation wrote
  `runs/g1/audits/defaults-round.json` and then failed while printing because it
  read `artifactTotal` at the wrong JSON nesting level. The bug was fixed and
  the authoritative report is `defaults-round-v2.json`; the first report was
  retained unchanged.
- A local exploratory conformance-runner build produced SHA-256
  `D2D719BE50765FB31A43D66E2C05C852C26011FEF2D738A0C22D9B38DB9ACC13` and was
  not used. All frozen gates used the shared read-only runner with the pinned
  SHA `A31959A0...7BB8A5F`; the local build log remains under
  `runs/g1/runner-build/`.
- Because commits are prohibited, frozen blind105/official949 runs invoked the
  pinned conformance runner directly with the same manifests, lock, oracle,
  candidate, 15 s per-case timeout, and runner, bypassing only the
  clean-worktree wrapper precondition. TypeNeg and R6 used the copied fixed
  runners against read-only shared inputs.
- Hono retains **35** residual diagnostics from the unchanged non-C2 clusters
  (Vue remains 33). No other candidate was brought into this workspace; no
  residual was suppressed, waived, or hard-coded. No full xUnit suite or
  performance claim was made.
