# EF.YooAsset

统一管理 YooAsset 的版本与资源加载：分包注册、版本检查、下载、版本持久化，并向 `AssetsManager` 门面注册资源系统。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.yooasset` / EF.YooAsset |
| 版本 / Unity | 0.0.1 / 2022.3+ |
| 依赖 | `cn.efefef.core`、`com.tuyoogame.yooasset` 2.3.19 |
| 程序集 / 命名空间 | `EF.YooAsset` / `EasyFramework.Managers.Assets` |

## 核心能力

- `PatchManager`（`[Manager]`，`MonoSingleton<PatchManager>`）负责更新：分包注册、版本检查、核心包 / 按需包下载、本地版本持久化。
- `YooAssetsSystem : IAssetsSystem` 承担运行时资源加载，与 `AssetsManager` 门面对接。
- `YooAssetPackageInitializer` 在 `BeforeSceneLoad` 通过 `RuntimeInitializeOnLoadMethod` 自动注册工厂，使 `ConfirmAssetsManagerType(YooAsset)` 可用。
- CDN 地址只有一个真源：`ProjectConfig.ResourcesArea`（core）。分包未填 `RemoteMainUrl` / `RemoteFallbackUrl` 时回落到它。
- `EPlayMode` 使用 YooAsset 枚举（HostPlay / Offline / WebPlay / EditorSimulate 等）。

## 快速开始

```csharp
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using EasyFramework.Managers.Assets;
using YooAsset;

var configs = new List<SubPackageConfig>
{
    new SubPackageConfig
    {
        PackageName = "DefaultPackage",
        IsEssential = true,
    },
};
PatchManager.Instance.RegisterSubPackages(configs);

await AssetsManager.Instance.ConfirmAssetsManagerType(AssetsSystemType.YooAsset);
bool needUpdate = await PatchManager.Instance.CheckAllPackagesForUpdate(EPlayMode.HostPlayMode);
if (needUpdate)
{
    bool ok = await PatchManager.Instance.DownloadEssentialPackages();
}
```

## API 速查

| 成员 | 作用 |
|---|---|
| `RegisterSubPackages(List<SubPackageConfig> configs)` | 注册分包 |
| `GetSubPackage(name)` / `GetPackage(name)` / `GetRegisteredConfigs()` | 分包 / ResourcePackage 查询 |
| `GetPackageEnableAddressable(name)` | 查询可寻址模式 |
| `CheckAllPackagesForUpdate(EPlayMode mode)` | 检查所有分包版本 |
| `CheckForUpdatePatches(EPlayMode mode, string packageName = "DefaultPackage")` | 检查单个包 |
| `StartUpdatePatches(onStart, onProgress, onFinish, onError)` | 执行补丁更新（四个回调均为可选） |
| `DownloadEssentialPackages(onStart, onProgress, onFinish, onError)` | 顺序下载所有核心包 |
| `DownloadPackageOnDemand(packageName, string[] tags = null, ...)` | 按需下载非核心包 |
| `CreateDownloader(string[] tags = null, int downloadMaxCount = 10, int failedTryAgain = 3)` | 创建下载器 |
| `StartDownloader(ResourceDownloaderOperation downloader)` | 启动下载器 |
| `LoadLocalVersion(name)` / `SaveLocalVersion(name, version)` / `ClearLocalVersion(name)` | 本地版本管理 |

## 配置与扩展点

`SubPackageConfig` 字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `PackageName` | `DefaultPackage` | 对应 YooAsset 的 ResourcePackage |
| `IsEssential` | true | 核心包启动下载，非核心按需下载 |
| `DownloadTags` | null | 下载标签过滤，空表示全部 |
| `RemoteMainUrl` | null | 远端主地址，空则用全局配置 |
| `RemoteFallbackUrl` | null | 远端备用地址，空则用全局配置 |

- `YooAssetsSystem` 实现 `IAssetsSystem`，所有运行时加载统一走 `AssetsManager` 的 `AssetHandle<T>`。
- `RemoteServices` 负责把 `ProjectConfig.ResourcesArea` 适配为 YooAsset 的远端服务。
- `OpenDebug` 控制更新侧日志；`YooAssetsSystem.OpenDebug` 独立控制加载侧日志。

## 边界与注意

- `DownloadEssentialPackages` 的签名是四个可选下载回调，**不接受** playMode / tags 参数；标签过滤请用 `CreateDownloader(tags, ...)` 或 `DownloadPackageOnDemand(name, tags, ...)`。
- 未注册分包就调用下载相关 API 会直接失败。
- `EPlayMode.EditorSimulateMode` 只用于编辑器；出包配置必须切到 HostPlay 等真实模式。
- `EF.Launcher` 负责 AOT 启动与热更程序集加载；本包只负责资源包，不负责启动流程。

## 目录结构

```
cn.efefef.yooasset/
├── Runtime/PatchManager.cs               # 更新门面
├── Runtime/YooAssetsSystem.cs            # IAssetsSystem 实现
├── Runtime/YooAssetPackageInitializer.cs # 自动注册工厂
├── Runtime/SubPackageConfig.cs / SubPackageInfo.cs
└── Runtime/RemoteServices.cs             # CDN 适配
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.yooasset": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.yooasset"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.yooasset": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.yooasset&ref=cn.efefef.yooasset-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖
- `Runtime/PatchManager.cs:98,131,143,155,165,179,363,413,488,510,529,549,577,741,763`：公开 API 与实际签名
- `Runtime/SubPackageConfig.cs:24,31,37,43,49`：分包字段
- `Runtime/YooAssetPackageInitializer.cs:26,29`：自动注册时机
- `Runtime/YooAssetsSystem.cs:26`：`IAssetsSystem` 实现
