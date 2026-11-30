# EF.YooAsset

统一管理 YooAsset 的版本与资源加载：分包注册、版本检查、下载、版本持久化，并向 `AssetsManager` 注册资源系统。

**依赖**：`cn.efefef.core`、`com.tuyoogame.yooasset` 2.3.19 ｜ **程序集**：`EF.YooAsset` ｜ **命名空间**：`EasyFramework.Managers.Assets`

## 特性

- `PatchManager`（`[Manager]`）负责更新：分包注册、版本检查、核心包 / 按需包下载、本地版本持久化。
- `YooAssetsSystem : IAssetsSystem` 承担运行时加载；`YooAssetPackageInitializer` 在 `BeforeSceneLoad` 自动注册工厂。
- CDN 地址唯一真源是 `ProjectConfig.ResourcesArea`；分包未填远端地址时回落到它。
- `EPlayMode` 使用 YooAsset 枚举（HostPlay / Offline / WebPlay / EditorSimulate 等）。

## 安装

```json
"cn.efefef.yooasset": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.yooasset"
```

## 使用

```csharp
using System.Collections.Generic;
using EasyFramework.Managers.Assets;
using YooAsset;

PatchManager.Instance.RegisterSubPackages(new List<SubPackageConfig>
{
    new SubPackageConfig { PackageName = "DefaultPackage", IsEssential = true },
});

await AssetsManager.Instance.ConfirmAssetsManagerType(AssetsSystemType.YooAsset);
bool need = await PatchManager.Instance.CheckAllPackagesForUpdate(EPlayMode.HostPlayMode);
if (need) await PatchManager.Instance.DownloadEssentialPackages();
```

## 常用 API

| API | 说明 |
|---|---|
| `RegisterSubPackages(List<SubPackageConfig>)` / `GetRegisteredConfigs()` | 分包注册与查询 |
| `GetSubPackage(name)` / `GetPackage(name)` / `GetPackageEnableAddressable(name)` | 分包 / ResourcePackage 查询 |
| `CheckAllPackagesForUpdate(EPlayMode)` / `CheckForUpdatePatches(mode, packageName)` | 版本检查 |
| `StartUpdatePatches(onStart, onProgress, onFinish, onError)` | 补丁更新，回调可选 |
| `DownloadEssentialPackages(onStart, onProgress, onFinish, onError)` | 顺序下载核心包 |
| `DownloadPackageOnDemand(packageName, tags, ...)` / `CreateDownloader(tags, ...)` / `StartDownloader(...)` | 按需下载 |
| `LoadLocalVersion(name)` / `SaveLocalVersion(name, version)` / `ClearLocalVersion(name)` | 本地版本管理 |

## 注意

- `DownloadEssentialPackages` 只接受四个可选下载回调，不接受 playMode / tags；标签过滤用 `CreateDownloader(tags, ...)`。
- 未注册分包就调用下载 API 会失败；`EPlayMode.EditorSimulateMode` 只用于编辑器。
- `EF.Launcher` 负责 AOT 启动，本包只负责资源包。
