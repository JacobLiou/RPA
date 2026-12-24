# System architecture

状态：目标架构已确认。当前代码仍是引擎层实现，目标模块尚未全部落地。  
日期：2026-12-24  
服务对象：[benchmark-flows.md](../prd/benchmark-flows.md)、[acceptance.md](../prd/acceptance.md)

## 1. 目标

工程师在 Studio 构建、调试并发布 BF-1 / BF-2 / BF-3。Runtime 是唯一执行组合层。操作员用 Runner 打开本地目录包，填写本次参数后独立运行。CLI 继续承担无人值守与验收复跑。

产品面决策见 [ADR-0002](../../decisions/ADR-0002-studio-runtime-runner.md)。

## 2. 目标结构

```text
Studio / Runner / FlowRunnerCli
              │
              ▼
           Runtime
     组合根：包加载、参数合并、动作注册、
     FlowLoader、凭据解析、报告 listener
              │
              ▼
        FlowEngine.FlowRunner
              │
   ┌──────────┼──────────┬────────────┬──────────┐
   ▼          ▼          ▼            ▼          ▼
ActionSdk  ActionBuiltin ActionBrowser ActionDesktop ActionData
   │                                              │
   └────────────── ScriptHost ────────────────────┘
              │
              ▼
     Persistence  flow JSON / 目录包 / 报告
```

分层原则：

- Studio、Runner、CLI 只做宿主与体验，不实现动作。
- Runtime 组合引擎、动作注册、包加载、凭据解析、报告写出。
- 动作包通过 `IActionHandler` 扩展。引擎不引用 Playwright、FlaUI、ClosedXML。
- 活对象进入 `SharedState`，例如 `browser:default`、`desktop:default`。
- 秘密进入凭据库，运行时变成 `SecretString`。秘密不进 `SharedState`。

## 3. 模块边界

| 模块 | 职责 | 现状 |
|---|---|---|
| `src/ActionSdk` | 动作契约、元数据、注册表；后续 `SecretString` 与插件加载 | 已有契约与注册表 |
| `src/FlowEngine` | DSL、表达式、控制流、调试门闩、快照、诊断字段 | 引擎可用；诊断附件未加 |
| `src/Runtime` | 三宿主共用组合根 | 尚未创建 |
| `src/ActionBuiltin` | 文件、HTTP、断言、变量、进程 | 已有 |
| `src/ActionBrowser` | Playwright，服务 BF-1 | 尚未创建 |
| `src/ActionDesktop` | FlaUI UIA3，服务 BF-3 | 尚未创建 |
| `src/ActionData` | CsvHelper + ClosedXML，服务 BF-2 | 尚未创建 |
| `src/ScriptHost` | Python 执行 | 已有 |
| `src/Persistence` | flow JSON、schema、目录包、报告 | 仅有 flow JSON 与 JSON/Markdown 报告 |
| `src/FlowDesigner` | 演进为 Studio：编排 + 工程师调试 + 发布 | 目前是图/JSON 编辑器 |
| `src/FlowRunnerGUI` | 收敛为操作员 Runner | 目前是工程师调试器 |
| `src/FlowRunnerCli` | 无人值守 / 脚本化运行 | 已有 `run <flowPath>` |

Engine 不引用 Persistence。宿主通过 Runtime 注入 `ExecutionContext.FlowLoader`、报告写出和包加载。

## 4. 三宿主职责

| 宿主 | 用户 | 主路径 |
|---|---|---|
| Studio | 流程工程师 | 编排、调试、选择器、凭据录入、导出目录包 |
| Runner | 操作员 | 选包、填参、运行、看成功/失败与输出 |
| CLI | 工程师 / 值守 | `run` 开发中的 flow，或 `run-package` 复跑已发布包 |

Studio 调试与 Runner 运行走同一 Runtime，不另写执行器。当前调试能力在 `FlowRunnerGUI`，目标架构要求迁入 Studio。见 [studio.md](studio.md)、[runner.md](runner.md)。

## 5. 运行时数据流

```text
目录包或开发中的 flow
    → Runtime 加载并校验
    → 合并包默认变量、本次运行参数、凭据解析结果
    → FlowRunner 逐步执行
    → 动作包操作浏览器 / 桌面 / 表格 / 文件
    → 失败时写入步骤、selector、截图、关键变量
    → 同一 RunId 写出工程师诊断报告与操作员摘要
```

会话规则沿用 [ADR-0001](../../decisions/ADR-0001-v0.2-engine-contracts.md) D1：子流程共享父流程 `SharedState`，仅根流程负责释放。

## 6. 详细设计入口

| 主题 | 文档 |
|---|---|
| Runtime 组合根 | [runtime.md](runtime.md) |
| Studio | [studio.md](studio.md) |
| Runner | [runner.md](runner.md) |
| 动作包与选择器 | [action-packs.md](action-packs.md) |
| 目录包 | [flow-package.md](flow-package.md) |
| 凭据 | [credentials.md](credentials.md) |
| 报告 | [reports.md](reports.md) |

## 7. 必须先处理的契约冲突

这些冲突在实现前按文档结论处理，不在编码时临时决定。

1. **schema 与引擎不一致。** [src/Persistence/flow.schema.json](../../src/Persistence/flow.schema.json) 的 step 设置了 `additionalProperties: false`，且未声明 `InvokeFlow` 所需字段。引擎已执行 `InvokeFlow`。[docs/spec/flow-dsl.md](../spec/flow-dsl.md) 把 schema 定为持久化契约。实现 UI 动作前先修 schema 与规格，补齐 `InvokeFlow` 字段，并为后续 `inputs.selector` 留出对象形态。
2. **ADR-0001 D3 已接受但未实现。** `SecretString`、共享 `SensitiveKeys`、`SnapshotSanitizer` 仍只存在于 ADR。报告与快照目前可能写出明文。BF-1 登录会立刻用到密码，脱敏与凭据要在 UI 动作之前或并行落地。
3. **Studio 保存会丢掉流程身份与变量。** 当前 Designer 保存会重置 `flowId` / `name` / `version` / `variables`。BF-2 要成为可复跑资产，Studio 必须保留这些字段。
4. **当前 GUI 是调试器。** 断点、单步、变量监视迁入 Studio；`FlowRunnerGUI` 改为操作员 Runner。

## 8. 本轮架构必达范围之外

录制器、图像识别、多租户 Orchestrator、插件市场不进入三条标杆流的架构必达范围。插件 ALC 策略继续沿用 ADR-0001 D4，但不是 BF-1/BF-2/BF-3 的前置条件。

## 9. 建议实现顺序

架构确认后的实现顺序，供任务重排使用：

1. 契约修复：schema、`SecretString`、快照脱敏
2. Runtime 组合根 + 目录包加载
3. ActionBrowser，打通 BF-1
4. ActionData，打通 BF-2
5. ActionDesktop，打通 BF-3
6. Studio 补齐编辑、调试、发布
7. Runner 操作员闭环与双读者报告

Real RPA 验收要求三条流同一阶段完成。第 3 到第 5 步属于同一产品阶段，只是实现先后不同。

Landscape comparison: [landscape-analysis.md](landscape-analysis.md).
