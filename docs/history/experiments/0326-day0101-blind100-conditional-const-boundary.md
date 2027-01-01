# Experiment 0326 — blind100 q31Final：条件 const 边界复审与收敛
> Integration provenance (2027-01-01): migrated from `j03-q3` uncommitted final change; originally Experiment 0265 on that branch, renumbered to 0326. Combined integration is Experiment 0329.


日期：2027-01-01（Asia/Shanghai）。本记录保留 Experiment 0325 的历史结论，并补充独立审查后的复现实测、新增回归修复、拒绝扩展项与最终目标复核。

## 独立审查两点的实测判定

- **采纳修复：条件分支错误继承 const context，确认为 q31 新增回归。** 对 `declare const cond: boolean; let ok: { bar: string[] & { tag?: string } } = { bar: cond ? ["a"] : ["b"] } as const;` 实测：固定 Go 退出 0，冻结 rc6 0.6.0 AOT 基线退出 0，q31 候选退出 2 并报 TS2322 `readonly ["a"] | readonly ["b"]` 不可赋给可变交叉数组。根因位于 `Checker.Helpers.cs` 的 `CheckExpressionWithContextResult`：contextual conditional 两支继承了 `inConstContext`，而固定 Go `isConstContext` 不跨 `ConditionalExpression`。
- **拒绝扩展修改：unique symbol 对象属性加宽与显示名，实测为基线已有边界。** 对 `declare const tag: unique symbol; let key = "bar", value: any; ({[key]: value} = {bar: tag});` 实测：固定 Go TS2537 为 `{ bar: symbol; }`；冻结 rc6 基线与 q31/最终候选均为 `{ bar: typeof tag; }`。该差异在 q31 前已存在且不在盲测目标路径，本轮只记录，不修改 `WidenMutableLiteralType`，也不增加锁死错误行为的测试。

## 最终修改

- `src/TypeScriptCS.Core/Semantic/Checker.Helpers.cs`：contextual `ConditionalExpression` 的 `WhenTrue`/`WhenFalse` 固定以 `inConstContext: false` 检查，并补固定 Go `isConstContext` provenance 注释。直接 `as const` 对象属性/数组元素的 const 规则保持不变。
- `tests/TypeScriptCS.Tests/Blind100DestructuringWideningRegressionTests.cs`：在原有 4 条 q31 测试上新增 3 条永久回归，共 7 条，覆盖直接/别名/属性顺序/嵌套数组条件分支、错误元素诊断显示，以及 direct const 的 `readonly` 值和条件字面量显示。
- `Checker.cs` 的 q31 行为保持，保留整对象/属性 `as const` 在父级 contextual 路径中的 const 语义和 `readonly` 收益。

## 22 例变体矩阵

矩阵同时运行固定 Go、冻结 rc6 AOT 基线与修复前/最终框架依赖候选，逐例限时 20 秒并置于 2 GiB Windows Job：

- **基线稳定一致 5 例**：direct const 负例、条件对象分支、readonly 目标、简单数组目标、unique-symbol 数组元素。
- **q31 新增回归、本轮修复 6 例**：直接交叉数组目标、别名目标、带前后属性的顺序目标、顶层数组元素条件、属性内数组元素条件、错误元素诊断显示。修复前这 6 例均为基线与 Go 一致而候选偏离；最终 6 例全部与 Go 精确一致。
- **相对 rc6 的 q31 收益、最终保留 3 例**：直接数组 `as const` 显示 `{ readonly bar: readonly ["a"]; }`、条件数组显示 `{ readonly bar: string[]; }`、条件字面量显示 `{ readonly bar: "a" | "b"; }`。rc6 基线缺 `readonly` 或错显，最终候选三者均与 Go 精确一致。
- **基线已存在、最终仍开放的 unique-symbol 边界 8 例**：直接、局部、嵌套、属性顺序、别名、声明类型、别名声明、`as const`。其中属性顺序实测 Go `{ first: number; tag: symbol; last: string; }`，rc6 `{ first: 1; tag: typeof tag; last: "x"; }`，最终候选 `{ first: number; tag: typeof tag; last: string; }`；普通字面量加宽收益保留，unique symbol 旧边界仍在。数组元素 `{ bar: symbol[]; }` 三者一致。
- **最终未预期回归 0 例。**

## 构建、定向测试与原始 100 回放

- 离线 Release 单节点构建 `-m:1 -nr:false -p:UseSharedCompilation=false`：Core、CLI、测试项目均 **0 警告 / 0 错误**。
- 永久定向 xUnit **7/7 passed**；相邻定向 xUnit（解构、对象 rest/spread、字面量推断、`as const`/`satisfies`、诊断加宽）**80/80 passed**。
- 原始 100 例回放使用固定 Go、冻结 manifest/lock、最终框架依赖候选；2 GiB Windows Job、外层 120 秒、逐例 15000 毫秒，退出 0 且未超时。
- 最终回放 **69 pass / 27 fail / 4 skip**；4 个 skip 排除后，96 个执行例双端 stdout 均存在且非 null，raw stdout 精确 **71/96**，stdout+stderr **71/96**，诊断 **71/96**，退出码 **86/96**。
- 相对只读 a2 基线（68/28/4、raw 70/96），仍只有 `computedpropertiesindestructuring1es6` 从 `fail→pass`，候选仅该例 stdout/diagnostics 变化；相对 q31 候选 `replay/run-02`，100 例状态、stdout、stderr、诊断与退出码 **0 项变化**。目标例 stdout/stderr/exit/诊断与 Go 完全一致。

## 最终产物绑定

- 最终 Core DLL：`A7367AA2A8B957B287D1A53FF926EE8078B51B86FCB48AC2687081A1730B6BE0`。
- CLI `tscs.exe`：`F324F558B3880661EA12BA9AA541920905E95F5EFD6CA1E68B823EF3B6C60DA0`；`tscs.dll`：`A65A1A95B6E61F636916F8B71979C85D3FEEA6A91F1428822F3C7481C2F16478`。
- 定向 TRX：`379CAE8F9A39A06AE17AC60BF1361C4D272ED1A8974963EB3B7455FF4D0FAFB5`；相邻 TRX：`D5664EB71AA03ED116665093680A06D7F16AC8A9CD5D50EA2272762F93D05387`。
- 最终回放 `results.json`：`7A8E09CB477E83DEBE91530873169633C8EC5A0F665E0AA0B1A9FB0036435EFC`；变体矩阵与逐例分类、脚本和原始输出位于 ignored `artifacts/jan/q31Final/`。

## 边界与限制

- 未运行 AOT、全量测试或性能采样；不作全量或性能声明。
- unique symbol 可变位置加宽与其源码显示名是已记录的基线旧边界，本轮不扩展修复；同步自定义迭代器协议与空绑定模式 `void` 仍是 q31 已知其他分支。
- 公开记录只含仓库相对路径、固定提交与 SHA-256，不含本机账号或绝对地址。
