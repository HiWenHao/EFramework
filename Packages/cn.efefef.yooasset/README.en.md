# EF.YooAsset

Unified YooAsset version and loading management: sub-package registration, version checks, downloads, version persistence, and registration with `AssetsManager`.

---

## Core Concepts

`PatchManager` owns the update flow, `YooAssetsSystem : IAssetsSystem` handles runtime loading. Division of labor: this package manages asset bundles, AOT boot is handled by `EF.Launcher`.

- **Update** `PatchManager` (`[Manager(Order = 99650)]`): sub-package registration, version checks, essential / on-demand downloads, local version persistence.
- **Loading** `YooAssetsSystem`: implements `IAssetsSystem`, providing sync / async / per-package loading and unloading; `SystemType = AssetsSystemType.YooAsset`.
- **Initialization** `YooAssetPackageInitializer` auto-registers the factory at `BeforeSceneLoad`; call `AssetsManager.Instance.ConfirmAssetsManagerType(AssetsSystemType.YooAsset)` before use.
- **CDN source of truth**: `ProjectConfig.ResourcesArea` is the single source of truth; a sub-package without a remote URL falls back to it, a missing or empty config produces an explicit error.

> `EPlayMode` uses YooAsset's enum (HostPlay / Offline / WebPlay / EditorSimulate, etc.); `CurrentPlayMode` defaults to `EditorSimulateMode`, set it to `HostPlayMode` before online play.

## Features

- **Sub-package config** `SubPackageConfig`: `PackageName` defaults to `DefaultPackage`, `IsEssential = true` means downloaded at startup, non-essentials on demand.
- **Version check** `CheckAllPackagesForUpdate` only requests version numbers and updates manifests, no downloads; `IsChecked` distinguishes "check failed" from "checked, no update needed".
- **Tiered downloads**: `DownloadEssentialPackages` downloads essentials sequentially; `DownloadPackageOnDemand` / `CreateDownloader` + `StartDownloader` handle non-essentials, DLCs, levels on demand.
- **Tag filtering**: `CreateDownloader(tags, ...)` filters by tag; partial completion is recorded in `SubPackageInfo.CompletedTagSets` without committing the whole package version.
- **Local version**: `LoadLocalVersion` / `SaveLocalVersion` / `ClearLocalVersion` manage version cache; clearing forces a re-download on next launch.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core` and `com.tuyoogame.yooasset` 2.3.19):

```json
"cn.efefef.yooasset": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.yooasset"
```

## Quick Start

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

---

## API Reference

### Update Facade `PatchManager`

```csharp
/// <summary>Whether to enable debug logs (reserved, currently inert: PatchManager logs unconditionally and never reads this switch)</summary>
bool OpenDebug { get; set; }

/// <summary>Whether Yoo is in use (reserved, currently inert: only written by Init/Quit, never read, and not used as a disposal guard)</summary>
bool IsUse { get; }

/// <summary>The name of the package currently being updated</summary>
string PackageName { get; }

/// <summary>Enable addressable resource location</summary>
bool EnableAddressable { get; }

/// <summary>Current runtime play mode, defaults to EditorSimulateMode</summary>
EPlayMode CurrentPlayMode { get; set; }

/// <summary>Whether the last update check completed successfully (false on failure, distinct from "checked with no update needed")</summary>
bool IsChecked { get; }

/// <summary>Whether the last successful check found an available update (always false when the check failed)</summary>
bool IsNeedUpdate { get; }

/// <summary>[Sub-package] Register all sub-packages; called once at the beginning of the startup flow</summary>
/// <param name="configs">Sub-package config list, must contain at least one essential package</param>
void RegisterSubPackages(List<SubPackageConfig> configs);

/// <summary>[Sub-package] Get the registered sub-package info by name</summary>
/// <param name="packageName">Package name</param>
/// <returns>Sub-package info, or null if not found</returns>
SubPackageInfo GetSubPackage(string packageName);

/// <summary>[Sub-package] Check whether the specified package has addressable mode enabled</summary>
/// <param name="packageName">Package name</param>
bool GetPackageEnableAddressable(string packageName);

/// <summary>[Sub-package] Get the ResourcePackage instance; null with a warning when not registered (no silent fallback to the wrong package)</summary>
/// <param name="packageName">Package name</param>
/// <returns>ResourcePackage instance</returns>
ResourcePackage GetPackage(string packageName);

/// <summary>[Sub-package] Get all registered sub-package configs (read-only)</summary>
List<SubPackageConfig> GetRegisteredConfigs();

/// <summary>[Sub-package] Check all registered packages for updates; only version numbers and manifests, no downloads</summary>
/// <param name="mode">Play mode</param>
/// <returns>Whether any package needs an update</returns>
UniTask<bool> CheckAllPackagesForUpdate(EPlayMode mode);

/// <summary>Check if a patch update is required; failures also return false — combine with IsChecked</summary>
/// <param name="mode">Play mode</param>
/// <param name="packageName">Package name to update</param>
/// <returns>Whether an update is needed</returns>
UniTask<bool> CheckForUpdatePatches(EPlayMode mode, string packageName = "DefaultPackage");

/// <summary>Start updating patches; check CurrentPlayMode before starting</summary>
/// <param name="onStartDownloadFile">Start download files.</param>
/// <param name="onDownloadProgressUpdate">Downloading progress update</param>
/// <param name="onDownloadOver">Download completed</param>
/// <param name="onDownloadError">Download error</param>
UniTask<bool> StartUpdatePatches(DownloaderOperation.DownloadFileBegin onStartDownloadFile = null, DownloaderOperation.DownloadUpdate onDownloadProgressUpdate = null, DownloaderOperation.DownloaderFinish onDownloadOver = null, DownloaderOperation.DownloadError onDownloadError = null);

/// <summary>[Sub-package] Download all essential packages (IsEssential = true), sequentially</summary>
/// <param name="onStart">Download start callback</param>
/// <param name="onProgress">Download progress callback</param>
/// <param name="onFinish">Download finish callback</param>
/// <param name="onError">Download error callback</param>
/// <returns>Whether all essential packages downloaded successfully</returns>
UniTask<bool> DownloadEssentialPackages(DownloaderOperation.DownloadFileBegin onStart = null, DownloaderOperation.DownloadUpdate onProgress = null, DownloaderOperation.DownloaderFinish onFinish = null, DownloaderOperation.DownloadError onError = null);

/// <summary>[Sub-package] Download a specific package on demand (non-essentials, DLCs, levels)</summary>
/// <param name="packageName">Package name</param>
/// <param name="tags">Resource tag filter (null = all resources in this package)</param>
/// <param name="onStart">Download start callback</param>
/// <param name="onProgress">Download progress callback</param>
/// <param name="onFinish">Download finish callback</param>
/// <param name="onError">Download error callback</param>
/// <returns>Whether the download succeeded</returns>
UniTask<bool> DownloadPackageOnDemand(string packageName, string[] tags = null, DownloaderOperation.DownloadFileBegin onStart = null, DownloaderOperation.DownloadUpdate onProgress = null, DownloaderOperation.DownloaderFinish onFinish = null, DownloaderOperation.DownloadError onError = null);

/// <summary>Create a resource downloader</summary>
/// <param name="tags">Resource tag list</param>
/// <param name="downloadMaxCount">Max concurrent download count, default 10</param>
/// <param name="failedTryAgain">Retry count on failure, default 3</param>
/// <returns>Resource downloader operation; null when the package is not ready or creation threw</returns>
UniTask<ResourceDownloaderOperation> CreateDownloader(string[] tags = null, int downloadMaxCount = 10, int failedTryAgain = 3);

/// <summary>Start downloading patch resources with the given downloader; zero pending files counts as success, a null downloader counts as failure</summary>
/// <param name="downloader">Resource downloader operation</param>
/// <returns>Whether the download succeeded</returns>
UniTask<bool> StartDownloader(ResourceDownloaderOperation downloader);

/// <summary>Read the locally cached package version</summary>
/// <param name="packageName">Package name</param>
/// <returns>Version string, or empty if not cached</returns>
string LoadLocalVersion(string packageName);

/// <summary>Save the package version to local storage</summary>
/// <param name="packageName">Package name</param>
/// <param name="version">Version string</param>
void SaveLocalVersion(string packageName, string version);

/// <summary>Clear a package's version cache (forces re-download on next launch)</summary>
/// <param name="packageName">Package name</param>
void ClearLocalVersion(string packageName);
```

### Asset System `YooAssetsSystem`

```csharp
/// <summary>Whether to enable debug logs</summary>
bool OpenDebug { get; set; }

/// <summary>Asset system type, always AssetsSystemType.YooAsset</summary>
AssetsSystemType SystemType { get; }

/// <summary>Initialize the asset system</summary>
UniTask Initialize();

/// <summary>Destroy the asset system</summary>
UniTask Destroy();

/// <summary>Synchronously load an asset</summary>
T Load<T>(string path) where T : Object;

/// <summary>Asynchronously load an asset</summary>
/// <param name="path">Asset path</param>
/// <param name="token">Cancellation token</param>
UniTask<T> LoadAsync<T>(string path, CancellationToken token = default) where T : Object;

/// <summary>Synchronously load an asset from a specific package</summary>
T LoadFromPackage<T>(string packageName, string path) where T : Object;

/// <summary>Asynchronously load an asset from a specific package</summary>
/// <param name="packageName">Package name</param>
/// <param name="path">Asset path</param>
/// <param name="token">Cancellation token</param>
UniTask<T> LoadAsyncFromPackage<T>(string packageName, string path, CancellationToken token = default) where T : Object;

/// <summary>Release an asset</summary>
UniTask Release(string packageName, string path, Type assetType);

/// <summary>Release all assets</summary>
UniTask ReleaseAll();

/// <summary>Unload unused assets</summary>
UniTask CleanupUnusedAssets();

/// <summary>Unload unused assets from a specific sub-package</summary>
/// <param name="packageName">Package name</param>
UniTask CleanupUnusedAssetsFromPackage(string packageName);

/// <summary>Unload unused assets from all registered sub-packages</summary>
UniTask CleanupAllPackages();
```

### Configuration Types

```csharp
/// <summary>Package name, defaults to DefaultPackage</summary>
string SubPackageConfig.PackageName;

/// <summary>Whether it is essential: essentials download at startup, non-essentials on demand, default true</summary>
bool SubPackageConfig.IsEssential;

/// <summary>Completed tag-combination keys for partial downloads; cleared when the version changes</summary>
HashSet<string> SubPackageInfo.CompletedTagSets;
```

---

## Address and Version Semantics

- The CDN source of truth is `ProjectConfig.ResourcesArea` (`InnerUrl` / `StandbyUrl`); `SubPackageConfig`'s `RemoteMainUrl` / `RemoteFallbackUrl` take priority and fall back to it when empty.
- A missing config or empty address produces an explicit error, no silent fallback; `GetPackage` returns `null` with a warning for unregistered packages, no silent fallback to the wrong package.
- `IsChecked` distinguishes check failure (false) from checked-no-update (true with `IsNeedUpdate` false).
- Partial tag downloads only record in `CompletedTagSets` and do not commit the package version, avoiding other tags being falsely treated as up-to-date.

## Boundaries and Notes

> `DownloadEssentialPackages` accepts only four optional download callbacks, not playMode / tags; use `CreateDownloader(tags, ...)` for tag filtering.

- Calling download APIs before registering sub-packages fails; `EPlayMode.EditorSimulateMode` is editor-only, set `CurrentPlayMode` to `HostPlayMode` before online play.
- `EF.Launcher` handles AOT boot, this package only manages asset bundles; `ClearLocalVersion` forces re-download on next launch.
- `YooAssetsSystem` plugs into `AssetsManager` via `IAssetsSystem`; call `ConfirmAssetsManagerType(AssetsSystemType.YooAsset)` first.
