/*
 * ================================================
 * Describe:      YooAsset 资产管理器 —— 集成 PatchManager 的分包加载实现
 * Author:        Alvin8412
 * CreationTime:  2026-05-29 16:20:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 11:50:00
 * ScriptVersion: 0.3
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using YooAsset;
using Object = UnityEngine.Object;

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// YooAsset 资产管理器 —— 实现 <see cref="IAssetsSystem"/>，支持分包加载
    /// <para>YooAsset asset manager — implements <see cref="IAssetsSystem"/> with sub-package loading support</para>
    /// </summary>
    public class YooAssetsSystem : IAssetsSystem
    {
        // 默认包键名：与门面 AssetsManager 的 DefaultPackageKey 保持一致 / Default package key, aligned with AssetsManager.DefaultPackageKey
        private const string DefaultPackageKey = "DefaultPackage";

        /// <summary>
        /// 是否开启调试日志
        /// <para>Whether to enable debug logs</para>
        /// </summary>
        public bool OpenDebug { get; set; }

        /// <summary>
        /// 当前资源系统类型（恒为 YooAsset）
        /// <para>Current asset system type (always YooAsset)</para>
        /// </summary>
        public AssetsSystemType SystemType => AssetsSystemType.YooAsset;

        // 资源句柄缓存（键 = 规范化包名 + 资源路径 + 类型）/ Asset handle cache (key = normalized package name + path + type)
        private Dictionary<HandleKey, AssetHandle> _assetHandles;

        // 默认包缺失只报一次 Error：加载失败会被调用方反复重试，每次刷屏会淹掉真正的首因
        // Log the missing-default-package Error only once; repeated loads would otherwise flood the console
        private bool _defaultPackageMissingLogged;

        // 当前存活的实例：供同包的 PatchManager 在 YooAssets.Destroy() 前确认句柄是否已全部释放
        // The currently live instance, so PatchManager (same package) can verify handles are released before YooAssets.Destroy()
        internal static YooAssetsSystem Active { get; private set; }

        // 尚未释放的句柄数量（0 = 已全部释放）/ Number of handles not yet released (0 = all released)
        internal int UnreleasedHandleCount => _assetHandles?.Count ?? 0;

        // 句柄缓存键：包名 + 路径 + 类型 / Handle cache key: package + path + type
        private readonly struct HandleKey : IEquatable<HandleKey>
        {
            /*
             * 引用计数只在门面 AssetsManager 维护：同一 key 的 N 次 Load 在门面计数归零时才向本层发 1 次 Release。
             * 本层只负责"一个缓存条目一个句柄"，收到 Release 即真正释放，不再重复计数——
             * 否则门面只发 1 次 Release、本层却按每次 Load +1，计数永不归零导致句柄泄漏。
             * 句柄键 = 规范化包名 + path + 类型，与门面 AssetsManager.MakeKey 完全一致（含类型维度）。
             * 包名参与键：支持不同包同名 path 的不同资源；规范化保证 Load(path) 与
             * LoadFromPackage(默认包名, path) 落到同一条目（原始 Y3 问题）。
             * 类型参与键：同一 path 的 Texture2D 与 Sprite 是两个独立 AssetHandle，不能合并。
             */

            // 规范化包名 / Normalized package name
            private readonly string _package;
            // 资源路径 / Asset path
            private readonly string _path;
            // 资源类型 / Asset type
            private readonly Type _type;

            public HandleKey(string package, string path, Type type)
            {
                _package = package ?? DefaultPackageKey;
                _path = path;
                _type = type;
            }

            public bool Equals(HandleKey other) =>
                string.Equals(_package, other._package, StringComparison.Ordinal)
                && string.Equals(_path, other._path, StringComparison.Ordinal)
                && _type == other._type;

            public override bool Equals(object obj) => obj is HandleKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = ((_package != null ? _package.GetHashCode() : 0) * 397)
                               ^ (_path != null ? _path.GetHashCode() : 0);
                    return (hash * 397) ^ (_type != null ? _type.GetHashCode() : 0);
                }
            }
        }

        /// <summary>
        /// 规范化包名：解析为实际 ResourcePackage.PackageName，与底层缓存键完全一致。
        /// 门面引用计数键也调用本方法，两层共用同一解析逻辑；与加载走同一路由，
        /// 保证 Load(path) 与 LoadFromPackage(默认包名, path) 归一到同一键。
        /// <para>Normalize a package name to the actual ResourcePackage.PackageName so it matches the
        /// underlying cache key. Shared by the facade's reference-count keys and the load route.</para>
        /// </summary>
        /// <param name="packageName">待规范化的包名，空值表示默认包<para>Package name to normalize; empty means the default package</para></param>
        /// <returns>规范化后的包名<para>The normalized package name</para></returns>
        public string NormalizePackageName(string packageName)
        {
            var pkg = ResolvePackage(packageName);
            return pkg != null
                ? pkg.PackageName
                : (string.IsNullOrEmpty(packageName) ? DefaultPackageKey : packageName);
        }

        // 统一的包名解析路由：null/空走默认包，其余走 PatchManager 命名包查询。
        // 门面规范化、加载、释放三处共用，保证键完全一致。
        // Unified resolution: null/empty uses the default package, others query PatchManager.
        // Shared by normalization, load and release so the keys stay identical.
        private ResourcePackage ResolvePackage(string packageName)
        {
            return string.IsNullOrEmpty(packageName) ? 
                GetDefaultPackage() :
                PatchManager.Instance?.GetPackage(packageName);
        }

        // 取规范包名，空包回退默认包名 / Canonical package name; falls back to the default when the package is null
        private static string CanonicalPackageName(ResourcePackage pkg) => pkg?.PackageName ?? DefaultPackageKey;

        // 与接口约定的差异：PatchManager.Init 已先行初始化 YooAssets，此处仅创建句柄缓存
        public async UniTask Initialize()
        {
            await UniTask.CompletedTask;
            _assetHandles = new Dictionary<HandleKey, AssetHandle>();
            Active = this;
            Log("YooAssetsSystem initialized.");
        }

        // 与接口约定的差异：销毁时释放所有句柄并清空缓存（不只是标记销毁）
        public async UniTask Destroy()
        {
            await ReleaseAll();
            _assetHandles = null;
            if (Active == this) Active = null;
            Log("YooAssetsSystem destroyed.");
        }

        // 接口实现：从默认包同步加载资源，与接口约定无行为差异（默认包缺失时返回 null 并打错误日志）
        public T Load<T>(string path) where T : Object
        {
            var pkg = GetDefaultPackage();
            return pkg == null ? null : LoadInternal<T>(pkg, path);
        }

        // 接口实现：从默认包异步加载资源，与接口约定无行为差异（默认包缺失时返回 null 并打错误日志）
        public async UniTask<T> LoadAsync<T>(string path, CancellationToken token = default) where T : Object
        {
            var pkg = GetDefaultPackage();
            if (pkg == null) return null;
            return await LoadAsyncInternal<T>(pkg, path, token);
        }

        // 与接口约定的差异：包名须已通过 PatchManager.RegisterSubPackages 注册，未注册时打错误日志并返回 null
        public T LoadFromPackage<T>(string packageName, string path) where T : Object
        {
            var pkg = ResolvePackage(packageName);
            if (pkg == null)
            {
                Error($"Package not found: {packageName ?? "default"}");
                return null;
            }

            return LoadInternal<T>(pkg, path);
        }

        // 与接口约定的差异：包名须已通过 PatchManager.RegisterSubPackages 注册，未注册时打错误日志并返回 null
        public async UniTask<T> LoadAsyncFromPackage<T>(string packageName, string path,
            CancellationToken token = default) where T : Object
        {
            var pkg = ResolvePackage(packageName);
            if (pkg != null) return await LoadAsyncInternal<T>(pkg, path, token);
            Error($"Package not found: {packageName ?? "default"}");
            return null;
        }

        // 接口实现：释放指定路径的资源句柄，与接口约定无行为差异（键含类型维度，未命中时静默返回）
        public async UniTask Release(string packageName, string path, Type assetType)
        {
            await UniTask.CompletedTask;
            var key = new HandleKey(NormalizePackageName(packageName), path, assetType);
            if (_assetHandles == null || !_assetHandles.TryGetValue(key, out var handle)) return;

            handle.Release();
            _assetHandles.Remove(key);
            Log($"Released: {packageName ?? "default"}:{path}");
        }

        // 接口实现：释放所有已缓存的资源句柄，与接口约定无行为差异
        public async UniTask ReleaseAll()
        {
            await UniTask.CompletedTask;
            if (_assetHandles == null) return;
            foreach (var kvp in _assetHandles)
            {
                kvp.Value.Release();
            }

            _assetHandles.Clear();
            Log("All handles released.");
        }

        // 接口实现：清理默认包的未使用资源，与接口约定无行为差异（默认包缺失时仅打日志跳过）
        // 警告：本 API 绕过 YooAsset 的 AutoUnloadBundleWhenUnused（默认 false）开关，零引用 bundle 会被真的卸载；
        // 调用前必须确保不再持有已释放资源的引用，否则会拿到已销毁对象。
        // Warning: this API bypasses AutoUnloadBundleWhenUnused (default false) and really unloads zero-ref bundles.
        // Make sure no released asset is still referenced before calling it.
        public async UniTask CleanupUnusedAssets()
        {
            var pkg = GetDefaultPackage();
            if (pkg != null)
                await pkg.UnloadUnusedAssetsAsync().ToUniTask();
            Log("Default package unused assets cleaned up.");
        }

        /// <summary>
        /// 清理指定包的未使用资源
        /// <para>Unload unused assets from a specific sub-package</para>
        /// <remarks>
        /// 绕过 YooAsset 的 AutoUnloadBundleWhenUnused（默认 false）开关，零引用 bundle 会被真的卸载；
        /// 调用前必须确保不再持有已释放资源的引用。
        /// <para>Bypasses AutoUnloadBundleWhenUnused (default false) and really unloads zero-ref bundles;
        /// make sure no released asset is still referenced before calling.</para>
        /// </remarks>
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        public async UniTask CleanupUnusedAssetsFromPackage(string packageName)
        {
            var pkg = PatchManager.Instance?.GetPackage(packageName);
            if (pkg != null)
                await pkg.UnloadUnusedAssetsAsync().ToUniTask();
            Log($"Unused assets cleaned up from package: {packageName}");
        }

        /// <summary>
        /// 清理所有已注册包的未使用资源
        /// <para>Unload unused assets from all registered sub-packages</para>
        /// <remarks>
        /// 绕过 YooAsset 的 AutoUnloadBundleWhenUnused（默认 false）开关，零引用 bundle 会被真的卸载；
        /// 调用前必须确保不再持有已释放资源的引用。
        /// <para>Bypasses AutoUnloadBundleWhenUnused (default false) and really unloads zero-ref bundles;
        /// make sure no released asset is still referenced before calling.</para>
        /// </remarks>
        /// </summary>
        public async UniTask CleanupAllPackages()
        {
            // await 期间可能发生 QuitGames（Instance 随即恒为 null）：只取一次快照，循环内不再解引用 Instance
            // QuitGames may run during the await and make Instance null; snapshot once instead of re-reading it
            var pm = PatchManager.Instance;
            var registeredConfigs = pm?.GetRegisteredConfigs();
            if (registeredConfigs == null) return;

            foreach (var cfg in registeredConfigs)
            {
                var pkg = pm?.GetPackage(cfg.PackageName);
                if (pkg == null) continue;
                await pkg.UnloadUnusedAssetsAsync().ToUniTask();
            }

            Log("All packages unused assets cleaned up.");
        }

        #region 私有函数

        // 获取默认资源包 —— 路由优先级：第一个核心包 → 第一个注册包 → 单包 _package → 已创建的唯一包 → 返回 null
        // Resolve the default package — priority: first essential → first registered → single package → the only created → null
        private ResourcePackage GetDefaultPackage()
        {
            // 框架未运行 / 退出期 Instance 返回 null（SingletonMono 的 !EFC.IsRunning 分支）：只取一次快照，
            // 方法内全部解引用走它，让缺包按既有约定返回 null，而不是 NRE。
            // Instance is null while the framework is not running / quitting; snapshot once so every
            // dereference below is null-safe and a miss returns null instead of throwing NRE.
            var pm = PatchManager.Instance;
            var registered = pm?.GetRegisteredConfigs();
            if (registered is { Count: > 0 })
            {
                foreach (var cfg in registered)
                {
                    if (!cfg.IsEssential) continue;
                    return ClearMissingLog(pm.GetPackage(cfg.PackageName));
                }

                return ClearMissingLog(pm.GetPackage(registered[0].PackageName));
            }
            var pkg = pm?.GetPackage(DefaultPackageKey, warn: false)
                      ?? (YooAssets.Initialized ? YooAssets.TryGetPackage(DefaultPackageKey) : null);
            if (pkg != null)
                return ClearMissingLog(pkg);

            var all = YooAssets.GetAllPackages();
            if (all.Count == 1)
                return ClearMissingLog(all[0]);

            //  不再兜底新建：Launcher 配置的默认包名可能不叫 DefaultPackage，贸然
            //  CreatePackage + SetDefaultPackage 会新建一个未初始化的包把默认包顶掉。
            //  此处返回 null，由调用方按“包不存在”处理（Load 返回 null / Error 日志）
            // 首次缺失报 Error，之后降级为 OpenDebug 门控的 Log：加载失败会被反复重试，每次 Error 会刷屏
            // First miss raises Error; later ones drop to the OpenDebug-gated Log to avoid flooding on retries
            if (_defaultPackageMissingLogged)
            {
                Log("Default package not found. Initialize YooAsset / PatchManager before loading resources.");
            }
            else
            {
                _defaultPackageMissingLogged = true;
                Error($"Default package not found. " +
                      "Initialize YooAsset / PatchManager before loading resources.");
            }

            return null;
        }

        // 解析成功即复位一次性告警标志：否则包恢复后再次缺失就只剩 Debug 日志，丢掉 Error 信号
        // Reset the one-shot flag on success so a later miss can raise Error again
        private ResourcePackage ClearMissingLog(ResourcePackage pkg)
        {
            if (pkg != null) _defaultPackageMissingLogged = false;
            return pkg;
        }

        // 从指定包同步加载资源（命中缓存则直接返回）/ Synchronously load from a package (returns cached handle if available)
        private T LoadInternal<T>(ResourcePackage pkg, string path) where T : Object
        {
            // 与释放路径一致：未 Initialize / 已 Destroy 时按既有约定报错返回 null，不做懒初始化
            // （懒初始化会让 Destroy 之后的加载静默成功并重新缓存句柄，与 Active/UnreleasedHandleCount 语义冲突）
            // Match the release path: report and return null instead of lazily re-creating the cache after Destroy
            if (_assetHandles == null)
            {
                Error("YooAssetsSystem not initialized (or already destroyed).");
                return null;
            }

            var canonical = CanonicalPackageName(pkg);
            var key = new HandleKey(canonical, path, typeof(T));
            if (_assetHandles.TryGetValue(key, out var handle) && handle.IsValid)
                return handle.AssetObject as T;

            var newHandle = pkg.LoadAssetSync<T>(path);
            if (!newHandle.IsValid || newHandle.AssetObject == null)
            {
                Error($"Failed to load: {path} from package: {pkg.PackageName}");
                newHandle.Release();
                return null;
            }

            // 旧的失效句柄仍占缓存位：先释放再覆盖，避免泄漏
            if (_assetHandles.TryGetValue(key, out var invalid))
                invalid.Release();

            _assetHandles[key] = newHandle;
            Log($"Loaded: {canonical}:{path} [{pkg.PackageName}]");
            return newHandle.AssetObject as T;
        }

        // 从指定包异步加载资源（命中缓存则直接返回）/ Asynchronously load from a package (returns cached handle if available)
        private async UniTask<T> LoadAsyncInternal<T>(ResourcePackage pkg, string path,
            CancellationToken token) where T : Object
        {
            // 同 LoadInternal：Destroy 之后不得懒初始化重建句柄缓存 / Same as LoadInternal: never re-create the cache after Destroy
            if (_assetHandles == null)
            {
                Error("YooAssetsSystem not initialized (or already destroyed).");
                return null;
            }

            var canonical = CanonicalPackageName(pkg);
            var key = new HandleKey(canonical, path, typeof(T));
            if (_assetHandles.TryGetValue(key, out var handle) && handle.IsValid)
                return handle.AssetObject as T;

            var newHandle = pkg.LoadAssetAsync<T>(path);
            try
            {
                await newHandle.ToUniTask(cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                newHandle.Release();
                throw;
            }

            if (!newHandle.IsValid || newHandle.AssetObject == null)
            {
                Error($"Failed to load async: {canonical}:{path} from package: {pkg.PackageName}");
                newHandle.Release();
                return null;
            }

            // 并发同 key：await 期间另一个请求已写入缓存。释放本请求的句柄，复用缓存的那个。
            // 引用计数由门面统一维护，本层不做二次计数。
            if (_assetHandles.TryGetValue(key, out var existing) && existing.IsValid)
            {
                newHandle.Release();
                return existing.AssetObject as T;
            }

            if (_assetHandles.TryGetValue(key, out var invalid))
                invalid.Release();

            _assetHandles[key] = newHandle;
            Log($"Loaded async: {canonical}:{path} [{pkg.PackageName}]");
            return newHandle.AssetObject as T;
        }

        // 打印调试日志，仅 OpenDebug 开启时输出 / Debug log, emitted only when OpenDebug is on
        private void Log(string msg)
        {
            if (OpenDebug) D.Log($"[ YooAssetsSystem ] {msg}");
        }

        // 打印错误日志（不受 OpenDebug 影响）/ Error log (always emitted)
        private static void Error(string msg) => D.Error($"[ YooAssetsSystem ] {msg}");

        #endregion
    }
}