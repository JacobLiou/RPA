# Action packs and selectors

动作包按三条标杆流定义最小集，而不是按动作数量扩张。决策见 [ADR-0004](../../decisions/ADR-0004-action-packs-and-selectors.md)。

## 包划分

| 包 | 技术 | 服务 |
|---|---|---|
| `ActionBuiltin` | 现有内置动作 | 文件、HTTP、断言、变量、进程 |
| `ActionBrowser` | Microsoft.Playwright | BF-1 |
| `ActionData` | CsvHelper + ClosedXML | BF-2 |
| `ActionDesktop` | FlaUI UIA3 | BF-3 |
| `ScriptHost` | Python | 现有脚本步骤 |
| 凭据动作 | Windows Credential Manager | BF-1 登录，也可被其他流复用 |

引擎不引用这些第三方库。宿主通过 Runtime 注册动作包。

浏览器默认可用系统 Edge：`channel: "msedge"`，减少额外浏览器下载。测试使用本地页面，不依赖外网。

## 最小动作集

### BF-1 网页

- `BrowserOpen` / `BrowserClose`
- `WebNavigate`
- `WebClick` / `WebType` / `WebSelect`
- `WebWaitFor`
- `WebGetText` / `WebExtractTable`
- `WebScreenshot`

会话放入 `SharedState["browser:default"]`。

### BF-2 数据

- `ReadCsv` / `WriteCsv`
- `ReadExcel` / `WriteExcel`

清洗、核对、循环使用现有 ForEach / While / 表达式 / `AssertEquals`。写回文件由本包完成；写回系统时 `InvokeFlow` 调用 BF-1 或 BF-3 子流程。

### BF-3 桌面

- `DesktopLaunch` / `DesktopAttach`
- `DesktopClick` / `DesktopType`
- `DesktopGetText` / `DesktopWait`
- `DesktopScreenshot`

会话放入 `SharedState["desktop:default"]`。

### 凭据

- `GetCredential`：输入凭据名，输出 `username` 与 `SecretString` 密码

## 选择器模型

选择器保存为步骤 `inputs.selector` 的 JSON 对象，兼容 schema 扩展与 `{{Var}}` 插值。浏览器与桌面模型分开。

浏览器选择器：

```json
{
  "by": "css|xpath|text|role|testId",
  "value": "...",
  "frame": "...",
  "timeoutMs": 5000
}
```

桌面选择器：

```json
{
  "window": { "title": "*登录*", "processName": "erp" },
  "path": [
    { "controlType": "Pane", "automationId": "loginPanel" },
    { "controlType": "Button", "name": "登录" }
  ],
  "timeoutMs": 10000
}
```

定位失败时，动作返回稳定 `ErrorCode`，并附带 selector 原文与截图路径，供报告使用。

## 失败码

动作失败使用稳定错误码，例如 `ELEMENT_NOT_FOUND`、`NAVIGATION_FAILED`、`WINDOW_NOT_FOUND`、`FILE_NOT_FOUND`。报告和 Runner 摘要依赖这些错误码，而不是只依赖异常消息。

## 本轮不做

- 录制器
- 图像识别 / OCR 兜底
- 为 Citrix、SAP 等 UIA 覆盖差的场景单独做视觉自动化
- 先堆大量非标杆流动作
