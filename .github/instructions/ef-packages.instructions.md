---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF 包管理与配置中心时使用，覆盖 ServerToolkit 静态 API、包目录读写、Gitee/GitHub/Local 三平台、SemVer 版本递增与配置面板。输入是 Packages/cn.efefef.packages 下的 C# 代码或包配置需求，输出符合版本语义与读失败禁写约定的代码与修复方案。不用于非 EF 的 UPM 包管理或第三方包工具任务。"
applyTo: "Packages/cn.efefef.packages/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-packages/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Packages 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确读写包配置、递增版本、定位包目录，不触碰读失败禁写与令牌存储的坑。

权威文档：`Packages/cn.efefef.packages/README.md`。**仅 Editor 程序集**，玩家构建不可引用。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.packages`，**只有 Editor / Editor Resources**，无 Runtime / Samples
- 程序集 `EF.PackageManager.Editor`（`Editor/EF.PackageManager.Editor.asmdef`，`includePlatforms: ["Editor"]`）
- 命名空间 `EasyFramework.Packages`（所有 `.cs`）；包依赖 `cn.efefef.core: 1.0.0`
- 面板入口：`EFPackageConfigPanel`（`[EFConfigPanel(Priority = 10)]`，`Editor/EFPackageConfigPanel.cs`），宿主菜单 `EFTools/⚙️ Settings &E`（由 core 的 `EFConfigsPanel.cs` 提供）
- 注意 README 写「包版本 0.1.1」（`README.md`），实际 `package.json` 是 `1.0.0`——以 package.json 为准

## 2. 心智模型

1. `ServerToolkit`（`public static class`，`Editor/ServerToolkit.cs`）是所有包管理操作的静态 API 集中地；**面板 `EFPackageConfigPanel` 的 UI/业务方法几乎全是 private**，业务不要调用面板方法。
2. 两类文件：本地配置 `ConfigPath`（**private static**，指向 `ProjectSettings/EFPackageCache.json`）与官方包目录 `CatalogPath`（**public static**，指向 `Packages/cn.efefef.packages/Editor Resources/EFPackageCache.json`，常量 `RemoteCatalogRepoPath`）。两者不是同一文件。
3. 三平台 `ServerType { Gitee, GitHub, Local }`（`PackageConfig.cs`；README 只列 Gitee/GitHub，**漏 Local**）。
4. 版本递增只产生**候选字符串**（`PendingVersion` / `CurrentVersion`），**不自动打 tag 或提交**；写 `package.json` 的路径有三条：`PublishVersion` / `ResetVersion` 经 `internal static TryWritePackageVersion`（`ServerToolkit.cs`）、新建包时 `CreatePackageJson` 直接 `File.WriteAllText`（`EFPackageConfigPanel.cs`）、`SyncCoreDependencyVersion` 同步各包 `dependencies.core`（`ServerToolkit.cs`）。

## 3. 硬性规则（不可违反）

- **`_configLoadFailed == true` 时禁止写本地配置**：`OnDestroy` 不保存，`SaveConfig` 记 `D.Error(LC.Combine("Packages.ConfigLoadFailedNoWrite"))` 并拒绝（`EFPackageConfigPanel.cs`）——**仅拦本地配置写盘**，维护者按钮仍可直接 `SaveCatalog`。
- **令牌取字段 `_token`（面板输入框，由 `SetToken` 存 EditorPrefs），不是 `_config.token`**——源码明确 `_config.token` 从未被赋值，用它会导致 401/404（`EFPackageConfigPanel.cs`）。
- `GetPackageConfig()`：文件不存在返回 `null` 且 `readFailed=false`；存在但读取/反序列化失败返回 `null` 且 `readFailed=true` 并记 `D.Error`（`ServerToolkit.cs`）。调用方要区分这两种 null。
- `SavePackageConfig` 先 `BackupFile`，失败仅 `D.Warning(LC.Format("Packages.ConfigBackupFailed", ...))`，随后 `WriteAllTextAtomic`，**备份在 `finally` 中删除**——备份失败不中止主写。
- `LoadCatalog` 不存在或异常返回 `null`，异常记 `D.Error`。
- `TryReadPackageJsonVersion` 失败 `version=null`、返回 `false`（异常被吞）。
- `TryBumpSemVer` 仅接受 `segment ∈ [0,2]`、段数 ≤3、目标段 ≠ `int.MaxValue`，失败返回 `bumped = source` + `false`；**`TryBumpVersion` 不限制段数**（`1.2.3.4 → 1.2.3.5`，末位进位）。两者对 null/空按 `"0.0.0"`。`TryParseVersionParts` 用 `NumberStyles.None`，拒绝 `"+1"` / `" 1"` / `"1,000"` / `"1.0-beta"`（方法体）。注意 `TryBumpSemVer` / `TryBumpVersion` 入口先 `version.Trim()`，所以**整串首尾空白会被接受**，被拒的只是段内空白（如 `"1. 2"`）。
- `GetFrameworkPath` / `GetFrameworkOwner` 支持 Gitee/GitHub/Local，其余 `throw new NotSupportedException()`；**`GetRawUrl` 仅支持 GitHub/Gitee**，Local 及其他均抛。`GetRawUrl` 对 `filePath` 按 `/` 分段 `Uri.EscapeDataString` 再拼回，避免 `%2F` 导致 404。
- `GetToken` 缺省返回 `""`；存储键 = `Application.productName + GetKey(platform)`，`GetKey` 映射 GitHub→`"EFPackagesGitHub"`、Gitee→`"EFPackagesGitee"`、Local→`"Local"`，**另有默认分支 `_ => "Local"`**。**不要提交含真实凭证的配置**（见 README）。
- `Local` 模式下 `UpdateAllFromGitOrGitee` 记 `D.Warning` 并提前返回，不走远端（`EFPackageConfigPanel.cs`）。
- 维护者按钮（Generate & Save Catalog、SemVer 三按钮、恢复默认）需 `ServerToolkit.IsFrameworkProject`（检测目录下有 `EFramework.sln` / `EasyFramework-Unity.xmind` / `.github`），且 SemVer 按钮与「恢复默认版本」都要求 `EFPackageSource.Local`（`EFPackageConfigPanel.cs`）。
- `SyncCoreDependencyVersion` 扫 `Packages/cn.efefef.*` 同步 `dependencies.core`，**同步失败只 `D.Warning` 不回滚**；面板 `PublishVersion` / `ResetVersion` 写盘失败记 **`D.Error`**（`EFPackageConfigPanel.cs`）。
- 包目录生成用磁盘 `package.json` 版本**优先于** `PackageInfo.version`。

## 4. 标准流程

```csharp
using EasyFramework.Packages;

// 读配置（区分两种 null）
bool readFailed;
PackageConfig cfg = ServerToolkit.GetPackageConfig(out readFailed);
if (cfg == null && readFailed) { /* 读失败：禁止写盘 */ }

// 读官方包目录
EFPackageCatalog catalog = ServerToolkit.LoadCatalog();   // 不存在/异常 → null

// 版本递增（只产生候选，不写 package.json）
bool ok = ServerToolkit.TryBumpVersion("1.0.9", out string bumped); // → "1.1.0"

// URL 与令牌
string url = ServerToolkit.GetRawUrl(ServerType.GitHub, owner, repo, branch, "path/file.json");
string token = ServerToolkit.GetToken(ServerType.GitHub);
ServerToolkit.SetToken(ServerType.GitHub, "new-token");
```

## 5. 数据模型与默认值

- `ServerType { Gitee, GitHub, Local }`（`PackageConfig.cs`），默认 `serverType = Gitee`。
- `EFPackageSource { Unknown=0, Local, Git, NotInstalled }`（`EFPackageInfo.cs`）；`EFPackageInfo` 默认 `SourceType=Unknown`、`ServerVersion="0.1.0"`、`CurrentVersion="0.1.0"`、`PendingVersion=""`（注释指出曾漏改 0.0.1）。
- `EFPackageCatalog`：`packages = new()`、`generatedTimestamp=0`，`FromJson` 静态 / `ToJson` 实例。
- `PackageConfig.RefreshSummary()` 实例、`FromJson` 静态、`ToJson` 实例。
- `GitPackageConfig` / `Author` / `Sample` 是 Newtonsoft `[JsonProperty]` 字段模型（`GitPackageInfo.cs`）；`GitHubContentItem` / `Links` 是属性模型（`GitHubContentList.cs`）。

## 6. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 用 `_config.token` 做下载认证 | 用 `_token`（面板输入框，SetToken 存 EditorPrefs） |
| 读失败时继续 SaveConfig | `_configLoadFailed` 时拒绝写盘并记 ConfigLoadFailedNoWrite |
| 以为 `GetPackageConfig()==null` 都是文件不存在 | 看 `out readFailed` 区分 |
| 以为版本递增会打 tag / 写 package.json | 只产生候选，不打 tag；写盘只有三条路径（PublishVersion/ResetVersion、新建包 CreatePackageJson、SyncCoreDependencyVersion） |
| 用 `GetRawUrl(ServerType.Local, ...)` | Local 抛 NotSupportedException；只有 GitHub/Gitee |
| 把 `+1` / `1.0-beta` 当版本传给 TryBump | NumberStyles.None 拒绝，失败返回 false + 原值 |
| 把 `ConfigPath` 与 `CatalogPath` 当一个文件 | 前者本地配置（private），后者官方目录（public） |
| 在玩家构建里引用本包 | 仅 Editor 程序集，玩家构建不可引用 |
| 提交含真实 token 的配置 | 令牌存 EditorPrefs，不进版本库 |
| 调用面板的 private 方法（SaveConfig 等） | 用 ServerToolkit 的 public static API |

## 7. 自检清单

- [ ] 读配置区分了「不存在」与「读失败」，读失败未写盘
- [ ] 认证用 `_token` 而非 `_config.token`
- [ ] 版本递增只当候选，未误以为写盘
- [ ] URL 平台只传 GitHub/Gitee
- [ ] 版本号为纯数字点分格式
- [ ] 未在玩家构建引用本包
- [ ] 未提交真实凭证
- [ ] 用 ServerToolkit 静态方法，未调面板私有方法

## 8. 参考

- 静态 API：`Editor/ServerToolkit.cs`（`GetPackageConfig` / `SavePackageConfig` / `LoadCatalog` / `TryBumpVersion` / `GetRawUrl` / `GetToken`）
- 面板：`Editor/EFPackageConfigPanel.cs`（`[EFConfigPanel(Priority=10)]`）
- 数据模型：`Editor/PackageConfig/JsonData/`（`EFPackageCatalog.cs` / `PackageConfig.cs` / `EFPackageInfo.cs` / `GitPackageInfo.cs` / `GitHubContentList.cs`）
- 宿主菜单：`cn.efefef.core/Editor/Windows/ConfigPanel/EFConfigsPanel.cs`（`EFTools/⚙️ Settings &E`）
