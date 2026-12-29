# Studio architecture

Studio 是第一用户的工作台，基于现有 `src/FlowDesigner` 演进。它接受专业门槛，负责把 BF-1 / BF-2 / BF-3 做成可发布资产。

## 当前差距

- 画布已覆盖顺序、If、ForEach、While、TryCatch、InvokeFlow。
- 保存已保留流程身份与变量，并可编辑变量 JSON。
- 动作下拉来自 Runtime 注册表；目录按浏览器 / 桌面 / 数据 / 文件 / 断言 / 脚本分组。
- 调试已接入断点、单步、暂停、继续、停止、从指定步骤运行、变量监视和失败诊断。
- 运行已注入 `FlowLoader`，调试走 Runtime。
- 选择器可在步骤 Inputs JSON 中编辑。目录包发布已接入。Windows 凭据录入与测试读取已接入，密码不回显；选择器拾取高亮仍待后续。

## 必达能力

### 编排

- 完整 DSL：顺序、If、ForEach、While、TryCatch、InvokeFlow
- 保存时保留流程身份与变量
- 变量编辑：默认值、说明、是否作为操作员运行参数
- 动作面板来自注册表元数据，按浏览器 / 桌面 / 数据 / 文件 / 断言 / 脚本分组

### 选择器

- 浏览器：CSS / XPath / text / role，可编辑、可高亮
- 桌面：窗口条件 + 控件路径，可编辑、可高亮
- 选择器保存为步骤 `inputs.selector` JSON，支持 `{{Var}}` 插值
- 浏览器与桌面选择器模型分开，见 [action-packs.md](action-packs.md)

### 调试

从当前 Runner GUI 迁入：

- 断点、单步、暂停、继续、停止
- 从指定步骤运行
- 变量监视
- 失败步骤展示截图、selector、输入输出

调试执行走 Runtime，打开 headed 浏览器或真实桌面会话，便于工程师看见现场。当前实现已在 Studio 提供上述调试入口；`FlowRunnerGUI` 已收敛为操作员 Runner（见 [runner.md](runner.md)）。

### 凭据

- 录入 Windows Credential Manager
- 流程步骤只保存凭据名
- 可测试读取，界面不回显明文密码

### 发布

- 导出本地目录包：`manifest.json` + `flows/` + `assets/`
- 发布前校验 schema、入口流程、必填动作包、参数契约
- 包内禁止明文密码

发布契约见 [flow-package.md](flow-package.md)。

## 非目标

Studio 本轮不做零门槛录制优先体验。选择器以工程师可编辑、可复跑为准。录制器等选择器模型稳定后再做。
