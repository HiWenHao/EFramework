# EF.Datable

Luban 导表工具的 Unity 编辑器封装：统一全量 / 单表生成流程，路径以工程根相对值保存。

---

## 核心概念

本包只有 Editor 程序集 `EF.Datable.Editor`（命名空间 `EasyFramework.Dataable`），导表需本地安装 Luban。面板统一扫描表格目录并调用 Luban 生成代码与数据。

- **配置** `DatableConfig`：`LubanSourcePath` / `LubanCodePath` / `LubanDataPath` / `LubanNamespace`，路径存工程根相对值，`ResolveSourcePath()` 换算本机绝对路径。
- **面板** `DatableConfigPanel`：全量 / 单表生成入口，`GenerateTables` 是静态调用口。
- **表格维护** `XlsxRowAppender`：读写 `__tables__.xlsx` / `__beans__.xlsx` 等工作簿，含追加、查重、删行、生成过滤副本。
- **表格目录** `DatableFolderMenu.OpenExcelFolderPath()` 打开 `EFTools/Datable/Datas`。

> 单表生成刻意用临时 schema + 临时 conf + 输出隔离，不覆盖代码目录，避免破坏 `DatableMgr` 注册表。

## 特性

- **全量生成**：扫描 `EFTools/Datable/Datas` 下的 `.xlsx` / `.xls` / `.xlsm` / `.csv`，按 `luban.conf` 输出代码与数据。
- **单表生成**：过滤 `__tables__.xlsx` 只保留指定表定义的副本，绕过其它坏表定义。
- **表格维护**：按列追加 / 查重 / 删行，登记 Luban bean 定义（幂等 Ensure 语义），按数据源反查表全名。
- **路径可移植**：相对工程根保存，跨机器无 git 噪音；历史遗留的绝对路径直接沿用。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core`）：

```json
"cn.efefef.datable": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.datable"
```

导表需本地安装 Luban，未安装时生成会失败。

## 快速开始

菜单 `EFTools/📂 Folders/Excel` 放入表格，`EFTools/🎈 Utility/📊 Start Datable (Luban)` 打开面板并生成。也可静态调用：

```csharp
using EasyFramework.Dataable;

bool ok = DatableConfigPanel.GenerateTables(new[] { "item.ItemTb" });
```

---

## API 参考

### 生成入口 `DatableConfigPanel`

```csharp
/// <summary>按表全名生成（全量 / 单表由面板配置决定）</summary>
/// <param name="tableFullNames">表全名列表</param>
/// <returns>生成是否成功</returns>
bool GenerateTables(IReadOnlyList<string> tableFullNames);
```

### 配置 `DatableConfig`

```csharp
/// <summary>默认表格源目录</summary>
const string DefaultSourceDir = "EFTools/Datable/Datas/";

/// <summary>Luban 管理器名，默认 DatableMgr</summary>
string LubanManagerName;

/// <summary>Luban 命名空间，默认 Cfg</summary>
string LubanNamespace;

/// <summary>Luban 表格源路径，默认 DefaultSourceDir</summary>
string LubanSourcePath;

/// <summary>Luban 代码输出路径，默认 Assets/luban/Code</summary>
string LubanCodePath;

/// <summary>Luban 数据输出路径，默认 Assets/luban/Data</summary>
string LubanDataPath;

/// <summary>把 LubanSourcePath 换算为本机绝对路径：相对值按工程根拼接，历史遗留的绝对值直接沿用</summary>
string ResolveSourcePath();
```

### 表格维护 `XlsxRowAppender`

```csharp
/// <summary>把一个数据增加到指定列的尾部</summary>
/// <param name="columnIndex">列号（1-based，A 列 = 1）</param>
/// <param name="value">单元格值：int 写为数字，其余写为文本</param>
/// <returns>true = 追加成功；false = 数据不正确或写入失败</returns>
bool AppendToColumn(int columnIndex, object value);

/// <summary>增加一行数据至尾部</summary>
/// <param name="cells">列号（1-based）到单元格值：int 写为数字，其余写为文本</param>
/// <param name="uniqueColumn">唯一性判定列号，必须包含在 cells 中</param>
/// <param name="rowNumber">目标行号：0 = 自动紧贴最后一个有内容的行；大于 0 = 指定行号（已有内容时失败）</param>
/// <returns>true = 追加成功；false = 数据不正确或写入失败</returns>
bool AppendLastRow(IReadOnlyDictionary<int, object> cells, int uniqueColumn, int rowNumber = 0);

/// <summary>检测指定列中是否已存在某个数据</summary>
/// <param name="columnIndex">列号（1-based，A 列 = 1）</param>
/// <param name="value">要检测的数据：int 按数字比对，其余按文本比对</param>
/// <returns>true = 已存在；false = 不存在或检测失败</returns>
bool ContainsColumn(int columnIndex, object value);

/// <summary>检测 Luban 表定义工作簿（__tables__.xlsx）是否存在</summary>
/// <returns>true = 文件存在；false = 不存在（未配置数据表的工程属正常状态）</returns>
bool Exists();

/// <summary>删除工作簿中「指定列的值等于指定文本」的那一行（整行删除）</summary>
/// <param name="columnIndex">列号（1-based，A 列 = 1）</param>
/// <param name="value">要匹配的值（按文本比对）</param>
/// <returns>实际删除的行数（0 = 无匹配行，属正常情况）</returns>
int RemoveRowsByColumnValue(int columnIndex, string value);

/// <summary>读取指定列中所有非空值（去重，保持出现顺序；跳过表头说明行）</summary>
/// <param name="columnIndex">列号（1-based，A 列 = 1）</param>
/// <returns>该列的所有值；失败返回空列表</returns>
List<string> GetColumnValues(int columnIndex);

/// <summary>按数据源文件查找对应的表全名（读 __tables__.xlsx 的 E 列 input 与 B 列 full_name 配对）</summary>
/// <param name="inputFile">数据源：相对路径或纯文件名均可</param>
/// <returns>匹配的表全名列表（一个文件可对应多表）</returns>
List<string> GetTableNamesByInput(string inputFile);

/// <summary>生成只保留指定表定义的 __tables__.xlsx 副本（原文件不动）</summary>
/// <param name="keepFullNames">要保留的表全名列表</param>
/// <param name="targetPath">副本输出路径</param>
/// <returns>true = 生成成功</returns>
bool CreateFilteredTablesWorkbook(IReadOnlyList<string> keepFullNames, string targetPath);

/// <summary>登记 Luban bean 定义（写入 __beans__.xlsx），幂等 Ensure 语义</summary>
/// <param name="beanFullName">bean 全名（包含模块），如 L10n.Text</param>
/// <param name="rowNumber">目标起始行号：0 = 自动；大于 0 = 指定起始行</param>
/// <param name="fields">字段列表（字段名, 类型），按声明顺序写入</param>
/// <returns>true = 已存在或登记成功；false = 数据不正确或写入失败</returns>
bool AppendBean(string beanFullName, int rowNumber, params (string name, string type)[] fields);

/// <summary> Luban 配置文件是否存在</summary>
/// <param name="file">配置文件类型</param>
bool Exists(LubanConfigFile file);

/// <summary>在指定配置文件中查找某列是否包含某值（表头行不参与）</summary>
/// <param name="file">配置文件类型</param>
/// <param name="columnIndex">列号（1-based）</param>
/// <param name="value">匹配值</param>
bool ContainsValue(LubanConfigFile file, int columnIndex, string value);

/// <summary>读取指定配置文件某列的所有非空值（去重、保序、跳过表头）</summary>
/// <param name="file">配置文件类型</param>
/// <param name="columnIndex">列号（1-based）</param>
List<string> ReadColumn(LubanConfigFile file, int columnIndex);

/// <summary>在指定配置文件追加一行（列号到值；uniqueColumn 用于查重，rowNumber=0 自动定位末行）</summary>
/// <param name="file">配置文件类型</param>
/// <param name="cells">列号到值</param>
/// <param name="uniqueColumn">查重列</param>
/// <param name="rowNumber">目标行号，0 = 自动</param>
bool AppendRow(LubanConfigFile file, IReadOnlyDictionary<int, object> cells, int uniqueColumn, int rowNumber = 0);

/// <summary>删除指定配置文件中「某列值等于给定值」的所有数据行（表头不参与）</summary>
/// <param name="file">配置文件类型</param>
/// <param name="columnIndex">列号（1-based）</param>
/// <param name="value">匹配值</param>
/// <returns>删除行数</returns>
int RemoveRows(LubanConfigFile file, int columnIndex, string value);

/// <summary>统计指定配置文件的数据行数（跳过表头）</summary>
/// <param name="file">配置文件类型</param>
int CountDataRows(LubanConfigFile file);
```

### 目录菜单 `DatableFolderMenu`

```csharp
/// <summary>打开表格目录（EFTools/Datable/Datas）</summary>
void OpenExcelFolderPath();
```

---

## 生成语义

- 全量生成按 `luban.conf` 输出代码与数据；单表生成用临时 schema + 临时 conf + 输出隔离，不覆盖代码目录。
- `CreateFilteredTablesWorkbook` 只保留指定表的定义副本，绕过其它坏表定义；原 `__tables__.xlsx` 不动。
- `AppendBean` 是幂等 Ensure：bean 全名已存在时跳过并返回 true；字段按 Luban 约定分行（首字段与 bean 名同行，后续字段 full_name 留空）。
- 表头说明行（行号 <= 3）永不参与匹配或统计。

## 边界与注意

> 新增 bean / 字段时先跑一次全量生成，单表生成刻意不覆盖代码目录。

- `DatableConfig` 关键字段：`LubanSourcePath`、`LubanCodePath`、`LubanDataPath`、`LubanNamespace`。
- 未安装 Luban 时生成会失败；路径保存为工程根相对值，跨机器无 git 噪音。
