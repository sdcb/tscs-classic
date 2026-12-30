# Experiment 0136: night13 narrowB brand-safety review fixes

- **Night13 migration:** source narrowB final review record renumbered from 0130; integrated as `71bd464` with exact source/test hashes; source artifacts remain read-only under `../n31-jwtNarrow/artifacts/night/narrowB/`; fresh night13 targeted/combined evidence is Experiment 0141.
- **日期：** 2026-12-31（Asia/Shanghai），night 1231 / narrowB。
- **工作树/基线：** `night/n31-jwtNarrow`，clean base `d83e061`；续接未提交的 Experiment 0129 窄修复，仅改当前工作树，未提交。
- **固定 oracle：** TypeScript-Go `C:/Users/sdfly/source/repos/typescript-go` @ `89d5d5b2849a0db0957065889ca58536fa6d2e4a`；共享 `C:/Users/sdfly/source/repos/tscs/artifacts/tools/tsgo.exe` SHA-256 `28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5`。
- **父 AOT：** `C:/Users/sdfly/tscs-workspaces/n31-integrate/artifacts/night/night11/runs/r11/publish/win-x64-aot-r11/tscs.exe` SHA-256 `6ED6F9A8E076016397D140409F35F3A8861FE68DEC2C37E0E449A75254D8D7DC`。
- **结论：** **Accepted local narrow candidate（PASS，旧 0129 声明已修正）。** 先实测复核 `../n31-jwtTest/artifacts/night/narrowProbe` 与直接/嵌套品牌反例，确认 protected 可选成员与嵌套品牌名义身份问题；收紧目标可见性与属性类型安全集合后，Hono 8 处、原 209 例、r6 922 字节及 `narrowProbe` 旧收益全部保持，新增反例不再静默通过。

## 复核实测：确认与未确认项

在 `artifacts/night/narrowB/` 独立复制输入、运行 Go/父 AOT/旧候选，全部落盘到 `baseline/`、`outputs/round1/`：

- `narrowProbe` 27 例：旧候选 `candidateExactGo=8`、`parentExactGo=3`、`exactFixed=5`、`exactRegressed=0`，但有 5 个完全吞错的 hold（`13/14/20/25/27`）与 1 个部分丢诊断的 hold（`15`）吞掉 protected 诊断、8 个 `reviewDiagnosticDiff`；与只读 `REPORT.md` 一致。
- 直接类 protected 可选最小反例 `03-direct-protected-optional-extra`（同一语义的 `narrowProbe 27`）：固定 Go `exit 2 TS2445`，父 AOT `exit 2 TS2339`，旧候选 `exit 0`，确认为新增漏报。
- 用户给出的带 rest 私有同名样例（`01`/`13`，双引号版本一致）：本机固定 oracle 实测 **Go exit 0**、父 AOT `exit 2 TS2339`、旧候选 `exit 0`；Go 并非报告所述的 `exit 2`。控制探针 `17`/`18` 显示固定 Go 在“union + rest 解构缺失属性”下本来就不报该诊断（即使 union 明确保留），因此不能把该带 rest 样例当作相对 Go 的候选回归。
- 去掉 rest 的直接同名私牌控制 `15`：固定 Go `exit 2`（两条 `TS2353` 分支字面量多余属性），父 AOT `exit 2 TS2339`，旧候选 `exit 0`，确认为真实吞错回归。
- 无 rest 嵌套私牌 `19`、嵌套 protected `20`、可选嵌套私牌 `21`：固定 Go `exit 2 TS2353`，父 AOT `exit 2 TS2339`，旧候选 `exit 0`；确认嵌套类实例被品牌无感知的 `AreIdentical` 错误视为相等。同形状两品牌实例直接赋值（`14`/`16`）三方均为 `TS2322`，证明 Go 的品牌语义本身存在，问题位于联合归并路径。
- 带 rest 的嵌套探针 `04`–`08` 在本机固定 Go 均为 `exit 0`（同一继承的 rest/union 行为），父为 `exit 2`、旧候选为 `exit 0`；不用于证明相对 Go 的新回归，保留作对照。

## 收紧后的归并条件

在 Experiment 0129 的单点路径上增加两项纯语义约束，仍只在 `IsBindingPatternContextualType` 的条件表达式上报：

1. **目标成员可见性：** `HasExactObjectSurfaceForBindingPatternSubtype` 对目标 `ObjectType` 及交叉类型的每个成员检查解析后的 `Properties`；只要任意成员带 `CheckFlags.ContainsPrivate | CheckFlags.ContainsProtected`（含可选、继承与交叉），整次归并拒绝。
2. **属性类型安全集合：** 不再对一般对象类型调用品牌无感知的 `AreIdentical`。属性类型必须 `ReferenceEquals` 相同，或双方都属于仅由 `PrimitiveType`/`LiteralType`/其联合组成的无名义身份集合，再用 `AreIdentical` 做该安全集合内的精确比较。
3. 其余限制保持不变：新鲜字面量必须匿名、无调用/构造/索引/spread、显式必选字符串键；目标必选属性需存在；只读性相等；不满足即回退原始不归并联合。

这保留了 Hono `alg` 的字面量联合（走安全集合）与 `raw: Request`（引用相同），也保留同品牌引用属性及纯公开类目标；不同私有/受保护品牌、公开同名冒充与 protected 可选属性不再参与归并。

## 回归测试与定向结果

`tests/TypeScriptCS.Tests/BindingPatternConditionalUnionRegressionTests.cs` 由 5 Facts 扩展为 **14 Facts**，新增 9 个正反回归：直接类私牌同名、protected 可选成员、protected 交叉成员、嵌套 private/protected 品牌、可选嵌套 private 品牌、公开类目标正向、引用相同嵌套品牌正向、嵌套字面量联合正向。

- 新测试类：**14/14 passed**（`outputs/xunit/round2/BindingPatternConditionalUnionRegressionTests.trx` SHA-256 `4AA1AABF6D99431BD8FE9AFB828635DEF009BF179AD966477C70C671A0F29D68`）；
- 相邻 cohort（同 0129 的 8 个类）：**63/63 passed**（`outputs/xunit/round2/binding-pattern-adjacent.trx` SHA-256 `40D1383C74FAC4AF1D86F325F1B0A76AFAF61BEE352856F8F20C7D3F8DDC9592`）；
- Release 单节点构建 0 warnings / 0 errors；未运行全量 xUnit。

## narrowProbe、审查探针与原门禁

最终 AOT 对 `narrowProbe` 27 例（`outputs/final/analysis/narrowProbe-summary.json` SHA-256 `A0FF822586050EDF1F86A8E58AB6A13E8164EA5E7667BDA7971F79CE5686BC3C`）：

- `candidateExactGo=7`、`parentExactGo=3`、`exactFixed=4`、`exactRegressed=0`、`keyRegressed=0`、`newDiagnosticCases=0`、`removedDiagnosticCases=4`、超时 0；
- 保留 4 个 Go-exact 收益：`06`/`18` 公开可选额外属性、`22`/`23` well-known symbol；
- 5 个完全吞错 hold（`13/14/20/25/27`）与部分丢诊断的 `15` 全部恢复为与父相同的错误输出，不再静默通过（与固定 Go 的诊断码/位置差异仍是继承残差）；
- 显式拒绝全部 private/protected 目标后，`16` 从旧候选的 Go-exact `TS2341` 回到父的 `TS2339`（相对父无回归，Go-exact 计数由 8 变为 7）；这是按本轮契约保留的安全取舍；候选 23/27 与父逐字相同。

审查探针 21 例（`outputs/final/analysis/review-summary.json` SHA-256 `C94150DDF6A08A3009C41BDB382DD9E7C77D273D5F889F3BF7F5117AB9692754`）：

- `candidateExactGo=6`、`parentExactGo=2`、`exactFixed=4`、`exactRegressed=0`、`keyRegressed=0`、`newDiagnosticCases=0`；17/21 与父逐字相同；
- `02` 公开类目标及 `09`/`10`/`11` 同品牌引用/字面量联合正向保持 exit 0；
- 无 rest 直接/嵌套品牌反例 `15/19/20/21` 均恢复父 `TS2339`（固定 Go 为 `TS2353`，两方均 exit 2）；原带 rest 样例 `01`/`13` 恢复父 `TS2339`（本机固定 Go exit 0，作为已记录残差）。

原 13 例语义探针（`probes-summary.json` SHA-256 `7DDF73D596DDB8F7FABDD8CA74209D633F6838778FDA1FCD14CD76BF0F02DDF0`）：`candidateExactGo=7`、`parentExactGo=4`、`exactFixed=3`、`exactRegressed=0`、`newDiagnosticCases=0`，与 0129 一致。

原 209 例反例矩阵（最终 AOT 重新运行）：

| 集合 | 用例 | 候选与父 AOT 逐字相同 | 新增/变更诊断 | 超时 | 候选与 Go 逐字一致 |
| --- | ---: | ---: | ---: | ---: | ---: |
| `jwtTest` | 179 | **179/179** | 0 | 0 | 55（父 55） |
| `jwtVerify` | 30 | **30/30** | 0 | 0 | 5（父 5） |

汇总：`jwtTest-summary.json` SHA-256 `C3FB9FBBE54592845C823B9D1CB13FE237044D981D2B20453FB659CA1F417F04`；`jwtVerify-summary.json` SHA-256 `1F9D67B25C149C5675C69BCFAD40AA32DFCCFF9696AF25CF66D46769FC864376`。

## r6、922 字节与最终产物

- 四个项目 4,253 个输入文件与 8 个冻结配置逐文件哈希匹配（`r6-inputs-verification.json` SHA-256 `EBCFFB891E696ABA865E4970F26B6BBC395B72DE1242CD8D0296942486C7DD6C`）；
- Hono check/emit：Go 0 / 父 **53** / 候选 **45**，删除 **8**、新增 **0**，仍为 JWT 与 proxy 的 8 个目标位置；Vue **42** 与父逐字一致；routing-controllers / ts-essentials 0/0；emit 诊断 stdout 与 check 相同（`r6-check-vs-parent-go.json` SHA-256 `5843DF48FDC94A9DE0B9863FF7418AEBC01549764C40FF6F5FC3CA7B9F78F478`）；
- 直接 Go 产物：**922/922** 字节一致（461 JS + 461 map），0 missing/extra/changed（`r6-artifacts-direct-go.json` SHA-256 `9A968E8C2531D7249CA737E09BFA457BFF69ECBA1718C742717DCD5540B2868D`）；
- 最终 AOT：`runs/aot/round1/publish/win-x64-aot-narrowB-r1/tscs.exe`，Version `0.4.0`，19,851,264 B，SHA-256 `7F6BE7A7D5E58B238367FE83EDDC15C07BEB83561E4CA64076CE1373039FF538`；
- 最终源码 `Checker.Helpers.cs` SHA-256 `465DA2D36A690D40672B8D46B70E6F45A05C714BF0B941AA695E39E879721398`；测试 SHA-256 `75AF62713D9C285AB2C9BFE44E62686CCC22EB059152705D8308645E57710B39`。

所有独立证据位于 `artifacts/night/narrowB/{inputs,baseline,outputs,runs,scripts}/`；旧 `artifacts/night/jwtNarrow/` 与 sibling `narrowProbe` 保持只读未改。未联网、未提交/推送、未改版本或部署配置、未跑全量 xUnit、未做正式性能声明，未清理/删除已有成果。
