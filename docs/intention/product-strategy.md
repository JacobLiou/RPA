# 成熟 RPA 产品战略（PM 视角）

状态：草案，供产品讨论，不作为当前 Sprint 的实现指令。  
日期：2026-12-24

## 1. 我们现在有什么

当前交付物是 **通用自动化工作流引擎 + 设计器/运行器**。它能编排步骤、传变量、调试、出报告。它还不能稳定操作真实业务软件的界面，因此还不能称为完整 RPA 产品。

## 2. Power Automate 是不是 RPA

是，但不只是。

- Gartner 2025 RPA Magic Quadrant 将 Microsoft 列为 Leader。
- Microsoft 自己把 Power Automate 描述为同时包含 DPA、RPA 与 AI。
- **Cloud flows**：连接器 / API，属于数字流程自动化（DPA）和 iPaaS。
- **Desktop flows（Power Automate Desktop）**：操作桌面与网页界面，这是 RPA。

结论：对标 Power Automate，不能只学它的云连接器，也不能只学它的桌面点击。成熟产品要同时回答“有 API 怎么办”和“没 API 怎么办”。

## 3. 品类边界

| 品类 | 工作位置 | 代表 |
|---|---|---|
| RPA | 无稳定 API 的界面 | UiPath、PAD、OpenRPA |
| DPA / iPaaS | 云应用与 API | Power Automate Cloud、n8n |
| 测试自动化 | 验证软件行为 | Robot Framework、Playwright |
| Agentic Automation | AI 决策 + 机器人执行 | UiPath Maestro、Automation Anywhere APA |

## 4. 建议定位

不要以当前团队规模对标 UiPath 全家桶。推荐路径：

1. 先把内核做硬（已基本完成）。
2. 做成 **Windows 上可交付的专业级桌面 RPA**：UI 自动化、凭据、报告、本地调度。
3. 有稳定使用后再做团队级编排与治理。
4. AI 作为增强层，执行层保持可审计。

## 5. 产品原则

1. 先可靠执行，再智能决策。
2. 有 API 走 API，没 API 才走 UI。
3. 流程是可版本、可复用、可审计、可交接的资产。
4. 失败必须能定位到步骤、Selector、截图和变量。
5. Agent 理解目标，Robot 完成操作。

## 6. 阶段结果，而非功能堆砌

| 阶段 | 用户能完成的工作 |
|---|---|
| Engine | 编排并调试 JSON 流程 |
| Real RPA | 操作真实网页/桌面并产出业务结果 |
| Operable | 非作者可值守运行并排障 |
| Team | 多人共享流程资产、权限与审计 |
| Intelligent | 文档理解与智能体调用，执行仍可追溯 |

## 7. 明确不做（当前阶段）

- 先做多租户 Orchestrator
- 先做 Agentic 品牌包装
- 先堆大量动作数量
- 用通用工作流引擎替换自研 RPA 内核

## 8. 下一步产品工作

在继续写功能前，先确认三件事：

1. 第一目标用户是谁：内部工程师、测试、还是业务操作员。
2. 三条必须跑通的标杆业务流程是什么。
3. “Real RPA” 的验收标准：稳定性、失败可解释、非作者可复跑。
