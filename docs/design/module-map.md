# Implementation module map

当前代码与目标架构的对照。目标边界以 [`docs/architecture/system.md`](../architecture/system.md) 为准。

| Path | Design notes |
|---|---|
| `src/FlowEngine/FlowRunner.cs` | Execution loop, retry/timeout, If/ForEach/While/TryCatch/InvokeFlow |
| `src/FlowEngine/Expressions/` | DynamicExpresso evaluator |
| `src/FlowEngine/Listeners/` | `IExecutionListener`；目标报告挂接点 |
| `src/ActionSdk/ActionCore.cs` | `IActionHandler`, `ActionRequest.SharedState` |
| `src/ActionSdk/SecretString.cs` | `SecretString`, `SensitiveKeys`, runtime reveal helpers |
| `src/FlowEngine/SnapshotSanitizer.cs` | Snapshot redaction before reports |
| `src/Persistence/flow.schema.json` | Persistence contract；InvokeFlow inputs 与 selector 对象 |
| `src/Persistence/FlowPersistence.cs` | Flow JSON + JSON/Markdown reports |
| `src/FlowDesigner` | 演进为 Studio |
| `src/FlowRunnerGUI` | 收敛为操作员 Runner |
| `src/FlowRunnerCli` | 无人值守宿主；`run` 与 `run-package` |
| `src/Runtime/RuntimeHost.cs` | 三宿主共用组合根：注册动作、加载/发布/运行目录包、注入 FlowLoader、写报告 |
| `src/Persistence/FlowPackage.cs` | 目录包 manifest 加载与运行参数合并 |
| `src/Persistence/FlowPackagePublisher.cs` | 目录包发布、子流程复制、资产收集与秘密字段校验 |
| `src/ActionBrowser` | Playwright 网页动作包，服务 BF-1 |
| `src/ActionData` | CsvHelper + ClosedXML 表格包，服务 BF-2 |
| `src/ActionDesktop` | FlaUI UIA3 桌面包，服务 BF-3 |
| `samples/bf3/Bf3Client` | BF-3 本地 Windows 录入客户端 |
| `samples/` | Golden example flows |
| `tests/` | Unit + sample E2E |

决策：

- [`ADR-0001`](../../decisions/ADR-0001-v0.2-engine-contracts.md) 引擎契约
- [`ADR-0002`](../../decisions/ADR-0002-studio-runtime-runner.md) 产品面
- [`ADR-0003`](../../decisions/ADR-0003-flow-package-contract.md) 目录包
- [`ADR-0004`](../../decisions/ADR-0004-action-packs-and-selectors.md) 动作包与选择器
- [`ADR-0005`](../../decisions/ADR-0005-step-diagnostics-and-reports.md) 诊断与报告
