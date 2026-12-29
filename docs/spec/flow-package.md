# Flow package contract

Canonical manifest schema: [`src/Persistence/manifest.schema.json`](../../src/Persistence/manifest.schema.json)

目录包是工程师交给操作员的发布单元。决策见 [ADR-0003](../../decisions/ADR-0003-flow-package-contract.md)，架构说明见 [flow-package.md](../architecture/flow-package.md)。

## 目录

```text
<packageDir>/
  manifest.json
  flows/main.json
  flows/<child>.json
  assets/
  README.md
```

入口流程继续使用现有 flow schema。`InvokeFlow` 子流程发布后位于 `flows/`，路径相对包根目录，例如 `flows/child-greet.json`。

## 发布校验

- 入口流程与子流程必须通过 `flow.schema.json`
- `manifest.json` 必须通过 `manifest.schema.json`
- 发现明文密码、令牌或其他敏感字段时拒绝发布
- 允许 `credential:<name>` 形式的凭据引用
- 流程中已存在的相对输入文件会复制到 `assets/`，并改写成包内相对路径

## 运行

```text
FlowRunnerCli publish <flowPath> <packageOutputDir>
FlowRunnerCli run-package <packageDir> [--param key=value]
```

`publish` 会清空并重建目标目录。复制 `.exe` 资产时，如果同目录存在同名 `.dll`、`.deps.json`、`.runtimeconfig.json`，会一并写入 `assets/`，保证 .NET 桌面客户端可脱离原构建目录运行。

Runtime 合并顺序：入口 flow 变量 → manifest 参数默认值 → 本次 `--param`。操作员只能覆盖 manifest 声明的参数。

凭据不进入目录包。操作员机器必须预先在 Windows Credential Manager 中配置流程所需目标；`GetCredential` 或 `credential:<target>` 在运行时读取，密码以 `SecretString` 传递，快照、日志与报告只保留脱敏结果。凭据目标可作为普通 manifest 参数暴露，例如 BF-1 的 `LoginTarget`。

相对路径绑定：已存在于包内的相对路径（如 `assets/invoices.csv`）绑定到包根目录；manifest `outputs` 声明的输出是写目标，运行前不存在，相对值同样一律绑定到包根目录，保证目录包自包含、Runner 能列出输出文件。
