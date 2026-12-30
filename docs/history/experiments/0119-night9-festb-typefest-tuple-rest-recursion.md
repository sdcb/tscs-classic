# Experiment 0119: type-fest conditional tuple-rest recursion stability

- **Night9 migration：** 已按 `8c54d63` 合入 night9；源证据 `../n31-typeFest/artifacts/night/{festB,typeFest}/` 与 `../n31-declA/` 保持只读，night9 独立受限进程与定向证据见 `artifacts/night/night9/festB/`，组合门禁见 Experiment 0120。
- **日期：** 2026-12-31（Asia/Shanghai）
- **工作树/基线：** `night/n31-typeFest`，clean base `b72d898`；本轮修改保留为未提交工作树改动。
- **固定 oracle：** TypeScript-Go `C:/Users/sdfly/source/repos/typescript-go` @ `89d5d5b2849a0db0957065889ca58536fa6d2e4a`；共享 `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`。
- **结论：** **Accepted（night9 合并为 `8c54d63`；经 festB 独立审查补正缓存身份回归后成立）**。主线复现旧 declA 的 type-fest 失控递归；最小化为 6 行可执行 `.d.ts` 后完成算法修复，完整 type-fest 由 21 秒级 OOM/超时恢复为秒级完成，诊断集合与固定 Go 完全一致。

## 复现与归因

旧 declA 证据（只读参考，未修改）：`../n31-declA/artifacts/night/declA/outputs/real-projects/20261223/type-fest/`。其中旧候选以 `-532462766` 退出，栈在 `Materialize -> ResolveConditional -> Materialize` 与 `ConditionalType.GetDefaultConstraint -> IsAssignableToCoreWorker -> ResolveTupleType -> ConditionalType.FalseType -> IsArrayLikeRestType` 间循环。

先在 clean base `b72d898` 用 `dotnet build src\TypeScriptCS.Cli\TypeScriptCS.Cli.csproj -c Release -m:1 -nr:false` 重建主线候选，再把 declA 的只读输入复制到独立路径 `artifacts/night/typeFest/inputs/type-fest/work`（219 files / 503,555 B）。独立 Job Object 子进程（1 GiB process / 1.5 GiB Job，60 s timeout）复现：

- 候选：`OutOfMemoryException`，raw exit `-532462766`，`memoryLimitExceeded=true`（推断），峰值 `854,462,464` B，约 `21.0 s`，栈顶反复出现同一条件元组 rest 递归链。
- 固定 Go：exit `2`，`0.5 s` 级完成，3 条预期诊断（2 × `TS2307` `tagged-tag` + 1 × `TS2304` `Float16Array`）。

按 `source/**/*.d.ts` 单文件逐个隔离，唯一触发入口为 `source/merge-deep.d.ts`。进一步最小化为 `artifacts/night/typeFest/inputs/minimize/21-self-contained-generic.d.ts`：

```ts
type Tail<T extends unknown[]> = T extends [unknown, ...infer Rest] ? Rest : [];
type Recurse<T extends unknown[]> = T extends [] ? [] : [unknown, ...Recurse<Tail<T>>];
type Root<T extends unknown[]> = [...Recurse<T>];
```

修复前该 6 行输入在 512 MiB / 768 MiB / 5 s 下必现超时；Go exit `0`。

根因是 C# `ResolveTupleType` 同时承担源语法校验与延迟条件分支实例化，并且每次遇到 rest 元素都调用 `IsArrayLikeRestType`。Go 的 `checkTupleType` 只在源 AST 遍历时校验 rest，type-node 实例化（`getTypeFromArrayOrTupleTypeNode`）不重复校验；C# 在关系求值期间懒解析条件 false 分支时再次进入同一 rest 校验，形成无界递归。另有一处诊断真分支收窄把 `TypeParameterType` 包成新 `IntersectionType`，丢失参数身份，导致 `NonNullableDeep<Parameters<T>>` 的 rest 参数误报 `TS2370`。

## 修复

1. `TypeResolver` 增加线程级上下文计数：条件分支诊断、别名实例化、延迟条件分支解析。`ResolveTupleType` 保留源语法和普通实例化的 `TS2574` 校验，在延迟分支物化或条件分支诊断触发的投机别名实例化中跳过重复校验；同时保留同一 rest 元素的活动集合防重入。
2. `ConditionalType.TrueType` / `FalseType` 的懒解析器进入延迟分支作用域；`TypeAliasSymbol` 的实例化入口进入别名实例化作用域。
3. `CreateConditionalTrueDiagnosticEnvironment` 对类型参数改用 `TypeParameterType.Narrow` 保留同一 identity 与隐含约束，对应 pinned Go `getSubstitutionType`；不再用新 intersection 擦除参数身份。

> festB 审查指出仅保留同一 identity 会使别名实例缓存键冲突；该中间态已废弃，最终修复见文末“独立审查补正”。

相关源码注释记录了 pinned Go 的 `internal/checker/checker.go` 来源（`checkTupleType`、`getTypeFromArrayOrTupleTypeNode`、`getSubstitutionType`）。

## 被拒绝的尝试

- **仅同节点活动集合防重入（rejected）：** 6 行最小例停止递归，但完整 type-fest 在 2.76 s / 101 MiB 下返回 5 条 Go 不报告的额外诊断（1 × `TS2536` 内部数组、3 × `TS2574` merge-deep、1 × `TS2370` non-nullable-deep）。由于它仍校验投机别名实例化中的重复源语法，语义不等价，故未保留为最终方案。
- **独立简化探针边界（保留记录）：** `artifacts/night/typeFest/inputs/minimize/40-narrowed-deep-params-rest.d.ts` 是 4 行 `Deep<Params<T>>` 简化探针，Go exit `0`、当前候选仍报 `TS2370`；原始 `source/non-nullable-deep.d.ts` 单文件与完整 type-fest 项目均已与 Go 一致。该简化探针属于未纳入本稳定性目标的条件推断泛化边界，未为它扩大修改范围。

## 验证证据

独立证据根：`artifacts/night/typeFest/`，输入/输出/基线分离：

- 输入：`inputs/type-fest/work`、`inputs/minimize/`、`inputs/controls/normal.ts`。
- 固定 Go 基线：`baselines/go/{type-fest-full,minimal-generic-rest,minimal-nullable-rest,invalid-rest-diagnostics,normal-control}.{stdout.txt,stderr.txt,meta.json}` 与 `oracle.json`。
- 修复后候选输出：`outputs/post-fix/` 同名文件、`comparison.json`、`binaries.json`。

`outputs/post-fix/comparison.json` 中 5 个用例的退出码与规范化 stdout 全部与 Go 一致：

| 用例 | 候选 | Go | 结果 |
| --- | --- | --- | --- |
| 完整 type-fest | exit 2，1.82 s，峰值 96 MiB | exit 2，0.54 s，峰值 281 MiB | stdout 规范化完全一致：3 条预期诊断 |
| 最小泛型递归元组 rest | exit 0，0.26 s，峰值 19 MiB | exit 0，0.21 s，峰值 116 MiB | 无诊断 |
| 条件真分支嵌套 `Parameters<T>` rest | exit 0，0.46 s，峰值 39 MiB | exit 0，0.20 s，峰值 116 MiB | 无诊断 |
| 无效 rest 诊断保留 | exit 2，0.24 s，峰值 31 MiB | exit 2，0.21 s，峰值 117 MiB | 3 条 `TS2574` 位置/文本完全一致 |
| 正常控制输入 | exit 0，0.23 s，峰值 18 MiB | exit 0，0.21 s，峰值 117 MiB | 无诊断 |

构建：`dotnet build src\TypeScriptCS.Cli\TypeScriptCS.Cli.csproj -c Release -m:1 -nr:false`，0 warnings / 0 errors；候选 `TypeScriptCS.Core.dll` SHA-256 `05D1CC562FC3A5030AF61C315B5DEC126E0CA7C1946FB920F9FB75FB9020E1CD`。

定向测试（未跑全量 xUnit）：

- 中间态新增 `ConditionalTupleRestRecursionRegressionTests`：**3/3**。
- 中间态相关条件/元组/推迟实例化回归第一批：**59/59**（已包含上述 3 条）。
- 相关条件/元组/映射关系回归第二批：**31/31**。
- 中间态实际合计 **90/90**；原记录误将“已包含新增 3 条的 59”再次加 3 记为 93，特此更正。

## 独立审查补正（festB，2026-12-31）

独立审查反例（4 行，`artifacts/night/festB/inputs/cache-identity/04-narrowed-cache-collision.d.ts`）：

```ts
type Id<T> = T;
type Test<T> = T extends unknown[]
  ? (...args: Id<T>) => void
  : (...args: Id<T>) => void;
```

实测确认这是上一轮中间态新引入的漏报回归：修复前候选 `exit 0`（空 stdout），固定 Go `exit 2` 并仅报告假分支 `TS2370` `(4,6): A rest parameter must be of an array type.`。

根因：`TypeParameterType.Narrow` 保留原类型参数的 `Identity`，而 `TypeSymbol.BuildInstantiationKey` / `InstantiationKeyPart` 按这个 `Identity` 生成别名实例缓存键。条件真分支诊断先写入 `Id<T→unknown[]>`，随后假分支以原 `T` 命中同一缓存键并返回窄化实例，导致 rest 数组检查错误放行。Go 的 substitution type 使用独立 type id；C# 需要在保持关系/替换语义所需 `Identity` 的同时，为实例缓存提供独立键身份。

同时核实“作用域自增与手动自增双重泄漏”疑点：`EnterConditionalBranchDiagnostics()` 维护跨 resolver 的线程级 `t_conditionalBranchDiagnosticDepth`，方法内手动增减的是既有实例字段 `_conditionalBranchDiagnosticDepth`，两者是不同计数器，作用域退出会释放线程级计数；已加注释并用 `06-depth-leak-guard.d.ts` 验证条件诊断之后的普通 `N.Bad` 实例化仍报告 `TS2574`。

最终修复：

1. `TypeParameterType` 增加内部 `_instantiationKeyIdentityOverride` 与 `GetInstantiationKeyIdentity()`；默认仍返回 `Identity`，所有约束元数据克隆方法保留该 override。
2. `Narrow` 生成的新类型参数分配独立缓存键身份，同时保留原 `Identity` 供关系、替换和类型参数等价使用。
3. `TypeSymbol.InstantiationKeyPart` 对普通 `TypeParameterType` 使用 `GetInstantiationKeyIdentity()`，使真假分支的别名实例缓存互相隔离。
4. 删除 `CreateConditionalTrueDiagnosticEnvironment` 重复的 provenance 注释。

festB 独立证据根：`artifacts/night/festB/`（输入/输出/基线分离）：

- 反例修复前：`outputs/before-fix/04-narrowed-cache-collision.*`；Go 基线：`baselines/go/04-narrowed-cache-collision.*`；修复后：`outputs/after-fix/04-narrowed-cache-collision.*`，恢复为唯一 `TS2370` `(4,6)`。
- 正向约束对照 `05-constrained-cache-control.d.ts`：候选与 Go 均 `exit 0`。
- 深度泄漏/顺序守卫 `06-depth-leak-guard.d.ts`：候选与 Go 均 `exit 2`，精确为 `TS2574 (4,17)` + `TS2370 (9,6)`。
- 完整 smoke：`outputs/smoke/comparison.json`，8 个用例退出码与规范化 stdout 全部与 `baselines/go-smoke` 匹配；输入副本在 `inputs/type-fest/work` 与 `inputs/regression`。

| festB smoke 用例 | 候选 | Go | 结果 |
| --- | --- | --- | --- |
| 完整 type-fest | exit 2，2.27 s，97 MiB | exit 2，0.57 s，272 MiB | 3 条预期诊断逐行一致，未超时/OOM |
| 缓存污染反例 | exit 2，0.29 s，31 MiB | exit 2，0.23 s，120 MiB | 仅假分支 1 条 `TS2370 (4,6)` |
| 约束对照 | exit 0，0.26 s，19 MiB | exit 0，0.23 s，120 MiB | 无诊断 |
| 深度泄漏守卫 | exit 2，0.29 s，31 MiB | exit 2，0.22 s，118 MiB | `TS2574` + 假分支 `TS2370` 精确一致 |
| 最小泛型递归元组 rest | exit 0，0.27 s，19 MiB | exit 0，0.32 s，118 MiB | 无诊断 |
| Nullable 真分支嵌套 rest | exit 0，0.48 s，39 MiB | exit 0，0.23 s，117 MiB | 无诊断 |
| 无效 rest 诊断 | exit 2，0.27 s，31 MiB | exit 2，0.21 s，116 MiB | 3 条 `TS2574` 精确一致 |
| 正常控制 | exit 0，0.27 s，18 MiB | exit 0，0.24 s，115 MiB | 无诊断 |

最终定向测试：`ConditionalTupleRestRecursionRegressionTests` **6/6**；第一批 **62/62** + 第二批 **31/31**，合计 **93/93**，0 failed / 0 skipped。最终候选 `TypeScriptCS.Core.dll` SHA-256 `AEF2E81B9D2C8CF038D04ABD4243911FA1F0BE10ED1D8D262323A687926E3464`；`outputs/smoke/binaries.json` 与 `baselines/go-smoke/oracle.json` 记录构建与 oracle 哈希。

既有旧证据 `artifacts/night/typeFest/` 保持只读未改；简化探针 `40-narrowed-deep-params-rest.d.ts` 的既有边界在 `artifacts/night/festB/outputs/after-fix/residual-40.*` 复测仍为 Go `0` / 候选 `TS2370`，未在本目标内扩大处理。

## 边界

仅运行定向测试；遵循指令未跑全量 xUnit、未提交、未 push、未改版本/部署/网络/系统栈/资源限制，也未修改旧证据或清理其他工作树成果。
