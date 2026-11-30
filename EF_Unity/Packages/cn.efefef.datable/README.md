# EF.Datable

Luban 导表工具的 Unity 编辑器封装，统一全量 / 单表生成流程，路径以工程根相对值保存。

**依赖**：`cn.efefef.core`，导表需本地安装 Luban ｜ **程序集**：`EF.Datable.Editor`（仅 Editor）｜ **命名空间**：`EasyFramework.Dataable`

## 使用

菜单 `EFTools/📂 Folders/Excel` 放入表格，`EFTools/🎈 Utility/📊 Start Datable (Luban)` 打开面板并生成。

```csharp
using EasyFramework.Dataable;

bool ok = DatableConfigPanel.GenerateTables(new[] { "item.ItemTb" });
```

## 特性

- 扫描 `EFTools/Datable/Datas` 下的 `.xlsx` / `.xls` / `.xlsm` / `.csv`。
- 全量生成：按 `luban.conf` 输出代码与数据。
- 单表生成：临时 schema + 临时 conf + 输出隔离，不覆盖代码目录，避免破坏 `DatableMgr` 注册表。
- 路径保存为工程根相对值，跨机器无 git 噪音。

## 安装

```json
"cn.efefef.datable": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.datable"
```

## 常用 API

| API | 说明 |
|---|---|
| `DatableConfigPanel.GenerateTables(IReadOnlyList<string> tableFullNames)` | 按表名生成 |
| `DatableConfig.ResolveSourcePath()` | 工程根相对路径转绝对路径 |
| `DatableFolderMenu.OpenExcelFolderPath()` | 打开表格目录 |
| `XlsxRowAppender.GetColumnValues(int)` / `AppendRow(...)` / `RemoveRows(...)` | 表格维护 |

## 注意

- 新增 bean / 字段时先跑一次全量生成，单表生成刻意不覆盖代码目录。
- `DatableConfig` 关键字段：`LubanSourcePath`、`LubanCodePath`、`LubanDataPath`、`LubanNamespace`。
- 未安装 Luban 时生成会失败。
