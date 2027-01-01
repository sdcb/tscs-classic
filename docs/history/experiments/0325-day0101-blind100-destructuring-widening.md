# Experiment 0325 — blind100 第 3 簇 fresh-object 解构加宽
> Integration provenance (2027-01-01): migrated from `j03-q3` uncommitted final change; originally Experiment 0264 on that branch, renumbered to 0325. Combined integration is Experiment 0329.


日期：2027-01-01（Asia/Shanghai）。范围是 newq0 第 3 簇（G4）中最可控的共享根因：fresh object literal 进入解构源类型时未按 Go 的可变位置规则加宽。同步迭代器协议与空绑定模式 `void` 检查保留为独立后续项。

## 变更

- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`：`CheckObjectLiteralWithContext` 对非 const、非受保护目标上下文的非对象/数组属性值执行 `WidenMutableLiteralType`，不再以 `targetType != null` 为前置条件。嵌套对象、数组、条件分支、spread 和 `satisfies` 因此在各自实际检查位置得到通用处理。
- `src/TypeScriptCS.Core/Semantic/Checker.cs`：`CheckAssertion` 在父级转发 contextual type 的 `as const` 分支传递 `inConstContext: true`，与固定 Go 的 `isConstContext` 对齐，避免整对象 `as const` 被误加宽并保留 `readonly` 显示。
- `tests/TypeScriptCS.Tests/Blind100DestructuringWideningRegressionTests.cs`：新增 4 个永久正反例，覆盖原始计算键赋值 TS2537、函数/命名空间局部无注解解构、嵌套/条件/spread/`satisfies`，以及属性 `as const`、非 fresh 类型、数组、整对象 `as const` 的保持边界。

## 接受与拒绝的实验

- **拒绝**：只改变 `CheckObjectLiteralWithContext` 的加宽条件而不传播 const assertion context。定向 xUnit 实测 3/4；`({[key]: value} = {bar: "bar"} as const)` 退化为 `{ bar: string; }`，违反 Go 的正例。
- **接受**：保留根因修复，并在父级 contextual 路径继续传递 `inConstContext: true`。重新构建后定向 4/4 通过，整对象 `as const` 精确输出 `{ readonly bar: "bar"; }`。

## 验证

- 离线还原仅使用本地包缓存；Release 单节点构建参数含 `-m:1 -nr:false -p:UseSharedCompilation=false`。CLI 与测试项目均为 **0 警告 / 0 错误**。
- 新增定向 xUnit **4/4 passed**；相邻定向 xUnit（对象 rest/spread、解构、字面量推断、`as const`/`satisfies`、诊断加宽等）**80/80 passed**。
- 原始 100 例回放使用固定 Go、冻结 manifest/lock 与本地框架依赖 CLI；子进程置于 2 GiB Windows Job，外层 120 秒，逐例 15000 毫秒。回放正常退出，未超时。
- 回放结果为 **69 pass / 27 fail / 4 skip**。排除 4 个 skip 后的 96 个执行例中，双端 stdout 均存在且非 null；原始 stdout 逐字符相等 **71/96**，stdout+stderr 相等 **71/96**，parsed diagnostics 相等 **71/96**，exit code 相等 **86/96**。
- 相对只读 a2 基线 **68/28/4**、raw stdout **70/96**，唯一状态变化为 `janqa/expressions-runtime/computedpropertiesindestructuring1es6-00846f81` 从 `fail` 到 `pass`；唯一候选字段变化是该例的 stdout 与 diagnostics，其余 99 例候选输出、stderr、诊断与退出码保持不变。目标例第 25/29/31/32 行 4 条 TS2537 恢复为 Go 的 `{ bar: string; }`，stdout/stderr/退出码/诊断全部精确相等，退出码仍为 2。
- 本轮验证产物哈希：框架依赖 `tscs.dll` `A65A1A95…C2F16478`，回放 `results.json` `82E68A64…45A5C300A`，新增 xUnit TRX `7232F49A…D3C75672`。完整哈希与逐例分析位于 ignored `artifacts/jan/q31/`。

## 边界与限制

- 未运行 Native AOT、全量正确性门禁或性能采样；不作全量或性能声明。
- 本轮未修复同簇的 `iterableArrayPattern2` 迭代器协议/`this` 问题及 `destructuringVoidStrictNullChecks` 的空绑定模式 `void` 问题。
- 公开记录只使用仓库相对路径、固定提交和 SHA-256，不含本机账号或绝对地址。
