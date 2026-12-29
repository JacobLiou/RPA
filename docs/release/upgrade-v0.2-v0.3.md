# v0.2 → v0.3 升级说明

## 1. 升级前准备

- 备份自行发布的流程包、运行报告和业务输出。
- 确认目标 Windows 用户能够安装或使用 .NET 9 Desktop Runtime。
- 记录 BF-1 使用的业务账号；不要把密码写回流程 JSON。

## 2. 替换程序

解压 v0.3.0 后运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

程序目录可以整体替换，但不要覆盖需要保留的流程包和报告。安装脚本只检查程序与 .NET，并创建当前用户的开始菜单快捷方式，不需要管理员权限。

## 3. 迁移 BF-1 凭据

旧 BF-1 的 `Password` 明文变量已移除。工程师需要在目标 Windows 用户的 Credential Manager 中创建凭据：

- 默认目标：`RpaPlatform.Samples/BF1`
- 本地演示用户名：`ada`
- 本地演示密码：任意非空测试值

可在 Studio 工具栏“凭据”中录入并测试读取。真实业务可使用其他目标，并通过 Runner 的 `LoginTarget` 参数指定。凭据按 Windows 用户隔离，Runner 使用其他 Windows 账号时需要重新配置。

## 4. 重建流程包

建议使用 v0.3.0 CLI 重建流程包：

```powershell
FlowRunnerCli publish <flowPath> <packageOutputDir>
```

`publish` 会清空并重建目标目录，不要指向包含手工文件或唯一业务输出的目录。BF-3 包需要保留客户端及全部 .NET 伴随文件。

既有 DSL 控制流结构保持兼容；含明文敏感字段的包仍会被发布校验拒绝，必须先改为凭据引用。

## 5. 验证升级

1. 在 Runner 中选择流程包并点击“环境预检”。
2. 处理所有 `[失败]` 项；`[跳过]` 表示当前包不需要该依赖。
3. 运行 `verify-install.ps1` 完成 BF-2 部署验证。
4. 对实际使用的流程包各做一次标准运行，并保留诊断报告。
