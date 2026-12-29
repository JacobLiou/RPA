# Credentials architecture

凭据架构沿用并补完 [ADR-0001](../../decisions/ADR-0001-v0.2-engine-contracts.md) D3。`SecretString`、快照/报告脱敏、Windows Credential Manager、`GetCredential` 与 Studio 凭据录入/测试读取均已落地。

## 存储

本机专业平台使用 Windows Credential Manager。

- Studio 负责录入与测试读取
- Runtime 的 `GetCredential` 按凭据名读取
- 目录包只保存凭据名，不保存密码

BF-1 登录是第一验收场景：流程里出现的是凭据目标，运行时才取出用户名和密码。

## 流程用法

`GetCredential` 的 `target` 是 Windows Credential Manager 中的凭据目标，输出 `userName` 和 `password`；密码输出为 `SecretString`。BF-1 通过 `LoginTarget` 参数指定目标，并映射输出：

```json
{
  "id": "read_login_credential",
  "type": "CallMethod",
  "action": "GetCredential",
  "inputs": { "target": "{{LoginTarget}}" },
  "outputs": { "userName": "UserName", "password": "Password" }
}
```

只需要密码的变量或动作输入也可写 `credential:<target>`。Runtime 会读取对应凭据并把密码解析为 `SecretString`；该写法不会返回用户名。`==credential:<target>` 可按现有转义规则保留字面文本。

Studio 工具栏的“凭据”入口支持保存与测试读取。保存后清空密码输入框，测试读取只显示用户名和 `***`，不回显密码。

## 内存契约

- 密码以 `SecretString` 进入变量表
- `SecretString.ToString()` 与序列化结果恒为 `***`
- 动作内部通过 `Reveal()` 取真值，例如填入登录框
- 秘密不进入 `SharedState`

## 脱敏规则

满足其一即脱敏：

1. 值是 `SecretString`
2. 键名大小写不敏感地包含 `password` / `passwd` / `token` / `secret` / `apikey` / `api_key` / `credential` / `authorization`

统一入口是快照与序列化层。引擎内部变量表保留真值，避免登录动作拿不到密码。

必须覆盖三处：

- 步骤快照写入前
- 报告写出前
- 日志输出前

快照、JSON/Markdown 报告与 `RunScript` 输出已走共享脱敏规则。日志当前不输出变量值。`GetCredential` 与 `credential:<target>` 均从同一凭据库读取，Studio、CLI、Runner 和子流程共用该凭据库。

## 宿主职责

| 宿主 | 职责 |
|---|---|
| Studio | 录入、更新、测试读取凭据 |
| Runtime | 执行 `GetCredential`，保证后续步骤能用真值 |
| Runner | 运行已配置好凭据的机器；不提供改凭据的主路径 |
| Persistence | 报告写出前再次脱敏 |

操作员机器需要事先具备流程所需凭据。凭据分发不进入本轮架构，由工程师在目标机器上录入。
