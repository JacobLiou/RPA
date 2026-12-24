# ADR-0003：目录包与操作员参数契约

- Status: Accepted
- Date: 2026-12-24
- Related: `docs/architecture/flow-package.md`、`docs/prd/acceptance.md`

## 背景

Operable 验收要求工程师发布带运行参数的流程包，操作员只在 Runner 中选流程、填参数、启动、看结果。当前流程资产是松散 JSON，没有发布契约。

## 决策

发布形态采用本地目录包：

```text
packages/<flowId>/
  manifest.json
  flows/main.json
  assets/
  README.md
```

- `manifest.json` 声明包 id、名称、版本、入口流程、所需动作包、操作员参数、输出说明。
- 入口流程继续使用现有 flow schema。
- Runner 只列出带 manifest 的目录包。
- 包内禁止明文密码，只允许凭据引用名。
- 子流程路径相对包根目录解析。

不采用“继续单个 flow.json、运行参数等于全部 variables”，也不采用本轮 zip/`.rpapkg` 单文件分发。

## 后果

- Persistence 新增包仓库；Engine 仍只接收 `FlowDefinition`。
- CLI 增加 `run-package`，供值守与连续复跑验收。
- Studio 发布时做 schema、动作包、参数与秘密字段校验。

## 非目标

本 ADR 不定义企业级制品库、签名分发或跨机器凭据同步。
