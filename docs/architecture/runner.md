# Runner architecture

Runner 是操作员界面，基于现有 `src/FlowRunnerGUI` 收敛。操作员不编排流程，不改选择器。

## 实现状态

已收敛为操作员 Runner。工程师调试器能力（断点、单步、日志倾倒、变量快照、直接打开原始 JSON）已移除，调试统一在 Studio。

操作员侧由三个可测服务支撑（`src/FlowRunnerGUI/Services`）：

- `PackageCatalog`：扫描发布目录，只列出含 `manifest.json` 且可加载的目录包；损坏的包跳过。
- `PackageParameterForm`：按 manifest 参数生成表单字段（预填默认值、必填标记），收集操作员覆盖值；空的可选字段回落到 manifest 默认值。
- `OperatorRunService`：经 `RuntimeHost.RunPackageAsync` 执行，产出 `OperatorRunOutcome`（成功/失败、输出文件、操作员可读失败原因、诊断报告路径）。
- `RunnerPreflightService`：选择包时和启动前检查 .NET、Edge、Python、凭据、输入文件、桌面客户端及 .NET 伴随文件、输出路径；失败项阻断运行，非当前包所需依赖显示跳过。

发布目录约定：配置键 `Runner:PackageDirectory`（`appsettings.json`，默认 `packages`，相对路径按工作目录解析）；界面可浏览切换目录并刷新。报告写入工作目录下 `run-reports/`。

## 主路径

1. 列出本机已发布目录包
2. 按 `manifest.json` 生成参数表单
3. 调用 Runtime 启动入口流程
4. 展示成功或失败、输出文件、操作员可读失败原因
5. 提供把诊断报告交给工程师的入口

## 界面约束

- 不提供改步骤、改选择器、断点、单步
- 不展示选择器细节和完整变量倾倒作为主视图
- 失败时给出可行动原因，例如“登录失败，请联系工程师并附上本次报告”
- 一次标准运行不需要打开 Studio

这对应 Operable 验收：操作员只在 Runner 里选流程、填参数、启动、看结果。

## 包发现

Runner 扫描约定的本机发布目录，读取每个子目录中的 `manifest.json`。没有 manifest 的原始 flow JSON 不出现在操作员列表中。工程师调试仍走 Studio 或 CLI。

## CLI 对应能力

CLI 保留无人值守路径：

```text
FlowRunnerCli run <flowPath>
FlowRunnerCli run-package <packageDir> --param key=value
```

验收连续复跑 3 次，优先走 CLI `run-package`，避免把 Runner 手工点击当成唯一证据。

## 与 Studio 的分工

| 事项 | Studio | Runner |
|---|---|---|
| 编辑流程 | 是 | 否 |
| 调试 | 是 | 否 |
| 发布目录包 | 是 | 否 |
| 填写本次运行参数 | 可在调试时填写 | 是，主路径 |
| 查看工程师诊断报告 | 是 | 提供入口，主视图仍是操作员摘要 |
