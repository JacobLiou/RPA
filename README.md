# RPA Platform

面向工程师的专业 RPA 平台：工程师构建、调试并发布自动化业务流，操作员在配置完成后运行这些流程。当前代码基线仍是 JSON 流程引擎，支持 C# 动作、Python 脚本、变量传递、日志与报告。

Agent 工作方式见 [AGENTS.md](AGENTS.md)。Cursor 通过 `.cursor/rules/agents-contract.mdc` 在每次会话强制先读该文件。工程知识地图见 [docs/README.md](docs/README.md)。

## 当前能力

- 流程引擎：顺序 / If / ForEach / While / TryCatch / InvokeFlow
- 表达式：`{{Var}}` 插值、If 条件表达式、输入 `=` 求值
- 动作：文件、HTTP、断言、延时、进程、SetVariable、Break/Continue、RunScript、Playwright 浏览器动作、CSV/Excel 表格动作、FlaUI 桌面动作
- 凭据：Windows Credential Manager、GetCredential、`credential:<target>` 引用、快照/日志/报告脱敏
- 宿主：CLI、WPF 设计器、WPF 运行器，共用 Runtime
- 调试：断点、单步、步骤快照

## 仓库结构

```text
AGENTS.md          Agent 操作契约与上下文路由
docs/              意图 / PRD / 规格 / 架构 / 设计 / 验证
decisions/         ADR
tasks/             版本任务与未完项
src/               实现
tests/             可执行验证
samples/           示例流程与脚本
knowledge/         辅助知识
.agent/            运行期上下文（不入库）
```

## 构建与测试

需要 .NET 9 SDK。脚本样例需要本机 Python（`python`、`python3` 或 Windows `py` 均可）。

```powershell
dotnet build RpaPlatform.sln
dotnet test tests/Tests.csproj
```

运行示例：

```powershell
dotnet run --project src/FlowRunnerCli -- run samples/flow-01-basic.json
dotnet run --project src/FlowRunnerCli -- run samples/bf1/flow.json
dotnet run --project src/FlowRunnerCli -- run samples/bf2/flow.json
dotnet run --project src/FlowRunnerCli -- run samples/bf3/flow.json
powershell -File samples/run-demos.ps1
dotnet run --project src/FlowRunnerCli -- run-package samples/packages/bf1-web-invoice
dotnet run --project src/FlowRunnerCli -- run-package samples/packages/bf2-invoice-clean
dotnet run --project src/FlowRunnerCli -- run-package samples/packages/bf3-desktop-entry
```

BF-1 需先按 [samples/README.md](samples/README.md) 配置 Windows 凭据。更多可运行案例与标准包重建命令见该文档。打开 `RpaPlatform.sln` 可启动 Studio（`FlowDesigner`）或操作员 Runner（`FlowRunnerGUI`）。Studio 可加载标杆流和 `samples/demos` 流程并调试运行、发布目录包；Runner 扫描发布目录（配置键 `Runner:PackageDirectory`，默认 `packages`，可指向 `samples/packages` 体验），操作员选包、填参、启动并查看成功/失败、输出文件与诊断报告。

## Windows 发布

```powershell
powershell -File eng/package-release.ps1 -Version 0.3.0
```

生成 `win-x64` 的 Studio / Runner / CLI 目录包、ZIP 和 SHA256。安装与操作见 [部署指南](docs/release/deployment.md)，版本说明见 [v0.3.0 发布说明](docs/release/v0.3.0.md)，升级见 [升级说明](docs/release/upgrade-v0.2-v0.3.md)，限制见 [已知问题](docs/release/known-issues.md)，六项发布门槛证据见 [发布门槛验收报告](docs/verification/v0.3.0-release-gate.md)。

## 文档入口

| 类型 | 路径 |
|---|---|
| 产品战略 | [docs/intention/product-strategy.md](docs/intention/product-strategy.md) |
| 用户角色 | [docs/intention/personas.md](docs/intention/personas.md) |
| 标杆业务流 | [docs/prd/benchmark-flows.md](docs/prd/benchmark-flows.md) |
| 验收标准 | [docs/prd/acceptance.md](docs/prd/acceptance.md) |
| PRD v0.1 | [docs/prd/v0.1.md](docs/prd/v0.1.md) |
| 系统架构 | [docs/architecture/system.md](docs/architecture/system.md) |
| 架构决策 | [decisions/ADR-0002-studio-runtime-runner.md](decisions/ADR-0002-studio-runtime-runner.md) |
| 流程契约 | [docs/spec/flow-dsl.md](docs/spec/flow-dsl.md) |
| v0.2 决策 | [decisions/ADR-0001-v0.2-engine-contracts.md](decisions/ADR-0001-v0.2-engine-contracts.md) |
| v0.2 任务 | [tasks/v0.2-backlog.md](tasks/v0.2-backlog.md) |
