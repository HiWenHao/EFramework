/*
 * ================================================
 * Describe:      YooAsset 资产管理器 —— 集成 PatchManager 的分包加载实现
 * Author:        Alvin8412
 * CreationTime:  2026-05-29 16:20:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-05-30 17:34:00
 * ScriptVersion: 0.2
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
        // 默认包键名：与门面 AssetsManager 的 DefaultPackageKey 保持一致
        private const string DefaultPackageKey = "DefaultPackage";

        public bool OpenDebug { get; set; }
        public AssetsSystemType SystemType => AssetsSystemType.YooAsset;

        /// <summary>资源句柄缓存（键 = 规范化包名 + 资源路径 + 类型）<para>Asset handle cache (key = normalized package name + path + type)</para></summary>
        private Dictionary<HandleKey, AssetHandle> _assetHandles;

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

            private readonly string _package;
            private readonly string _path;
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

        // 规范化包名：解析为实际 ResourcePackage.PackageName，与底层缓存键完全一致。
        // 门面引用计数键也调用本方法，两层共用同一解析逻辑。
        // 与加载走同一路由（GetDefaultPackage / GetPackage），保证 Load(path) 与
        // LoadFromPackage(默认包名, path) 归一到同一键（Y3 原始问题）。
        public string NormalizePackageName(string packageName)
        {
            var pkg = ResolvePackage(packageName);
            return pkg != null
                ? pkg.PackageName
                : (string.IsNullOrEmpty(packageName) ? DefaultPackageKey : packageName);
        }

        // 统一的包名解析路由：null/空走默认包，其余走 PatchManager 命名包查询。
        // 门面规范化、加载、释放三处共用，保证键完全一致。
        private ResourcePackage ResolvePackage(string packageName)
        {
            return string.IsNullOrEmpty(packageName) ? 
                GetDefaultPackage() :
                PatchManager.Instance?.GetPackage(packageName);
        }

        private static string CanonicalPackageName(ResourcePackage pkg) => pkg?.PackageName ?? DefaultPackageKey;

        /// <summary>
        /// 初始化管理器 —— PatchManager.Init 已先行初始化 YooAssets，此处仅创建句柄缓存
        /// <para>Initialize the manager — PatchManager.Init already initialized YooAssets; here we only create the handle cache</para>
        /// </summary>
        public async UniTask Initialize()
        {
            await UniTask.CompletedTask;
            _assetHandles = new Dictionary<HandleKey, AssetHandle>();
            Log("YooAssetsSystem initialized.");
        }

        /// <summary>
        /// 销毁管理器 —— 释放所有句柄并清空缓存
        /// <para>Destroy the manager — release all handles and clear the cache</para>
        /// </summary>
        public async UniTask Destroy()
        {
            await ReleaseAll();
            _assetHandles = null;
            Log("YooAssetsSystem destroyed.");
        }

        /// <summary>
        /// 从默认包同步加载资源
        /// <para>Synchronously load an asset from the default package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <returns>加载成功返回资源对象，失败返回 null<para>The loaded asset, or null on failure</para></returns>
        public T Load<T>(string path) where T : Object
        {
            var pkg = GetDefaultPackage();
            return pkg == null ? null : LoadInternal<T>(pkg, path);
        }

        /// <summary>
        /// 从默认包异步加载资源
        /// <para>Asynchronously load an asset from the default package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <param name="token">取消令牌<para>Cancellation token</para></param>
        /// <returns>加载成功返回资源对象，失败返回 null<para>The loaded asset, or null on failure</para></returns>
        public async UniTask<T> LoadAsync<T>(string path, CancellationToken token = default) where T : Object
        {
            var pkg = GetDefaultPackage();
            if (pkg == null) return null;
            return await LoadAsyncInternal<T>(pkg, path, token);
        }

        /// <summary>
        /// 从指定资源包同步加载资源
        /// <para>Synchronously load an asset from a named resource package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="packageName">包名（需已通过 PatchManager.RegisterSubPackages 注册）<para>Package name (must be registered via PatchManager.RegisterSubPackages)</para></param>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <returns>加载成功返回资源对象，失败返回 null<para>The loaded asset, or null on failure</para></returns>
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

        /// <summary>
        /// 从指定资源包异步加载资源
        /// <para>Asynchronously load an asset from a named resource package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="packageName">包名（需已通过 PatchManager.RegisterSubPackages 注册）<para>Package name (must be registered via PatchManager.RegisterSubPackages)</para></param>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <param name="token">取消令牌<para>Cancellation token</para></param>
        /// <returns>加载成功返回资源对象，失败返回 null<para>The loaded asset, or null on failure</para></returns>
        public async UniTask<T> LoadAsyncFromPackage<T>(string packageName, string path,
            CancellationToken token = default) where T : Object
        {
            var pkg = ResolvePackage(packageName);
            if (pkg != null) return await LoadAsyncInternal<T>(pkg, path, token);
            Error($"Package not found: {packageName ?? "default"}");
            return null;
        }

        /// <summary>
        /// 释放指定路径的资源句柄
        /// <para>Release the asset handle at the given path</para>
        /// </summary>
        /// <param name="packageName">包名，null 表示默认包<para>Package name, null for default package</para></param>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <param name="assetType">资源类型，与加载时 T 一致<para>Asset type, matching the load-time T</para></param>
        public async UniTask Release(string packageName, string path, Type assetType)
        {
            await UniTask.CompletedTask;
            var key = new HandleKey(NormalizePackageName(packageName), path, assetType);
            if (_assetHandles == null || !_assetHandles.TryGetValue(key, out var handle)) return;

            handle.Release();
            _assetHandles.Remove(key);
            Log($"Released: {packageName ?? "default"}:{path}");
        }

        /// <summary>
        /// 释放所有已缓存的资源句柄
        /// <para>Release all cached asset handles</para>
        /// </summary>
        public async UniTask ReleaseAll()
        {
            await UniTask.CompletedTask;
            foreach (var kvp in _assetHandles)
            {
                kvp.Value.Release();
            }

            _assetHandles.Clear();
            Log("All handles released.");
        }

        /// <summary>
        /// 清理默认包的未使用资源
        /// <para>Unload unused assets from the default package</para>
        /// </summary>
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
        /// </summary>
        /// <param name="packageName">包名<para>Package name</para></param>
        public async UniTask CleanupUnusedAssetsFromPackage(string packageName)
        {
            var pkg = PatchManager.Instance.GetPackage(packageName);
            if (pkg != null)
                await pkg.UnloadUnusedAssetsAsync().ToUniTask();
            Log($"Unused assets cleaned up from package: {packageName}");
        }

        /// <summary>
        /// 清理所有已注册包的未使用资源
        /// <para>Unload unused assets from all registered sub-packages</para>
        /// </summary>
        public async UniTask CleanupAllPackages()
        {
            var registeredConfigs = PatchManager.Instance.GetRegisteredConfigs();
            if (registeredConfigs == null) return;

            foreach (var cfg in registeredConfigs)
            {
                var pkg = PatchManager.Instance.GetPackage(cfg.PackageName);
                if (pkg == null) continue;
                await pkg.UnloadUnusedAssetsAsync().ToUniTask();
            }

            Log("All packages unused assets cleaned up.");
        }

        #region 私有函数

        /// <summary>
        /// 获取默认资源包 —— 路由优先级：第一个核心包 → 第一个注册包 → 单包 _package → 已创建的唯一包 → 返回 null
        /// <para>Resolve the default resource package — priority: first essential package → first registered package → single package → the only created package → null</para>
        /// </summary>
        private ResourcePackage GetDefaultPackage()
        {
            var registered = PatchManager.Instance.GetRegisteredConfigs();
            if (registered is { Count: > 0 })
            {
                foreach (var cfg in registered)
                {
                    if (!cfg.IsEssential) continue;
                    return PatchManager.Instance.GetPackage(cfg.PackageName);
                }

                return PatchManager.Instance.GetPackage(registered[0].PackageName);
            }

            var pkg = PatchManager.Instance.GetPackage(DefaultPackageKey)
                      ?? YooAssets.TryGetPackage(DefaultPackageKey);
            if (pkg != null)
                return pkg;

            var all = YooAssets.GetAllPackages();
            if (all.Count == 1)
                return all[0];

            //  不再兜底新建：Launcher 配置的默认包名可能不叫 DefaultPackage，贸然
            //  CreatePackage + SetDefaultPackage 会新建一个未初始化的包把默认包顶掉。
            //  此处返回 null，由调用方按“包不存在”处理（Load 返回 null / Error 日志）
            Error($"Default package not found. " +
                  "Initialize YooAsset / PatchManager before loading resources.");

            return null;
        }

        /// <summary>
        /// 从指定 ResourcePackage 同步加载资源（命中缓存则直接返回）
        /// <para>Synchronously load an asset from a specific ResourcePackage (returns cached handle if available)</para>
        /// </summary>
        private T LoadInternal<T>(ResourcePackage pkg, string path) where T : Object
        {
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

        /// <summary>
        /// 从指定 ResourcePackage 异步加载资源（命中缓存则直接返回）
        /// <para>Asynchronously load an asset from a specific ResourcePackage (returns cached handle if available)</para>
        /// </summary>
        private async UniTask<T> LoadAsyncInternal<T>(ResourcePackage pkg, string path,
            CancellationToken token) where T : Object
        {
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

        private void Log(string msg)
        {
            if (OpenDebug) D.Log($"[ YooAssetsSystem ] {msg}");
        }

        private static void Error(string msg) => D.Error($"[ YooAssetsSystem ] {msg}");

        #endregion
    }
}