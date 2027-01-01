# Experiment 0328: day0101 j03-robust parserFinal modifier-error short-circuit
> Integration provenance (2027-01-01): migrated from `j03-robust` uncommitted final change; originally Experiment 0264 on that branch, renumbered to 0328. Combined integration is Experiment 0329.


- Date: 2027-01-01 (Asia/Shanghai), `holiday/j03-robust` parserFinal audit repair.
- Status: **Accepted audit-confirmed regression fix; Experiment 0263 and all prior
  evidence preserved.** Base HEAD `8063c53`; changes remain uncommitted in this
  worktree. Product files are `src/TypeScriptCS.Core/Syntax/Parser.cs`,
  `src/TypeScriptCS.Core/Semantic/Checker.Classes.cs`, and
  `src/TypeScriptCS.Core/Semantic/Checker.cs`; permanent regression cases remain in
  `tests/TypeScriptCS.Tests/ParserVariableDeclarationRecoveryRegressionTests.cs`.
- Provenance: fixed `typescript-go` HEAD
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; fixed oracle SHA-256
  `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`; frozen
  0.6.0 AOT `rc6-g2` SHA-256
  `FE7002D0753E420C0352D0E35FDBF5352FBE8266670B66062D3D74FB0431DC02`;
  pre-fix managed DLL SHA-256
  `52CFBF0545D6FCA28BE63670584561D15ACA8F95B7260A465B38761108BC2316`; final
  managed apphost `tscs.exe` SHA-256
  `F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0` and
  `tscs.dll` SHA-256
  `34BD17CC80D5ECD5C59C70A2FEFD10A6426380B81A2778220266C1A0DDC8D0A8`.
  Full hash bindings are in `artifacts/jan/parserFinal/bindings.json`. No commit,
  push, tag, release, version change, AOT build, full correctness gate, performance
  sample, network access, configuration change, or old-evidence deletion occurred.

## Audit reproduction and accepted fix

- Actual Go-first runs before editing source confirmed the audit counterexample:

| Source | Frozen 0.6.0 | Pre-fix candidate | Fixed Go / final candidate |
| --- | --- | --- | --- |
| `declare module "p" { declare const; }` | `TS1038@1:22` | `TS1038@1:22` + `TS1123@1:35` | `TS1038@1:22` |
| `declare namespace N { export declare const; }` | `TS1038@1:30` | `TS1038@1:30` + `TS1123@1:43` | `TS1038@1:30` |
| `readonly const;` | `TS1024@1:1` | `TS1024@1:1` + `TS1123@1:15` | `TS1024@1:1` |
| `function f() { declare const; }` | `TS1184@1:16` | `TS1184@1:16` + `TS1123@1:29` | `TS1184@1:16` |
| `@dec const;` | `TS1206@1:1` | `TS1206@1:1` + `TS1123@1:11` | `TS1206@1:1` |

- Root cause: pinned Go `checkVariableStatement` runs
  `!c.checkGrammarModifiers(node) && !c.checkGrammarVariableDeclarationList(...)`.
  Parsed modifier-list and decorator errors are checker-side grammar gates, so an
  existing modifier/decorator error suppresses list-level `TS1123`. Experiment 0263
  added the general `TS1123` report without that short-circuit.
- Accepted minimal fix: `Parser.ValidateDeclarationModifiers` now returns whether
  it reported a grammar error (also recording context errors from
  `ReportModuleElementContextErrorIfNeeded`) in a weak statement table queried by
  `Parser.HasModifierGrammarError`. `Checker.Classes` computes a per-variable-statement
  modifier error from combined declare/async errors, ambient-module `TS1038`,
  decorators, and the parser flag, then passes `reportEmptyDeclarationList: false`
  only for that statement. Declaration-level grammar and trailing-comma paths stay
  in place; sibling statements and plain empty lists keep `TS1123`.
- Provenance comments cite pinned `checkVariableStatement` and the parser/checker
  modifier split. No broad modifier-diagnostic rewrite was attempted.

## Variant matrix and evidence

- `artifacts/jan/parserFinal/variant_probe.py` (SHA-256
  `55720476d0156a451963895e24f379d81346abef82827ab4070721ce9a4331e2`) uses the
  existing bounded Windows Job runner: 2 GiB Job/process memory cap, 15 s wall
  timeout, 1 MiB stdout/stderr capture cap. Fixed Go ran first, then frozen rc6,
  pre-fix managed, and final managed candidate. Inputs, baselines, candidates and
  comparisons are separate under `artifacts/jan/parserFinal/`.
- `variants` has 65 cases and `extra` has 27 cases. Coverage includes the audit
  reproduction, `const/var/let/using/await using` empty lists, ambient/non-ambient
  modules/namespaces/global blocks/`.d.ts`, modifier order and duplicates, combined
  declare/async, decorators before/after `export` and before `declare`, illegal
  modifiers (`readonly/public/private/protected/static/abstract/accessor`),
  context errors, valid positive controls, module/namespace aliases, dotted
  namespaces, legacy `module`, and source display names `alpha.ts`,
  `sub/beta.ts`, `alias.ts`, `pkg.ts`, and `case.d.ts`.
- All **1,028 bounded tool runs** across `variants` (4 labels x 65), `extra`
  (4 x 27), `old120` (3 x 120), and `new100` (3 x 100) executed with **0**
  timeouts, **0** capture-limit hits, **0** truncated streams, and **0** abnormal
  exit codes. Final candidate result JSONs bind DLL hash `34bd17cc...d8d0a8`;
  pre-fix JSONs bind `52cfbf05...8bc2316`.

| Matrix cohort | Cases | Frozen rc6 exact | Pre-fix exact | Final exact | Final vs frozen regressions |
| --- | ---: | ---: | ---: | ---: | ---: |
| variants | 65 | 39 | 16 | 51 | 0 |
| extra | 27 | 20 | 6 | 22 | 0 |
| combined variants | 92 | 59 | 22 | **73** | **0** |

- The pre-fix build had **61** erroneous extra `TS1123` cases versus Go; the final
  build has **0**. All 59 frozen-exact matrix cases remain exact, with 14 newly exact
  improvements and 51 pre-fix matches becoming exact. Display-name cases
  (`alpha.ts`, `sub/beta.ts`, `alias.ts`, `pkg.ts`) and valid positive controls are
  all exact after the fix.
- Target replay after the fix under `artifacts/jan/parserFinal/`:

| Target | Cases | Frozen rc6 diag/LF exact | Final diag/LF exact | Improvements | Regressions |
| --- | ---: | ---: | ---: | ---: | ---: |
| old120 | 120 | 55 | **119** | 64 | **0** |
| new100 | 100 | 33 | **100** | 67 | **0** |

- Final target outcomes are identical per case to Experiment 0263's `cand-fix2`
  outcomes on all 220 cases. Raw byte stdout exact counts remain `18/120` and
  `9/100` because the Windows managed CLI emits CRLF while fixed Go emits LF;
  LF-normalized stdout exact counts are `119/120` and `100/100`, matching parsed
  diagnostics plus exit. `top-const-bind` remains the sole old120 mismatch
  (pre-existing missing `TS7005`).
- Permanent tests and TRX: offline Release build completed with 0 warnings/errors;
  the targeted parser/ambient/grammar/let cohort passed **99/99**, 0 failed,
  0 skipped. TRX is
  `artifacts/jan/parserFinal/test-results/parser-recovery-fixed.trx` (SHA-256
  `5ec9b3b4040665e1a41aaccd718584b9e9deabde66fa977b301ab55b4ba20229`),
  containing the 8 new permanent audit/variant cases added to the prior 20.
- Comparison SHA-256 values (also in `bindings.json`):
  `variants/fixed-vs-go` `3f61f0e0e520d18cc492bdb6ecf89c66c1275d9a736f43d326cc7182915ac9a9`;
  `extra/fixed-vs-go` `e7420a40723c18b01870361b7fe37a888ba096b782e5c78d0302ffc181dcceeb`;
  `old120/fixed-vs-go` `e3b4a0c63bce1e7e59e89c06975dc284514b483881d6fdb98478791fed4faa63`;
  `new100/fixed-vs-go` `4eb48092a226f33b9d8d0efe389b310c1dacb70021ebeebd94ca305f3f95af2f`.

## Remaining risks (pre-existing matrix mismatches)

All 19 remaining variant mismatches are already non-exact in frozen rc6; none is a
new `TS1123` over-report:

- `global-declare-const` (missing `TS2669`);
  `extra-global-export-declare-const` (missing `TS2669`).
- Modifier error ordering/selection: `module-declare-async-const` and
  `module-export-declare-async-const` (Go `TS1038` vs `TS1040`);
  `module-async-declare-const` (`TS1040` column differs);
  `module-declare-export-const` (extra `TS1029`); `module-double-declare-const`
  (extra `TS1030`); `module-declare-readonly-const` and
  `module-export-declare-readonly-const` (extra `TS1024`);
  `module-readonly-declare-const` and `extra-module-declare-const-order-reverse`
  (extra `TS1038`); `top-readonly-declare-async-const` (extra `TS1040`).
- Decorator/modifier first-error selection: `module-decorated-declare-const`,
  `extra-module-decorator-export-declare-const`, and
  `extra-module-export-decorator-declare-const` (Go `TS1206` vs candidate `TS1038`).
- Alias/module-resolution residuals: `alias-import-module-declare-const` (missing
  `TS2664/TS1202/TS2307`; candidate/Go both report `TS1038`) and
  `alias-export-module-declare-const` (missing `TS2664`).
- Legacy/using residuals: `legacy-module-nonambient-declare-const` (final now has
  correct `TS1123` but still lacks `TS1540`); `extra-module-declare-using` (Go has
  `TS1036 + two `TS2304`; candidate has `TS1036` only).

## Rejected experiments and boundaries

- **Rejected: fix only ambient `TS1038`.** The matrix disproved that narrow guess:
  nonblocking parser modifier/context/duplicate errors and decorators produced 61
  erroneous `TS1123` cases; gating by the parser error record plus decorators/checker
  flags is required.
- **Rejected: skip the whole `CheckVariableDeclarationListGrammar` call.** That
  would drop declaration-level and trailing-comma behavior outside the Go
  `checkGrammarVariableDeclarationList` short-circuit; only empty-list reporting is
  gated.
- **Rejected: repair the 19 pre-existing modifier/decorator/alias/using residuals in
  this task.** They existed in frozen 0.6.0, are outside the confirmed new `TS1123`
  regression, and broadening would be an unbounded modifier-diagnostic rewrite.
- No full `blind105`/`official949` gate, TypeNeg/Vue/Hono/1,104-byte replay, AOT
  build, or performance sample was run; the user-supplied frozen metrics are not
  claimed as rerun. No performance claim is made.
