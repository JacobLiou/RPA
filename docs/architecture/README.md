# Architecture

目标架构：工程师用 Studio 构建并发布目录包，Runtime 执行，操作员用 Runner 运行。当前代码仍是引擎层实现。

- [system.md](system.md) — 目标结构、模块边界、契约冲突、实现顺序
- [runtime.md](runtime.md) — 三宿主共用组合根
- [studio.md](studio.md) — 工程师工作台
- [runner.md](runner.md) — 操作员运行面
- [action-packs.md](action-packs.md) — 浏览器 / 数据 / 桌面动作包与选择器
- [flow-package.md](flow-package.md) — 目录包契约
- [credentials.md](credentials.md) — 凭据与脱敏
- [reports.md](reports.md) — 工程师诊断报告与操作员摘要
- [landscape-analysis.md](landscape-analysis.md) — 与知名 RPA 产品对照

决策：

- [ADR-0002](../../decisions/ADR-0002-studio-runtime-runner.md) Studio / Runtime / Runner
- [ADR-0003](../../decisions/ADR-0003-flow-package-contract.md) 目录包
- [ADR-0004](../../decisions/ADR-0004-action-packs-and-selectors.md) 动作包与选择器
- [ADR-0005](../../decisions/ADR-0005-step-diagnostics-and-reports.md) 诊断与双读者报告
