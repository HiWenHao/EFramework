# EF.Packages

EF 包管理与配置中心，**仅编辑器**，无运行时程序集。

**依赖**：`cn.efefef.core` ｜ **程序集**：`EF.PackageManager.Editor` ｜ **命名空间**：`EasyFramework.Packages`

## 特性

- `EFPackageConfigPanel`：集中管理本地包 / Git 包清单、版本状态与更新检查。
- `ServerToolkit`：配置读写、目录生成、SemVer 版本递增、远端地址拼装与 token 存取。
- 数据模型：`EFPackageCatalog` / `EFPackageInfo` / `PackageConfig`，JSON 序列化。

## 安装

```json
"cn.efefef.packages": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.packages"
```

## 使用

```csharp
using EasyFramework.Packages;

PackageConfig config = ServerToolkit.GetPackageConfig();
ServerToolkit.SavePackageConfig(config);

EFPackageCatalog catalog = ServerToolkit.GenerateCatalogFromLocalPackages();
ServerToolkit.SaveCatalog(catalog);
```

## 常用 API

| API | 说明 |
|---|---|
| `GetPackageConfig()` / `SavePackageConfig(...)` | 读取 / 保存本地包配置 |
| `LoadCatalog()` / `SaveCatalog(...)` / `GenerateCatalogFromLocalPackages()` | 目录读取 / 保存 / 生成 |
| `TryReadPackageJsonVersion(name, out version)` | 读取包版本 |
| `TryBumpSemVer(...)` / `TryBumpVersion(...)` | SemVer 递增预览 |
| `GetRawUrl(platform, owner, repo, branch, filePath)` | 生成 raw 下载地址 |
| `GetToken(ServerType)` / `SetToken(ServerType, token)` | token 读写 |

## 注意

- 仅 Unity Editor 生效，玩家构建中不可引用。
- 版本递增只产生候选字符串，不会自动打 tag 或提交代码。
- 不要提交包含真实凭证的配置文件。
