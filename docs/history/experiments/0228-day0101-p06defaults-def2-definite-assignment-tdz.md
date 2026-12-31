# Experiment 0228: day0101 p06-defaults def2 definite-assignment TDZ follow-up

- Date: 2027-01-01 (Asia/Shanghai), night060 / p06-defaults / def2.
- Status: **Accepted final def2 revision migrated as the cumulative patch into `p06-anchor`.** The final source/test includes the 0227 draft and this captured-module `let` definite-assignment/TDZ correction; original evidence remains read-only. Targeted verification was rerun before the item commit, and the combined gate is Experiment 0231 (independent a3 evidence under `artifacts/night/a3/`). No push, release, tag, version change, deployment change, configuration change, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`,
  29,468,672 B, SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Frozen conformance execution used the shared read-only runner SHA-256
  `A31959A059EC3580FB6D5B524F099FB96EC9769D829D130D08DB40E817BB8A5F`.
  All new inputs, baselines, outputs, and logs are separated under
  `artifacts/night/def2/`; `artifacts/night/defaults/` remains unchanged. Independent a3 evidence is under `artifacts/night/a3/`.

## Confirmed review regression

Experiment 0227 classified an unexported, uninitialized module-local `let` as
never initialized only when `GetFlowAssignmentSites(symbol).Count == 0`. That
treated every assignment site, including arithmetic compound assignments and
increments, as clearing the never-initialized state. Pinned Go uses
`isSymbolAssignedDefinitely`, which sets `hasDefiniteAssignment` only for
`AssignmentKindDefinite` (`=` and logical/coalescing assignments); compound
assignments and prefix/postfix increments remain non-definite.

The smallest independent probe was:

```ts
export {};
let x: number;
// @ts-ignore
x += 1;
function f(a = x): void {
  void a;
}
f();
```

Fixed Go reports one TS2454 at `a = x` (`5,16`). The pre-fix candidate AOT
(Experiment 0227 `g1`, SHA-256
`8E017116AAD890610DC12AD6E7A5087EA30D27EBDE20A3E3F03697634705FAA4`)
returned exit 0 with no diagnostics. The bug affected both default-parameter
and ordinary captured-body reads, not only H38.

## Product change

- `IsNeverInitializedCapturedTopLevelVariable` now checks only definite
  assignment sites: `!GetFlowAssignmentSites(symbol).Any(IsDefiniteAssignmentSite)`.
- `IsDefiniteAssignmentSite` mirrors pinned
  `internal/checker/utilities.go` `getAssignmentTargetKind`. `=`,
  `&&=`, `||=`, and `??=` are definite; prefix/postfix increments and
  arithmetic/bitwise compound assignments are not. The C# assignment scanner
  records `for...in/of` targets with `EqualsToken`, matching Go's definite
  kind for those statements.
- The captured-variable comment now states that compound and increment targets
  do not clear the uninitialized state. The prior H08 contextual default
  initialization, H23/H24 optional indexed-access undefined removal, and H38
  deferred default-initializer flow changes are preserved.
- `DefaultParameterContextualAndCapturedFlowRegressionTests` gained ten
  permanent cases: four non-definite compound/increment operators in a default
  initializer, a captured function-body read after `+=`, four definite
  assignment operators (`=`, `||=`, `&&=`, `??=`), and `for...of`. The class now
  contains 16 cases.

## Independent probes

Inputs are under `artifacts/night/def2/inputs/probes/`, fixed-Go outputs under
`baselines/go-probes/`, pre-fix outputs under `outputs/g1-pre-probes/`, and
final outputs under `outputs/g2-probes/`.

| Probe | Fixed Go | g1 pre-fix | g2 final |
|---|---|---|---|
| `tdz-compound-default.ts` (`+=` default read) | TS2454 `5,16` | exit 0, missed | TS2454 `5,16` |
| `tdz-increment-default.ts` (`++` default read) | TS2454 `5,16` | exit 0, missed | TS2454 `5,16` |
| `tdz-compound-body.ts` (`return x`) | TS2454 `6,10` | exit 0, missed | TS2454 `6,10` |
| `tdz-simple-assign-positive.ts` (`=`) | exit 0 | exit 0 | exit 0 |
| `tdz-logical-assign-positive.ts` (`\|\|=`) | exit 0 | exit 0 | exit 0 |
| `tdz-forof-positive.ts` (`for (x of ...)`) | exit 0 | exit 0 | exit 0 |

The pre-fix mismatch set is exactly those three expected leaks; final `g2`
matches Go **6/6** exits and **6/6** LF-normalized stdouts. Re-running the seven
previous C2 probes with `g2` also matches Go **7/7** exits and **7/7**
LF-normalized stdouts (`outputs/audits/probes.json`, SHA-256
`8776B84A0655D57AFEEB566E2AC03C785D72F3229EA8B29F89648658AB5F124B`).

## Verification

- Offline single-node tests (`-m:1 -nr:false`, shared compilation disabled):
  new regression class **16/16 passed**; default/captured/top-level neighborhood
  **42/42 passed**; wider targeted Captured/DefiniteAssignment/TopLevel/
  DefaultParameter filter **125/125 passed**. No full xUnit run was made.
- Final Native AOT `runs/g2/publish/win-x64-aot-g2/tscs.exe`: 19,962,880 B,
  SHA-256 `54F08731969BB943E6D45DAE41A5D14200F1DB24C3FBC0CD5EFCC62E5C44C002`,
  reporting `Version 0.5.0`.
- TypeNeg: **49/60** strict Go diagnostic-key matches, **60/60** candidate
  diagnostics identical to day11, 0 added, 0 removed, no skips
  (`runs/g2/type-neg/summary.json`, SHA-256
  `F2C700D4614F1A73580DFB542651F8BD4BA7725CC738BFE40874B27BC14BF9FB`).
- Blind105: **74 pass / 15 fail / 16 skip**; raw stdout exact **81/89**
  executed non-skip cases (8 mismatches, 16 double-missing skips excluded,
  0 one-sided missing); all **105/105** candidate per-case projections
  identical to day11, 0 added/removed (`runs/g2/audits/blind105.json`, SHA-256
  `CA642E8518F123127D8203B94AB752D2061A225301D90DFE3BD56D5C46E7D2B4`).
- Official949: **754 pass / 65 fail / 130 skip**; raw stdout exact **819/819**
  executed non-skip cases (0 mismatches, 130 double-missing skips excluded,
  0 one-sided missing); all **949/949** candidate per-case projections
  identical to day11 (`runs/g2/audits/official949-diagnostics.json`, SHA-256
  `49500BE8E810471589F5F085E5382DCCC9FE03FFB5000C3152215DF3A3E42235`).
- R6 default check and emit: Vue **33**, Hono **35**, routing-controllers **0**,
  ts-essentials **0**; check and emit stdout match per project. Strict
  block-level diff against day11 removes only the same four target diagnostic
  blocks in check and emit (H08 TS2322 `ssg.ts(319,3)` with two output lines;
  H23 TS18048 `secure-headers.ts(333,10)`; H24 TS18048
  `secure-headers.ts(337,10)`; H38 TS2454 `mime.ts(8,35)`), with zero added
  blocks and zero changes in all other project/variant rows
  (`runs/g2/audits/defaults-round.json`, SHA-256
  `0D8E18DADD89EDCDF1A8B5BE70276E94477ED2675CCEB642121B850849388A59`).
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS +
  **461** maps), 0 missing, 0 extra, 0 changed from day11, 0 regressions
  (`runs/g2/audits/r6-artifacts.json`, SHA-256
  `494A374554E71DC62AD13D5E49014A4E0AC2F7827B49704A8332815FFFF89B54`).

## Rejected/superseded wording and remaining boundaries

- The Experiment 0227 rule "any assignment site clears never-initialized" is
  rejected and superseded by the definite-assignment rule above. Its artifacts,
  scripts, and experiment record were retained unchanged.
- Because commits are prohibited, frozen blind105/official949 runs invoked the
  pinned conformance runner directly with the frozen manifests/lock/oracle,
  candidate, 15 s per-case timeout, and runner, bypassing only the
  clean-worktree wrapper precondition.
- Hono retains **35** residual diagnostics from the unchanged non-C2 clusters
  (Vue remains 33). No other candidate was introduced, and no residual was
  suppressed, waived, or hard-coded. No performance claim is made.
