# Project overview

- Product: 面向工程师的专业 RPA 平台；工程师构建业务流，操作员负责运行
- Goal: 成熟强大的 RPA 平台，可构建一系列自动化业务流
- Stack: .NET 9, WPF, JSON flow DSL, Python script host
- Solution: `RpaPlatform.sln`
- Status: v0.1 MVP 已完成；v0.2 Sprint 1 引擎增强（SharedState、Listener、表达式、循环、InvokeFlow）已落地
- Next product theme: 能操作真实软件的 RPA；标杆流为网页登录填报导出、Excel/CSV 清洗写回、Windows 客户端录入核对
- Benchmark flows: [docs/prd/benchmark-flows.md](../prd/benchmark-flows.md)
- Acceptance: [docs/prd/acceptance.md](../prd/acceptance.md)
- Architecture: [docs/architecture/system.md](../architecture/system.md)
- Contract status: schema, SecretString/sanitization, and Studio identity save are in place
- Runtime: `src/Runtime` 已被 CLI / Designer / GUI 共用
- ActionBrowser: `src/ActionBrowser` 已落地；样例 `samples/bf1/flow.json` 可复跑 BF-1
- ActionData: `src/ActionData` 已落地；样例 `samples/bf2/flow.json` 可复跑 BF-2
- ActionDesktop: `src/ActionDesktop` 已落地；样例 `samples/bf3/flow.json` 可复跑 BF-3
- Studio: `src/FlowDesigner` 已支持完整 DSL 编排与断点调试
- Next planning step: Runner 操作员路径与目录包发布

Canonical code lives in `src/`. Executable evidence lives in `tests/`. Sample flows live in `samples/`.
