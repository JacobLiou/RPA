---
name: RPA Architecture Design
overview: 按已确认的产品闭环，产出面向三条标杆流的系统架构：Studio 编排调试、Runtime 执行、Runner 交接运行，并定义动作包、目录包、凭据与报告边界。本次只做架构与 ADR，不进入功能实现。
todos:
  - id: rewrite-system-arch
    content: Rewrite docs/architecture/system.md with Studio/Runtime/Runner target architecture
    status: completed
  - id: write-arch-docs
    content: Write runtime, studio, runner, action-packs, flow-package, credentials, reports architecture docs
    status: completed
  - id: write-adrs
    content: Add ADR-0002 to ADR-0005 for surfaces, package, selectors, diagnostics
    status: completed
  - id: update-indexes
    content: Update architecture README, AGENTS.md, module-map, and architecture canvas
    status: completed
isProject: false
---

# 专业 RPA 平台架构设计

## 目标

把已确认的产品决策落成可执行架构：工程师在 Studio 构建 BF-1/BF-2/BF-3，Runtime 稳定执行，操作员用 Runner 打开本地目录包独立运行。架构服务 [docs/prd/benchmark-flows.md](docs/prd/benchmark-flows.md) 与 [docs/prd/acceptance.md](docs/prd/acceptance.md)。

已锁定的产品面：

- `FlowDesigner` 升级为 Studio：编排 + 工程师调试
- `FlowRunnerGUI` 收敛为操作员 Runner
- `FlowRunnerCli` 保留为无人值守 Runtime 宿主
- 发布形态：本地目录包（`manifest` + `flow.json` + 资源）

本次交付是架构文档与 ADR，不写业务功能代码。

## 现状与必须先承认的差距

当前系统是 JSON 工作流引擎，不是完整 RPA。关键事实：

- 引擎已有 `SharedState`、表达式、While/InvokeFlow、`IExecutionListener`，见 [src/FlowEngine/FlowRunner.cs](src/FlowEngine/FlowRunner.cs) 与 [decisions/ADR-0001-v0.2-engine-contracts.md](decisions/ADR-0001-v0.2-engine-contracts.md)
- 动作仅有文件/HTTP/断言/脚本，无浏览器、桌面 UI、Excel/CSV
- ADR-0001 D3 的 `SecretString` / `SnapshotSanitizer` 尚未落地；报告仍可能写出明文
- [src/Persistence/flow.schema.json](src/Persistence/flow.schema.json) 的 step `additionalProperties: false`，且未声明 `InvokeFlow` 所需字段；引擎已支持 `InvokeFlow`，规格与 schema 冲突，架构必须把它列为契约修复项
- Studio 还不能完整编辑 ForEach/While/TryCatch/InvokeFlow，保存会丢掉 `flowId`/`variables`；调试能力在当前 Runner GUI
- 无流程包、无操作员参数表单、无凭据库、无失败截图

## 目标架构

```mermaid
flowchart TB
  subgraph surfaces [ProductSurfaces]
    Studio[Studio]
    Runner[Runner]
    Cli[FlowRunnerCli]
  end

  subgraph runtime [Runtime]
    Host[HostComposition]
    Engine[FlowEngine]
    Registry[ActionRegistry]
  end

  subgraph packs [ActionPacks]
    Builtin[ActionBuiltin]
    Browser[ActionBrowser]
    Desktop[ActionDesktop]
    Data[ActionData]
    Script[ScriptHost]
  end

  subgraph assets [AssetsAndOps]
    Package[FlowPackage]
    Creds[CredentialStore]
    Reports[RunReports]
  end

  Studio --> Host
  Runner --> Host
  Cli --> Host
  Host --> Engine
  Host --> Registry
  Registry --> Builtin
  Registry --> Browser
  Registry --> Desktop
  Registry --> Data
  Registry --> Script
  Host --> Package
  Host --> Creds
  Engine --> Reports
```

分层原则：

- Studio / Runner / CLI 只做宿主与体验，不实现动作
- Runtime 组合引擎、动作注册、包加载、凭据解析、报告写出
- 动作包通过 `IActionHandler` 扩展，引擎不引用 Playwright / FlaUI / ClosedXML
- 活对象进 `SharedState`（`browser:default`、`desktop:default`）；秘密进凭据库，运行时变成 `SecretString`

## 模块边界

保留现有内核，新增宿主组合层与三个动作包：

- [src/ActionSdk](src/ActionSdk)：动作契约、`SecretString`、插件加载（D4）
- [src/FlowEngine](src/FlowEngine)：控制流、表达式、快照、失败诊断字段
- 新增 `src/Runtime`：三个宿主共用的组合根。负责注册内置包、注入 `FlowLoader`、加载目录包、解析运行参数、挂接报告 listener
- 新增 `src/ActionBrowser`：Playwright，服务 BF-1
- 新增 `src/ActionDesktop`：FlaUI UIA3，服务 BF-3
- 新增 `src/ActionData`：CsvHelper + ClosedXML，服务 BF-2
- [src/Persistence](src/Persistence)：flow JSON、目录包、报告
- Studio：基于 [src/FlowDesigner](src/FlowDesigner)，补齐 DSL 编辑、元数据驱动动作面板、选择器、凭据录入、调试
- Runner：基于 [src/FlowRunnerGUI](src/FlowRunnerGUI)，去掉工程师调试主路径，改为选包、填参、运行、看结果
- CLI：继续脚本化/无人值守跑包或 flow

`docs/architecture/system.md` 目前写 Engine 不引用 Persistence，这条保持不变。宿主通过 Runtime 注入加载与报告。

## Studio 架构

Studio 是第一用户的工作台，接受专业门槛。

必须具备：

- 完整 DSL：顺序、If、ForEach、While、TryCatch、InvokeFlow
- 保存时保留 `flowId` / `name` / `version` / `variables`
- 动作面板来自 `ActionRegistry` 元数据，按浏览器 / 桌面 / 数据 / 文件 / 断言 / 脚本分组
- 变量与运行参数定义：哪些变量是操作员可填参数
- 选择器编辑与拾取：浏览器 CSS/XPath/text/role；桌面窗口 + 控件路径
- 调试：断点、单步、从指定步骤运行、变量监视、失败截图。这些能力从当前 [src/FlowRunnerGUI](src/FlowRunnerGUI) 迁入 Studio
- 发布：把当前工程导出为目录包，并做 schema / 必填动作 / 参数契约校验
- 凭据：录入 Windows Credential Manager，流程里只存凭据名

Studio 运行调试走同一 Runtime，不另写一套执行器。

## Runtime 架构

Runtime 是唯一执行内核的组合层。

职责：

- 加载目录包或开发中的 flow
- 合并包内默认变量、操作员本次参数、凭据解析结果
- 注册 ActionBuiltin / Browser / Desktop / Data / Script
- 注入 `FlowLoader`，保证 InvokeFlow 可用
- 步骤失败时收集诊断：ErrorCode、selector、截图路径、关键变量
- 结束时释放 SharedState 中的浏览器/桌面会话
- 写出工程师报告与操作员摘要

会话模型：

- BF-1：`BrowserOpen` 把 Playwright context 放入 `SharedState["browser:default"]`
- BF-3：`DesktopAttach` 把 FlaUI 会话放入 `SharedState["desktop:default"]`
- 子流程共享会话，根流程结束统一释放，沿用 ADR-0001 D1

选择器作为步骤 `inputs.selector` 的 JSON 保存，兼容现有 schema 扩展与 `{{Var}}` 插值。浏览器与桌面选择器模型分开，不做成一种万能 selector。

动作包最小集，按标杆流而不是按“动作数量”：

- BF-1：Open/Close、Navigate、Click、Type、Select、WaitFor、GetText、ExtractTable、Screenshot
- BF-2：ReadCsv/WriteCsv、ReadExcel/WriteExcel；清洗核对用现有循环、表达式、Assert；写回系统时 InvokeFlow 调用 BF-1 或 BF-3 子流程
- BF-3：Launch/Attach、Click、Type、GetText、Wait、Screenshot
- 凭据：GetCredential，输出 `SecretString`

录制器、图像识别、Orchestrator、插件市场不进入本轮架构必达范围。插件 ALC 策略沿用 ADR-0001 D4，但不是三条标杆流的前置条件。

## Runner 与目录包

目录包是 Operable 的交接单元：

```text
packages/<flowId>/
  manifest.json
  flows/main.json
  assets/
  README.md
```

`manifest.json` 至少包含：包 id、名称、版本、入口流程、操作员参数定义、所需动作包、输出说明。流程 JSON 继续走现有 schema。包内禁止写入明文密码，只允许凭据引用名。

Runner 主路径：

1. 列出本机已发布目录包
2. 按 manifest 生成参数表单
3. 启动 Runtime
4. 展示成功/失败、输出文件、操作员可读失败原因
5. 提供“把报告交给工程师”的报告入口

Runner 不提供改步骤、改选择器、断点调试。CLI 可 `run-package <dir> --param key=value`，供值守和验收复跑。

## 凭据架构

沿用并补完 ADR-0001 D3：

- 存储：Windows Credential Manager，本机专业平台足够
- Studio 录入，Runtime 的 `GetCredential` 读取
- 内存中用 `SecretString`，`ToString()` 恒为 `***`
- 变量名兜底脱敏：password / token / secret / apikey / credential / authorization
- 快照入库前、报告写出前、日志输出前三处脱敏
- 秘密不进 SharedState

BF-1 登录是凭据架构的第一验收场景。

## 报告架构

报告分两种读者，同一 RunId：

- 工程师诊断报告：HTML 步骤树 + JSON。失败步骤展开，含输入/输出/变量、selector、截图
- 操作员结果摘要：成功或失败、关键输出、可行动原因，不展示选择器细节

实现挂在已有 `IExecutionListener` 上，由 Runtime 注册，而不是各宿主自己拼报告。

Real RPA 失败验收要求“步骤 + 截图或选择器 + 关键变量”，因此 `StepExecutionResult` 需要增加诊断附件字段，例如 `Diagnostics`（screenshotPath、selector、url/window）。这是引擎契约增量，需新 ADR。

## 契约与冲突处理

架构文档必须显式处理这些冲突，不在实现时临时决定：

- schema 未覆盖 `InvokeFlow` 字段，且 `additionalProperties: false`：先修 schema 与 [docs/spec/flow-dsl.md](docs/spec/flow-dsl.md)
- Designer 保存丢变量：列为 Studio 必达，否则 BF-2 无法成为可复跑资产
- 当前 GUI 是调试器：调试迁入 Studio，GUI 改为 Runner
- D3 已接受但未实现：凭据与报告架构以 ADR-0001 为准，实现排在 UI 动作之前或并行，因为登录流会立刻用到密码

## 文档交付

确认本计划后，写入仓库这些文件：

- 重写 [docs/architecture/system.md](docs/architecture/system.md)：目标架构、模块边界、三宿主职责
- 新增 `docs/architecture/runtime.md`、`studio.md`、`runner.md`、`action-packs.md`、`flow-package.md`、`credentials.md`、`reports.md`
- 新增 ADR：
  - ADR-0002 产品面拆分：Studio / Runtime / Runner
  - ADR-0003 目录包与操作员参数契约
  - ADR-0004 动作包与选择器模型
  - ADR-0005 步骤诊断附件与双读者报告
- 更新 [docs/architecture/README.md](docs/architecture/README.md)、[AGENTS.md](AGENTS.md)、[docs/design/module-map.md](docs/design/module-map.md)
- 架构规划 canvas，便于对照三条标杆流检查边界

不在本次改 `src/` 实现，也不改 v0.2 backlog 排期；架构确认后再重排任务。

## 建议的后续实现顺序

架构确认后的实现顺序，供下一轮任务分解使用：

1. 契约修复：schema、SecretString、快照脱敏
2. Runtime 组合根 + 目录包加载
3. ActionBrowser，打通 BF-1
4. ActionData，打通 BF-2
5. ActionDesktop，打通 BF-3
6. Studio 补齐编辑/调试/发布
7. Runner 操作员闭环与双读者报告

Real RPA 验收要求三条流同一阶段完成，因此 3/4/5 都属于同一产品阶段，只是实现先后不同。