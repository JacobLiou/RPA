# System architecture

状态：目标架构已确认。Runtime 与三个标杆动作包均已落地。  
日期：2026-12-25  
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
| `src/ActionSdk` | 动作契约、元数据、注册表、`SecretString`；后续插件加载 | 契约、注册表与 `SecretString` 已落地 |
| `src/FlowEngine` | DSL、表达式、控制流、调试门闩、快照、诊断字段 | 引擎可用；快照已脱敏；失败步骤可带 Diagnostics |
| `src/Runtime` | 三宿主共用组合根 | 已创建；CLI / Designer / GUI 均通过 RuntimeHost 执行，并注册三个标杆动作包 |
| `src/ActionBuiltin` | 文件、HTTP、断言、变量、进程 | 已有；`WriteFile` 可将对象内容写成 JSON |
| `src/ActionBrowser` | Playwright，服务 BF-1 | 已创建；默认 `channel: msedge`，会话键 `browser:default` |
| `src/ActionDesktop` | FlaUI UIA3，服务 BF-3 | 已创建；会话键 `desktop:default` |
| `src/ActionData` | CsvHelper + ClosedXML，服务 BF-2 | 已创建；ReadCsv/WriteCsv/ReadExcel/WriteExcel |
| `src/ScriptHost` | Python 执行 | 已有 |
| `src/Persistence` | flow JSON、schema、目录包、报告 | 已支持目录包加载、发布校验与 manifest schema；报告写出前脱敏 |
| `src/FlowDesigner` | 演进为 Studio：编排 + 工程师调试 + 发布 | 已支持完整 DSL 画布、变量编辑、注册表动作、断点调试和目录包发布 |
| `src/FlowRunnerGUI` | 收敛为操作员 Runner | 已实现：包目录列表、manifest 参数表单、运行、结果摘要与报告入口 |
| `src/FlowRunnerCli` | 无人值守 / 脚本化运行 | 已有 `run <flowPath>` 与 `run-package <packageDir>` |

Engine 不引用 Persistence。宿主通过 Runtime 注入 `ExecutionContext.FlowLoader`、报告写出和包加载。

## 4. 三宿主职责

| 宿主 | 用户 | 主路径 |
|---|---|---|
| Studio | 流程工程师 | 编排、调试、选择器、凭据录入、导出目录包 |
| Runner | 操作员 | 选包、填参、运行、看成功/失败与输出 |
| CLI | 工程师 / 值守 | `run` 开发中的 flow，或 `run-package` 复跑已发布包 |

Studio 调试与 Runner 运行走同一 Runtime，不另写执行器。断点、单步、变量监视已在 Studio。`FlowRunnerGUI` 仍待改为操作员 Runner。见 [studio.md](studio.md)、[runner.md](runner.md)。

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

1. **schema 与引擎不一致。** 已修复：schema 声明 `inputs.flowPath` / `inputs.variables` / `inputs.selector` 对象，规格同步更新。
2. **ADR-0001 D3。** 已落地 `SecretString`、`SensitiveKeys`、`SnapshotSanitizer`；快照与报告写出前脱敏。Windows Credential Manager、`GetCredential`、`credential:<target>` 与 Studio 凭据录入/测试读取均已接入。
3. **Studio 保存丢失身份与变量。** 已修复：保存时保留 `flowId` / `name` / `version` / `variables`。
4. **当前 GUI 是调试器。** 已解决：断点、单步、变量监视在 Studio；`FlowRunnerGUI` 已收敛为操作员 Runner（选包、填参、运行、结果摘要、报告入口）。

## 8. 本轮架构必达范围之外

录制器、图像识别、多租户 Orchestrator、插件市场不进入三条标杆流的架构必达范围。插件 ALC 策略继续沿用 ADR-0001 D4，但不是 BF-1/BF-2/BF-3 的前置条件。

## 9. 建议实现顺序

架构确认后的实现顺序，供任务重排使用：

1. 契约修复：schema、`SecretString`、快照脱敏（已完成）
2. Runtime 组合根 + 目录包加载/发布（CLI 已支持 `run` 与 `run-package`）
3. ActionBrowser，打通 BF-1
4. ActionData，打通 BF-2
5. ActionDesktop，打通 BF-3
6. Studio 补齐编辑、调试、发布
7. Runner 操作员闭环与双读者报告

Real RPA 验收要求三条流同一阶段完成。第 3 到第 5 步属于同一产品阶段，只是实现先后不同。

Landscape comparison: [landscape-analysis.md](landscape-analysis.md).
