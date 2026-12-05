# EF.Packages

EF 包管理与配置中心，仅编辑器，无运行时程序集。

---

## 核心概念

包版本 0.1.1，Editor 程序集 `EF.PackageManager.Editor`（命名空间 `EasyFramework.Packages`）。集中管理本地包 / Git 包清单、版本状态与更新检查。

- **面板** `EFPackageConfigPanel`：集中管理包清单、版本状态与更新检查。
- **工具** `ServerToolkit`：配置读写、目录生成、SemVer 版本递增、远端地址拼装与 token 存取。
- **模型** `EFPackageCatalog` / `EFPackageInfo` / `PackageConfig` / `GitPackageInfo`，JSON 序列化。
- **平台** `ServerType`：`Gitee` / `GitHub`，默认 `Gitee`；raw 地址与 token 按平台分别配置。

> 版本递增只产生候选字符串，不会自动打 tag 或提交代码；不要提交包含真实凭证的配置文件。

## 特性

- **配置读写**：`GetPackageConfig` / `SavePackageConfig` 读取 / 保存本地包配置，`FromJson` / `ToJson` 支持序列化。
- **目录管理**：`LoadCatalog` / `SaveCatalog` / `GenerateCatalogFromLocalPackages` 扫描本地 EF 包生成官方目录。
- **版本工具**：`TryReadPackageJsonVersion` 直读 `package.json`（不依赖 Unity 缓存）；`TryBumpSemVer` / `TryBumpVersion` 递增预览。
- **远端地址**：`GetFrameworkPath` / `GetFrameworkOwner` / `GetRawUrl` 拼装 raw 下载地址。
- **凭证管理**：`GetToken` / `SetToken` 按 `ServerType` 读写请求令牌。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core`）：

```json
"cn.efefef.packages": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.packages"
```

## 快速开始

```csharp
using EasyFramework.Packages;

PackageConfig config = ServerToolkit.GetPackageConfig();
ServerToolkit.SavePackageConfig(config);

EFPackageCatalog catalog = ServerToolkit.GenerateCatalogFromLocalPackages();
ServerToolkit.SaveCatalog(catalog);
```

---

## API 参考

### 工具 `ServerToolkit`

```csharp
/// <summary>获取包配置数据</summary>
/// <returns>包配置数据，文件不存在时返回 null</returns>
PackageConfig GetPackageConfig();

/// <summary>保存包配置数据</summary>
/// <param name="packageConfig">包配置数据</param>
void SavePackageConfig(PackageConfig packageConfig);

/// <summary>保存包配置 JSON 文本</summary>
/// <param name="packageConfig">包配置 JSON 文本</param>
void SavePackageConfig(string packageConfig);

/// <summary>加载本地官方包目录</summary>
/// <returns>本地官方包目录，不存在时返回 null</returns>
EFPackageCatalog LoadCatalog();

/// <summary>保存官方包目录</summary>
/// <param name="catalog">官方包目录</param>
void SaveCatalog(EFPackageCatalog catalog);

/// <summary>从本地扫描所有 EF 包，生成官方目录</summary>
/// <returns>生成的官方包目录</returns>
EFPackageCatalog GenerateCatalogFromLocalPackages();

/// <summary>读取指定包 package.json 中的版本号（不依赖 Unity 的包信息缓存）</summary>
/// <param name="packageName">包名</param>
/// <param name="version">读到的版本号</param>
/// <returns>文件存在且解析成功返回 true</returns>
bool TryReadPackageJsonVersion(string packageName, out string version);

/// <summary>按 SemVer 规则上升指定段：MAJOR/MINOR/PATCH，高位 +1 时低位归零</summary>
/// <param name="version">原版本号；空串按 0.0.0 起算</param>
/// <param name="segment">要上升的段（0=MAJOR, 1=MINOR, 2=PATCH）</param>
/// <param name="bumped">上升后的版本号</param>
/// <returns>解析成功返回 true；段越界、非数字或溢出时返回 false</returns>
bool TryBumpSemVer(string version, int segment, out string bumped);

/// <summary>末位版本号 +1 并按十进制进位（0.0.9 到 0.1.0、0.9.9 到 1.0.0、9.9.9 到 10.0.0）</summary>
/// <param name="version">原版本号；空串按 0.0.0 起算</param>
/// <param name="bumped">上升后的版本号</param>
/// <returns>解析成功返回 true；含非数字分段或溢出时返回 false</returns>
bool TryBumpVersion(string version, out string bumped);

/// <summary>获取请求链接地址（框架仓库）</summary>
/// <param name="platform">远端类型</param>
/// <returns>框架仓库链接地址</returns>
string GetFrameworkPath(ServerType platform);

/// <summary>获取框架作者名</summary>
/// <param name="platform">远端类型</param>
/// <returns>框架作者名</returns>
string GetFrameworkOwner(ServerType platform);

/// <summary>获取文件的原始链接地址</summary>
/// <param name="platform">远端类型</param>
/// <param name="owner">仓库拥有者名</param>
/// <param name="repo">框架名</param>
/// <param name="branch">分支名</param>
/// <param name="filePath">位于项目下的具体位置</param>
/// <returns>文件的原始链接地址</returns>
string GetRawUrl(ServerType platform, string owner, string repo, string branch, string filePath);

/// <summary>获取指定平台的请求令牌</summary>
/// <param name="platform">远端类型</param>
/// <returns>请求令牌</returns>
string GetToken(ServerType platform);

/// <summary>设置指定平台的请求令牌</summary>
/// <param name="platform">远端类型</param>
/// <param name="token">请求令牌</param>
void SetToken(ServerType platform, string token);
```

### 数据模型

```csharp
/// <summary>从 JSON 反序列化官方包目录</summary>
/// <param name="json">JSON 文本</param>
/// <returns>官方包目录</returns>
EFPackageCatalog FromJson(string json);

/// <summary>将官方包目录序列化为 JSON</summary>
/// <returns>JSON 文本</returns>
string EFPackageCatalog.ToJson();

/// <summary>刷新统计摘要</summary>
void PackageConfig.RefreshSummary();

/// <summary>从 JSON 反序列化包配置并刷新统计摘要</summary>
/// <param name="json">JSON 文本</param>
/// <returns>包配置对象；反序列化失败时返回 null</returns>
PackageConfig FromJson(string json);

/// <summary>刷新统计摘要并将包配置序列化为 JSON</summary>
/// <returns>JSON 文本</returns>
string PackageConfig.ToJson();
```

### 枚举 `ServerType`

```csharp
/// <summary>Gitee 平台</summary>
Gitee,

/// <summary>GitHub 平台</summary>
GitHub
```

---

## 版本语义

- `TryBumpSemVer` 按 MAJOR/MINOR/PATCH 段上升，高位 +1 时低位归零。
- `TryBumpVersion` 末位 +1 并按十进制进位：`0.0.9 → 0.1.0`、`0.9.9 → 1.0.0`、`9.9.9 → 10.0.0`。
- 版本递增只产生候选字符串，不会自动打 tag 或提交代码。
- `TryReadPackageJsonVersion` 直读 `package.json`，不依赖 Unity 包信息缓存。

## 边界与注意

> 仅 Unity Editor 生效，玩家构建中不可引用。

- `GetRawUrl` 对不支持的 `ServerType` 抛 `NotSupportedException`。
- 默认 `serverType = Gitee`；不要提交包含真实凭证的配置文件。
