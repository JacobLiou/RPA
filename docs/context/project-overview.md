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
- Next planning step: re-sequence implementation from the accepted architecture; do not start from the old v0.2 backlog order

Canonical code lives in `src/`. Executable evidence lives in `tests/`. Sample flows live in `samples/`.
