# Real RPA / Operable 验收证明

产品标准见 [docs/prd/acceptance.md](../prd/acceptance.md)。

## Real RPA 证明方式

| 条目 | 证明 |
|---|---|
| 工程师构建 BF-1 / BF-2 / BF-3 | Studio 中保存三条流程资产 |
| 每条连续成功 3 次 | 三次独立运行报告均为成功 |
| 失败可定位 | 失败报告含步骤、截图或选择器、关键变量 |
| BF-2 读写表格 | 输入 Excel/CSV，输出结果文件 |

## Operable 证明方式

| 条目 | 证明 |
|---|---|
| 发布带参数流程包 | 存在可被 Runner 打开的已发布资产 |
| 操作员只使用 Runner | 验收过程不打开设计器、不编辑流程 |
| 一次标准运行 | 操作员填参、启动、看到成功或失败结果 |

仓库级回归仍以 `dotnet build` 与 `dotnet test` 为底线；产品验收以本节标杆流证据为准。
