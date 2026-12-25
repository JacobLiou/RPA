# Runtime architecture

Runtime 是 Studio、Runner、CLI 共用的执行组合根。项目：`src/Runtime`。三个宿主通过 `RuntimeHost` 注册动作、注入 `FlowLoader` 并执行流程。

## 职责

- 加载开发中的 flow，或加载已发布目录包
- 校验 schema、入口流程、所需动作包
- 合并变量：流程默认值 → 包默认值 → 本次运行参数
- 通过凭据库解析凭据引用，写入 `SecretString`
- 注册 ActionBuiltin、ActionBrowser、ActionDesktop、ActionData、ScriptHost
- 注入 `ExecutionContext.FlowLoader`，保证 `InvokeFlow` 可用
- 注册报告 listener
- 步骤失败时收集诊断：`ErrorCode`、selector、截图路径、关键变量
- 根流程结束时释放 `SharedState` 中的浏览器 / 桌面会话
- 写出工程师诊断报告与操作员摘要

宿主不直接 new 一套执行器。Studio 调试、Runner 运行、CLI 复跑都调用同一 Runtime API。

## 建议宿主 API

```text
RuntimeHost.LoadFlow(path)
RuntimeHost.LoadPackage(packageDir)
RuntimeHost.PublishPackage(request)
RuntimeHost.RunPackage(packageDir, runParameters)
RuntimeHost.RunAsync(loadResult, runParameters, debugOptions?)
```

`debugOptions` 仅 Studio 与工程师 CLI 调试使用。Runner 不传入断点与单步。

## 变量合并顺序

1. 入口 flow 的 `variables`
2. `manifest.json` 中的参数默认值
3. 本次运行参数，覆盖同名变量
4. 流程内 `GetCredential` 在步骤执行时读取凭据，不在启动时把密码写进包文件

操作员只能覆盖 manifest 声明为可填的参数。未声明变量保持工程师配置值。

## 会话模型

| 标杆流 | 打开动作 | SharedState 键 | 释放 |
|---|---|---|---|
| BF-1 | `BrowserOpen` | `browser:default`，或显式 `browserKey` | 根流程 `finally` |
| BF-3 | `DesktopLaunch` / `DesktopAttach` | `desktop:default`，或显式 `desktopKey` | 根流程 `finally` |

子流程共享会话。BF-2 写回系统时通过 `InvokeFlow` 复用 BF-1 或 BF-3 子流程，沿用同一 Runtime。

## 失败诊断

动作失败时，Runtime / 动作包把现场信息写入步骤诊断附件，而不是只留异常文本。浏览器失败至少包含 URL、selector、截图路径；桌面失败至少包含窗口标识、selector、截图路径。详见 [reports.md](reports.md) 与 [ADR-0005](../../decisions/ADR-0005-step-diagnostics-and-reports.md)。

## 与现有代码的衔接

- 引擎继续不引用 Persistence。`FlowLoader` 由 Runtime 注入，内部再调用 Persistence。
- CLI / GUI / Designer 的动作注册与 `FlowLoader` 已收口到 Runtime。
- Runtime 已注册 ActionBrowser、ActionData 与 ActionDesktop。
- Designer 运行路径已注入 `FlowLoader`，`InvokeFlow` 可在 Studio 运行。
