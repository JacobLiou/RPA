# ADR-0004：动作包与选择器模型

- Status: Accepted
- Date: 2026-12-24
- Related: `docs/architecture/action-packs.md`、`docs/prd/benchmark-flows.md`

## 背景

三条标杆流分别需要网页、表格和 Windows 桌面能力。当前内置动作无法构建这些流。选择器若做成一种万能模型，会把浏览器 DOM 与桌面 UIA 缠在一起。

## 决策

1. 新增三个动作包，引擎不引用其第三方库：
   - `ActionBrowser`：Microsoft.Playwright，服务 BF-1
   - `ActionData`：CsvHelper + ClosedXML，服务 BF-2
   - `ActionDesktop`：FlaUI UIA3，服务 BF-3
2. 浏览器默认可用 `channel: "msedge"`。
3. 会话进入 `SharedState`：`browser:default`、`desktop:default`。
4. 选择器保存为步骤 `inputs.selector` JSON。浏览器与桌面选择器模型分开。
5. BF-2 写回系统时，通过 `InvokeFlow` 复用 BF-1 或 BF-3，而不是在数据包装一套 UI 动作。
6. 动作包最小集以标杆流为准。录制器、图像识别不进入本轮必达范围。

## 后果

- schema 需允许 `inputs.selector` 为对象。
- Studio 需要两套选择器编辑与高亮。
- 失败诊断必须带回 selector 与截图，见 ADR-0005。

## 非目标

本 ADR 不引入 Selenium 作为主浏览器栈，也不把桌面自动化建立在图像匹配上。
