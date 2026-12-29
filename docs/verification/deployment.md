# v0.3.0 安装与部署验收记录

日期：2026-12-29

## 结论范围

- 发布目录、ZIP、SHA256 生成：**通过**。
- 发布版安装检查：**通过**。
- 同一 Windows 主机的全新 release-only 隔离目录中，工程师发布与操作员运行：**通过**。
- 独立 Windows VM 或全新物理机验收：**未执行**。当前主机未提供 Windows Sandbox（`WindowsSandboxPresent=False`），因此本记录不宣称覆盖全新 OS 环境。

## 交付物

- 版本：`RpaPlatform-0.3.0-win-x64`
- 内容：Studio、Runner、CLI、三条标准包、工程样例、安装/验证脚本、发布/升级/已知问题/部署文档。
- 隔离验收 ZIP SHA256：`AE732EB6901AD8C5C275DDE0C8E9075F7C4B113D4FF2458CD239816FC96306EA`

## 验收过程

1. 使用 `eng/package-release.ps1` 生成 Release 配置的框架依赖部署目录，不引用原仓库中的 DLL 或构建输出。
2. 在隔离部署目录执行 `install.ps1 -NoShortcuts`：
   - 找到 `Microsoft.WindowsDesktop.App 9.x`。
   - Studio、Runner、CLI 可执行文件完整。
3. 在 `Engineering` 目录使用发布版 CLI 完成工程师发布：

   ```powershell
   ..\Cli\FlowRunnerCli.exe publish samples\bf2\flow.json ..\Runner\acceptance-packages\bf2-invoice-clean-from-release
   ```

4. 启动发布版 `Runner/FlowRunnerGUI.exe`，目录中只有刚发布的 BF-2 包。
5. 通过实际 WPF 界面选择流程并查看环境预检：
   - `.NET Desktop Runtime`：通过，当前 `9.0.22`。
   - Edge：跳过，当前包无浏览器动作。
   - Python：跳过，当前包无 `RunScript`。
   - `InputCsv`：通过，使用新包内的 `assets/invoices.csv`。
   - `read_excel`：跳过，文件由前序步骤生成。
   - CSV/Excel 输出路径：通过。
6. 在实际 Runner 界面点击“启动运行”。未打开 Studio，未编辑流程 JSON。

## 运行证据

- Runner 结果：**运行成功**。
- RunId：`622bd5ab740440409bf049e0a6edc991`。
- 报告：20 个步骤均为 `Success`。
- Runner 输出区列出：
  - `demo-output/bf2-clean.csv`
  - `demo-output/bf2-clean.xlsx`
- CSV 内容核验：保留 `INV-100`、`INV-103`、`INV-104`，与 BF-2 预期 3 行一致。

另执行 `verify-install.ps1`，发布版 CLI 独立运行 BF-2 成功，CSV、Excel 和独立运行报告均生成。

## 后续目标机门槛

在可用于正式交付的独立 Windows VM 或目标机上，仍需重复：安装检查 → BF-1 凭据配置 → Runner 预检 → 三条实际使用流程的标准运行。独立目标机结果不能由本次同机隔离目录结果替代。
