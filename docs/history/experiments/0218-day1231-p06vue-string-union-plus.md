# Experiment 0218: day1231 p06-vue string-like union result for `+`

- Date: 2026-12-31 (Asia/Shanghai), day1231 / p06-vue.
- Status: **Accepted candidate migrated into `p06-anchor`.** The exact Checker and test change
  was migrated from read-only `p06-vue`, renumbered from conflicting sibling 0212; targeted
  verification was rerun before the item commit and the combined five-removal Vue gate is
  Experiment 0222. Rejected prototypes remain preserved below; no push, release, tag, version
  change, deployment change, configuration change, or performance claim was made.
- Provenance: pinned `typescript-go` commit
  `89d5d5b2849a0db0957065889ca58536fa6d2e4a`; shared fixed `tsgo.exe`, 29,468,672 B,
  SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`.
  Original sibling inputs, fixed-Go baselines, candidate output, logs, and comparisons are
  separated under `artifacts/night/vue/`; independent a2 evidence is under
  `artifacts/night/a2/` (Experiment 0222).

## Product change

- `Checker.CheckNonLogicalBinaryWithLeft` now computes the strict StringLike status of both
  `+` operands once and reuses it for the BigInt/`+` validation and the result type, matching
  pinned `internal/checker/checker.go` `checkBinaryLikeExpression`.
- This recognizes a union consisting only of template-literal and string-literal members as
  StringLike, so `PatchFlags.TEXT + (__DEV__ ? \`...\` : \`\`)` has type `string`. A mixed
  `number | template-literal` union remains invalid for `+`, and numeric-only arithmetic remains
  `number`; neither error is masked.
- `StringLikeUnionPlusRegressionTests` adds three permanent tests: a positive test for numeric
  enum/template-union plus, a negative test preserving both argument-direction TS2345 diagnostics
  and the mixed-union TS2365 diagnostic, and a nullable-string control preserving only TS18048.
- No version number, bundled library, upstream checkout, or test expectation was changed.

## Rejected intermediate stage

- The first prototype (`runs/g1`, AOT SHA-256
  `3240D3341776DE26BF4AE1950750FA0EDDD163AFFC37A24F668501DCB4CA0D41`, 19,961,344 B) called
  strict StringLike recursively in the non-null check, BigInt check, and result switch. It is
  retained unchanged as a rejected prototype because it repeated work on every `+`; timing
  observations on the busy host were noisy and are not performance evidence.
- The second prototype (`runs/g2`, AOT SHA-256
  `3BD2306FE91FF2EB6FDF5D9E19E60E0DD9730A112CBFB266E53412DF841F4C4F`, 19,961,856 B) cached
  the two strict StringLike results before non-null handling. It fixed the target but exposed an
  extra TS2365 after TS18048 for `string | undefined` plus `1`; it is retained unchanged as a
  rejected prototype and guarded by the nullable negative control.
- Final accepted `runs/g3` AOT: **19,961,856 B**, SHA-256
  `2DF877246FA46806FBC7AB122CD7DA7D7368B3475AD692581E5DA2235FBC75E9`, reporting
  `Version 0.5.0`. It computes strict StringLike once after non-null handling, matching pinned
  `checkBinaryLikeExpression`.

## Frozen Vue33/Hono39 cluster inventory

The inventory parses the 33 Vue and 39 Hono top-level diagnostic records from the frozen day11
`r6-check-default` stdout (continuation lines excluded). Every record is assigned once below;
counts sum to 72. Cluster sizes are diagnostic yield, not an estimate of implementation effort.

| Code | Cluster | Count | Risk-adjusted priority | Evidence / boundary |
|---|---|---:|---:|---|
| C1 | String-like union result of `+` | 3 | implemented | Fixed; V04,V07,V10; probe exact vs Go |
| C2 | Default-parameter typing and initialization | 4 | 3 | H08,H23,H24,H38; three mechanisms: contextual init, undefined removal, later-const flow |
| C3 | CFG narrowing of element access and aliased property guards | 13 | 15 | Largest raw yield; many syntax shapes in core flow analysis, high regression surface |
| C4 | Type-guard union/callable retention | 3 | 5 | V14,V20,V22; union/intersection narrowing details |
| C5 | Collection constructor inference and unique-symbol widening | 3 | 2 | V05,V11,H26; unique-symbol array widening plus iterable Set overload |
| C6 | Object-literal method/accessor contextual typing | 4 | 9 | V16-V19; contextual signatures through large factory objects |
| C7 | Generic/overload callable assignability | 5 | 14 | H02,H03,H04,H36,H37; variance, rest tuples, union algorithm arguments |
| C8 | TS2352 cast overlap for branded/tuple/array shapes | 5 | 11 | V15,H09,H13,H19,H25; type-overlap relation |
| C9 | `for...in` target assignability | 2 | 4 | V01,V02; one reversed relation and downstream assignment flow |
| C10 | Function declaration expando properties | 2 | 7 | V23,V24; `.options` properties assigned on the function object |
| C11 | Proxy/mapped conditional assignment | 2 | 12 | V25,V26; `ComponentPublicInstance` conditional/mapped result |
| C12 | Circular generic default false positive | 2 | 8 | V28,V29; lazy mapped/conditional default cycle |
| C13 | Object/union property access and generic spread | 4 | 10 | V27,V30,V31,H11; union-map method and spread/index properties |
| C14 | Router self-constraint and protected subclass access | 3 | 6 | H27,H28,H29; `Router<T>` identity constraint plus protected call |
| C15 | `Function.call` generic contextual callback | 2 | 13 | H20,H34; callback parameter contextual typing |
| C16 | Isolated structural/generic/literal residuals | 15 | 16 | V13,V21,V33,H01,H07,H14,H18,H21,H22,H30,H31,H32,H33,H35,H39 |

Risk-adjusted priority of the other clusters (excluding implemented C1):

1. **C5** (3): two confirmed constructor/widening probes, localized inference surface.
2. **C2** (4): useful Hono yield, but combines three distinct default-parameter paths.
3. **C9** (2): smallest localized semantic defect; probe gives Go 0 errors vs candidate TS2405+2×TS2454.
4. **C4** (3): clear callable retention target; needs careful union/intersection narrowing.
5. **C14** (3): generic self-constraint and protected access can be tested in isolation.
6. **C10** (2): expando-property resolution is localized to function symbols.
7. **C12** (2): cycle detection needs lazy mapped/conditional defaults, moderate risk.
8. **C6** (4): contextual typing yield is good, but factory overloads are complex.
9. **C13** (4): union property/index-signature access plus spread collection.
10. **C8** (5): cast-overlap yield is good, but several branded/tuple/array paths are distinct.
11. **C11** (2): conditional/mapped instance assignment is lower-confidence to constrain.
12. **C15** (2): generic `call` inference needs callback context propagation.
13. **C7** (5): broad callable assignability; generic/variance changes risk unrelated gates.
14. **C3** (13): highest raw count, but one implementation would span element accesses, optional
    chains, aliases, tuple indices, logical assignment, and discriminated unions; not controllable
    as one low-regression change in this round.
15. **C16** (15): fifteen independent one-diagnostic residuals; no shared controllable cause.

## Per-diagnostic assignment

### Vue (33)

| ID | Frozen diagnostic | Cluster |
|---|---|---|
| V01 | `parser.ts:1044` TS2405 | C9 |
| V02 | `parser.ts:1045` TS2454 | C9 |
| V03 | `cacheStatic.ts:58` TS2322 | C3 |
| V04 | `cacheStatic.ts:122` TS2345 | C1 |
| V05 | `cacheStatic.ts:410` TS2345 | C5 |
| V06 | `transformElement.ts:818` TS2339 | C3 |
| V07 | `transformText.ts:102` TS2345 | C1 |
| V08 | `vFor.ts:89` TS18048 | C3 |
| V09 | `vFor.ts:89` TS2339 | C3 |
| V10 | `vSlot.ts:362` TS2345 | C1 |
| V11 | `utils.ts:381` TS2345 | C5 |
| V12 | `utils.ts:601` TS2322 | C3 |
| V13 | `ref.ts:367` TS2345 | C16 |
| V14 | `ref.ts:508` TS2345 | C4 |
| V15 | `apiAsyncComponent.ts:119` TS2352 | C8 |
| V16 | `apiAsyncComponent.ts:124` TS7006 (`el`) | C6 |
| V17 | `apiAsyncComponent.ts:124` TS7006 (`instance`) | C6 |
| V18 | `apiAsyncComponent.ts:124` TS7006 (`hydrate`) | C6 |
| V19 | `apiCreateApp.ts:287` TS7006 | C6 |
| V20 | `apiCreateApp.ts:303` TS2349 | C4 |
| V21 | `apiCreateApp.ts:391` TS2345 | C16 |
| V22 | `compat/global.ts:188` TS2349 | C4 |
| V23 | `compat/global.ts:238` TS2339 | C10 |
| V24 | `compat/global.ts:242` TS2339 | C10 |
| V25 | `component.ts:866` TS2322 | C11 |
| V26 | `component.ts:997` TS2322 | C11 |
| V27 | `componentEmits.ts:276` TS2345 | C13 |
| V28 | `componentPublicInstance.ts:237` TS2716 | C12 |
| V29 | `componentPublicInstance.ts:300` TS2716 | C12 |
| V30 | `componentRenderUtils.ts:225` TS2339 (`class`) | C13 |
| V31 | `componentRenderUtils.ts:225` TS2339 (`style`) | C13 |
| V32 | `directives.ts:170` TS2322 | C3 |
| V33 | `shared/general.ts:6` TS2322 | C16 |

### Hono (39)

| ID | Frozen diagnostic | Cluster |
|---|---|---|
| H01 | `client/types.ts:28` TS2339 | C16 |
| H02 | `context.ts:750` TS2322 | C7 |
| H03 | `context.ts:770` TS2322 | C7 |
| H04 | `helper/handler/compose-handlers.ts:63` TS2322 | C7 |
| H05 | `helper/route/index.ts:131` TS2769 | C3 |
| H06 | `helper/route/index.ts:131` TS18048 | C3 |
| H07 | `helper/ssg/ssg.ts:235` TS2322 | C16 |
| H08 | `helper/ssg/ssg.ts:319` TS2322 | C2 |
| H09 | `helper/websocket/index.ts:124` TS2352 | C8 |
| H10 | `helper/websocket/index.ts:132` TS2349 | C3 |
| H11 | `jsx/base.ts:396` TS2339 | C13 |
| H12 | `jsx/base.ts:473` TS2345 | C3 |
| H13 | `jsx/components.ts:32` TS2352 | C8 |
| H14 | `jsx/components.ts:121` TS2345 | C16 |
| H15 | `jsx/dom/render.ts:406` TS18048 | C3 |
| H16 | `jsx/dom/render.ts:662` TS2532 | C3 |
| H17 | `jsx/dom/render.ts:933` TS2349 | C3 |
| H18 | `jsx/intrinsic-element/components.ts:89` TS7005 | C16 |
| H19 | `jsx/signal/index.ts:62` TS2352 | C8 |
| H20 | `middleware/etag/digest.ts:93` TS7006 | C15 |
| H21 | `middleware/jsx-renderer/index.ts:122` TS2698 | C16 |
| H22 | `middleware/secure-headers/secure-headers.ts:95` TS2740 | C16 |
| H23 | `middleware/secure-headers/secure-headers.ts:333` TS18048 | C2 |
| H24 | `middleware/secure-headers/secure-headers.ts:337` TS18048 | C2 |
| H25 | `router/linear-router/router.ts:102` TS2352 | C8 |
| H26 | `router/reg-exp-router/node.ts:15` TS2769 | C5 |
| H27 | `router/reg-exp-router/prepared-router.ts:92` TS2344 | C14 |
| H28 | `router/reg-exp-router/prepared-router.ts:100` TS2445 | C14 |
| H29 | `router/reg-exp-router/router.ts:92` TS2344 | C14 |
| H30 | `router/reg-exp-router/router.ts:116` TS2322 | C16 |
| H31 | `router/reg-exp-router/trie.ts:57` TS2345 | C16 |
| H32 | `router/trie-router/node.ts:77` TS2322 | C16 |
| H33 | `utils/body.ts:250` TS2358 | C16 |
| H34 | `utils/crypto.ts:53` TS7006 | C15 |
| H35 | `utils/ipaddr.ts:116` TS2322 | C16 |
| H36 | `utils/jwt/jws.ts:35` TS2345 | C7 |
| H37 | `utils/jwt/jws.ts:46` TS2345 | C7 |
| H38 | `utils/mime.ts:8` TS2454 | C2 |
| H39 | `utils/stream.ts:35` TS2769 | C16 |

## Verification

- Targeted offline single-node tests (`-m:1 -nr:false`, shared compilation disabled): new
  regression class **3/3**, operator-related filter **14/14**, Vue-family filter **44/44**.
  No full xUnit suite was run.
- Fixed-Go vs final-AOT probe `string-plus.ts`: exit **2/2**, raw LF-normalized stdout exact,
  **3/3** diagnostics. `array-plus-control.ts`: exit **2/2**, raw stdout exact, **2/2**
  diagnostics. `nullable-plus.ts`: exit **2/2**, raw stdout exact, only the single TS18048
  diagnostic (no extra TS2365). Staging probes for C5/C9/C2 retain their observed divergences.
- Stripped-directive Vue input: Go **7** diagnostics, final candidate **37** (down from 40);
  **7/7** Go location/code matches, **6/7** exact blocks (known `useModel.ts` `Ref` wording),
  all **3** target diagnostics removed, **30** pre-existing residual extras retained explicitly.
- TypeNeg: **49/60** strict Go diagnostic-key matches, **60/60** candidate diagnostics identical
  to day11; raw LF-normalized stdout exact **35/60** (gate metric is diagnostic keys, not raw
  stdout). No skips.
- blind105: **74 pass / 15 fail / 16 skip**; raw stdout exact **81/89** executed non-skip cases
  (8 mismatches, 16 double-missing skips excluded, 0 one-sided missing); all **105** per-case
  projections identical to day11.
- official949: **754 pass / 65 fail / 130 skip**; raw stdout exact **819/819** executed non-skip
  cases (0 mismatches, 130 double-missing skips excluded, 0 one-sided missing); all **949**
  candidate projections identical to day11.
- R6 default check and emit: Vue **33→30**, Hono **39**, routing-controllers **0**,
  ts-essentials **0**. Check and emit stdout match per project. Each project's candidate stdout
  equals day11 stdout after removing exactly the three C1 diagnostic lines and nothing else.
  An intermediate g2 emit attempt is preserved as a host-contention timeout with zero
  diagnostics; final g3 check and emit both completed without timeout under default limits.
- Direct-Go artifact audit: **922/922** byte-identical artifacts (**461** JS + **461** maps),
  0 missing, 0 extra, 0 changed from day11, 0 regressions.
- Because commits are prohibited, the frozen blind105/official949 runs invoked the pinned
  conformance runner directly with the same manifests, lock, oracle, candidate, 15 s case timeout,
  and runner, bypassing only `eng/conformance.ps1`'s clean-worktree precondition. The failed
  wrapper attempts are retained under `runs/g2/blind-13x6` and `runs/g2/official949`.

## Remaining boundaries

- Vue has **30** residual R6 diagnostics and Hono **39**, mapped line-by-line above; no residual
  was suppressed, waived, or hard-coded. C3 is the largest raw cluster (13) but was deferred for
  high-control-risk core flow changes. No performance claim is made.
