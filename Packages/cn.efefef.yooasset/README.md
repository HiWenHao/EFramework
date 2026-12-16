# EF.YooAsset

统一管理 YooAsset 的版本与资源加载：分包注册、版本检查、下载、版本持久化，并向 `AssetsManager` 注册资源系统。

---

## 核心概念

`PatchManager` 负责更新流程，`YooAssetsSystem : IAssetsSystem` 承担运行时加载。两者分工：本包只管资源包，AOT 启动由 `EF.Launcher` 负责。

- **更新** `PatchManager`（`[Manager(Order = 99650)]`）：分包注册、版本检查、核心包 / 按需包下载、本地版本持久化。
- **加载** `YooAssetsSystem`：实现 `IAssetsSystem`，提供同步 / 异步 / 分包加载与资源释放；`SystemType = AssetsSystemType.YooAsset`。
- **初始化** `YooAssetPackageInitializer` 在 `BeforeSceneLoad` 自动注册工厂；使用前需 `AssetsManager.Instance.ConfirmAssetsManagerType(AssetsSystemType.YooAsset)`。
- **CDN 真源**：`ProjectConfig.ResourcesArea` 是唯一真源；分包配置未填远端地址时回落到它，配置资产缺失或没填会明确报错。

> `EPlayMode` 使用 YooAsset 枚举（HostPlay / Offline / WebPlay / EditorSimulate 等）；`CurrentPlayMode` 默认 `EditorSimulateMode`，联机前需设置为 `HostPlayMode`。

## 特性

- **分包配置** `SubPackageConfig`：`PackageName` 默认 `DefaultPackage`，`IsEssential = true` 表示核心包启动时下载，非核心按需触发。
- **版本检查** `CheckAllPackagesForUpdate` 只请求版本号与更新 Manifest，不下发下载；`IsChecked` 区分"检查失败"与"检查成功但无需更新"。
- **下载分层**：`DownloadEssentialPackages` 顺序下载核心包；`DownloadPackageOnDemand` / `CreateDownloader` + `StartDownloader` 按需下载非核心、DLC、关卡。
- **标签过滤**：`CreateDownloader(tags, ...)` 按 tag 过滤资源；部分下载完成记入 `SubPackageInfo.CompletedTagSets`，不提交整个包版本。
- **本地版本**：`LoadLocalVersion` / `SaveLocalVersion` / `ClearLocalVersion` 管理包版本缓存，清除后下次启动强制重新下载。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core` 与 `com.tuyoogame.yooasset` 2.3.19）：

```json
"cn.efefef.yooasset": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.yooasset"
```

## 快速开始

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

## API 参考

### 更新门面 `PatchManager`

```csharp
/// <summary>是否开启调试日志（预留，当前未生效：PatchManager 的日志全部无条件输出，不读该开关）</summary>
bool OpenDebug { get; set; }

/// <summary>是否使用 Yoo（预留，当前未生效：只由 Init/Quit 写入，无读取方，也不作为销毁守卫）</summary>
bool IsUse { get; }

/// <summary>当前被更新的包名</summary>
string PackageName { get; }

/// <summary>启用可寻址资源定位</summary>
bool EnableAddressable { get; }

/// <summary>当前运行模式，默认 EditorSimulateMode</summary>
EPlayMode CurrentPlayMode { get; set; }

/// <summary>最近一次更新检查是否成功完成（失败为 false，可与"检查成功但无需更新"区分）</summary>
bool IsChecked { get; }

/// <summary>最近一次成功检查是否发现需要更新（检查失败时恒为 false）</summary>
bool IsNeedUpdate { get; }

/// <summary>[分包] 注册所有子包，在启动流程最前面调用一次</summary>
/// <param name="configs">子包配置列表，至少包含一个核心包</param>
void RegisterSubPackages(List<SubPackageConfig> configs);

/// <summary>[分包] 获取已注册的子包信息</summary>
/// <param name="packageName">包名</param>
/// <returns>子包信息，未找到则返回 null</returns>
SubPackageInfo GetSubPackage(string packageName);

/// <summary>[分包] 查询指定包的寻址开关</summary>
/// <param name="packageName">包名</param>
bool GetPackageEnableAddressable(string packageName);

/// <summary>[分包] 获取指定包的 ResourcePackage 实例；未注册且无单包实例时返回 null 并告警，不再静默回退错误包</summary>
/// <param name="packageName">包名</param>
/// <returns>ResourcePackage 实例</returns>
ResourcePackage GetPackage(string packageName);

/// <summary>[分包] 获取所有已注册的子包配置列表（只读）</summary>
List<SubPackageConfig> GetRegisteredConfigs();

/// <summary>[分包] 批量检查所有已注册包的更新，只请求版本号与更新 Manifest，不下发下载</summary>
/// <param name="mode">运行模式</param>
/// <returns>是否有任何一个包需要更新</returns>
UniTask<bool> CheckAllPackagesForUpdate(EPlayMode mode);

/// <summary>[分包] 检查是否需要更新补丁；检查失败也返回 false，需结合 IsChecked 区分</summary>
/// <param name="mode">更新模式</param>
/// <param name="packageName">要更新的包名</param>
/// <returns>是否需要更新</returns>
UniTask<bool> CheckForUpdatePatches(EPlayMode mode, string packageName = "DefaultPackage");

/// <summary>开始更新补丁；开始前请检查 CurrentPlayMode 是否设置正确</summary>
/// <param name="onStartDownloadFile">下载开始</param>
/// <param name="onDownloadProgressUpdate">下载进度更新</param>
/// <param name="onDownloadOver">下载结束</param>
/// <param name="onDownloadError">下载错误</param>
UniTask<bool> StartUpdatePatches(DownloaderOperation.DownloadFileBegin onStartDownloadFile = null, DownloaderOperation.DownloadUpdate onDownloadProgressUpdate = null, DownloaderOperation.DownloaderFinish onDownloadOver = null, DownloaderOperation.DownloadError onDownloadError = null);

/// <summary>[分包] 下载所有核心包（IsEssential = true），按序下载</summary>
/// <param name="onStart">下载开始回调</param>
/// <param name="onProgress">下载进度回调</param>
/// <param name="onFinish">下载完成回调</param>
/// <param name="onError">下载错误回调</param>
/// <returns>所有核心包是否下载成功</returns>
UniTask<bool> DownloadEssentialPackages(DownloaderOperation.DownloadFileBegin onStart = null, DownloaderOperation.DownloadUpdate onProgress = null, DownloaderOperation.DownloaderFinish onFinish = null, DownloaderOperation.DownloadError onError = null);

/// <summary>[分包] 按需下载指定包，用于非核心包、DLC、关卡等动态触发的下载</summary>
/// <param name="packageName">包名</param>
/// <param name="tags">资源标签过滤（null = 该包全部资源）</param>
/// <param name="onStart">下载开始回调</param>
/// <param name="onProgress">下载进度回调</param>
/// <param name="onFinish">下载完成回调</param>
/// <param name="onError">下载错误回调</param>
/// <returns>是否下载成功</returns>
UniTask<bool> DownloadPackageOnDemand(string packageName, string[] tags = null, DownloaderOperation.DownloadFileBegin onStart = null, DownloaderOperation.DownloadUpdate onProgress = null, DownloaderOperation.DownloaderFinish onFinish = null, DownloaderOperation.DownloadError onError = null);

/// <summary>创建一个资源下载器</summary>
/// <param name="tags">资源标签列表</param>
/// <param name="downloadMaxCount">同时最大下载数，默认 10</param>
/// <param name="failedTryAgain">失败后的再次下载尝试次数，默认 3</param>
/// <returns>下载器；包未就绪或创建抛异常时为 null</returns>
UniTask<ResourceDownloaderOperation> CreateDownloader(string[] tags = null, int downloadMaxCount = 10, int failedTryAgain = 3);

/// <summary>使用给定下载器开始下载补丁资源；无待下载文件视为成功，downloader 为 null 视为失败</summary>
/// <param name="downloader">下载器</param>
/// <returns>下载完成结果通知</returns>
UniTask<bool> StartDownloader(ResourceDownloaderOperation downloader);

/// <summary>读取本地缓存的包版本</summary>
/// <param name="packageName">包名</param>
/// <returns>版本字符串，未缓存则返回空</returns>
string LoadLocalVersion(string packageName);

/// <summary>保存包版本到本地</summary>
/// <param name="packageName">包名</param>
/// <param name="version">版本号</param>
void SaveLocalVersion(string packageName, string version);

/// <summary>清除某个包的版本缓存（下次启动强制重新下载）</summary>
/// <param name="packageName">包名</param>
void ClearLocalVersion(string packageName);
```

### 资源系统 `YooAssetsSystem`

```csharp
/// <summary>是否开启调试日志</summary>
bool OpenDebug { get; set; }

/// <summary>资源系统类型，固定为 AssetsSystemType.YooAsset</summary>
AssetsSystemType SystemType { get; }

/// <summary>初始化资源系统</summary>
UniTask Initialize();

/// <summary>销毁资源系统</summary>
UniTask Destroy();

/// <summary>同步加载资源</summary>
T Load<T>(string path) where T : Object;

/// <summary>异步加载资源</summary>
/// <param name="path">资源路径</param>
/// <param name="token">取消令牌</param>
UniTask<T> LoadAsync<T>(string path, CancellationToken token = default) where T : Object;

/// <summary>从指定包同步加载资源</summary>
T LoadFromPackage<T>(string packageName, string path) where T : Object;

/// <summary>从指定包异步加载资源</summary>
/// <param name="packageName">包名</param>
/// <param name="path">资源路径</param>
/// <param name="token">取消令牌</param>
UniTask<T> LoadAsyncFromPackage<T>(string packageName, string path, CancellationToken token = default) where T : Object;

/// <summary>释放指定资源</summary>
UniTask Release(string packageName, string path, Type assetType);

/// <summary>释放全部资源</summary>
UniTask ReleaseAll();

/// <summary>清理未使用资源。绕过 AutoUnloadBundleWhenUnused 开关，调用前确保不再持有已释放资源的引用</summary>
UniTask CleanupUnusedAssets();

/// <summary>清理指定包的未使用资源。绕过 AutoUnloadBundleWhenUnused 开关，调用前确保不再持有已释放资源的引用</summary>
/// <param name="packageName">包名</param>
UniTask CleanupUnusedAssetsFromPackage(string packageName);

/// <summary>清理所有已注册包的未使用资源。绕过 AutoUnloadBundleWhenUnused 开关，调用前确保不再持有已释放资源的引用</summary>
UniTask CleanupAllPackages();
```

### 配置类型

```csharp
/// <summary>资源包名，默认 DefaultPackage</summary>
string SubPackageConfig.PackageName;

/// <summary>是否为核心包：核心包在启动时下载，非核心按需下载，默认 true</summary>
bool SubPackageConfig.IsEssential;

/// <summary>下载时过滤的资源标签。当前未生效，预留字段：DownloadEssentialPackages 不读取它，核心包恒为全量下载</summary>
string[] SubPackageConfig.DownloadTags;

/// <summary>按 tag 部分下载已完成的 tag 组合键集合；版本变化时清空。仅存内存、重启即丢（见「边界与注意」）</summary>
HashSet<string> SubPackageInfo.CompletedTagSets;

/// <summary>CompletedTagSets 当前对应的远端版本号；仅存内存、不持久化</summary>
string SubPackageInfo.CompletedTagVersion;
```

---

## 地址与版本语义

- CDN 地址真源是 `ProjectConfig.ResourcesArea`（`InnerUrl` / `StandbyUrl`）；`SubPackageConfig` 的 `RemoteMainUrl` / `RemoteFallbackUrl` 优先，未填时回落到真源。
- 配置资产缺失或地址都没填时明确报错，不静默回退；`GetPackage` 对未注册包返回 `null` 并告警，不再静默回退错误包。
- `IsChecked` 区分检查失败（false）与检查成功但无需更新（true 且 `IsNeedUpdate` 为 false）。
- 部分 tag 下载完成只记入 `CompletedTagSets`，不提交整个包版本，避免其它 tag 被误判为无需更新。

## 边界与注意

> `DownloadEssentialPackages` 只接受四个可选下载回调，不接受 playMode / tags；标签过滤用 `CreateDownloader(tags, ...)`。

- 未注册分包就调用下载 API 会失败；`EPlayMode.EditorSimulateMode` 只用于编辑器，联机前设 `CurrentPlayMode` 为 `HostPlayMode`。
- `EF.Launcher` 负责 AOT 启动，本包只负责资源包；`ClearLocalVersion` 后下次启动强制重新下载。
- `YooAssetsSystem` 通过 `IAssetsSystem` 接入 `AssetsManager`，需先 `ConfirmAssetsManagerType(AssetsSystemType.YooAsset)`。
- **卸载开关**：`Release` 后对象仍存活，依赖 YooAsset 默认 `AutoUnloadBundleWhenUnused = false`（本包不设置该字段，策略留给宿主）。但 `CleanupUnusedAssets` / `CleanupUnusedAssetsFromPackage` / `CleanupAllPackages` **完全绕过该开关**（`UnloadUnusedAssetsOperation.LoopUnloadUnused()` 无此判断），零引用 bundle 会被真的卸载；调用前必须确保不再持有已释放资源的引用，否则会拿到已销毁对象。
- **多包回调不聚合**：`DownloadEssentialPackages` 把同一组回调原样传给每个核心包，多核心包时进度会 0→100% 反复重置、`onFinish` 触发 N 次。回调数据自带 `PackageName`，调用方需自行按包区分；框架不做聚合，也不改回调语义。
- **tag 记录仅内存**：`CompletedTagSets` / `CompletedTagVersion` 不持久化，重启即丢。重启后首次按需下载会重跑一遍校验，已下载文件由 YooAsset 缓存命中（`TotalDownloadCount == 0`），**无额外资源文件下载**；但**版本请求仍会发一次**（`RequestPackageVersionAsync(appendTimeTicks: true)` 显式追加时间戳、绕过 CDN 缓存），版本未变时清单走本地装载。
- **`.ToUniTask()` 的隐式契约**：本包 12 处 `.ToUniTask()` 走的是 UniTask 的**通用 `IEnumerator` 适配器**——项目内没有 YooAsset 专用扩展（官方扩展只在未编译的 `Samples~/`）。这依赖 `AsyncOperationBase` / `HandleBase` 实现 `IEnumerator`；一旦 YooAsset 去掉该实现，本包会全量编译失败。升级 YooAsset 时需先确认这一点。
