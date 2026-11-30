# EF.Packages

EF 包管理与配置中心（**仅编辑器**，`EF.PackageManager.Editor` 程序集，无运行时代码）。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.packages` / EF.Packages |
| 版本 / Unity | 0.1.1 / 2021.3.10f1+ |
| 依赖 | `cn.efefef.core` |
| 程序集 / 命名空间 | `EF.PackageManager.Editor` / `EasyFramework.Packages` |

## 核心能力

- `EFPackageConfigPanel`：EF 配置中心中的「包资源」页，集中管理本地包 / Git 包清单、版本状态与更新检查。
- `ServerToolkit`：配置读写、目录生成、SemVer 版本处理、远端地址拼装与 token 存取。
- 数据模型 `Editor/PackageConfig/JsonData/`：`EFPackageCatalog` / `EFPackageInfo` / `GitPackageConfig` / `PackageConfig`，均以 JSON 序列化。

## 快速开始

编辑器内打开 EF 配置中心即可使用面板；工具方法可从 Editor 脚本调用：

```csharp
using EasyFramework.Packages;
using UnityEditor;

// 读取并保存包配置
PackageConfig config = ServerToolkit.GetPackageConfig();
ServerToolkit.SavePackageConfig(config);

// 根据本地包生成目录
EFPackageCatalog catalog = ServerToolkit.GenerateCatalogFromLocalPackages();
ServerToolkit.SaveCatalog(catalog);
```

## API 速查

| 成员 | 作用 |
|---|---|
| `ServerToolkit.GetPackageConfig()` / `SavePackageConfig(...)` | 读取 / 保存本地包配置 |
| `ServerToolkit.LoadCatalog()` / `SaveCatalog(...)` | 读取 / 保存远端目录 |
| `ServerToolkit.GenerateCatalogFromLocalPackages()` | 由本地包生成目录 |
| `ServerToolkit.TryReadPackageJsonVersion(name, out version)` | 读取包版本 |
| `ServerToolkit.TryBumpSemVer(...)` / `TryBumpVersion(...)` | SemVer 递增预览 |
| `ServerToolkit.GetFrameworkPath(ServerType)` / `GetFrameworkOwner(...)` | 仓库路径 / 所有者 |
| `ServerToolkit.GetRawUrl(platform, owner, repo, branch, filePath)` | 生成 raw 下载地址 |
| `ServerToolkit.GetToken(ServerType)` / `SetToken(ServerType, string)` | token 读写 |
| `PackageConfig.FromJson(json)` / `ToJson()` / `RefreshSummary()` | 配置序列化与摘要刷新 |

## 配置与扩展点

- `ServerType` 区分不同托管平台；`EFPackageSource` 区分本地包与 Git 包。
- `GitPackageConfig` 描述 Git 源包元数据（作者、samples 等）。
- token 由 `ServerToolkit.SetToken` 写入本地编辑器配置；不要提交包含真实凭证的配置文件。

## 边界与注意

- 本包**没有 Runtime 程序集**，不可在玩家构建中引用。
- 面板与工具只在 Unity Editor 生效；修改配置后需保存并刷新目录。
- 版本递增只产生候选字符串，不会自动打 tag 或提交代码。

## 目录结构

```
cn.efefef.packages/
├── Editor/EFPackageConfigPanel.cs    # 面板入口
├── Editor/ServerToolkit.cs           # 配置 / 版本 / URL 工具
└── Editor/PackageConfig/JsonData/    # JSON 数据模型
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.packages": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.packages"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.packages": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.packages&ref=cn.efefef.packages-v0.1.1"
```

## 资料来源

- `package.json`：版本、依赖、无 samples 声明
- `Editor/EF.PackageManager.Editor.asmdef`：仅 Editor 平台
- `Editor/ServerToolkit.cs:69,93,104,144,164,180,268,324,365,515,532,554,571,582`：公开工具方法
- `Editor/PackageConfig/JsonData/PackageConfig.cs:112,127,139`：配置序列化
