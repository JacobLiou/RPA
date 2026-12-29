# Real RPA / Operable 验收证明

产品标准见 [docs/prd/acceptance.md](../prd/acceptance.md)。

## Real RPA 证明方式

| 条目 | 证明 |
|---|---|
| 工程师构建 BF-1 / BF-2 / BF-3 | Studio 中保存三条流程资产 |
| 每条连续成功 3 次 | 三次独立运行报告均为成功 |
| 失败可定位 | 失败报告含步骤、截图或选择器、关键变量 |
| BF-2 读写表格 | 输入 Excel/CSV，输出结果文件 |

## Operable 证明方式

| 条目 | 证明 |
|---|---|
| 发布带参数流程包 | `samples/packages/bf1-web-invoice`、`bf2-invoice-clean`、`bf3-desktop-entry` 均可被 Runner 与 CLI 打开；Studio 发布走 `StudioPackagePublisher`，CLI 可用 `publish` 重建 |
| 操作员只使用 Runner | Runner 主视图无步骤/选择器编辑、无断点单步；`tests/Operable_Tests.cs` 按包目录发现 → manifest 表单 → 参数覆盖 → 运行验证三条流，不调用 Studio、不编辑流程 JSON |
| 一次标准运行 | `tests/Operable_Tests.cs` 分别验证三条流的成功摘要、输出文件、失败提示与诊断报告；每条流还通过真实 CLI `run-package` 连续复跑 3 次，并断言 3 个独立 RunId、3 份成功 JSON 报告和 3 份 Markdown 报告 |

仓库级回归仍以 `dotnet build` 与 `dotnet test` 为底线；产品验收以本节标杆流证据为准。

## Operable 验收结论

- 状态：**通过**
- 日期：2026-12-29
- 代码基线：`0690a3d`（`feat: 让操作员独立运行三条标杆流`）

| PRD 验收标准 | BF-1 | BF-2 | BF-3 | 可复核证据 |
|---|---|---|---|---|
| 工程师发布带运行参数的流程包 | 通过 | 通过 | 通过 | 三个标准包均含 manifest 参数与输出声明，`PackageCatalog` 可发现 |
| 操作员只在 Runner 选包、填参、启动、看结果 | 通过 | 通过 | 通过 | `Operable_Tests.Runner_StandardPackage_OperatorCompletesRunAndGetsOutputs` 覆盖目录发现、表单、运行、输出与报告，不调用 Studio、不编辑流程 JSON |
| 标准运行不打开设计器、不改流程 | 通过 | 通过 | 通过 | 三条流均使用已发布包完成标准运行；另有各一条失败路径验证可行动提示与诊断报告 |

正式复验命令：

```powershell
dotnet test tests/Tests.csproj --no-build --nologo --filter "FullyQualifiedName~Operable_Tests"
```

复验结果：**10/10 通过，0 失败，0 跳过**。其中真实 CLI `run-package` 对每条流连续执行 3 次，共 9 次成功，产生 9 个独立 RunId、9 份成功 JSON 报告和 9 份 Markdown 报告。完整仓库回归为 **158/158 通过**；从代码基线创建干净克隆后，同一 Operable 套件也为 **10/10 通过**。

本结论覆盖 Operable 交接验收，不替代后续干净 Windows 环境的安装、部署与环境预检验收。安装部署证据及其环境边界见 [deployment.md](deployment.md)。v0.3.0 六项发布门槛汇总见 [v0.3.0-release-gate.md](v0.3.0-release-gate.md)。
