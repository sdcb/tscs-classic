# Experiment 0135: night13 narrowB Hono JWT binding-pattern conditional exact subtype reduction

- **Night13 migration:** source narrowB initial candidate record renumbered from 0129; final candidate/review evidence is Experiment 0136, integrated as `71bd464`; source artifacts remain read-only under `../n31-jwtNarrow/artifacts/night/narrowB/`; combined gate is Experiment 0141.
- **日期：** 2026-12-31（Asia/Shanghai），night 1231 / jwtNarrow。
- **工作树/基线：** `night/n31-jwtNarrow`，clean base `d83e061`（最新主线）。本轮源码、测试与文档均为未提交工作树改动。
- **固定 oracle：** TypeScript-Go `C:/Users/sdfly/source/repos/typescript-go` @ `89d5d5b2849a0db0957065889ca58536fa6d2e4a`；共享 `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`。
- **父 AOT：** `C:/Users/sdfly/tscs-workspaces/n31-integrate/artifacts/night/night11/runs/r11/publish/win-x64-aot-r11/tscs.exe` SHA-256 `6ED6F9A8E076016397D140409F35F3A8861FE68DEC2C37E0E449A75254D8D7DC`。
- **结论（已由 Experiment 0130 复核修正）：** 初版 local candidate 在 Hono 8 处、原 209 例与 r6 922 字节上通过，但其属性类型 `AreIdentical` 比较与未拒绝 private/protected 目标成员被 `narrowProbe` 与品牌反例否定；当前实现、最终 AOT 与门禁以 Experiment 0130 为准。
- **复核注记：** 保留本文件作为初版候选与第一次验收的记录；0129 的 `5/5`、`54/54` 与 `61242339…14B2096` AOT 证据不重写，后续修正与最终证据位于 `artifacts/night/narrowB/` 与 Experiment 0130。

## 先读证据与拒绝的宽方案

先核对只读 `../n31-jwtA` 的 jwtA–jwtE 记录及 `../n31-jwtTest/artifacts/night/jwtVerify/REPORT.md`。`jwtE` 虽修掉 Hono 8 处，但相对父 AOT/固定 Go 新增私有品牌接口漏诊断与 `[-0]`/`"-0"` 假阴性，并保留数值枚举计算键漏修；其 872 行通用严格对象比较器及数值键/联合归并路径不迁移到本树。

本轮采用按语义可证明的保守子集，不修改 `TsType.cs`、数值键解析、私有品牌身份或通用关系算法。

## Hono 8 处诊断与共同路径

父 AOT 在 r6 Hono check/emit 均为 53 条诊断；本轮删除的 8 处均在未注解对象解构的初始化器中：

| 位置 | 诊断 | 分支形状 |
| --- | --- | --- |
| `src/utils/jwt/jwt.ts(120,5)` | `TS2339` `iss` | 新鲜对象 `{ alg: SignatureAlgorithm }` vs 别名交叉 `VerifyOptionsWithAlg` |
| `src/utils/jwt/jwt.ts(121,5)` | `TS2339` `nbf` | 同上 |
| `src/utils/jwt/jwt.ts(122,5)` | `TS2339` `exp` | 同上 |
| `src/utils/jwt/jwt.ts(123,5)` | `TS2339` `iat` | 同上 |
| `src/utils/jwt/jwt.ts(124,5)` | `TS2339` `aud` | 同上 |
| `src/utils/jwt/jwt.ts(125,5)` | `TS2339` `typ` | 同上 |
| `src/helper/proxy/index.ts(163,5)` | `TS2339` `customFetch` | `{ raw: Request }` vs `(proxyInit ?? {})` 得到 `ProxyRequestInit` |
| `src/helper/proxy/index.ts(164,5)` | `TS2339` `strictConnectionProcessing` | 同上 |

调用链为 `GetBindingPatternContextualType` → `CheckExpressionWithContextPropagated` → `CheckExpressionWithContextResult` 的 `ConditionalExpressionSyntax` 分支。该分支原先直接返回 `new UnionType([whenTrue.Type, whenFalse.Type])`，保留新鲜对象字面量成员；随后解构在字面量成员上查询缺失属性并报 `TS2339`。固定 Go 的 `checkConditionalExpression` 使用 `getUnionTypeEx(..., UnionReductionSubtype)`，会把该严格子类型分支归并掉。

## 最小修复

`Checker.Helpers.cs` 只改该上下文条件分支：当上下文是 `ObjectType { IsBindingPatternContextualType: true }` 时尝试 `CreateBindingPatternConditionalUnion`，否则保持原来的不归并 `UnionType`。归并条件是严格子类型的可证明子集：

- 源分支是 `IsFreshLiteral` 的匿名对象字面量，无调用/构造签名、无索引签名、无 spread，且所有显式属性均为必选、字符串键；
- 目标分支是纯对象或对象交叉类型（成员均无调用/构造/索引签名）；
- 源分支每个属性都在目标中存在，只读性相同；初版使用 `AreIdentical`，该判断对嵌套 private/protected 身份无感知，已由 0130 收紧为“引用相同或原始/字面量联合”；
- 目标所有必选属性都存在于源分支；
- 正反分支顺序都检查；任一条不满足就回退到原始不归并联合。

初版据此认为删除该分支不会改变后续属性联合或诊断归属；这一结论对目标成员 private/protected 可见性及嵌套名义品牌不成立，0130 已补入目标全部 private/protected（含可选、继承与交叉）拒绝和属性类型安全集合。最终实现仍不借用 `IsAssignableTo` 的宽关系，不推断可选/只读/回调方差，不处理用户可观察的其他联合归并。代码注释记录了 pinned Go `checkConditionalExpression`/`getUnionTypeEx`/`removeSubtypes` 与 `propertiesRelatedTo` 的 provenance。

## 新增测试与定向

`tests/TypeScriptCS.Tests/BindingPatternConditionalUnionRegressionTests.cs` 新增 5 Facts：

1. Hono 形状的别名交叉解构正向例（`String` 判别、默认解构）；
2. 同一正向例的新鲜字面量位于假分支；
3. `instanceof` + `?? {}` + rest 解构的 proxy 形状正向例；
4. 新鲜字面量含目标外已知属性时保持联合，精确断言 `TS2339` 及 Go 文本；
5. 属性类型不同时保持联合，精确断言 `TS2322` 两行文本。

定向结果：

- 新测试类：**5/5 passed**（`outputs/xunit/round2/BindingPatternConditionalUnionRegressionTests.trx`）；
- 相邻 cohort（BindingPattern/ContextualTypePropagation/DestructuredIntersectionFlow/CallableUnionSubtypeReduction/ObjectLiteralDiagnostics/VueArrayConditionalSpread 及新测试）：**54/54 passed**（`outputs/xunit/round2/binding-pattern-adjacent.trx`）；
- Release 构建 0 warnings / 0 errors，单节点 `-m:1 -nr:false`；未运行全量 xUnit。

## 既有反例复验

独立复制 `jwtTest`（`matrix-v1` 141 + `matrix-v2` 38）与 `jwtVerify`（`blockers` 13 + `followup-v1` 5 + `new-probes` 12）输入到本树 `artifacts/night/jwtNarrow/inputs/existing/`，对固定 Go、父 AOT 与最终 AOT 分别运行 `--noEmit --strict --target ES2022 --skipLibCheck`。

| 集合 | 用例 | 候选与父 AOT 完全相同 | 候选新增/变更诊断 | 超时 | 候选与 Go 逐字一致 |
| --- | ---: | ---: | ---: | ---: | ---: |
| `jwtTest` | 179 | **179/179** | 0 | 0 | 55（父同为 55） |
| `jwtVerify` | 30 | **30/30** | 0 | 0 | 5（父同为 5） |

父 AOT 与最终 AOT 的 `jwtTest`/`jwtVerify` stdout、stderr、退出码逐字相同；`jwtVerify` 中私有品牌、`[-0]`/`"-0"`、枚举计算键与 `this` 反例保持父基线，没有重现 `jwtE` 回归。汇总：`outputs/final/analysis/jwtTest-summary.json` SHA-256 `9F8CE519A03EAE91CE8280A1E54C815DBB85E6A06E3EBC08EB2BBAF6BE4D701C`；`jwtVerify-summary.json` SHA-256 `9F7FEF7A0964A6FE74CCA6D519D4BE8E71FFF91C042933E394C3069F59396870`。

## 定向语义探针与边界

`inputs/probes/` 保留 13 个正向/边界输入；最终 AOT 汇总 `outputs/final/analysis/probes-summary.json` SHA-256 `08411C45076D13EA0F17D5AF60ECB934A23090CE451B90B699759E3C0FBDA75D`：

- 3 个正向例（`09` 别名交叉、`10` 反向分支，`03` `instanceof`/`??`/rest）由父误报 `TS2339` 修复为与 Go 相同 exit 0；
- `06` 属性类型不同、`07` 目标索引签名、`08` 数字键、`13` 新鲜字面量含目标外已知属性保持父行为且与 Go 逐字一致；
- 其余 6 个旧残留/无效命名或过宽边界保持与父相同（候选 8/13 与父逐字相同；父/候选 Go-exact 分别 4/7；新增/变更 0）。`05`（缺失必选属性）与 `11`（私有品牌目标）是父既有与 Go 的差异，未被本窄子集扩大或修复；`04` 仅保留父的 `TS2339`（Go 多已有 `TS2353`）；`12` 带 spread 的残余仍与父相同；`01`/`02` 最初探针因 `Algorithm` 与 lib 全局名冲突保留原样，正确的 `09`/`10` 另行保存。

## r6 check/emit 与 922 字节复验

复制并逐文件校验 4 个项目输入与 8 个冻结配置：

| 项目 | 文件 | 字节 | 输入/配置 |
| --- | ---: | ---: | --- |
| Hono | 280 | 3,553,115 | 全哈希匹配 |
| Vue | 614 | 9,385,731 | 全哈希匹配 |
| routing-controllers | 3,285 | 25,290,753 | 全哈希匹配 |
| ts-essentials | 74 | 29,907 | 全哈希匹配 |

校验汇总：`outputs/final/audit/r6-inputs-verification.json` SHA-256 `C3BC89FD4061EDF47B41D0817B1ED7507FB8A00738657D6137EC3268642DAD02`。

最终 AOT 的 r6 check/emit 与父/Go 对比（`outputs/final/audit/r6-check-vs-parent-go.json` SHA-256 `1C9F178E7BBE5D3A368B47249FCBF197B274FB3F6359CD98CEEC7DF721B89198`）：

- Hono：Go 0 / 父 **53** / 候选 **45**，删除 **8** 条、新增 **0** 条（恰为上表 8 个位置；剩余 `jws.ts(35,56)` 与 `(46,54)` 两条 `TS2345` 为既有残差）；
- Vue：Go 0 / 父 **42** / 候选 **42**，stdout 与父逐字一致；
- routing-controllers：0 / 0 / 0；ts-essentials：0 / 0 / 0；
- emit 诊断 stdout 与各自 check 逐字一致；emit 退出码 Hono/Vue 为 2（既有残差），routing/ts 为 0。

直接 Go 产物审计（`outputs/final/audit/r6-artifacts-direct-go.json` SHA-256 `30E4FC3798BC9347706DFE3E995F05AEB85A73716A0DB91B575976026D74491F`）：**922/922** 文件（461 JS + 461 map）字节一致，0 missing / 0 extra / 0 changed；项目分布 314/248/214/146。

## 构建产物与证据边界

- 最终 AOT：`runs/aot/round1/publish/win-x64-aot-jwtNarrow-r1/tscs.exe`，Version `0.4.0`，19,849,728 B，SHA-256 `6124233908EDAB81497B2F06E5D21E71A65DA13EF3243707B50AE6E5114B2096`；
- 源码 `Checker.Helpers.cs` SHA-256 `79190ECE086342C4755D945AFF819396E9D57031EE2C2C61B73CAA3696399986`；新增测试 SHA-256 `027B43C92220B6B7EC6F5B330D7DE9BF7305503EE40067D35B249FBDC6894385`；
- 所有独立证据位于 `artifacts/night/jwtNarrow/{inputs,baseline,outputs,runs,scripts}/`，输入副本、Go/父基线、候选输出与构建产物分离保存；
- 未拉取网络、未提交/推送、未改版本或部署配置、未运行全量 xUnit、未做正式性能声明；未修改 sibling 树或旧证据，未清理/删除已有成果。
