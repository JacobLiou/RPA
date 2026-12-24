# Flow package architecture

目录包是 Operable 的交接单元。决策见 [ADR-0003](../../decisions/ADR-0003-flow-package-contract.md)。

## 目录形态

```text
packages/<flowId>/
  manifest.json
  flows/main.json
  assets/
  README.md
```

- `manifest.json`：包契约
- `flows/main.json`：入口流程，继续使用现有 flow schema
- `flows/` 也可放 `InvokeFlow` 子流程
- `assets/`：样例输入、选择器辅助文件、说明性资源
- `README.md`：给操作员的任务说明

开发中的单文件 flow 仍可由 Studio 与 CLI 直接打开。操作员 Runner 只列出带 manifest 的目录包。

## manifest 最小字段

```json
{
  "packageId": "bf1-web-export",
  "name": "网页查询导出",
  "version": "1.0.0",
  "entryFlow": "flows/main.json",
  "requiredPacks": ["ActionBrowser", "ActionBuiltin"],
  "parameters": [
    {
      "name": "QueryDate",
      "type": "string",
      "required": true,
      "description": "查询日期"
    }
  ],
  "outputs": [
    {
      "name": "ExportFile",
      "description": "导出文件路径"
    }
  ]
}
```

参数定义决定 Runner 表单和 CLI `--param` 可覆盖的键。流程 JSON 的 `variables` 仍保存工程师默认值。

## 安全规则

- 包内禁止明文密码、令牌、连接串密码
- 登录步骤只保存凭据名，例如 `credential:portal`
- 发布校验发现疑似秘密字段时失败，不生成包
- 凭据保留在运行机器的 Windows Credential Manager 中，不随包复制

## 加载规则

Runtime 加载目录包时：

1. 读取并校验 manifest
2. 解析入口流程，必要时解析子流程相对路径
3. 校验 schema
4. 检查本机已注册动作是否覆盖 `requiredPacks`
5. 用 manifest 参数定义合并本次运行参数

子流程路径相对包根目录解析，避免依赖工程师机器上的绝对路径。

## 与现有 Persistence 的关系

`FlowJsonRepository` 继续负责单个 flow 文件。新增包仓库负责目录包读写与发布校验。Engine 仍然只接收 `FlowDefinition`，不感知包格式。
