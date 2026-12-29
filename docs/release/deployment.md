# RPA Platform v0.3.0 部署指南

## 1. 环境要求

- Windows x64，交互式桌面会话。
- .NET 9 Desktop Runtime（`Microsoft.WindowsDesktop.App 9.x`）。
- 网页流：Microsoft Edge。
- 含 `RunScript` 的流程：Python 及脚本所需依赖。
- BF-1：目标 Windows 用户下已配置对应凭据。

## 2. 安装

1. 解压 `RpaPlatform-0.3.0-win-x64.zip`，并用同名 `.sha256` 文件校验 ZIP。
2. 在解压目录运行：

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

3. 如只做检查、不创建开始菜单快捷方式：

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -NoShortcuts
   ```

安装脚本检查 .NET 和程序文件。开始菜单快捷方式以各自程序目录作为工作目录，确保 Runner 能找到 `Runner/packages`。

## 3. 操作员运行

1. 启动 `Runner/FlowRunnerGUI.exe`。
2. 确认流程包目录为 `Runner/packages`，选择 BF-1、BF-2 或 BF-3。
3. 检查本次参数，点击“环境预检”。
4. 处理所有 `[失败]` 项，然后点击“启动运行”。
5. 在结果区打开输出文件或诊断报告。

Runner 在选择包时自动预检，启动前会再次预检。Edge 和 Python 只在当前包需要时检查；BF-2 先写出再回读的 Excel 不会被误判为缺失输入。

也可运行内置部署验证：

```powershell
powershell -ExecutionPolicy Bypass -File .\verify-install.ps1
```

该脚本通过发布版 CLI 运行 BF-2，并检查 CSV、Excel 和运行报告。

## 4. 工程师重新发布

`Engineering/samples` 包含标杆流源资产。例如重新发布 BF-2：

```powershell
cd Engineering
..\Cli\FlowRunnerCli.exe publish samples\bf2\flow.json ..\Runner\packages\bf2-invoice-clean-from-release
```

然后启动 Runner，刷新包目录并选择 `bf2_invoice_clean`。工程师发布与操作员运行均只使用发布目录中的程序，不依赖源代码仓库。

注意：`publish` 会清空并重建指定输出目录。请使用新的包目录，或先备份需要保留的内容。

## 5. 目录说明

```text
Studio/                 工程师 Studio
Runner/                 操作员 Runner
Runner/packages/        三条标准流程包
Cli/                    发布与运行 CLI
Engineering/samples/    可重新发布的标杆流源资产
install.ps1             .NET 与安装检查、快捷方式
verify-install.ps1      BF-2 部署验证
```

## 6. 常见问题

- 程序无法启动：先运行 `dotnet --list-runtimes`，确认存在 `Microsoft.WindowsDesktop.App 9.x`。
- 网页流被阻断：查看预检中的 Edge、凭据和网页资产路径。
- Python 被跳过：当前包没有 `RunScript`，属于正常情况。
- 客户端依赖失败：确认 BF-3 包内 `.exe`、`.dll`、`.deps.json`、`.runtimeconfig.json` 同时存在。
- 输出失败：检查输出路径是否为目录、驱动器是否可用，以及当前用户是否有写权限。

## 7. 验收记录

随包 `VERIFICATION.md` 记录发布版工程师发布和实际 Runner 操作员运行的证据。该记录明确区分同机 release-only 隔离目录与独立 Windows VM/物理机，正式目标机仍需按第 1–3 节复核。
