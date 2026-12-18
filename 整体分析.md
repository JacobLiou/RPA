我已经完整阅读了您的项目（PRD、任务清单、头脑风暴、全部核心源码、样例流程和测试）。下面结合 **OpenRPA、taskt、Robot Framework/Robocorp、UiPath、Power Automate** 等知名开源/商业 RPA，给出一版深度对标分析。

---

# 一、项目现状盘点

## 1.1 架构与完成度

您的解决方案结构清晰，与 PRD 第 8 节的模块划分完全落地：

| 模块 | 状态 | 说明 |
|---|---|---|
| `ActionSdk` | ✅ 完成 | `IActionHandler` + `RpaAction` 特性 + `ActionRegistry` 反射注册 |
| `FlowEngine` | ✅ 完成 | 顺序/If/ForEach/TryCatch、超时、重试、断点、单步、变量快照 |
| `ActionBuiltin` | ✅ 7 个动作 | Delay、SetVariable、ReadFile、WriteFile、AssertEquals、HttpRequest、LaunchProcess |
| `ScriptHost` | ✅ 完成（选了 Python） | 进程隔离 + 路径沙箱 + 敏感键脱敏 |
| `Persistence` | ✅ JSON + Schema 校验 | 运行报告 JSON/Markdown；**SQLite 运行记录未做**（TASK-5002） |
| `FlowDesigner` / `FlowRunnerGUI` | ✅ 双 UI | 图形化设计器 + MVVM 运行器（含断点调试，见 git log） |
| `Tests` | ✅ ~25 个测试 | 含 E2E 样例流程，超过 PRD 验收线 |

**结论：v0.1 MVP 目标已达成，引擎工程质量在同类开源项目早期版本中属于上乘**（结构化日志 scope、每步输入/输出/变量三快照、断点门闩 `StepGate` 这些细节，taskt 早期都没有）。

## 1.2 一句话定位

您目前造出的是一个 **"通用自动化工作流引擎 + 编辑器"**，能力约等于 Robot Framework 内核或 taskt 的引擎层；但距离"RPA 工具"还差最关键的一层——**UI 自动化动作生态**。这正是下文对标分析的主线。

---

# 二、对标对象总览

| 项目 | 技术栈 | 与您的相关度 | 核心借鉴价值 |
|---|---|---|---|
| [OpenRPA](https://github.com/open-rpa/openrpa) | .NET / WPF | ★★★★★ 同为 C# 桌面 RPA | **Selector 模型、录制器、UIA 动作、OpenFlow 编排** |
| [taskt](https://github.com/saucepleez/taskt) | .NET / WinForms | ★★★★★ 架构几乎同构 | **命令元数据驱动 UI、~150 命令生态、变量引擎** |
| [Robot Framework](https://github.com/robotframework/robotframework) + [RPA.Framework](https://github.com/robocorp/rpaframework) | Python | ★★★★ 测试自动化场景重叠 | **库生态策略、Listener 钩子、log.html 报告（行业金标准）** |
| [Robocorp](https://github.com/robocorp)（现 Sema4.ai） | Python | ★★★ | **环境隔离（RCC）、Work Items 模式、开发者优先** |
| [UiPath](https://www.uipath.com)（商业） | .NET | ★★★★ 产品形态标杆 | **Selector 金标准、Orchestrator、REFramework、Marketplace** |
| [Power Automate Desktop](https://www.microsoft.com/power-automate)（商业，Windows 免费） | .NET | ★★★ | **动作分组 UX、类型化变量、表达式语言** |
| [Elsa Workflows](https://github.com/elsa-workflows/elsa-core) | .NET | ★★ 头脑风暴中点名 | 见 §4.1 的明确结论 |
| [FlaUI](https://github.com/FlaUI/FlaUI) | .NET | ★★★★★ 头脑风暴中点名 | 见 §4.2 的明确结论 |

---

# 三、分维度深度对标

## 3.1 引擎与 DSL —— 您做得最好的部分，保持自研

**业界现状**：OpenRPA 自研引擎、taskt 自研引擎、UiPath 早期基于 Windows Workflow Foundation 后转自研。**RPA 领域几乎没人用通用工作流引擎**，原因：RPA 步骤是"短平快"的动作执行 + 丰富的单步策略（超时/重试/截屏/继续），而非服务端长事务。

**您的现状**：`FlowRunner` 约 540 行，已覆盖：

```320:340:FlowEngine/FlowRunner.cs
            switch (step.Type.ToLowerInvariant())
            {
                case "if":
                    await ExecuteIfAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                case "foreach":
                    await ExecuteForEachAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                case "trycatch":
                    await ExecuteTryCatchAsync(step, context, cancellationToken);
                    result.Status = StepStatus.Success;
                    break;
                default:
                    await ExecuteActionStepAsync(step, context, result, cancellationToken);
                    break;
            }
```

控制流、重试（`ExecuteStepWithPolicyAsync`）、超时（linked CTS）、断点（`CheckBreakpoint` + `StepGate`）都已具备。

**差距与建议**（按优先级）：

1. **无子流程调用（P0）**。UiPath 的 `Invoke Workflow`、taskt 的 `RunTask`、Robot Framework 的关键字复用，是流程资产化的根基。您的引擎加一个 `InvokeFlow` 内置动作（加载子流程 JSON → 递归调用 `FlowRunner.RunAsync` → 输出映射回父上下文）成本极低，收益极大。
2. **无表达式引擎（P0）**。当前 `If` 只能对解析后的值做真值判断（`ConvertToBoolean`），无法写 `{{Count}} > 3 && {{Status}} == "ok"`。Power Automate 和 UiPath（内嵌 VB 表达式）都把表达式作为一等公民。建议引入 [DynamicExpresso](https://github.com/dynamicexpresso/DynamicExpresso) 或 NCalc，先只用于 `If.condition` 和 `SetVariable.value`，风险可控。
3. **TryCatch 语义缺陷（P1）**。当前 catch 的触发依赖子步骤 `OnError=Stop` 的 `shouldStop` 传播，且 **catch 块拿不到异常信息**——UiPath 有 `exception` 变量、Robot Framework 有 `${ERROR}`。建议在 `ExecuteTryCatchAsync` 捕获时把 `ErrorCode/ErrorMessage` 写入 `context.Variables["LastError"]`。
4. **步骤结果平铺、无层级（P1）**。所有嵌套子步骤的结果都平铺在 `context.StepResults`，`StepExecutionResult` 没有 `ParentStepId`。流程一嵌套，报告里就看不出归属。Robot Framework 的 log.html 之所以是标杆，核心就是**可折叠的步骤树**。加 `ParentStepId` + 报告按树渲染即可。
5. **重试历史丢失（P2）**：

```286:291:FlowEngine/FlowRunner.cs
            if (i < attempts - 1 && context.StepResults.Count > 0)
            {
                context.StepResults.RemoveAt(context.StepResults.Count - 1);
            }
```

失败 attempt 被直接删除。UiPath/OpenRPA 会保留每次 attempt 供审计。建议改为 `result.Attempt = i` 标记而非删除。

6. **变量作用域（P2）**：所有变量全局，`ForEach` 的 `itemName` 循环后泄漏。UiPath 有 Sequence 级作用域。可在进入控制流节点时快照变量字典、退出时还原（白名单保留输出）。

## 3.2 动作生态 —— 数量差距可以追，结构您已经对了

**业界数量级**：taskt ~150 命令；UiPath 官方 600+ Activity + Marketplace 数千；RPA.Framework 数十个库。

**您的现状**：7 个动作。但 **`ActionMetadata`（名称/说明/输入输出参数定义）的设计与 taskt 的命令元数据、UiPath 的 Activity 设计器标注是同构的**——这是正确的地基，生态只是堆量问题。

**按您 PRD 自己列的场景，缺失动作的优先级清单**：

| PRD 场景 | 需要但缺失的动作 | 推荐实现 |
|---|---|---|
| 数据处理自动化（读文件→转换→**入库**/导出） | **数据库动作**（SqlQuery/SqlExecute）、**CSV/Excel**（ReadExcel/WriteExcel）、**JSON 查询**（JsonPath） | Dapper + ClosedXML + JsonPath.Net，全是 NuGet 现成包 |
| 自动化测试（登录→调接口→校验→报告） | 已有 HttpRequest/AssertEquals；缺 **断言族**（AssertContains/AssertGreater/AssertJsonPath） | 半天工作量 |
| 运维自动化（采集日志→关键字→告警） | **邮件动作**（SendMail）、**正则提取**、**文件监视** | MailKit + 正则动作 |
| 通用 | GetClipboard/SetClipboard、GetEnvironmentVariable、WaitForFile、KillProcess、TakeScreenshot | 各几十行代码 |

**一个代码级发现**：`SetVariableAction` 的元数据声明了输入参数 `name`，但实现完全没用它，固定输出 `value` 键——设计器里会出现一个"死参数"。建议要么删掉 `name`，要么改为直接按 `name` 写变量（更符合"Set Variable"的直觉）。

## 3.3 UI 自动化 —— 最大差距，RPA 的"主战场"（P0 中的 P0）

**这是您与所有知名 RPA 的本质差距。** RPA 存在的意义就是操作**没有 API 的桌面/网页应用**；您目前只有 `LaunchProcess`，连一个 UI 操作动作都没有。

**业界三层能力模型**（UiPath/OpenRPA/taskt 均如此）：

| 层 | 技术 | 开源方案 | 说明 |
|---|---|---|---|
| 桌面 UI | Windows UIA2/UIA3 | **FlaUI**（MIT，活跃）；OpenRPA 自封装 UIA | 覆盖 Win32/WPF/WinForms/Office |
| 浏览器 | CDP / WebDriver | **Playwright for .NET**（微软官方，自带 codegen 录制）；Selenium | 新项目首选 Playwright |
| 图像兜底 | 模板匹配/OCR | SikuliX 思路 / EmguCV / PaddleOCR | 用于 Citrix/远程桌面/老应用 |

**比库更重要的是 Selector 模型**。UiPath 的核心资产就是 selector（XML 描述"窗口→控件树路径"，支持属性匹配、通配符、anchor 锚点、模糊匹配）。OpenRPA 的实现值得直接研读：selector 是一条 `SelectorItem[]` 链，每项带多属性条件，运行时逐级解析 + 失败高亮。

**建议的动作包设计**（与现有 DSL 无缝衔接）：

```json
{
  "id": "step_click_login",
  "type": "CallMethod",
  "action": "UiClick",
  "inputs": {
    "selector": {
      "window": { "title": "*登录*", "processName": "erp" },
      "path": [
        { "controlType": "Pane", "automationId": "loginPanel" },
        { "controlType": "Button", "name": "登录" }
      ]
    },
    "clickType": "single",
    "highlightMs": 500
  },
  "timeoutMs": 10000,
  "retry": 2,
  "onError": "Stop"
}
```

selector 作为普通 JSON 存进步骤，天然兼容您现有的 Schema 校验、变量插值（`"name": "{{ButtonName}}"`）和快照机制。

**落地顺序建议**：先做浏览器包（Playwright，一周可见效，且自带 `codegen` 录制器可直接生成 selector），再做桌面包（FlaUI UIA3），图像识别放到 v1.0 后按需。

## 3.4 录制器 —— v1.0 的体验分水岭，现在不急

taskt、OpenRPA、UiPath 都有录制器，它是"业务人员能用起来"的分水岭。但录制器依赖 selector 模型先行（录制的产物就是 selector 序列）。技术路径：
- 浏览器：Playwright `codegen` 思路，注入 JS 监听事件 → 生成步骤 JSON；
- 桌面：UIA Focus Changed / Structure Changed 事件 → 反解 selector（OpenRPA 的 `Recorder` 插件可直接参考）。

**建议：P2，等 selector 模型稳定后再做。**

## 3.5 编排、调度与无人值守 —— MVP 不做是对的，但要预留接口

**业界格局**：UiPath Orchestrator（机器人注册/队列/触发器/资产）、OpenRPA + OpenFlow（开源对应物）、Robocorp Control Room。

**您的现状**：有 `FlowRunnerCli`，已可被 Windows 任务计划程序调用——这是最小可用调度。建议的演进路径：

1. **P1：触发器层**。在 CLI 上加 `--watch`（文件监视）和 `--cron`，或独立 `FlowScheduler` 进程。OpenRPA 的 Detector 插件（文件/邮件/队列触发）是参考。
2. **P1：无人值守运行模式**。CLI 静默运行 + 退出码语义化（0 成功 / 2 业务失败 / 3 引擎错误），方便被任何外部调度器集成。
3. **P2：要不要服务端编排？** 若只是"多台机器跑流程"，先学 OpenRPA+OpenFlow 的轻量思路（机器人注册 + 心跳 + 下发流程 JSON）即可，不必上重型平台。

## 3.6 调试与可观测 —— 您的相对优势，继续投资

您已有：断点、单步（`StepGate`）、每步输入/输出/变量三快照、RunId/StepId/ActionName 结构化日志 scope、JSON+MD 报告。这在开源 RPA 早期版本里是超前的。

**再进一步的两个低成本高收益点**：
1. **HTML 报告（P1）**：对标 Robot Framework 的 log.html——单文件、步骤树可折叠、失败步骤自动展开、变量快照可查看。这是"给业务/领导看结果"的关键载体，MD 表格撑不住复杂流程。
2. **Listener 插件点（P1）**：把 `OnStepCompleted`/`OnBeforeStep` 升级为正式接口 `IExecutionListener`（Robot Framework 的 Listener 机制），让日志、报告、监控、截图都成为可插拔监听器，引擎不再硬编码。

## 3.7 凭据与安全 —— 有萌芽，需体系化

**您已做**：Python 脚本路径沙箱、输出敏感键脱敏（`password/token/secret/apikey` → `***`）。

**业界做法**：UiPath Orchestrator Assets（凭据分级下发）、Power Automate 连接（OAuth 托管）、OpenRPA/taskt 用 Windows Credential Manager。

**建议（P1）**：
1. 新增 `GetCredential` 动作，基于 **Windows Credential Manager / DPAPI**，输出标记为 `secret` 类型的变量；
2. `ActionResult` 层面：凡 `secret` 类型变量，在 `InputSnapshot`/`VariableSnapshot` 落盘和日志时统一脱敏（目前只有 RunScript 脱敏，**步骤快照里密码是明文的**——这是一个真实的安全漏洞，`StepExecutionResult.VariableSnapshot` 会原样写入 run-reports JSON）；
3. 把 Python 沙箱的思路推广：`ReadFile`/`WriteFile` 增加允许根目录配置；`HttpRequest` 可选 URL 白名单。
4. **一个隐患**：`RunScriptAction` 把**全部流程变量**合并后经环境变量 `RPA_INPUT_JSON` 传给子进程——既可能泄露敏感变量，又会撞 Windows 环境块 ~32KB 上限。建议改为 stdin 或临时文件传入，并只传白名单变量。

## 3.8 扩展与分发 —— 机制已有，缺"包"的概念

`RegisterFromAssembly` 已支持程序集扫描。下一步对标 UiPath Marketplace（本质是 NuGet feed）和 taskt 的插件文件夹：

1. **P1**：`plugins/` 目录扫描 + `AssemblyLoadContext` 隔离加载（避免插件依赖冲突拖垮宿主）；
2. **P2**：动作包 = NuGet 包约定（`.nupkg` 内含 DLL + metadata.json），CLI 提供 `rpa plugin install`；
3. **P2**：从 `ActionMetadata` 自动生成动作参考文档（Robot Framework 的 libdoc 就是这么做的，文档与代码永不脱节）。

另外，Python 集成建议学 **Robocorp RCC**：为每个流程声明 `conda.yaml`/venv，脚本在隔离环境运行。当前直接调系统 `python`，依赖不可控，换台机器就崩。

---

# 四、直接回答头脑风暴中的三个问题

## 4.1 "看 Elsa 能否作为你的流程引擎内核？" —— **不建议，保持自研**

| 对比 | Elsa | 您的 FlowRunner |
|---|---|---|
| 设计目标 | 服务端**长事务**业务流（审批、订单），含书签/挂起/恢复/关联 | 桌面**短平快**动作执行 |
| 宿主 | ASP.NET + 数据库持久化 | 进程内，零依赖 |
| 设计器 | Web 设计器（很强） | 您已有 WPF 设计器 |
| 单步策略 | 需自行包装超时/重试/断点 | 原生具备 |

**理由**：① RPA 领域主流（OpenRPA/taskt/UiPath）全部自研轻量引擎，因为 RPA 的难点从来不在引擎，而在**动作生态和 UI 自动化**；② 您 540 行的引擎已覆盖 RPA 核心语义，换成 Elsa 反而要适配它的活动模型、背上一个 DB；③ 只有当未来要做**服务端长流程编排**（跨天的人工审批、等待外部事件唤醒）时，Elsa（或 Durable Functions/Temporal）才值得重新评估。

## 4.2 "看 FlaUI 能否满足你的 UI 操作需求？" —— **能，桌面端就选它**

FlaUI 是 .NET 封装 UIA2/UIA3 的事实标准（MIT 许可、持续维护、OpenRPA/taskt 生态都在用 UIA 系）。注意三点：① 新项目直接用 **UIA3**；② FlaUI 只解决"调用"，**selector 存储/解析/高亮模型要自己设计**（参考 OpenRPA）；③ 对 Java 应用、SAP、Citrix 等 UIA 覆盖差的场景，最终需要图像识别兜底（v1.0+ 的事）。浏览器不要走 UIA，直接 **Playwright**。

## 4.3 taskt / OpenRPA 值得抄什么？

- **OpenRPA（重点读源码）**：`Selector`/`SelectorItem` 链式模型与运行时解析；Recorder 插件（UIA 事件 → selector 生成）；Detector 触发器插件体系；与 OpenFlow 的机器人注册协议（做调度时参考）。
- **taskt（重点读设计）**：命令元数据如何驱动属性面板自动生成（您的 `ActionMetadata` + FlowDesigner 属性页已在同一条路上，taskt 走得更远：参数分组、编辑器类型、输入建议）；变量引擎（任意输入嵌套变量）；`RunTask` 子任务调用。

---

# 五、差距矩阵与建议路线图

| 维度 | 现状评分 | 目标 | 优先级 |
|---|---|---|---|
| 引擎控制流 | ●●●●○ | 补 InvokeFlow/While/Break | P0 |
| 表达式 | ●○○○○ | DynamicExpresso 接入 If/SetVariable | P0 |
| **UI 自动化** | ○○○○○ | Playwright 包 → FlaUI 包 + selector 模型 | **P0** |
| 动作生态 | ●●○○○ | DB/Excel/JSON/邮件/断言族（→30 个） | P0 |
| 安全凭据 | ●●○○○ | GetCredential + secret 类型 + 快照脱敏 | P1 |
| 报告 | ●●●○○ | HTML 步骤树报告（对标 log.html） | P1 |
| 插件化 | ●●○○○ | plugins 目录 + ALC 隔离 | P1 |
| 触发器/调度 | ●○○○○ | 文件/定时触发 + 无人值守退出码 | P1 |
| 录制器 | ○○○○○ | 浏览器 codegen 式 → 桌面 UIA 式 | P2 |
| 编排平台 | ○○○○○ | 机器人注册 + 心跳（轻量 OpenFlow 式） | P2 |
| 图像/OCR | ○○○○○ | 按需 | P2 |

**建议的 v0.2 主题：「能操作真实软件的 RPA」**——Playwright 浏览器动作包 + `InvokeFlow` + 表达式引擎 + 数据类动作包（DB/Excel/JsonPath）。这四件事做完，您的工具就从"工作流引擎"质变为人话意义上的 RPA，且能覆盖 PRD 里全部三个典型场景。

---

如果需要，我可以下一步直接产出：**① v0.2 任务分解清单**（延续您 Jira 卡片格式），或 **② Playwright 浏览器动作包的接口设计 + selector JSON Schema**，或 **③ 把 `SetVariableAction` 死参数、TryCatch 语义、快照明文密码这几个已识别问题先修掉**。您想先要哪个？