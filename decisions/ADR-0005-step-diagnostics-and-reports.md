# ADR-0005：步骤诊断附件与双读者报告

- Status: Accepted
- Date: 2026-12-24
- Related: `docs/architecture/reports.md`、`docs/prd/acceptance.md`、`decisions/ADR-0001-v0.2-engine-contracts.md`

## 背景

Real RPA 失败验收要求看到步骤、现场截图或选择器信息、关键变量。Operable 要求操作员看到可行动的成功/失败结果。当前 `StepExecutionResult` 只有输入/输出/变量快照与错误文本，报告是 JSON + Markdown 表。

## 决策

1. `StepExecutionResult` 增加诊断附件，至少包含 `screenshotPath`、`selector`、`location`（URL 或窗口标题）。
2. 同一 `RunId` 产出两种报告：
   - 工程师：HTML 步骤树 + JSON 全量诊断
   - 操作员：成功/失败摘要、输出文件、可行动原因
3. 报告由 Runtime 注册的 `IExecutionListener` 生成。
4. 写出前执行 ADR-0001 D3 脱敏。操作员摘要默认不展示选择器细节。
5. 现有 JSON 报告保留为机器可读证据。

## 后果

- 这是引擎结果契约增量，Persistence、Studio、Runner 都要消费新字段。
- UI 动作失败路径必须采集截图；没有截图能力前，不能宣称 Real RPA 失败验收已满足。
- 连续复跑 3 次以独立 RunId 报告为证据。

## 非目标

本 ADR 不引入远程报告中心或 SQLite 运行历史作为本轮必达项。
