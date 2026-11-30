# EF.Datable

Luban 导表工具的 Unity 编辑器封装，统一「全量 / 单表」生成流程，路径以工程根相对值保存。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.datable` / EF.Datable |
| 版本 / Unity | 0.0.1 / 2022.3.10f1+ |
| 依赖 | `cn.efefef.core`；导表需本地安装 Luban |
| 程序集 / 命名空间 | `EF.Datable.Editor`（仅 Editor）/ `EasyFramework.Dataable`（`XlsxRowAppender` 属 `EasyFramework.Edit`） |

## 核心能力

- `DatableConfigPanel` 扫描 `EFTools/Datable/Datas` 下的 `.xlsx` / `.xls` / `.xlsm` / `.csv` 表格。
- **全量生成**：按 `luban.conf` 输出代码与数据。
- **单表生成**：临时精简 schema + 临时 conf + 输出隔离，仅合并该表数据；不覆盖代码目录，避免破坏 `DatableMgr` 注册表。
- `XlsxRowAppender` 提供列值查询、追加行、按列删除、过滤工作簿生成等表格维护能力。
- 配置路径一律保存为工程根相对值，运行时再换算绝对路径，避免跨机器 git 噪音。

## 快速开始

1. 菜单 `EFTools/📂 Folders/Excel` 打开源表目录，放入表格文件。
2. 菜单 `EFTools/🎈 Utility/📊 Start Datable (Luban)` 打开配置面板。
3. 确认 `LubanSourcePath` / `LubanCodePath` / `LubanDataPath`，选择全量或单表生成。

Editor 脚本也可直接触发生成：

```csharp
using EasyFramework.Dataable;
using UnityEditor;

bool ok = DatableConfigPanel.GenerateTables(new[] { "item.ItemTb" });
if (!ok) Debug.LogError("Luban 生成失败，请检查 luban.conf 与表结构");
```

## API 速查

| 成员 | 作用 |
|---|---|
| `DatableConfigPanel.GenerateTables(IReadOnlyList<string> tableFullNames)` | 按表名生成（全量列表传全部表） |
| `DatableConfig.ResolveSourcePath()` | 相对工程根解析为绝对路径 |
| `DatableFolderMenu.OpenExcelFolderPath()` | 打开表格目录 |
| `XlsxRowAppender.GetColumnValues(int)` / `ContainsColumn(...)` | 列数据查询 |
| `XlsxRowAppender.AppendRow(...)` / `RemoveRows(...)` / `CountDataRows(...)` | 行维护 |
| `XlsxRowAppender.CreateFilteredTablesWorkbook(...)` | 生成仅含指定表的临时工作簿 |

## 配置与扩展点

`DatableConfig`（ScriptableObject）关键字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `LubanDataType` | `Json` | 生成的数据类型 |
| `LubanDataTargetType` | `Both` | 生成端（客户端 / 服务端 / 双端） |
| `LubanManagerName` | `DatableMgr` | 生成的管理器脚本名 |
| `LubanNamespace` | `Cfg` | 生成代码命名空间 |
| `LubanSourcePath` | `EFTools/Datable/Datas/` | 源表目录（工程根相对） |
| `LubanCodePath` | `Assets/luban/Code` | 代码输出目录 |
| `LubanDataPath` | `Assets/luban/Data` | 数据输出目录 |

## 边界与注意

- 本包**只有 Editor 程序集**，不参与玩家构建。
- 单表生成刻意不覆盖代码目录：新增 bean / 字段时先跑一次全量生成。
- `LubanSourcePath` 兼容历史绝对路径，但新配置应使用工程根相对路径。
- 生成结果依赖外部 Luban 可执行文件；未安装时面板会失败。

## 目录结构

```
cn.efefef.datable/
├── Editor/DatableConfigPanel.cs   # 面板与生成流程
├── Editor/DatableConfig.cs        # 配置数据
├── Editor/DatableFolderMenu.cs    # 目录菜单
├── Editor/XlsxRowAppender.cs      # 表格维护工具
└── Editor/DataType.cs             # 数据类型枚举
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.datable": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.datable"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.datable": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.datable&ref=cn.efefef.datable-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖、Unity 版本
- `Editor/DatableConfig.cs:27,29,41,44,47,54`：配置字段与路径解析
- `Editor/DatableConfigPanel.cs:558`：`EFTools/🎈 Utility/📊 Start Datable (Luban)` 菜单
- `Editor/DatableFolderMenu.cs:32`：`EFTools/📂 Folders/Excel` 菜单
- `Editor/DatableConfigPanel.cs:566`：`GenerateTables` 签名
