# 可运行案例 Demo

所有流程都从仓库根目录运行。输出默认写到 `demo-output/`，报告写到 `demo-output/reports/` 或 `run-reports/`。

## 一键复跑

```powershell
powershell -File samples/run-demos.ps1
```

只跑离线能力与数据案例：

```powershell
powershell -File samples/run-demos.ps1 -Suite core
```

连续复跑 3 次：

```powershell
powershell -File samples/run-demos.ps1 -Repeat 3
```

单条流程：

```powershell
dotnet run --project src/FlowRunnerCli -- run samples/demos/d04-web-portal/flow.json --param Headless=true
```

Studio 中可直接加载同一批 `flow.json` 做编排和断点调试。

## 标杆流

BF-1 运行前，在 Studio 工具栏打开“凭据”，创建目标为 `RpaPlatform.Samples/BF1` 的 Windows 凭据。用户名为 `ada`，密码使用任意非空测试值；本地演示页只检查用户名和密码非空。也可通过 `--param LoginTarget=<target>` 选择其他凭据目标。流程和发布包只保存目标，不保存密码。

| ID | 路径 | 场景 |
|---|---|---|
| BF-1 | `samples/bf1/flow.json` | 网页登录、查询、提取、导出 |
| BF-2 | `samples/bf2/flow.json` | CSV 清洗、Excel 写回与回读 |
| BF-3 | `samples/bf3/flow.json` | Windows 客户端录入核对 |

## 扩展 Demo

| ID | 路径 | 场景 | 依赖 |
|---|---|---|---|
| D01 | `samples/demos/d01-control-flow/flow.json` | While / ForEach / Continue / Break / TryCatch / InvokeFlow | 无 UI |
| D02 | `samples/demos/d02-script-summary/flow.json` | CSV + Python 汇总有效/无效行 | Python / `py` |
| D03 | `samples/demos/d03-expense-reconcile/flow.json` | 发票与回款双表核对，输出匹配 Excel 与异常 CSV | 无 UI |
| D04 | `samples/demos/d04-web-portal/flow.json` | 本地门户登录、筛选、提取、导出 CSV | Edge |
| D05 | `samples/demos/d05-desktop-batch/flow.json` | 桌面客户端按 CSV 批量录入并核对条数 | Bf3Client |
| D06 | `samples/demos/d06-cross-channel/flow.json` | 先清洗 CSV，再回查网页门户 | Edge |
| D07 | `samples/demos/d07-parameterized-query/flow.json` | 用参数覆盖查询关键字和状态 | Edge |
| D08 | `samples/demos/d08-failure-diagnostics/flow.json` | 故意失败，用于查看选择器与截图诊断 | Edge，期望失败 |

D07 可用参数：

```powershell
dotnet run --project src/FlowRunnerCli -- run samples/demos/d07-parameterized-query/flow.json --param Query=Linus --param StatusFilter=paid --param ExpectedStatus="Found 1" --param Headless=true
```

旧引擎样例仍保留在 `samples/flow-01-basic.json` 等文件中，适合只验证 DSL。

## 已发布目录包

| 标杆流 | 包目录 | 默认输出 |
|---|---|---|
| BF-1 | `samples/packages/bf1-web-invoice` | JSON 查询结果与截图 |
| BF-2 | `samples/packages/bf2-invoice-clean` | 清洗后的 CSV 与 Excel |
| BF-3 | `samples/packages/bf3-desktop-entry` | 桌面客户端结果截图 |

Runner 将 `Runner:PackageDirectory` 指向 `samples/packages` 后即可发现三条标准包。CLI 也可直接复跑：

```powershell
dotnet run --project src/FlowRunnerCli -- run-package samples/packages/bf1-web-invoice
dotnet run --project src/FlowRunnerCli -- run-package samples/packages/bf2-invoice-clean
dotnet run --project src/FlowRunnerCli -- run-package samples/packages/bf3-desktop-entry
```

BF-1 需要先配置前文所述凭据。可用 `--param LoginTarget=<target>` 覆盖目标；各包输出参数可用 `--param` 指向包外目录。

Studio 打开流程后可点「发布」，导出 `manifest.json` + `flows/` + `assets/`。也可通过 CLI 重建标准包（目标目录会被清空后重建）：

```powershell
dotnet run --project src/FlowRunnerCli -- publish samples/bf1/flow.json samples/packages/bf1-web-invoice
dotnet run --project src/FlowRunnerCli -- publish samples/bf2/flow.json samples/packages/bf2-invoice-clean
dotnet run --project src/FlowRunnerCli -- publish samples/bf3/flow.json samples/packages/bf3-desktop-entry
```

含明文密码的流程会被拒绝发布。
