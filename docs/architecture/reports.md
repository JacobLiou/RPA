# Reports architecture

报告服务两类读者，共用同一 `RunId`。决策见 [ADR-0005](../../decisions/ADR-0005-step-diagnostics-and-reports.md)。

## 两种报告

| 读者 | 内容 | 用途 |
|---|---|---|
| 工程师 | HTML 步骤树 + JSON 全量诊断 | 定位失败步骤、selector、截图、关键变量 |
| 操作员 | 成功/失败摘要、输出文件、可行动原因 | 完成一次标准运行，必要时把报告交回工程师 |

当前 Persistence 只写 JSON + Markdown 表，没有步骤树、截图和操作员摘要。

## 诊断附件

Real RPA 失败验收要求看到步骤、现场截图或选择器信息、关键变量。因此 `StepExecutionResult` 增加诊断附件，例如：

```text
Diagnostics
  screenshotPath
  selector
  location    # URL 或窗口标题
```

浏览器失败写 URL + selector + 截图。桌面失败写窗口标识 + selector + 截图。数据流动作失败写文件路径与核对字段。

## 生成方式

报告由 Runtime 注册的 `IExecutionListener` 生成，宿主不再各自拼接报告文本。

- `OnAfterStepAsync`：收集失败诊断与截图
- `OnFlowEndAsync`：写出工程师 HTML/JSON 与操作员摘要

现有 JSON 报告保留，作为机器可读证据。Markdown 可继续作为轻量文本记录。HTML 步骤树是工程师主报告。

## 脱敏

两种报告写出前都走统一脱敏。操作员摘要默认不展示选择器细节和完整变量表。工程师报告可展示选择器与变量，但密码类字段仍为 `***`。

## 验收对应

- Real RPA：失败时工程师能从 Studio 或诊断报告看到步骤、截图或选择器、关键变量
- Operable：操作员在 Runner 看到成功/失败和输出；需要排障时把同一 RunId 的诊断报告交给工程师
- 连续复跑 3 次：每次运行产生独立 RunId 与报告文件，CLI 或测试可据此断言三次成功
