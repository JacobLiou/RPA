# ADR-0002：产品面拆分（Studio / Runtime / Runner）

- Status: Accepted
- Date: 2026-12-24
- Related: `docs/architecture/system.md`、`docs/intention/personas.md`、`docs/prd/acceptance.md`

## 背景

产品已确认：第一用户是工程师，操作员在流程配置完成后运行。当前 `FlowDesigner` 是编排器，`FlowRunnerGUI` 是工程师调试器，缺少操作员 Runner。三个宿主各自组合引擎与动作注册。

## 决策

1. `FlowDesigner` 升级为 Studio：编排、调试、发布。
2. 新增 `src/Runtime` 作为三宿主共用组合根。
3. `FlowRunnerGUI` 收敛为操作员 Runner。
4. `FlowRunnerCli` 保留为无人值守与验收复跑宿主。
5. 当前 GUI 中的断点、单步、变量监视迁入 Studio。

不采用“保留调试 GUI 再新增独立 Runner”，也不采用“单一应用内切换工程师/操作员模式”。

## 后果

- Studio 与 Runner 体验分离，同一 Runtime 执行。
- 现有 FlowRunnerGUI 的调试主路径会改变，这是有意的产品面调整。
- 实现前先抽出 Runtime，避免三个宿主继续分叉。

## 非目标

本 ADR 不规定录制器、Orchestrator 或多租户控制台。
