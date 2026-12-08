/*
 * ================================================
 * Describe:      EF 核心资产管理器外观 + 工厂注册表 + 句柄化引用计数
 * Author:        Alvin8412
 * CreationTime:  2026-05-01 20:59:20
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:48:21
 * ScriptVersion: 0.5
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Object = UnityEngine.Object;

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 资源管理器外观统一入口，路由到已注册的 IAssetsSystem 实现。
    /// 每次加载返回一个 <see cref="AssetHandle{T}"/>，释放由句柄 Dispose 驱动，用户无需手动按路径释放。
    /// <para>Assets system facade that routes to the registered IAssetsSystem implementation.
    /// Each load returns an <see cref="AssetHandle{T}"/>; release is driven by handle disposal.</para>
    /// </summary>
    [Manager(Order = 99600)]
    public class AssetsManager : MonoSingleton<AssetsManager>, ISingleton
    {
        #region 常量 Constants

        // 调试日志默认开关
        // Default switch for debug logging
        private const bool DefaultOpenDebug = false;

        // 日志前缀
        // Log prefix
        private const string LogTag = "[ AssetsManager ] ";

        // 默认包的键名（用于复合键）
        // Key name of the default package (used in composite keys)
        private const string DefaultPackageKey = "DefaultPackage";

        #endregion

        #region 属性 Properties

        /// <summary>
        /// 当前使用的资源管理器类型
        /// <para>Type of the currently active asset system</para>
        /// </summary>
        public AssetsSystemType CurrentSystemType { get; private set; }

        /// <summary>
        /// 是否输出调试日志
        /// <para>Whether to output debug logs</para>
        /// </summary>
        public bool OpenDebug { get; private set; }

        #endregion

        #region 字段 Fields

        // 切换实现的信号量，串行化并发切换
        // Semaphore for implementation switches, serializing concurrent switches
        private readonly SemaphoreSlim _switchLock = new SemaphoreSlim(1, 1);

        // 引用计数锁，保护 _refCounts 的读写
        // Ref-count lock guarding reads/writes of _refCounts
        private readonly object _refGate = new object();

        // 是否已成功初始化过某个实现
        // Whether an implementation has been successfully initialized
        private bool _isInitialized;

        // 正在退出标记：置位后异步切换流程会放弃提交结果，避免 Quit 后新实现又被装载
        // Quitting flag: once set, in-flight switches abandon their result so no implementation is loaded after Quit
        private volatile bool _quitting;

        // 当前生效的资源管理器实现
        // Currently active asset system implementation
        private IAssetsSystem _assetsManager;

        // 引用计数：复合键(包名+路径) → 引用次数
        // Reference counts: composite key (package + path) to count
        private Dictionary<AssetKey, int> _refCounts;

        // 资源代际：每次 ReleaseAll 递增。句柄记录创建时代际，Dispose 时若已落后则跳过计数扣减，
        // 避免旧句柄误释放 ReleaseAll 期间新加载的同 key 资源（代际隔离解决同 key 竞态）。
        // Prevents stale handles from mistakenly releasing same-key assets loaded during ReleaseAll (generation isolation resolves the same-key race)
        private int _generation;

        // 静态工厂注册表 —— 各包在启动时通过 Register<T>() 注册自己的 IAssetsSystem 工厂
        // Static factory registry: each package registers its IAssetsSystem factory via Register<T>() at startup
        private static readonly Dictionary<AssetsSystemType, Func<IAssetsSystem>> Factories = new()
        {
            [AssetsSystemType.Default] = () => new DefaultAssetsSystem()
        };

        #endregion

        #region 嵌套类型 Nested Types

        // 引用计数复合键：区分不同资源包、不同资源类型的同名路径
        // Ref-count composite key: distinguishes same-name paths across packages and asset types
        private readonly struct AssetKey : IEquatable<AssetKey>
        {
            // 资源包名 / Asset package name
            private readonly string _package;
            // 资源路径 / Asset path
            private readonly string _path;
            // 资源类型 / Asset type
            private readonly Type _type;

            public AssetKey(string package, string path, Type type)
            {
                _package = package ?? DefaultPackageKey;
                _path = path;
                _type = type;
            }

            public bool Equals(AssetKey other)
            {
                return string.Equals(_package, other._package, StringComparison.Ordinal)
                       && string.Equals(_path, other._path, StringComparison.Ordinal)
                       && _type == other._type;
            }

            public override bool Equals(object obj)
            {
                return obj is AssetKey other && Equals(other);
            }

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

        #endregion

        #region 生命周期 Lifecycle

        void ISingleton.Init()
        {
            OpenDebug = DefaultOpenDebug;
            _quitting = false;
            // 代际不在此重置：软重启可能复用同一实例，若代际回到 0，上一会话的旧句柄
            // （gen=0）会与新会话句柄同代，ReleaseInternal 的代际校验失效而误释放新资源。
            // 让代际随实例单调递增（全新实例CLR默认从0起）。
            _refCounts = new Dictionary<AssetKey, int>();
            Register<DefaultAssetsSystem>().Forget();
        }

        void ISingleton.Quit()
        {
            // 置位退出标记：让在途的 ConfirmAssetsManagerType 放弃后续提交，防止 Quit 后新实现又被装载。
            _quitting = true;
            _isInitialized = false;

            lock (_refGate)
            {
                // Quit 递增代际：软重启复用同一实例时，旧会话句柄的代际必然落后于新会话，
                // ReleaseInternal 的代际校验才能拦住旧句柄误释放新资源（ReleaseAll 也递增）。
                _generation++;
                _refCounts?.Clear();
                _refCounts = null;
            }

            // 不再用 _switchLock.Wait() 同步阻塞主线程：持锁方 ConfirmAssetsManagerType 在 await Initialize()
            // 时若需主线程续帧（可替换 IAssetsSystem 可能真异步），同步等待会造成死锁。
            // 改为 fire-and-forget 异步销毁，通过 WaitAsync 与在途切换串行化。
            DestroyCurrentAsync().Forget();
        }

        // 异步销毁当前实现：等待在途切换结束后再销毁，全程不阻塞主线程
        // Asynchronously destroys the current implementation: waits for in-flight switches, never blocks the main thread
        private async UniTask DestroyCurrentAsync()
        {
            try
            {
                await _switchLock.WaitAsync();
                try
                {
                    var manager = _assetsManager;
                    _assetsManager = null;
                    if (manager != null)
                        await manager.Destroy();
                }
                finally
                {
                    _switchLock.Release();
                }
            }
            catch (Exception e)
            {
                Error($"Failed to destroy asset system on quit: {e}");
            }
        }

        #endregion

        #region 公开方法 Public Methods

        /// <summary>
        /// 设置是否输出调试日志，并同步到当前实现
        /// <para>Set whether to output debug logs and sync to the active implementation</para>
        /// </summary>
        /// <param name="openDebug">是否开启<para>Whether to enable</para></param>
        public void SetOpenDebug(bool openDebug)
        {
            OpenDebug = openDebug;
            if (_assetsManager != null)
                _assetsManager.OpenDebug = openDebug;
        }

        /// <summary>
        /// 注册 IAssetsSystem 实现
        /// <para>Register an IAssetsSystem implementation</para>
        /// </summary>
        /// <typeparam name="T">实现类型<para>Implementation type</para></typeparam>
        /// <param name="switchTo">true 时注册后立即切换到该实现；false 时仅注册<para>Switch to it right after registering</para></param>
        /// <returns>切换成功返回 true；已是目标实现也视为成功<para>True on success or when already active</para></returns>
        public async UniTask<bool> Register<T>(bool switchTo = true) where T : IAssetsSystem, new()
        {
            try
            {
                var probe = new T();
                AssetsSystemType type = probe.SystemType;
                Factories[type] = () => new T();

                if (!switchTo)
                    return true;

                if (_isInitialized && CurrentSystemType == type && _assetsManager != null)
                    return true;

                return await ConfirmAssetsManagerType(type);
            }
            catch (Exception e)
            {
                // 异步方法内的异常必须在此捕获：调用方 .Forget() 的同步 try-catch 兜不住
                Error($"Register<{typeof(T).Name}> failed: {e}");
                return false;
            }
        }

        /// <summary>
        /// 确认 / 切换资源管理器类型
        /// <para>Confirm or switch the asset manager type</para>
        /// </summary>
        /// <param name="systemType">目标管理器类型：<see cref="AssetsSystemType"/>
        /// <para>Target asset system type: <see cref="AssetsSystemType"/></para></param>
        /// <returns>True - 成功， False - 失败;<para>True - Success, False - Failure</para></returns>
        public async UniTask<bool> ConfirmAssetsManagerType(AssetsSystemType systemType)
        {
            await _switchLock.WaitAsync();
            try
            {
                // 拿锁后先检查退出标记：Quit 已排队销毁，此时不再装载新实现
                if (_quitting)
                    return false;

                if (_isInitialized && CurrentSystemType == systemType && _assetsManager != null)
                {
                    Warning($"Already using [{CurrentSystemType}], no switch needed.");
                    return false;
                }

                if (!Factories.TryGetValue(systemType, out var factory) || factory == null)
                {
                    Error(
                        $"The {systemType} factory has not been registered. Please first call Register<T>() for registration.");
                    return false;
                }

                IAssetsSystem newManager = factory();
                if (newManager == null)
                {
                    Error($"Factory for {systemType} returned null.");
                    return false;
                }

                newManager.OpenDebug = OpenDebug;
                await newManager.Initialize();

                // await 期间可能发生 Quit：新实现已初始化但不能提交，立即销毁避免泄漏。
                // 旧实现由 DestroyCurrentAsync 负责销毁，此处不重复处理。
                if (_quitting)
                {
                    await newManager.Destroy();
                    return false;
                }

                var oldManager = _assetsManager;
                if (oldManager != null)
                {
                    Log($"Destroying old manager: {CurrentSystemType}");
                    await oldManager.Destroy();
                }

                lock (_refGate)
                {
                    // 切换实现时递增代际：旧实现的句柄延迟 Dispose 时，其代际已落后，
                    // 不会再按"新实现的规范化键"误扣新句柄的计数（否则新句柄的底层资源永不释放）。
                    _generation++;
                    _refCounts?.Clear();
                }

                _assetsManager = newManager;
                CurrentSystemType = systemType;
                _isInitialized = true;

                Log($"Initialized with [{systemType}].");
            }
            finally
            {
                _switchLock.Release();
            }

            return true;
        }

        /// <summary>
        /// 从默认包同步加载资源
        /// <para>Synchronously load an asset from the default package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <returns>加载句柄，失败返回 null<para>Load handle, or null on failure</para></returns>
        public AssetHandle<T> Load<T>(string path) where T : Object
        {
            if (!CheckInitialization())
                return null;
            var obj = _assetsManager.Load<T>(path);
            return WrapHandle(obj, null, path);
        }

        /// <summary>
        /// 从默认包异步加载资源
        /// <para>Asynchronously load an asset from the default package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <param name="token">取消令牌<para>Cancellation token</para></param>
        /// <returns>加载句柄，失败返回 null<para>Load handle, or null on failure</para></returns>
        public async UniTask<AssetHandle<T>> LoadAsync<T>(string path, CancellationToken token = default)
            where T : Object
        {
            if (!CheckInitialization())
                return null;
            var obj = await _assetsManager.LoadAsync<T>(path, token);
            return WrapHandle(obj, null, path);
        }

        /// <summary>
        /// 从指定资源包同步加载资源
        /// <para>Synchronously load an asset from a named package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <returns>加载句柄，失败返回 null<para>Load handle, or null on failure</para></returns>
        public AssetHandle<T> LoadFromPackage<T>(string packageName, string path) where T : Object
        {
            if (!CheckInitialization())
                return null;
            var obj = _assetsManager.LoadFromPackage<T>(packageName, path);
            return WrapHandle(obj, packageName, path);
        }

        /// <summary>
        /// 从指定资源包异步加载资源
        /// <para>Asynchronously load an asset from a named package</para>
        /// </summary>
        /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
        /// <param name="packageName">包名<para>Package name</para></param>
        /// <param name="path">资源路径<para>Asset path</para></param>
        /// <param name="token">取消令牌<para>Cancellation token</para></param>
        /// <returns>加载句柄，失败返回 null<para>Load handle, or null on failure</para></returns>
        public async UniTask<AssetHandle<T>> LoadAsyncFromPackage<T>(string packageName, string path,
            CancellationToken token = default) where T : Object
        {
            if (!CheckInitialization())
                return null;
            var obj = await _assetsManager.LoadAsyncFromPackage<T>(packageName, path, token);
            return WrapHandle(obj, packageName, path);
        }

        /// <summary>
        /// 释放所有已加载资源，清空引用计数（兜底用，场景切换 / 退出时调用）
        /// <para>Release all loaded assets and clear ref-counts (fallback for scene switch / exit)</para>
        /// </summary>
        public async UniTask ReleaseAll()
        {
            if (!CheckInitialization())
                return;

            // 代际隔离：ReleaseAll 对可替换实现可能真跨帧。递增代际后，旧句柄 Dispose 会因
            // 代际落后而跳过计数扣减（其资源由本次 ReleaseAll 统一释放），await 期间的新 Load
            // 使用新代际正常计数，两者互不干扰——解决了"同 key 旧句柄误释放新资源"的竞态。
            lock (_refGate)
            {
                _generation++;
                _refCounts?.Clear();
            }

            await _assetsManager.ReleaseAll();
            Log("All assets released.");
        }

        /// <summary>
        /// 主动清理未使用的资源
        /// <para>Proactively unload unused assets</para>
        /// </summary>
        public async UniTask CleanupUnusedAssets()
        {
            if (!CheckInitialization())
                return;

            await _assetsManager.CleanupUnusedAssets();
            Log("Unused assets cleaned up.");
        }

        #endregion

        #region 内部方法 Internal Methods

        // 构造引用计数键：包名经底层 NormalizePackageName 规范化后与 path、资源类型组成复合键。
        // 门面是唯一引用计数层，其键必须与底层缓存键用同一把尺子：
        //   - 底层按 (规范包名, path, 类型) 缓存（Default 归一为空串；YooAsset 归一为实际包名）
        //   - 门面用同一个规范化结果计数，保证 Load(path) 与 LoadFromPackage(默认包名, path)
        //     归一到同一键（修复 Y3 双句柄），同时不同包、不同类型的同名 path 仍是不同键。
        //      normalized to the same key (fixes the Y3 double-handle issue), while same paths in different packages or types stay distinct
        private AssetKey MakeKey(string packageName, string path, Type type)
        {
            var normalized = _assetsManager != null
                ? _assetsManager.NormalizePackageName(packageName)
                : DefaultPackageKey;
            return new AssetKey(normalized, path, type);
        }

        // 包装加载结果为句柄，成功时登记引用计数
        // Wraps a load result into a handle, registering the ref-count on success
        private AssetHandle<T> WrapHandle<T>(T obj, string packageName, string path) where T : Object
        {
            if (null == obj)
            {
                Error($"Load failed: {path}");
                return null;
            }

            var key = MakeKey(packageName, path, typeof(T));
            int generation;
            lock (_refGate)
            {
                generation = _generation;
                // 加载与 Quit 竞态：退出已摘走引用计数表时不再登记，句柄退化为不计数（其 Dispose 也会因 _quitting 安全返回）
                if (_refCounts == null)
                    return new AssetHandle<T>(this, packageName, path, obj, generation);
                _refCounts.TryGetValue(key, out var count);
                _refCounts[key] = count + 1;
            }

            Log($"Load succeeded: {packageName ?? "default"}:{path}");
            return new AssetHandle<T>(this, packageName, path, obj, generation);
        }

        // 供句柄 Dispose 调用：引用计数减一，归零时释放底层资源
        // generation 为句柄创建时的代际；落后于当前代际说明其资源已被 ReleaseAll 统一释放，跳过。
        // generation is the handle creation generation; a lagging value means its asset was already released by ReleaseAll, so skip
        internal void ReleaseInternal(string packageName, string path, Type assetType, int generation)
        {
            // 退出流程可能已把实现与引用计数表摘走：句柄在此时 Dispose 属于正常竞态，静默忽略即可
            if (_quitting || _assetsManager == null)
                return;

            // 捕获当前实现引用：异步释放期间若 ConfirmAssetsManagerType/Quit 改写了 _assetsManager，
            // 必须向持有资源的那个实现释放，而非新实现（否则释放错对象/NRE，引用计数已扣无法回滚）
            var manager = _assetsManager;

            var key = MakeKey(packageName, path, assetType);
            bool shouldRelease;
            lock (_refGate)
            {
                // 代际落后：旧句柄的资源已由 ReleaseAll 释放，此时计数可能被同 key 的新句柄复用，
                // 不可扣减，否则会误释放新加载的资源。
                if (generation != _generation)
                    return;
                if (_refCounts == null || !_refCounts.TryGetValue(key, out var count))
                    return;
                shouldRelease = count <= 1;
                if (shouldRelease)
                    _refCounts.Remove(key);
                else
                    _refCounts[key] = count - 1;
            }

            if (shouldRelease)
                ReleaseUnderlyingAsync(manager, packageName, path, assetType).Forget();
        }

        // 真正释放底层资源，隔离异常避免句柄 Dispose 抛出
        // Actually releases the underlying asset, isolating exceptions so handle Dispose never throws
        private async UniTaskVoid ReleaseUnderlyingAsync(IAssetsSystem manager, string packageName, string path, Type assetType)
        {
            try
            {
                await manager.Release(packageName, path, assetType);
                Log($"Released: {packageName ?? "default"}:{path}");
            }
            catch (Exception e)
            {
                Error($"Failed to release {path}: {e}");
            }
        }

        // 检查是否已通过 ConfirmAssetsManagerType 完成初始化
        // Checks whether initialization via ConfirmAssetsManagerType has completed
        private bool CheckInitialization()
        {
            if (_isInitialized && _assetsManager != null)
                return true;

            Error("Call ConfirmAssetsManagerType() before any asset operations.");
            return false;
        }

        // 内部日志（受 OpenDebug 控制） / Internal logging (gated by OpenDebug)
        private void Log(string msg)
        {
            if (OpenDebug) D.Log(LogTag + msg);
        }

        // 内部警告日志（受 OpenDebug 控制） / Internal warning log (gated by OpenDebug)
        private void Warning(string msg)
        {
            if (OpenDebug) D.Warning(LogTag + msg);
        }

        // 内部错误日志 / Internal error log
        private static void Error(string msg) => D.Error(LogTag + msg);

        #endregion
    }
}