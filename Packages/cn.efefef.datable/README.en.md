# EF.Datable

Unity Editor wrapper for the Luban table-export tool: unified full / single-table generation, paths stored relative to the project root.

---

## Core Concepts

This package has only the Editor assembly `EF.Datable.Editor` (namespace `EasyFramework.Dataable`); Luban must be installed locally to export. The panel scans the table directory and invokes Luban to generate code and data.

- **Config** `DatableConfig`: `LubanSourcePath` / `LubanCodePath` / `LubanDataPath` / `LubanNamespace`, paths stored relative to the project root; `ResolveSourcePath()` converts to a local absolute path.
- **Panel** `DatableConfigPanel`: full / single-table generation entry, `GenerateTables` is the static call.
- **Table maintenance** `XlsxRowAppender`: reads and writes `__tables__.xlsx` / `__beans__.xlsx` workbooks — append, dedupe, remove rows, create filtered copies.
- **Table folder** `DatableFolderMenu.OpenExcelFolderPath()` opens `EFTools/Datable/Datas`.

> Single-table generation deliberately uses a temporary schema + conf + isolated output, never overwriting the code directory, to avoid breaking the `DatableMgr` registry.

## Features

- **Full generation**: scans `.xlsx` / `.xls` / `.xlsm` / `.csv` under `EFTools/Datable/Datas`, outputs code and data per `luban.conf`.
- **Single-table generation**: creates a filtered `__tables__.xlsx` copy keeping only the given table definitions, bypassing other broken definitions.
- **Table maintenance**: append / dedupe / remove rows by column, register Luban bean definitions (idempotent Ensure), reverse-look-up table full names by data source.
- **Portable paths**: stored relative to the project root, no git noise across machines; legacy absolute paths are kept as-is.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core`):

```json
"cn.efefef.datable": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.datable"
```

Luban must be installed locally; generation fails without it.

## Quick Start

Use menu `EFTools/📂 Folders/Excel` to drop tables, then `EFTools/🎈 Utility/📊 Start Datable (Luban)` to open the panel and generate. Or call statically:

```csharp
using EasyFramework.Dataable;

bool ok = DatableConfigPanel.GenerateTables(new[] { "item.ItemTb" });
```

---

## API Reference

### Generation Entry `DatableConfigPanel`

```csharp
/// <summary>Generate by table full names (full / single decided by panel config)</summary>
/// <param name="tableFullNames">Table full name list</param>
/// <returns>Whether generation succeeded</returns>
bool GenerateTables(IReadOnlyList<string> tableFullNames);
```

### Config `DatableConfig`

```csharp
/// <summary>Default table source directory</summary>
const string DefaultSourceDir = "EFTools/Datable/Datas/";

/// <summary>Luban manager name, defaults to DatableMgr</summary>
string LubanManagerName;

/// <summary>Luban namespace, defaults to Cfg</summary>
string LubanNamespace;

/// <summary>Luban table source path, defaults to DefaultSourceDir</summary>
string LubanSourcePath;

/// <summary>Luban code output path, defaults to Assets/luban/Code</summary>
string LubanCodePath;

/// <summary>Luban data output path, defaults to Assets/luban/Data</summary>
string LubanDataPath;

/// <summary>Resolve LubanSourcePath to a local absolute path; relative values join the project root, legacy absolutes are kept.</summary>
string ResolveSourcePath();
```

### Table Maintenance `XlsxRowAppender`

```csharp
/// <summary>Append a data item to the end of a specified column.</summary>
/// <param name="columnIndex">Column index (1-based, A = 1).</param>
/// <param name="value">Cell value: int as a number, anything else as text.</param>
/// <returns>true on success; false when the data is invalid or the write failed.</returns>
bool AppendToColumn(int columnIndex, object value);

/// <summary>Add a row of data to the end.</summary>
/// <param name="cells">Column index (1-based) to cell value: int as a number, anything else as text.</param>
/// <param name="uniqueColumn">Uniqueness column index, must be one of the cells.</param>
/// <param name="rowNumber">Target row: 0 = auto after the last content row; greater than 0 = explicit row (fails if it already has content).</param>
/// <returns>true on success; false when the data is invalid or the write failed.</returns>
bool AppendLastRow(IReadOnlyDictionary<int, object> cells, int uniqueColumn, int rowNumber = 0);

/// <summary>Check whether a value already exists in the specified column.</summary>
/// <param name="columnIndex">Column index (1-based, A = 1).</param>
/// <param name="value">Value to check: int compares numerically, others as text.</param>
/// <returns>true when present; false when absent or the check failed.</returns>
bool ContainsColumn(int columnIndex, object value);

/// <summary>Checks whether the Luban table-definition workbook (__tables__.xlsx) exists.</summary>
/// <returns>true when the file exists; false otherwise (normal for projects without tables).</returns>
bool Exists();

/// <summary>Deletes the row whose value in the given column equals the given text (the whole row is removed).</summary>
/// <param name="columnIndex">Column index (1-based, A = 1).</param>
/// <param name="value">Value to match (compared as text).</param>
/// <returns>Number of rows actually removed (0 when nothing matched, which is normal).</returns>
int RemoveRowsByColumnValue(int columnIndex, string value);

/// <summary>Reads all non-empty values of a column (deduplicated, in order of appearance; header rows skipped).</summary>
/// <param name="columnIndex">Column index (1-based, A = 1).</param>
/// <returns>All values in the column; empty on failure.</returns>
List<string> GetColumnValues(int columnIndex);

/// <summary>Find table full names by data source file (pairs column E input with column B full_name).</summary>
/// <param name="inputFile">Data source: relative path or bare file name.</param>
/// <returns>Matched table full names (one file may map to several tables).</returns>
List<string> GetTableNamesByInput(string inputFile);

/// <summary>Create a filtered copy of __tables__.xlsx keeping only the given tables (original untouched).</summary>
/// <param name="keepFullNames">Table full names to keep</param>
/// <param name="targetPath">Output path for the filtered copy</param>
/// <returns>true on success</returns>
bool CreateFilteredTablesWorkbook(IReadOnlyList<string> keepFullNames, string targetPath);

/// <summary>Registers a Luban bean definition into __beans__.xlsx (idempotent Ensure).</summary>
/// <param name="beanFullName">Full bean name including module, e.g. L10n.Text.</param>
/// <param name="rowNumber">Start row: 0 = auto; greater than 0 = explicit start row.</param>
/// <param name="fields">Fields as (name, type) pairs, written in declaration order.</param>
/// <returns>true when present or registered; false when the data is invalid or the write failed.</returns>
bool AppendBean(string beanFullName, int rowNumber, params (string name, string type)[] fields);

/// <summary>Whether the given Luban config workbook exists.</summary>
/// <param name="file">Config file kind</param>
bool Exists(LubanConfigFile file);

/// <summary>Check whether a column in the given workbook contains a value (header rows excluded).</summary>
/// <param name="file">Config file kind</param>
/// <param name="columnIndex">Column index (1-based)</param>
/// <param name="value">Value to match</param>
bool ContainsValue(LubanConfigFile file, int columnIndex, string value);

/// <summary>Read all non-empty values of a column (deduplicated, ordered, header skipped).</summary>
/// <param name="file">Config file kind</param>
/// <param name="columnIndex">Column index (1-based)</param>
List<string> ReadColumn(LubanConfigFile file, int columnIndex);

/// <summary>Append a row to the given workbook.</summary>
/// <param name="file">Config file kind</param>
/// <param name="cells">Column index to value</param>
/// <param name="uniqueColumn">Uniqueness column</param>
/// <param name="rowNumber">Target row, 0 = auto</param>
bool AppendRow(LubanConfigFile file, IReadOnlyDictionary<int, object> cells, int uniqueColumn, int rowNumber = 0);

/// <summary>Delete rows whose column value matches, in the given workbook (header excluded).</summary>
/// <param name="file">Config file kind</param>
/// <param name="columnIndex">Column index (1-based)</param>
/// <param name="value">Value to match</param>
/// <returns>Number of rows removed</returns>
int RemoveRows(LubanConfigFile file, int columnIndex, string value);

/// <summary>Count data rows in the given workbook (header excluded).</summary>
/// <param name="file">Config file kind</param>
int CountDataRows(LubanConfigFile file);
```

### Folder Menu `DatableFolderMenu`

```csharp
/// <summary>Open the table folder (EFTools/Datable/Datas)</summary>
void OpenExcelFolderPath();
```

---

## Generation Semantics

- Full generation outputs code and data per `luban.conf`; single-table generation uses temp schema + conf + isolated output, never overwriting the code directory.
- `CreateFilteredTablesWorkbook` keeps only the given table definitions in a copy, bypassing other broken definitions; the original `__tables__.xlsx` is untouched.
- `AppendBean` is an idempotent Ensure: skips and returns true when the bean already exists; fields follow Luban's convention (first field on the bean name's row, later fields leave full_name empty).
- Header rows (row number <= 3) never participate in matching or counting.

## Boundaries and Notes

> Run a full generation first when adding a bean / field; single-table generation deliberately does not overwrite the code directory.

- `DatableConfig` key fields: `LubanSourcePath`, `LubanCodePath`, `LubanDataPath`, `LubanNamespace`.
- Generation fails without Luban installed; paths are stored relative to the project root, no git noise across machines.
