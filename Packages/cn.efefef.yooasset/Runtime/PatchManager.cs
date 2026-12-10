/*
 * ================================================
 * Describe:        用来处理补丁热更
 * Author:          Alvin8412
 * CreationTime:    2026-05-29 15:03:04
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-10 14:46:44
 * ScriptVersion:   0.3
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YooAsset;

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 补丁资源更新管理器
    /// <para>Patch resource update manager</para>
    /// </summary>
    // Order 必须晚于 AssetsManager(99600)：EFC 退出时按 Order 升序 Quit。
    // YooAssetsSystem 的句柄释放发生在 AssetsManager.Quit → YooAssetsSystem.Destroy → ReleaseAll；
    // 若本管理器先退出并 YooAssets.Destroy()，随后释放句柄会作用在已销毁的包/已卸载的 AB 上。
    // 取 99650（介于 AssetsManager 99600 与 I18NManager 99700 之间），保证先释放句柄再销毁 YooAssets。
    [Manager(Order = 99650)]
    public class PatchManager : MonoSingleton<PatchManager>, ISingleton
    {
        // 默认包名：与门面 AssetsManager / YooAssetsSystem 的默认包键名一致 / Default package name, aligned with the facade's default key
        private const string DefaultPackageName = "DefaultPackage";
        // 默认下载并发数 / Default max concurrent downloads
        private const int DefaultDownloadMaxCount = 10;
        // 默认失败重试次数 / Default download retry count
        private const int DefaultFailedTryAgain = 3;
        // 本地版本文件目录名（位于 persistentDataPath 下）/ Local version directory name under persistentDataPath
        private const string VersionDirName = "yoo_versions";
        // 日志前缀，统一为 [ PatchSystem ] / Log prefix, consistently [ PatchSystem ]
        private const string LogTag = "[ PatchSystem ]";

        /// <summary>
        /// 是否开启调试日志
        /// <para>Whether to enable debug logs</para>
        /// </summary>
        public bool OpenDebug { get; set; } = true;

        /// <summary>
        /// 是否使用Yoo
        /// <para>Yoo is in use.</para>
        /// </summary>
        public bool IsUse { get; private set; }

        /// <summary>
        /// 当前被更新的包名
        /// <para>The name of the package currently being updated</para>
        /// </summary>
        public string PackageName { get; private set; }

        /// <summary>
        /// 启用可寻址资源定位
        /// <para>Enable addressable resource location</para>
        /// </summary>
        public bool EnableAddressable => _package != null
            ? _package.GetPackageDetails().EnableAddressable
            : GetPackageEnableAddressable(DefaultPackageName);

        /// <summary>
        /// 当前运行模式
        /// <para>Current runtime play mode</para>
        /// </summary>
        public EPlayMode CurrentPlayMode { get; set; } = EPlayMode.EditorSimulateMode;

        /// <summary>
        /// 最近一次更新检查是否成功完成（失败为 false，可与 检查成功但无需更新 区分）
        /// <para>Whether the last update check completed successfully (false on failure, distinct from "checked with no update needed")</para>
        /// </summary>
        public bool IsChecked { get; private set; }

        /// <summary>
        /// 最近一次成功检查是否发现需要更新（检查失败时恒为 false）
        /// <para>Whether the last successful check found an available update (always false when the check failed)</para>
        /// </summary>
        public bool IsNeedUpdate => IsChecked && _isNeedUpdate;

        // 是否需要更新 / Whether an update is needed
        private bool _isNeedUpdate;
        // 远程资源版本号 / Remote resource version
        private string _packageVersion;
        // 单包模式下的 ResourcePackage 实例 / ResourcePackage instance in single-package mode
        private ResourcePackage _package;

        // 已注册的子包配置列表 / Registered sub-package config list
        private List<SubPackageConfig> _registeredConfigs;
        // 已注册的子包信息字典（key = 包名）/ Registered sub-package info dictionary (key = package name)
        private Dictionary<string, SubPackageInfo> _subPackages;
        // 本地版本文件存储目录 / Local version file storage directory
        private string VersionDir => Path.Combine(Application.persistentDataPath, VersionDirName);

        void ISingleton.Init()
        {
            if (!YooAssets.Initialized)
                YooAssets.Initialize();

            _subPackages = new Dictionary<string, SubPackageInfo>();
            IsChecked = false;
            _isNeedUpdate = false;
            _packageVersion = null;
            IsUse = true;
        }

        void ISingleton.Quit()
        {
            IsUse = false;
            _package = null;
            _subPackages.Clear();
            _registeredConfigs = null;
            IsChecked = false;
            _isNeedUpdate = false;
            _packageVersion = null;

            // 本管理器 Order(99650) 晚于 AssetsManager(99600)，此前 YooAssetsSystem 已随
            // AssetsManager.Quit 完成 ReleaseAll（句柄全部释放），此处销毁 YooAssets 才不会作用在已销毁对象上。
            // 兜底：若退出顺序被破坏（直接调用本 Quit），先释放残留句柄再销毁，
            // 否则随后的 Release 会作用在已销毁的包 / 已卸载的 AB 上。
            // Fallback: if the quit order is broken (this Quit is called directly), release leftover handles first,
            // otherwise a later Release would act on an already destroyed package / unloaded bundle.
            var assetsSystem = YooAssetsSystem.Active;
            if (assetsSystem != null && assetsSystem.UnreleasedHandleCount > 0)
            {
                D.Warning($"{LogTag} 销毁 YooAssets 前仍有 {assetsSystem.UnreleasedHandleCount} 个句柄未释放，先释放再销毁");
                assetsSystem.ReleaseAll().Forget();
            }

            YooAssets.Destroy();
        }

        #region [分包] 子包注册 & 查询

        /// <summary>
        /// [分包] 注册所有子包<br/>
        /// 在启动流程最前面调用一次，定义要管理的所有包
        /// <para>[Sub-package] Register all sub-packages.<br/>
        /// Called once at the beginning of the startup flow to define all packages to manage.</para>
        /// </summary>
        /// <param name="configs">子包配置列表，至少包含一个核心包<para>Sub-package config list, must contain at least one essential package</para></param>
        public void RegisterSubPackages(List<SubPackageConfig> configs)
        {
            _registeredConfigs = configs;
            if (configs == null || configs.Count == 0)
            {
                Error("子包配置列表为空，RegisterSubPackages 需要至少一个配置");
                return;
            }
            _subPackages.Clear();

            foreach (var cfg in configs)
            {
                var pkg = YooAssets.TryGetPackage(cfg.PackageName) ?? YooAssets.CreatePackage(cfg.PackageName);
                _subPackages[cfg.PackageName] = new SubPackageInfo
                {
                    Config = cfg,
                    Package = pkg,
                    LocalVersion = LoadLocalVersion(cfg.PackageName)
                };
            }

            if (_subPackages.Count != 1) return;
            ResourcePackage defaultPkg = null;
            foreach (var kv in _subPackages)
            {
                defaultPkg = kv.Value.Package;
                break;
            }

            YooAssets.SetDefaultPackage(defaultPkg);
        }

        /// <summary>
        /// [分包] 获取已注册的子包信息
        /// <para>[Sub-package] Get the registered sub-package info by name</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <returns>子包信息，未找到则返回 null<para>Sub-package info, or null if not found</para></returns>
        public SubPackageInfo GetSubPackage(string packageName)
        {
            if (_subPackages == null) return null;
            _subPackages.TryGetValue(packageName, out var info);
            return info;
        }

        /// <summary>
        /// [分包] 查询指定包的寻址开关
        /// <para>[Sub-package] Check whether the specified package has addressable mode enabled</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <returns>该包是否启用寻址模式<para>Whether addressable mode is enabled for the package</para></returns>
        public bool GetPackageEnableAddressable(string packageName)
        {
            var info = GetSubPackage(packageName);
            return info?.Package != null && info.Package.GetPackageDetails().EnableAddressable;
        }

        /// <summary>
        /// [分包] 获取指定包的 ResourcePackage 实例
        /// <para>[Sub-package] Get the ResourcePackage instance by name</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <returns>ResourcePackage 实例；未注册且无单包实例时返回 null 并告警，不再静默回退错误包<para>ResourcePackage instance; null with a warning when not registered (no silent fallback to the wrong package)</para></returns>
        public ResourcePackage GetPackage(string packageName)
        {
            var info = GetSubPackage(packageName);
            if (info?.Package != null)
                return info.Package;

            //  兜底单包实例仅用于"从未注册过分包"的单包模式流程；
            //  分包模式下查不到就是配置错误，静默回退会从错误的包里加载资源。
            if (_package != null && (_subPackages == null || _subPackages.Count == 0))
                return _package;

            D.Warning($"{LogTag} 未注册的子包: {packageName}，GetPackage 返回 null");
            return null;
        }

        /// <summary>
        /// [分包] 获取所有已注册的子包配置列表（只读）
        /// <para>[Sub-package] Get all registered sub-package configs (read-only)</para>
        /// </summary>
        public List<SubPackageConfig> GetRegisteredConfigs() => _registeredConfigs;

        #endregion

        #region [分包] 子包更新

        /// <summary>
        /// [分包] 批量检查所有已注册包的更新<br/>
        /// 只请求版本号、更新 Manifest，不下发下载
        /// <para>[Sub-package] Check all registered packages for updates.<br/>
        /// Only requests version numbers and updates manifests, does not trigger downloads.</para>
        /// </summary>
        /// <param name="mode">运行模式<para>Play mode</para></param>
        /// <returns>是否有任何一个包需要更新<para>Whether any package needs an update</para></returns>
        public async UniTask<bool> CheckAllPackagesForUpdate(EPlayMode mode)
        {
            CurrentPlayMode = mode;

            if (_registeredConfigs == null || _registeredConfigs.Count == 0)
            {
                Error("未注册任何子包，请先调用 RegisterSubPackages()");
                return false;
            }

            bool anyNeedUpdate = false;

            foreach (var cfg in _registeredConfigs)
            {
                await CheckSubPackageUpdate(cfg);
                var info = _subPackages[cfg.PackageName];
                // 用 Checked 判断检查是否成功完成（返回值只表示"是否需要更新"）：
                // 版本/Manifest/初始化失败时 Checked 保持 false，必须整体失败。
                if (!info.Checked)
                    return false;
                if (info.NeedUpdate)
                    anyNeedUpdate = true;
            }

            return anyNeedUpdate;
        }

        // [分包] 检查单个子包的更新，依次执行：初始化 → 请求远端版本 → 版本对比 → 更新 Manifest（版本相同也会执行清单更新）
        // [Sub-package] Check a single sub-package: init → request remote version → compare → update manifest (even when versions match)
        private async UniTask<bool> CheckSubPackageUpdate(SubPackageConfig cfg)
        {
            var info = _subPackages[cfg.PackageName];
            var pkg = info.Package;

            // "已初始化"只代表可以跳过初始化步骤，不代表"已是最新"：
            // 版本请求与 Manifest 更新必须照常执行，否则被其它路径初始化过的包
            // 会把"有更新"误判成"无需更新"而静默跳过。
            if (pkg.InitializeStatus != EOperationStatus.Succeed)
            {
                await InitializeSubPackage(pkg, cfg);
                if (pkg.InitializeStatus != EOperationStatus.Succeed)
                {
                    Error($"[{cfg.PackageName}] 子包初始化失败");
                    // 初始化失败不能标记为"检查完成且无需更新"：会让核心包被静默跳过。
                    info.Checked = false;
                    info.NeedUpdate = true;
                    return false;
                }
            }

            var versionOp = pkg.RequestPackageVersionAsync(appendTimeTicks: true);
            await versionOp.ToUniTask();

            if (versionOp.Status != EOperationStatus.Succeed)
            {
                Error($"[{cfg.PackageName}] 获取远程版本失败: {versionOp.Error}");
                // 检查未完成且标记为需要更新：避免调用方把失败当成"无需更新"静默跳过，
                // 同时也让下次重试能重新检查（Checked 保持 false）。
                info.Checked = false;
                info.NeedUpdate = true;
                return false;
            }

            info.RemoteVersion = versionOp.PackageVersion;
            info.Checked = true;

            bool versionChanged = info.LocalVersion != info.RemoteVersion;
            info.NeedUpdate = versionChanged;

            // 仅在"远端版本确实推进"时清空 tag 记录（记录上次已处理的远端版本）。
            // 纯分区下载不会提交 LocalVersion，用 LocalVersion 判断会在每次检查时重复清空。
            if (info.CompletedTagVersion != info.RemoteVersion)
            {
                info.CompletedTagSets.Clear();
                info.CompletedTagVersion = info.RemoteVersion;
            }

            // 版本相同也必须执行清单更新：YooAsset 的 InitializeAsync 不装载活动清单
            // （ActiveManifest 唯一赋值点在 UpdatePackageManifestOperation），冷启动时若因
            // “版本相同”跳过清单更新，后续加载资源会因 ActiveManifest == null 直接报错。
            // 版本相同只是装载本地已有清单，无远端下载开销，与单包模式 CheckForUpdatePatches 行为一致。
            var manifestOp = pkg.UpdatePackageManifestAsync(info.RemoteVersion);
            await manifestOp.ToUniTask();

            if (manifestOp.Status != EOperationStatus.Succeed)
            {
                Error($"[{cfg.PackageName}] 更新 Manifest 失败: {manifestOp.Error}");
                // 不能置 NeedUpdate=false：否则下载流程会认为无需更新而静默跳过，
                // 缺包却被判定为更新完成。保持 true 让调用方失败退出、下次重试。
                info.Checked = false;
                info.NeedUpdate = true;
                return false;
            }

            // 注：yoo_versions 与 YooAsset 沙盒清理不同步的问题暂未处理。
            // Manifest 更新成功后 GetPackageVersion 恒等于 RemoteVersion，无法据此发现沙盒被清空；
            // 真正修复需检查清单/资源文件是否实际存在。
            if (info.NeedUpdate)
                D.Log($"{LogTag} {cfg.PackageName} 检测到更新: {info.LocalVersion} → {info.RemoteVersion}");
            return info.NeedUpdate;
        }

        // [分包] 根据运行模式 + 子包配置，创建初始化参数并初始化包
        // [Sub-package] Build init parameters from play mode + config and initialize the package
        private async UniTask InitializeSubPackage(ResourcePackage pkg, SubPackageConfig cfg)
        {
            InitializeParameters initParams = null;

            // 解析远程地址：子包配置优先，否则用 ProjectConfig.ResourcesArea（地址唯一真源，
            // 随包常驻 AOT，启动器与热更层读的是同一份，不依赖是否装了 EF.Launcher）
            string mainUrl = string.IsNullOrEmpty(cfg.RemoteMainUrl)
                ? ProjectRemoteMainUrl
                : cfg.RemoteMainUrl;
            string fallbackUrl = string.IsNullOrEmpty(cfg.RemoteFallbackUrl)
                ? ProjectRemoteFallbackUrl
                : cfg.RemoteFallbackUrl;


            if (CurrentPlayMode != EPlayMode.EditorSimulateMode
                && CurrentPlayMode != EPlayMode.OfflinePlayMode
                && string.IsNullOrEmpty(mainUrl) && string.IsNullOrEmpty(fallbackUrl))
            {
                Error($"[{cfg.PackageName}] 没有可用的资源地址：SubPackageConfig中RemoteMainUrl与RemoteFallbackUrl 为空，ProjectConfig.ResourcesArea 也没填。");
                return;
            }

            switch (CurrentPlayMode)
            {
                case EPlayMode.EditorSimulateMode:
                    var simulateBuildResult = EditorSimulateModeHelper.SimulateBuild(pkg.PackageName);
                    initParams = new EditorSimulateModeParameters
                    {
                        EditorFileSystemParameters =
                            FileSystemParameters.CreateDefaultEditorFileSystemParameters(
                                simulateBuildResult.PackageRootDirectory)
                    };
                    break;

                case EPlayMode.OfflinePlayMode:
                    initParams = new OfflinePlayModeParameters
                    {
                        BuildinFileSystemParameters =
                            FileSystemParameters.CreateDefaultBuildinFileSystemParameters()
                    };
                    break;

                case EPlayMode.HostPlayMode:
                    initParams = new HostPlayModeParameters
                    {
                        BuildinFileSystemParameters =
                            FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                        CacheFileSystemParameters =
                            FileSystemParameters.CreateDefaultCacheFileSystemParameters(
                                new RemoteServices(mainUrl, fallbackUrl))
                    };
                    break;

                case EPlayMode.WebPlayMode:
                    initParams = new WebPlayModeParameters
                    {
#if UNITY_WEBGL && WEIXINMINIGAME && !UNITY_EDITOR
                        WebServerFileSystemParameters = WechatFileSystemCreater.CreateFileSystemParameters(
                            $"{WeChatWASM.WX.env.USER_DATA_PATH}/__GAME_FILE_CACHE",
                            new RemoteServices(mainUrl, fallbackUrl));
#else
                        WebServerFileSystemParameters =
                            FileSystemParameters.CreateDefaultWebServerFileSystemParameters()
#endif
                    };
                    break;
            }

            var initOp = pkg.InitializeAsync(initParams);
            await initOp.ToUniTask();

            if (initOp.Status != EOperationStatus.Succeed)
            {
                Error($"[{cfg.PackageName}] 初始化失败: {initOp.Error}");
                return;
            }
        }

        // 地址真源：ProjectConfig.ResourcesArea。配置资产缺失或没填时返回空串，由调用方给明确报错，
        // 而不是在这里抛 NullReference（EF.YooAsset 必须能脱离 EF.Launcher 独立使用）
        // Source of truth: ProjectConfig.ResourcesArea. Returns empty when missing/unfilled so the caller
        // reports a clear error instead of throwing NullReference (EF.YooAsset works standalone).
        private static string ProjectRemoteMainUrl =>
            EFC.Projects != null && EFC.Projects.ResourcesArea != null
                ? EFC.Projects.ResourcesArea.InnerUrl
                : string.Empty;

        // 备用地址真源，同 ProjectRemoteMainUrl / Fallback address source, same as ProjectRemoteMainUrl
        private static string ProjectRemoteFallbackUrl =>
            EFC.Projects != null && EFC.Projects.ResourcesArea != null
                ? EFC.Projects.ResourcesArea.StandbyUrl
                : string.Empty;

        #endregion

        #region [分包] 下载核心包

        /// <summary>
        /// [分包] 下载所有核心包（IsEssential = true）<br/>
        /// 核心包在主流程中按序下载，非核心包用 DownloadPackageOnDemand 按需触发
        /// <para>[Sub-package] Download all essential packages (IsEssential = true).<br/>
        /// Essential packages are downloaded sequentially in the main flow;
        /// non-essential packages use DownloadPackageOnDemand for on-demand triggering.</para>
        /// </summary>
        /// <param name="onStart">下载开始回调<para>Download start callback</para></param>
        /// <param name="onProgress">下载进度回调<para>Download progress callback</para></param>
        /// <param name="onFinish">下载完成回调<para>Download finish callback</para></param>
        /// <param name="onError">下载错误回调<para>Download error callback</para></param>
        /// <returns>所有核心包是否下载成功<para>Whether all essential packages downloaded successfully</para></returns>
        public async UniTask<bool> DownloadEssentialPackages(
            DownloaderOperation.DownloadFileBegin onStart = null,
            DownloaderOperation.DownloadUpdate onProgress = null,
            DownloaderOperation.DownloaderFinish onFinish = null,
            DownloaderOperation.DownloadError onError = null)
        {
            if (_registeredConfigs == null)
            {
                Error("未注册子包");
                return false;
            }

            foreach (var cfg in _registeredConfigs)
            {
                if (!cfg.IsEssential) continue;

                var info = _subPackages[cfg.PackageName];
                if (!info.Checked)
                {
                    // 还没有检查过，先检查。检查失败必须中止启动，
                    // 否则缺包会被判定为"无需更新"而静默跳过，最终带残缺资源进游戏。
                    await CheckSubPackageUpdate(cfg);
                    if (!info.Checked)
                        return false;
                }

                if (!info.NeedUpdate)
                {
                    // 同版本跳过下载是预期行为，但必须留痕：否则"检查成功且无需更新"与"下载被静默跳过"
                    // 在日志里无法区分，排查缺包问题时无从下手。
                    // Skipping the download on an identical version is expected, but it must leave a trace:
                    // otherwise "checked with no update" and "download silently skipped" are indistinguishable in logs.
                    D.Log($"{LogTag} {cfg.PackageName} 已是最新（{info.LocalVersion}），跳过下载");
                    continue;
                }

                bool success = await DownloadSubPackage(info, onStart, onProgress, onFinish, onError);
                if (!success)
                    return false;

                // 下载成功后保存版本
                SaveLocalVersion(cfg.PackageName, info.RemoteVersion);
                info.LocalVersion = info.RemoteVersion;
                info.CompletedTagSets.Clear(); // 版本已推进，旧的部分下载记录失效
            }

            return true;
        }

        // 把 tag 集合规范化为稳定的去重键（排序后拼接，避免顺序不同产生不同键）
        // Build a stable dedup key from a tag set (sorted so order does not matter)
        private static string BuildTagKey(string[] tags)
        {
            if (tags == null || tags.Length == 0) return string.Empty;
            var copy = (string[])tags.Clone();
            System.Array.Sort(copy, System.StringComparer.Ordinal);
            return string.Join("\u0001", copy);
        }

        /// <summary>
        /// [分包] 按需下载指定包<br/>
        /// 用于非核心包、DLC、关卡等动态触发的下载
        /// <para>[Sub-package] Download a specific package on demand.<br/>
        /// Used for dynamically triggered downloads such as non-essential packages, DLCs, and levels.</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <param name="tags">资源标签过滤（null=该包全部资源）<para>Resource tag filter (null = all resources in this package)</para></param>
        /// <param name="onStart">下载开始回调<para>Download start callback</para></param>
        /// <param name="onProgress">下载进度回调<para>Download progress callback</para></param>
        /// <param name="onFinish">下载完成回调<para>Download finish callback</para></param>
        /// <param name="onError">下载错误回调<para>Download error callback</para></param>
        /// <returns>是否下载成功<para>Whether the download succeeded</para></returns>
        public async UniTask<bool> DownloadPackageOnDemand(
            string packageName,
            string[] tags = null,
            DownloaderOperation.DownloadFileBegin onStart = null,
            DownloaderOperation.DownloadUpdate onProgress = null,
            DownloaderOperation.DownloaderFinish onFinish = null,
            DownloaderOperation.DownloadError onError = null)
        {
            var info = GetSubPackage(packageName);
            if (info == null)
            {
                Error($"未找到子包: {packageName}");
                return false;
            }

            if (!info.Checked)
            {
                await CheckSubPackageUpdate(info.Config);
                if (!info.Checked) return false; // 检查失败不能当成"无需更新"
            }

            if (!info.NeedUpdate)
            {
                // 同上：无需更新时留痕 / Same as above: leave a trace when no update is needed
                D.Log($"{LogTag} {packageName} 已是最新（{info.LocalVersion}），无需下载");
                return true;
            }

            // 部分下载（tags 非空）：按 tag 组合去重，且绝不提交整个包版本——
            // 否则其它 tag 的资源会因 NeedUpdate 变 false 而永不下载。
            string tagKey = BuildTagKey(tags);
            bool isPartial = tags != null && tags.Length > 0;
            if (isPartial && info.CompletedTagSets.Contains(tagKey))
                return true;

            bool success = await DownloadSubPackage(info, onStart, onProgress, onFinish, onError, tags);
            if (success)
            {
                if (isPartial)
                {
                    info.CompletedTagSets.Add(tagKey);
                }
                else
                {
                    // 仅全量下载成功才提交包版本
                    SaveLocalVersion(packageName, info.RemoteVersion);
                    info.LocalVersion = info.RemoteVersion;
                    info.CompletedTagSets.Clear();
                }
            }

            return success;
        }

        // [分包] 创建下载器并开始下载单个子包
        // [Sub-package] Create a downloader and start downloading a single sub-package
        private async UniTask<bool> DownloadSubPackage(
            SubPackageInfo info,
            DownloaderOperation.DownloadFileBegin onStart,
            DownloaderOperation.DownloadUpdate onProgress,
            DownloaderOperation.DownloaderFinish onFinish,
            DownloaderOperation.DownloadError onError,
            string[] tags = null)
        {
            var pkg = info.Package;
            // 按标签过滤创建下载器，无标签则下载全部
            var downloader = tags != null
                ? pkg.CreateResourceDownloader(tags, DefaultDownloadMaxCount, DefaultFailedTryAgain)
                : pkg.CreateResourceDownloader(DefaultDownloadMaxCount, DefaultFailedTryAgain);

            if (downloader.TotalDownloadCount == 0)
            {
                // 没有需要下载的文件，版本由外层调用方保存
                return true;
            }

            // 绑定下载回调
            downloader.DownloadFileBeginCallback = onStart;
            downloader.DownloadUpdateCallback = onProgress;
            downloader.DownloadFinishCallback = onFinish;
            downloader.DownloadErrorCallback = onError;

            downloader.BeginDownload();
            await downloader.ToUniTask();

            return downloader.Status == EOperationStatus.Succeed;
        }

        #endregion

        #region [分包] 版本持久化

        /// <summary>
        /// 读取本地缓存的包版本
        /// <para>Read the locally cached package version</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <returns>版本字符串，未缓存则返回空<para>Version string, or empty if not cached</para></returns>
        public string LoadLocalVersion(string packageName)
        {
            var path = GetVersionPath(packageName);
            try
            {
                if (File.Exists(path))
                    return File.ReadAllText(path).Trim();
            }
            catch (Exception e)
            {
                D.Warning($"{LogTag} 读取版本文件失败: {path}, {e.Message}");
            }

            return string.Empty;
        }

        /// <summary>
        /// 保存包版本到本地
        /// <para>Save the package version to local storage</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <param name="version">版本号<para>Version string</para></param>
        public void SaveLocalVersion(string packageName, string version)
        {
            try
            {
                if (!Directory.Exists(VersionDir))
                    Directory.CreateDirectory(VersionDir);
                File.WriteAllText(GetVersionPath(packageName), version);
            }
            catch (Exception e)
            {
                D.Warning($"{LogTag} 保存版本文件失败: {GetVersionPath(packageName)}, {e.Message}");
            }
        }

        /// <summary>
        /// 清除某个包的版本缓存（下次启动强制重新下载）
        /// <para>Clear a package's version cache (forces re-download on next launch)</para>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        public void ClearLocalVersion(string packageName)
        {
            var path = GetVersionPath(packageName);
            if (File.Exists(path))
                File.Delete(path);
        }

        // 获取版本文件路径（persistentDataPath/yoo_versions/{packageName}_version.txt）
        // Get the version file path (persistentDataPath/yoo_versions/{packageName}_version.txt)
        private string GetVersionPath(string packageName) => Path.Combine(VersionDir, $"{packageName}_version.txt");

        #endregion

        #region 单包模式

        /// <summary>
        /// 检查是否需要更新补丁
        /// <para>Check if a patch update is required</para>
        /// </summary>
        /// <param name="mode">更新模式<para>Play mode</para></param>
        /// <param name="packageName">要更新的包名<para>Name of the package to update</para></param>
        /// <returns>是否需要更新；检查失败也返回 false，需结合 <see cref="IsChecked"/> 区分（false=失败，true 且本值为 false=无需更新）
        /// <para>Whether an update is needed; failures also return false — combine with <see cref="IsChecked"/> (false = failed, true with this value false = no update needed)</para>
        /// </returns>
        public async UniTask<bool> CheckForUpdatePatches(EPlayMode mode, string packageName = DefaultPackageName)
        {
            CurrentPlayMode = mode;
            PackageName = packageName;
            _package = YooAssets.TryGetPackage(packageName);
            if (_package == null)
            {
                _package = YooAssets.CreatePackage(packageName);
                YooAssets.SetDefaultPackage(_package);
            }

            if (_package.InitializeStatus != EOperationStatus.Succeed)
                await CreateInitializeParameters(_package);

            // 版本请求失败必须让整体检查失败：原来丢弃返回值，失败时仍标记 _isChecked=true
            // 并继续，_packageVersion 未被赋值，后续 StartUpdatePatches 会落盘空/旧版本。
            if (!await GetRemotePackageVersionAsync())
            {
                IsChecked = false; // 检查失败：允许下次重试，也让调用方区分"失败"与"无需更新"
                return false;
            }

            // Manifest 更新失败同样是检查失败：不能沿用版本请求成功时的状态，
            // 否则调用方会把失败当成"已检查且无需更新"静默启动，带着旧 Manifest 进游戏。
            if (!await UpdatePackageManifestAsync())
            {
                IsChecked = false;
                return false;
            }

            // 只有版本与 Manifest 都成功才标记检查完成。返回值保持"是否需要更新"语义，
            // 兼容 GameLauncher 模板 `if (!CheckForUpdatePatches(...)) 直接启动` 的调用方式；
            // 失败 vs 无需更新通过 IsChecked 区分：false 为失败，true 且返回 false 为无需更新。
            IsChecked = true;
            return _isNeedUpdate;
        }

        /// <summary>
        /// 开始更新补丁, 开始前请检查 "CurrentPlayMode" 字段是否设置正确, 当然你也可以先调用CheckForUpdatePatches函数
        /// <para>Start updating the patches. Before starting, please check whether the "CurrentPlayMode" field is set correctly.
        /// Of course, you can also call the CheckForUpdatePatches function first.</para>
        /// </summary>
        /// <param name="onStartDownloadFile">下载开始<para>Start download files.</para></param>
        /// <param name="onDownloadProgressUpdate">下载进度更新<para>Downloading Progress Update</para></param>
        /// <param name="onDownloadOver">下载结束<para>Download completed</para></param>
        /// <param name="onDownloadError">下载错误<para>Download Error</para></param>
        /// <returns>补丁更新是否成功<para>Whether the patch update succeeded</para></returns>
        public async UniTask<bool> StartUpdatePatches(
            DownloaderOperation.DownloadFileBegin onStartDownloadFile = null,
            DownloaderOperation.DownloadUpdate onDownloadProgressUpdate = null,
            DownloaderOperation.DownloaderFinish onDownloadOver = null,
            DownloaderOperation.DownloadError onDownloadError = null
        )
        {
            if (!IsChecked)
            {
                if (!await CheckForUpdatePatches(CurrentPlayMode) && !IsChecked)
                    return false;
            }

            var downloader = await CreateDownloader();

            // 无文件需要下载：Manifest 已是最新，可安全落盘版本（修复版本落盘时机）。
            // 守卫版本号有效性：版本请求从未成功过时不能落盘空值，否则会污染本地版本缓存。
            if (downloader == null || downloader.TotalDownloadCount == 0)
            {
                if (!string.IsNullOrEmpty(_packageVersion))
                    SaveLocalVersion(PackageName, _packageVersion);
                return true;
            }

            downloader.DownloadFileBeginCallback = onStartDownloadFile;
            downloader.DownloadUpdateCallback = onDownloadProgressUpdate;
            downloader.DownloadFinishCallback = onDownloadOver;
            downloader.DownloadErrorCallback = onDownloadError;

            bool success = await StartDownloader(downloader);
            // 仅下载成功后提交版本：失败/中断时保留旧版本，下次启动仍会继续更新
            if (success && !string.IsNullOrEmpty(_packageVersion))
                SaveLocalVersion(PackageName, _packageVersion);
            return success;
        }

        #endregion

        #region Setting config Initialize.初始化更新设置

        // 单包模式：根据 EPlayMode 创建初始化参数并执行包初始化
        // Single-package mode: build init parameters from EPlayMode and initialize the package
        private async UniTask CreateInitializeParameters(ResourcePackage targetPackage = null)
        {
            // 优先使用传入的 package，否则回退到单包 _package
            var pkg = targetPackage ?? _package;
            InitializeParameters initParameters = null;

            // 联机模式必须有地址；真源是 ProjectConfig.ResourcesArea（不依赖是否装了 EF.Launcher）
            if (CurrentPlayMode == EPlayMode.HostPlayMode && string.IsNullOrEmpty(ProjectRemoteMainUrl))
            {
                Error("HostPlayMode 需要资源地址：请在 ProjectConfig.ResourcesArea 里填内网地址。");
                return;
            }

            switch (CurrentPlayMode)
            {
                // 编辑器模拟模式
                case EPlayMode.EditorSimulateMode:
                    var simulateBuildResult = EditorSimulateModeHelper.SimulateBuild(pkg.PackageName);
                    initParameters = new EditorSimulateModeParameters
                    {
                        EditorFileSystemParameters =
                            FileSystemParameters.CreateDefaultEditorFileSystemParameters(simulateBuildResult
                                .PackageRootDirectory)
                    };
                    break;
                // 单机离线模式
                case EPlayMode.OfflinePlayMode:
                    initParameters = new OfflinePlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters()
                    };
                    break;
                // 联机热更模式
                case EPlayMode.HostPlayMode:
                    initParameters = new HostPlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                        CacheFileSystemParameters = FileSystemParameters.CreateDefaultCacheFileSystemParameters
                        (
                            new RemoteServices(
                                ProjectRemoteMainUrl,
                                ProjectRemoteFallbackUrl
                            )
                        )
                    };
                    break;
                // WebGL 模式
                case EPlayMode.WebPlayMode:
                    initParameters = new WebPlayModeParameters
                    {
#if UNITY_WEBGL && WEIXINMINIGAME && !UNITY_EDITOR
                        WebServerFileSystemParameters = WechatFileSystemCreater.CreateFileSystemParameters(
                            $"{WeChatWASM.WX.env.USER_DATA_PATH}/__GAME_FILE_CACHE", 
                            new RemoteServices(
                                ProjectRemoteMainUrl,
                                ProjectRemoteFallbackUrl
                            )
                        );
#else
                        WebServerFileSystemParameters =
                            FileSystemParameters.CreateDefaultWebServerFileSystemParameters()
#endif
                    };
                    break;
            }

            InitializationOperation initializationOperation = pkg.InitializeAsync(initParameters);
            await initializationOperation.ToUniTask();

            if (initializationOperation.Status == EOperationStatus.Succeed) return;
            Error($"资源包初始化失败: {initializationOperation.Error}");
        }

        #endregion

        #region Update the StaticViersion file.更新静态版本文件

        // 单包模式：请求远程版本号并与本地缓存对比
        // Single-package mode: request the remote version and compare with the local cache
        private async UniTask<bool> GetRemotePackageVersionAsync()
        {
            // appendTimeTicks 与分包模式统一为 true：绕过 CDN 对版本文件的缓存，
            // 避免拿到陈旧版本号把"有更新"误判成"无需更新"。
            var operation = _package.RequestPackageVersionAsync(appendTimeTicks: true);
            await operation.ToUniTask();
            if (operation.Status == EOperationStatus.Succeed)
            {
                // 获取远程版本号并与本地文件缓存的版本对比
                string packageVersion = operation.PackageVersion;
                string localVersion = LoadLocalVersion(PackageName);
                _isNeedUpdate = localVersion != packageVersion;
                _packageVersion = packageVersion;
                return true;
            }

            Error($"Get the StaticVersion file error: {operation.Error}");
            return false;
        }

        #endregion

        #region Update the GetManifest file.更新配置文件清单

        // 单包模式：下载并更新 Manifest，成功后保存版本到本地
        // Single-package mode: download and update the manifest, persist the version on success
        private async UniTask<bool> UpdatePackageManifestAsync()
        {
            var operation = _package.UpdatePackageManifestAsync(_packageVersion);
            await operation.ToUniTask();
            if (operation.Status == EOperationStatus.Succeed)
            {
                // 此处只更新 Manifest，不落盘版本。
                // 版本必须在补丁资源真正下载成功后提交（见 StartDownloader）：
                // 若在检查阶段就写本地版本，一旦下载失败/中断，下次启动会因版本已相等而跳过更新，
                // 导致游戏带残缺缓存运行。
                return true;
            }

            Error($"Get the Manifest file error: {operation.Error}");
            return false;
        }

        #endregion

        #region Create one downloader.创建一个下载器

        /// <summary>
        /// Create a downloader. 创建一个下载器
        /// <para>Create a resource downloader for the current package</para>
        /// </summary>
        /// <param name="tags">资源标签列表<para>Resource tag list</para></param>
        /// <param name="downloadMaxCount">同时最大下载数<para>Max concurrent download count</para></param>
        /// <param name="failedTryAgain">失败后的再次下载尝试次数<para>Retry count on failure</para></param>
        /// <returns>下载器<para>Resource downloader operation</para></returns>
        public async UniTask<ResourceDownloaderOperation> CreateDownloader(string[] tags = null,
            int downloadMaxCount = DefaultDownloadMaxCount, int failedTryAgain = DefaultFailedTryAgain)
        {
            await UniTask.CompletedTask;

            var downloader = null == tags
                ? _package.CreateResourceDownloader(downloadMaxCount, failedTryAgain)
                : _package.CreateResourceDownloader(tags, downloadMaxCount, failedTryAgain);

            return downloader;
        }

        #endregion

        #region Start download.开始下载

        /// <summary>
        /// Download service pack. 下载补丁包
        /// <para>Start downloading patch resources using the given downloader</para>
        /// </summary>
        /// <param name="downloader">下载器<para>Resource downloader operation</para></param>
        /// <returns>下载完成结果通知；无待下载文件视为成功（资源已齐备）<para>Whether the download succeeded; zero pending files counts as success (resources already complete)</para></returns>
        public async UniTask<bool> StartDownloader(ResourceDownloaderOperation downloader)
        {
            await UniTask.CompletedTask;

            //  无待下载文件 = Manifest 已是最新且资源齐备，按成功返回：
            //  原语义返回 false 会被调用方当失败处理（弹出重试），与"无需更新即成功"的流程语义冲突。
            if (downloader.TotalDownloadCount == 0)
                return true;

            downloader.BeginDownload();
            await downloader.ToUniTask();

            return downloader.Status == EOperationStatus.Succeed;
        }

        #endregion

        // 输出错误日志，统一前缀 / Emit error logs with a unified prefix
        private static void Error(string msg) => D.Error($"{LogTag} {msg}");
    }
}