---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Datable Luban 导表封装时使用，覆盖全量/单表生成、工程根相对路径、XlsxRowAppender 工作簿维护、bean 登记与菜单入口。输入是 Packages/cn.efefef.datable 下的 C# 代码或导表需求，输出符合 Luban 约定的调用代码与修复方案。不用于非 Luban 的 Excel 处理或第三方导表工具任务。"
applyTo: "Packages/cn.efefef.datable/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-datable/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Datable 使用技能

面向任何 AI 编码工具的可执行指南。目标：在本仓库中用 EF.Datable 正确生成配置表、维护工作簿、排查导表失败，不破坏 `DatableMgr` 注册表，不制造跨机器路径噪音。

所有路径均为仓库根目录相对路径。权威文档：`Packages/cn.efefef.datable/README.md`。本技能给出心智模型、硬性规则和落地流程；API 细节以 README 和源码为准，拿不准时先读源码再写代码。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.datable`（**只有 Editor 程序集** `EF.Datable.Editor`）
- 命名空间：`EasyFramework.Dataable`（Config / Panel / FolderMenu / DataType；注意是 `Dataable` 拼写）；**`XlsxRowAppender` 例外，在 `EasyFramework.Edit` 且是 `public static class`（无构造函数，直接静态调用）**
- 依赖：包依赖只有 `cn.efefef.core`；导表依赖**本机 .NET 8 SDK**（`DotNetToolkit.EnsureDotNetVersion(8, ...)`），Luban 工具随包自带（`LubanTools~/Luban/Luban.dll`）——不是让用户另装 Luban
- 入口：`DatableConfigPanel.GenerateTables(...)`（静态调用口）+ 面板菜单
- 菜单：`EFTools/🎈 Utility/📊 Start Datable (Luban)`（面板）、`EFTools/📂 Folders/Excel`（打开表格目录）

## 2. 心智模型

1. 本包是 Luban 的编辑器封装：统一全量 / 单表生成流程，**路径以工程根相对值保存**，跨机器无 git 噪音。
2. 配置 `DatableConfig`（ScriptableObject）：
   - `LubanSourcePath` 默认 `"EFTools/Datable/Datas/"`（常量 `DefaultSourceDir`）
   - `LubanCodePath` 默认 `"Assets/luban/Code"`、`LubanDataPath` 默认 `"Assets/luban/Data"`
   - `LubanManagerName` 默认 `"DatableMgr"`、`LubanNamespace` 默认 `"Cfg"`
   - `ResolveSourcePath()` 把相对路径按工程根拼成绝对路径；历史遗留的绝对路径直接沿用。
3. 生成入口 `DatableConfigPanel.GenerateTables(IReadOnlyList<string> tableFullNames)` 返回 `bool`；表全名形如 `item.ItemTb`。
4. `XlsxRowAppender` 读写 `__tables__.xlsx` / `__beans__.xlsx` / `__enums__.xlsx`（枚举 `LubanConfigFile`：`Tables` / `Beans` / `Enums`），含追加、查重、删行、生成过滤副本。
5. **单表生成刻意用临时 schema + 临时 conf + 输出隔离**，不覆盖代码目录，避免破坏 `DatableMgr` 注册表。

## 3. 硬性规则（不可违反）

- **新增 bean / 字段后先跑一次全量生成**——单表生成刻意不覆盖代码目录，新定义不会生成到 `Assets/luban/Code`。
- 全量生成按 `luban.conf` 输出，**会弹清空确认并备份旧数据**；**单表生成用过滤后的 `__tables__.xlsx` 副本**（`CreateFilteredTablesWorkbook`），绕过其它坏表定义，**原工作簿不动**，生成的数据会合并回正式目录。
- 列号一律 **1-based**（A 列 = 1）；表头说明行（行号 ≤ 3）在**读取 / 删除 / 统计 / 过滤副本**中跳过，但**查重（`ColumnContains`）包含表头行**——查重值不要取表头文案。
- `int` 值按数字写入/比对，其余按文本；`AppendLastRow` 的 `uniqueColumn` 必须包含在 `cells` 中，否则**参数校验失败：`D.Error` 并直接返回 `false`**（不会执行查重）。
- `AppendBean` 是**幂等 Ensure**：bean 全名已存在时跳过并返回 `true`；字段按 Luban 约定分行（首字段与 bean 名同行，后续字段 `full_name` 留空）。
- 路径一律存**工程根相对值**；不要写死绝对路径（跨机器会产生 git 噪音）。读路径统一走 `ResolveSourcePath()`。
- 本机无 .NET 8 SDK 或版本过低时生成返回 false（前置检查 `EnsureDotNetVersion(8, ...)`）；Luban 工具随包自带，无需另装。
- `GenerateTables` 返回 `bool` 表示成功与否；**不抛异常给调用方**（失败信息在面板/日志里），不要靠 try/catch 判断。
- 路径解析统一走 `DatableConfig` **实例方法** `ResolveSourcePath()`（非静态）；`XlsxRowAppender` 内部有**私有** `ResolveTablesPath()`（不是公开 API）用它定位三份工作簿，配置目录不存在时回落默认目录。菜单 `EFTools/📂 Folders/Excel` **固定打开默认目录、不随 `LubanSourcePath` 变化**——改导表目录只改配置即可，不必改菜单。
- `DatableFolderMenu.OpenExcelFolderPath()` 固定打开默认目录；实际导表路径由配置的 `LubanSourcePath` 决定，**改导表目录只改配置即可，菜单无需改动**（菜单行为不随配置变化）。

## 4. 标准流程：生成配置表

### 4.1 编辑器路径（推荐）

1. 默认用菜单 `EFTools/📂 Folders/Excel` 放入表格（`.xlsx` / `.xls` / `.xlsm` / `.csv`）；自定义目录则把表放进配置的 `LubanSourcePath`，该菜单仍只打开默认目录。
2. 菜单 `EFTools/🎈 Utility/📊 Start Datable (Luban)` 打开面板；`LubanSourcePath` / `LubanCodePath` / `LubanDataPath` / `LubanNamespace` 在**配置资产上编辑**（面板只显示/复制/打开，字段名带 `Luban` 前缀）。
3. 全量生成走面板按钮；单表生成指定表全名，走临时 schema + 临时 conf + 输出隔离路径。

### 4.2 静态调用

```csharp
using EasyFramework.Dataable; // 注意 Dataable 拼写

// 单表生成（按表全名）
bool ok = DatableConfigPanel.GenerateTables(new[] { "item.ItemTb" });

// 全量生成（传空/全部表全名由面板配置决定）
bool all = DatableConfigPanel.GenerateTables(Array.Empty<string>());
```

### 4.3 工作簿维护（XlsxRowAppender）

```csharp
using EasyFramework.Edit; // XlsxRowAppender 在此命名空间，且是静态类，无构造函数

// 直接用静态方法，工作簿路径由配置 LubanSourcePath 解析
bool exists = XlsxRowAppender.Exists();

// 查重 + 追加（列号 1-based，uniqueColumn 必须在 cells 中）
if (!XlsxRowAppender.ContainsColumn(1, "item_001"))
{
    var cells = new Dictionary<int, object> { [1] = "item_001", [2] = 100 };
    bool added = XlsxRowAppender.AppendLastRow(cells, uniqueColumn: 1);
}

// 生成只保留指定表的 __tables__.xlsx 副本（单表生成用）
bool filtered = XlsxRowAppender.CreateFilteredTablesWorkbook(
    new[] { "item.ItemTb" }, targetPath);

// 登记 bean 定义（幂等）
bool ensured = XlsxRowAppender.AppendBean("L10n.Text", 0,
    ("key", "string"), ("value", "string"));
```

## 5. 运行时用法模板

本包**只有 Editor 程序集**，没有运行时 API。业务运行时只读 Luban 生成的代码与数据（默认命名空间 `Cfg`、管理器 `DatableMgr`），不引用本包：

```csharp
// 业务运行时（热更 / AOT 层）——只用 Luban 生成物，不 using EasyFramework.Dataable
var cfg = DatableMgr.Instance.GetItemTb(); // 示例：具体 API 以生成的 DatableMgr 为准
```

> 若看到业务 Runtime 代码 `using EasyFramework.Dataable;`，那是错的——该命名空间在 Editor 程序集，运行时引用会编译不过。

## 6. 路径与生成要点

- 路径保存形态：相对工程根（如 `"EFTools/Datable/Datas/"`、`"Assets/luban/Code"`）；`ResolveSourcePath()` 负责换算本机绝对路径。
- 常量只有 `DefaultSourceDir = "EFTools/Datable/Datas/"`；其余是 `[SerializeField]` **实例字段的默认值**：`LubanManagerName = "DatableMgr"`、`LubanNamespace = "Cfg"`、`LubanCodePath = "Assets/luban/Code"`、`LubanDataPath = "Assets/luban/Data"`。
- 全量生成识别扩展名：`.xlsx` / `.xls` / `.xlsm` / `.csv`。
- 单表生成的隔离目录是临时产物，不要手动往里写东西；生成结束后由包自行清理。
- `GetTableNamesByInput(inputFile)` 读 `__tables__.xlsx` 的 E 列 `input` 与 B 列 `full_name` 配对，一个数据源文件可对应多张表。

## 7. 工作簿维护 API 要点

- `LubanConfigFile` 三值：`Tables`（`__tables__.xlsx`）/ `Beans`（`__beans__.xlsx`）/ `Enums`（`__enums__.xlsx`）。
- 通用方法（带 `LubanConfigFile file` 参数）：`Exists(file)` / `ContainsValue(file, col, value)` / `ReadColumn(file, col)` / `AppendRow(file, cells, uniqueColumn, rowNumber)` / `RemoveRows(file, col, value)` / `CountDataRows(file)`（数据行数）。
- `__tables__` 专用：`Exists()` / `AppendToColumn(col, value)` / `AppendLastRow(cells, uniqueColumn, rowNumber)` / `ContainsColumn(col, value)` / `GetColumnValues(col)` / `RemoveRowsByColumnValue(col, value)` / `GetTableNamesByInput(input)` / `CreateFilteredTablesWorkbook(keepFullNames, targetPath)`。
- `__beans__` 登记 API：`AppendBean(beanFullName, rowNumber, fields)`（写入 `__beans__.xlsx`，**不是** `__tables__`，幂等 Ensure）。
- `rowNumber = 0` 表示自动紧贴最后一个有内容的行；大于 0 是指定行号，**该行已有内容时失败**（不覆盖）。
- `RemoveRowsByColumnValue` / `RemoveRows` 返回实际删除行数，`0` 表示无匹配（正常情况，不是错误）。
- `GetColumnValues` / `ReadColumn` 去重、保序、跳过表头（行号 ≤ 3）。

## 8. 常见错误对照

| 错误写法 | 正确做法 |
| --- | --- |
| `using EasyFramework.Datable;` | 命名空间是 `EasyFramework.Dataable`（Dataable） |
| Runtime 代码引用本包 | 本包只有 Editor 程序集；运行时只用 Luban 生成物 |
| 新增 bean 后只跑单表生成 | 先跑一次全量生成，否则新定义不进代码目录 |
| 列号从 0 开始 | 列号 1-based（A 列 = 1） |
| 把表头行算进读取/删除/统计 | 这些路径跳过行号 ≤ 3 的表头；但**查重包含表头**，别用表头文案当查重值 |
| 配置里写绝对路径 | 用工程根相对值；读走 `ResolveSourcePath()` |
| `AppendLastRow` 的 uniqueColumn 不在 cells 里 | uniqueColumn 必须包含在 cells 中 |
| 靠 try/catch 判断生成成功 | 看 `GenerateTables` 返回的 `bool` |
| 手动改单表生成的临时隔离目录 | 临时产物由包管理，不动它 |
| 以为表格目录不可改 | `LubanSourcePath` 可自定义；菜单只固定打开默认目录 |
| 以为要另装 Luban | Luban 随包自带；前置检查的是本机 .NET 8 SDK |

## 9. 自检清单

完成一次 EF.Datable 改动前逐项确认：

- [ ] using 命名空间拼写为 `EasyFramework.Dataable`
- [ ] 没有在 Runtime 代码里引用本包
- [ ] 新增 bean / 字段后先跑过全量生成
- [ ] 路径全部为工程根相对值，读取走 `ResolveSourcePath()`
- [ ] 列号 1-based；表头在读取/删除/统计跳过、**查重包含表头**
- [ ] `uniqueColumn` 包含在 `cells` 中
- [ ] 生成成功按返回 `bool` 判断，未套 try/catch
- [ ] 表文件路径与 `LubanSourcePath` 一致（默认 `EFTools/Datable/Datas`，可自定义）
- [ ] 单表生成的临时隔离目录未被手动改动

## 10. 参考

- 完整 API 与边界：`Packages/cn.efefef.datable/README.md`、`README.en.md`
- 生成入口：`Editor/DatableConfigPanel.cs`（`GenerateTables`、菜单 `EFTools/🎈 Utility/📊 Start Datable (Luban)`）
- 配置：`Editor/DatableConfig.cs`（`DefaultSourceDir` / `ResolveSourcePath()` / 默认路径）
- 工作簿维护：`Editor/XlsxRowAppender.cs`（`LubanConfigFile` / `AppendBean` / `CreateFilteredTablesWorkbook` 等）
- 目录菜单：`Editor/DatableFolderMenu.cs`（`EFTools/📂 Folders/Excel`）
- 数据类型：`Editor/DataType.cs`
