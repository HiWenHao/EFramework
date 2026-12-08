/*
 * ================================================
 * Describe:        This script is used to run the AOT boot kernel.
 * Author:          Alvin8412
 * CreationTime:    2026-11-14 15:58:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 13:49:16
 * ScriptVersion:   0.6
 * ================================================
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using HybridCLR;
using UnityEngine;
using YooAsset;

namespace EasyFramework.Launcher
{
    /// <summary>
    /// AOT 启动内核：YooAsset 初始化 → 版本检查 → 更新清单 → 下载 → 补 AOT 元数据 → 加载热更程序集 → 调热更入口。
    /// <para>AOT boot kernel. Order matters: AOT metadata must be loaded before the hot update assemblies.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Launcher : MonoBehaviour
    {
        // 日志前缀，统一为 [ Launcher ] / Log prefix, consistently [ Launcher ]
        private const string LogTag = "[ Launcher ]";

        #region 辅助类型

        // 协程方法不能带 out 参数，用一个小载体把失败原因带回主流程
        // Small carrier to return failure details from a coroutine method that cannot take out parameters
        private sealed class StepResult
        {
            // 是否失败 / Whether the step failed
            public bool Failed;
            // 失败原因码 / Failure reason code
            public LauncherErrorCode Code;
            // 失败描述 / Failure description
            public string Error;
        }

        #endregion

        #region 字段

        // 启动配置（Inspector 显式引用）/ Launcher config (explicit Inspector reference)
        [HeaderPro("★ 配置 ★", "★ Config ★", HeaderProType.Title)] [SerializeField]
        private LauncherConfig _config;

        [HeaderPro("", "", HeaderProType.Separator), Space]
        [HeaderPro("以 < ILauncher > 开头的接口注入（可选）",
            "Interface injection starting with < ILauncher > (optional)", HeaderProType.Title)]
        // 展示界面状态的 ILauncherView 引用（MonoBehaviour 承载）/ ILauncherView reference (backed by a MonoBehaviour)
        [HeaderPro("展示界面状态的 < ILauncherView >",
            "The < ILauncherView > that displays the interface status")]
        [SerializeField]
        private MonoBehaviour _viewRef;

        // 架构启动前的 ILauncherHook 引用 / ILauncherHook reference, invoked before the architecture starts
        [HeaderPro("架构启动前的 < ILauncherHook >",
            "Before the architecture is activated, < ILauncherHook >")]
        [SerializeField]
        private MonoBehaviour _hookRef;

        // 进入热更前的 ILauncherEnterConfirm 引用 / ILauncherEnterConfirm reference, invoked before entering hotfix
        [HeaderPro("进入热更前的 < ILauncherEnterConfirm >",
            "Before enter the hotfix logic conduction, < ILauncherEnterConfirm >")]
        [SerializeField]
        private MonoBehaviour _enterConfirmRef;

        [HeaderPro("", "", HeaderProType.Separator), Space]
        [HeaderPro("启动后的设置", "Settings after startup", HeaderProType.Title)]
        // 是否在 Start 时立即运行 / Whether to start the pipeline automatically in Start
        [HeaderPro("立刻运行，也可以通过调用 Run() 运行", "Run immediately, can also by calling the Run()")]
        [SerializeField]
        private bool _runOnStart = true;

        // 加载后是否跨场景常驻 / Whether the launcher survives scene loads
        [HeaderPro("加载后跨场景常驻", "Keep alive across scenes")] [SerializeField]
        private bool _dontDestroyOnLoad = true;

        // 未配置时的默认最大重试次数 / Default max retry count when not configured
        private const int DefaultMaxRetryCount = 3;

        // 未配置时的默认重试退避秒数 / Default retry backoff in seconds when not configured
        private const float DefaultRetryDelaySeconds = 2f;

        // 进度按 10Hz 广播：界面每帧拼字符串的代价远大于肉眼可见差异
        // Broadcast progress at 10Hz; per-frame string building in the view costs far more than the visual difference
        private const float ProgressIntervalSeconds = 0.1f;

        // 重试耗尽时给界面的空回调，避免界面拿到 null 后空引用
        // No-op retry callback given to the view when retries are exhausted, avoiding a null reference
        private static readonly Action NoopRetry = () => { };

        // 解析后的界面实现 / Resolved view implementation
        private ILauncherView _view;
        // 解析后的项目钩子实现 / Resolved project boot hook
        private ILauncherHook _hook;
        // 解析后的进入确认实现 / Resolved pre-entry confirmation hook
        private ILauncherEnterConfirm _enterConfirm;
        // 当前 YooAsset 资源包 / Active YooAsset resource package
        private ResourcePackage _package;
        // 管线是否运行中 / Whether the boot pipeline is running
        private bool _running;

        // 失败时管线仍在异步收尾，避免 _running 提前复位后与在途阶段并发跑起第二条管线
        // The pipeline is still winding down on failure; resetting _running early could start a concurrent second pipeline
        private bool _autoRetryRequested;

        // 已用重试次数 / Number of retries consumed
        private int _retryCount;

        // 退避等待是否已排上；UniTask 没有 Coroutine 句柄，用标记位防止重复排程
        // Whether a retry delay is scheduled; UniTask has no coroutine handle, so a flag prevents double scheduling
        private bool _retryScheduled;

        // 随 GameObject 销毁自动取消，异步流程不会在已销毁的对象上继续跑
        // Cancelled on GameObject destruction so async flows stop running on a destroyed object
        private CancellationToken _destroyToken;
        // 管线启动的实时时间戳（用于诊断耗时）/ Realtime timestamp at pipeline start, used for diagnostics
        private float _startTime;

        // 当前状态由状态机托管 / Current state, managed by the state machine
        private readonly StateMachine _fsm = new StateMachine(nameof(Launcher));

        // 已加载的热更程序集 / Loaded hot update assemblies
        private readonly List<Assembly> _hotfixAssemblies = new List<Assembly>();

        // Assembly.Load(byte[]) 每次都会创建新程序集；重试时重复加载同名 dll 会产生第二份类型身份
        // Assembly.Load(byte[]) creates a new assembly each time; reloading the same dll on retry yields duplicate type identities
        private readonly HashSet<string> _loadedAssemblyNames = new HashSet<string>();

        // 已成功补充过 AOT 元数据的程序集名（TextAsset.name）：
        // HybridCLR 二次 LoadMetadataForAOTAssembly 返回非 OK，重试时跳过已加载项防止误报失败。
        // 进程级集合、跨管线重开不清空：differential 元数据一旦 Load 不可撤销，与 _loadedAssemblyNames
        // 同生命周期；注意返回 OK 仅代表本次调用成功，与 AOT 程序集镜像版本漂移时的实际生效无必然保证
        // Names of assemblies whose AOT metadata was supplemented (TextAsset.name). HybridCLR rejects a second
        // LoadMetadataForAOTAssembly, so retries skip loaded items. Process-scoped and never cleared across pipeline
        // restarts: loaded differential metadata cannot be undone. An OK result only means this call succeeded.
        private readonly HashSet<string> _aotMetadataLoadedNames = new HashSet<string>();

        #endregion

        #region Unity 生命周期

        private void Reset()
        {
            name = "GameLauncher";
        }

        private void Awake()
        {
            ConfigureStateMachine();
            _view = ResolveRef<ILauncherView>(_viewRef, nameof(_viewRef));
            _hook = ResolveRef<ILauncherHook>(_hookRef, nameof(_hookRef));
            _enterConfirm = ResolveRef<ILauncherEnterConfirm>(_enterConfirmRef, nameof(_enterConfirmRef));
            _destroyToken = this.GetCancellationTokenOnDestroy();

            if (_view == null)
                Warn("未找到 ILauncherView 实现，启动过程将没有界面反馈。",
                    "No ILauncherView found; the boot sequence will have no UI feedback.");

            if (_dontDestroyOnLoad && transform.parent == null)
                DontDestroyOnLoad(gameObject);
        }

        // 注册启动阶段与合法转移，FSM 只记录阶段，不承载业务逻辑
        // Register boot stages and legal transitions; the FSM tracks stages only, no business logic
        private void ConfigureStateMachine()
        {
            foreach (LauncherState state in Enum.GetValues(typeof(LauncherState)))
                _fsm.Register((int)state, state.ToString());

            _fsm.Allow((int)LauncherState.Idle, (int)LauncherState.Booting);
            _fsm.Allow((int)LauncherState.Booting, (int)LauncherState.Initializing);
            _fsm.Allow((int)LauncherState.Initializing, (int)LauncherState.CheckingVersion);
            _fsm.Allow((int)LauncherState.CheckingVersion, (int)LauncherState.Downloading);
            _fsm.Allow((int)LauncherState.Downloading, (int)LauncherState.LoadingMetadata);
            _fsm.Allow((int)LauncherState.LoadingMetadata, (int)LauncherState.LoadingHotfix);
            _fsm.Allow((int)LauncherState.LoadingHotfix, (int)LauncherState.WaitingForConfirm);
            _fsm.Allow((int)LauncherState.LoadingHotfix, (int)LauncherState.Invoking);
            _fsm.Allow((int)LauncherState.WaitingForConfirm, (int)LauncherState.Invoking);
            _fsm.Allow((int)LauncherState.Invoking, (int)LauncherState.Completed);

            foreach (LauncherState state in Enum.GetValues(typeof(LauncherState)))
            {
                if (state != LauncherState.Failed)
                    _fsm.Allow((int)state, (int)LauncherState.Failed);
            }

            _fsm.Allow((int)LauncherState.Failed, (int)LauncherState.Retrying);
            _fsm.Allow((int)LauncherState.Failed, (int)LauncherState.Booting);
            _fsm.Allow((int)LauncherState.Retrying, (int)LauncherState.Idle);
            _fsm.SetInitial((int)LauncherState.Idle);
        }

        private void Start()
        {
            if (_runOnStart)
                Run();
        }

        #endregion

        #region 对外接口

        /// <summary>
        /// 启动。重复调用会被忽略
        /// <para>Start the pipeline. Repeated calls are ignored.</para>
        /// </summary>
        [ContextMenu("Run Launcher")]
        public void Run()
        {
            // 退避等待期间 _running 已是 false，不拦 _retryScheduled 会并发跑起第二条管线
            if (_running || _retryScheduled || _fsm.Current == (int)LauncherState.Completed)
                return;

            RunPipelineAsync(_destroyToken).Forget();
        }

        /// <summary>
        /// 运行时注入配置（供代码动态 AddComponent 使用）
        /// <para>Injects the config at runtime, for launchers created via AddComponent.</para>
        /// </summary>
        public void Configure(LauncherConfig config)
        {
            if (_running)
            {
                Warn("启动流程运行中，忽略 Configure（配置只可在启动前注入）。",
                    "Boot is running; Configure ignored (inject config before boot only).");
                return;
            }

            if (config != null)
                _config = config;
        }

        /// <summary>
        /// 失败后按退避重试，次数受 <see cref="LauncherConfig.MaxRetryCount"/> 限制
        /// <para>Retry after a failure with backoff, bounded by <see cref="LauncherConfig.MaxRetryCount"/>.</para>
        /// </summary>
        public void Retry()
        {
            if (_running || _fsm.Current == (int)LauncherState.Completed || _retryScheduled)
                return;

            int max = _config != null && _config.MaxRetryCount > 0
                ? _config.MaxRetryCount
                : DefaultMaxRetryCount;

            if (_retryCount >= max)
            {
                string message = L($"重试次数已用尽（{_retryCount}/{max}）",
                    $"Retry attempts exhausted ({_retryCount}/{max})");
                D.Error($"{LogTag} {L("启动失败", "Boot failed")} [{LauncherErrorCode.RetryExhausted}] {message}");
                SetState(LauncherState.Failed);
                BroadcastError(LauncherErrorCode.RetryExhausted, NoopRetry);
                return;
            }

            _retryCount++;
            float delay = _config != null && _config.RetryDelaySeconds > 0f
                ? _config.RetryDelaySeconds
                : DefaultRetryDelaySeconds;

            SetState(LauncherState.Retrying);
            _retryScheduled = true;
            RetryAfterDelayAsync(delay, _destroyToken).Forget();
        }

        #endregion

        #region 重试实现

        // 退避只作用于重试，首次启动不等待；用 realtime 避免 timeScale 为 0 时卡死
        // Backoff applies only to retries, not the first launch; realtime avoids stalling when timeScale is 0
        private async UniTask RetryAfterDelayAsync(float delay, CancellationToken token)
        {
            if (delay > 0f)
            {
                bool canceled = await UniTask.Delay(TimeSpan.FromSeconds(delay), DelayType.Realtime,
                    cancellationToken: token).SuppressCancellationThrow();

                if (canceled)
                {
                    _retryScheduled = false;
                    return;
                }
            }

            _retryScheduled = false;
            SetState(LauncherState.Idle);
            Run();
        }

        #endregion

        #region 主流程

        // 管线外壳：统一异常 / 取消 / 收口复位，再委托给分阶段实现
        // Pipeline shell: centralizes exception/cancellation handling and state reset, then delegates to staged work
        private async UniTask RunPipelineAsync(CancellationToken token)
        {
            _running = true;
            try
            {
                await RunPipelineInternalAsync(token);
            }
            catch (OperationCanceledException)
            {
                // GameObject 已销毁：静默收场，不再触碰已失效的 view
            }
            catch (Exception e)
            {
                // 协程时代这里会被 Unity 吞掉（表现为流程静默中断）；UniTask 下必须自己收口
                D.Exception(e);
                Fail(LauncherErrorCode.Unexpected, L($"启动流程异常：{e.Message}", $"Unexpected boot error: {e.Message}"));
            }
            finally
            {
                // 正常结束、失败、异常、取消都必须复位，否则 Retry()/Run() 会永久失效
                _running = false;

                // 管线已真正收口（所有在途阶段完成/取消），此刻排程自动重试不会与第二阶段并发
                if (_autoRetryRequested)
                {
                    _autoRetryRequested = false;
                    Retry();
                }
            }
        }

        // 八个阶段的主体：取消与异常一律向上抛给 RunPipelineAsync
        // The eight stages; cancellation and exceptions propagate up to RunPipelineAsync
        private async UniTask RunPipelineInternalAsync(CancellationToken token)
        {
            _startTime = Time.realtimeSinceStartup;

            if (!ValidateConfig(out string configError))
            {
                Fail(LauncherErrorCode.ConfigInvalid, configError);
                return;
            }

            #region 1. 项目钩子：隐私协议 / 渠道 SDK / 登录

            SetState(LauncherState.Booting);
            if (_hook != null)
            {
                bool finished = false;
                try
                {
                    _hook.OnBoot(() => finished = true);
                }
                catch (Exception e)
                {
                    Fail(LauncherErrorCode.HookFailed,
                        L($"ILauncherHook.OnBoot 抛出异常：{e.Message}", $"ILauncherHook.OnBoot threw: {e.Message}"));
                    return;
                }

                // 外部钩子不回调时不能永久挂起：按配置超时兜底（TimeoutSeconds<=0 表示不启用超时，保持兼容）
                float waited = 0f;
                float timeout = _config?.TimeoutSeconds ?? 0f;
                while (!finished)
                {
                    if (timeout > 0f)
                    {
                        waited += Time.unscaledDeltaTime;
                        if (waited >= timeout)
                        {
                            Fail(LauncherErrorCode.HookFailed,
                                L($"ILauncherHook.OnBoot 超时（{timeout}s），未收到完成回调",
                                  $"ILauncherHook.OnBoot timed out ({timeout}s), completion callback not received"));
                            return;
                        }
                    }
                    await UniTask.NextFrame(token);
                }
            }

            #endregion

            #region 2. 资源系统

            SetState(LauncherState.Initializing);

            if (!TryCreatePackage(out string packageError))
            {
                Fail(LauncherErrorCode.PackageInitFailed, packageError);
                return;
            }

            if (_package.InitializeStatus != EOperationStatus.Succeed)
            {
                InitializeParameters parameters;
                try
                {
                    parameters = CreateInitializeParameters();
                }
                catch (Exception e)
                {
                    Fail(LauncherErrorCode.PackageInitFailed, e.Message);
                    return;
                }

                var initOp = _package.InitializeAsync(parameters);
                await initOp.Task;
                token.ThrowIfCancellationRequested();
                if (initOp.Status != EOperationStatus.Succeed)
                {
                    Fail(LauncherErrorCode.PackageInitFailed,
                        L($"资源包初始化失败：{initOp.Error}", $"Package init failed: {initOp.Error}"));
                    return;
                }
            }

            #endregion

            #region 3. 版本 + 清单

            SetState(LauncherState.CheckingVersion);
            var versionOp = _package.RequestPackageVersionAsync(timeout: _config.TimeoutSeconds);
            await versionOp.Task;
            token.ThrowIfCancellationRequested();
            if (versionOp.Status != EOperationStatus.Succeed)
            {
                Fail(LauncherErrorCode.VersionRequestFailed,
                    L($"获取资源版本失败：{versionOp.Error}", $"Failed to request package version: {versionOp.Error}"));
                return;
            }

            var manifestOp = _package.UpdatePackageManifestAsync(versionOp.PackageVersion, _config.TimeoutSeconds);
            await manifestOp.Task;
            token.ThrowIfCancellationRequested();
            if (manifestOp.Status != EOperationStatus.Succeed)
            {
                Fail(LauncherErrorCode.ManifestUpdateFailed,
                    L($"更新资源清单失败：{manifestOp.Error}", $"Failed to update manifest: {manifestOp.Error}"));
                return;
            }

            #endregion

            #region 4. 下载

            SetState(LauncherState.Downloading);
            ReportProgress(0, 0, 0, 0);
            var downloader = _package.CreateResourceDownloader(_config.DownloadingMaxNumber, _config.FailedTryAgain);
            if (downloader.TotalDownloadCount > 0)
            {
                downloader.BeginDownload();
                float nextReport = 0f;
                while (!downloader.IsDone)
                {
                    // 节流：下载可能跑几分钟，每帧广播会让界面每帧拼一次字符串（数十 KB/s 的 GC）
                    if (Time.unscaledTime >= nextReport)
                    {
                        ReportProgress(downloader.CurrentDownloadCount, downloader.TotalDownloadCount,
                            downloader.CurrentDownloadBytes, downloader.TotalDownloadBytes);
                        nextReport = Time.unscaledTime + ProgressIntervalSeconds;
                    }

                    await UniTask.NextFrame(token);
                }

                ReportProgress(downloader.CurrentDownloadCount, downloader.TotalDownloadCount,
                    downloader.CurrentDownloadBytes, downloader.TotalDownloadBytes);

                if (downloader.Status != EOperationStatus.Succeed)
                {
                    Fail(LauncherErrorCode.DownloadFailed,
                        L($"资源下载失败：{downloader.Error}", $"Resource download failed: {downloader.Error}"));
                    return;
                }
            }

            #endregion

            #region 5. AOT 补充元数据（必须在热更程序集之前）

            SetState(LauncherState.LoadingMetadata);
            if (!TryLoadAotMetadata(out string metadataError))
            {
                Fail(LauncherErrorCode.MetadataLoadFailed, metadataError);
                return;
            }

            #endregion

            #region 6. 热更程序集（按配置顺序，即拓扑序）

            SetState(LauncherState.LoadingHotfix);
            var entries = _config.HotfixDlls;

            // 完整性清单必须在任何 Assembly.Load 之前就位；缺失/损坏一律失败，不静默放行
            Dictionary<string, HotfixDllHashEntry> expectedHashes = null;
            if (entries != null && RequiresHotfixIntegrityCheck(entries))
            {
                var (manifest, manifestError) = await LoadHotfixManifestAsync(token);
                if (manifest == null)
                {
                    Fail(LauncherErrorCode.HotfixIntegrityFailed, manifestError);
                    return;
                }

                if (!TryBuildHashLookup(manifest, out expectedHashes, out string lookupError))
                {
                    Fail(LauncherErrorCode.HotfixIntegrityFailed, lookupError);
                    return;
                }
            }

            if (entries != null)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    if (entry is not { Enabled: true })
                        continue;

                    string entryName = string.IsNullOrEmpty(entry.Name) ? $"#{i}" : entry.Name;
                    string assemblyName = ResolveAssemblyName(entry, entryName);

                    if (assemblyName != null && _loadedAssemblyNames.Contains(assemblyName))
                        continue;

#if UNITY_EDITOR
                    // 编辑器模拟模式：热更 asmdef 本来就跟着工程编译进 ScriptAssemblies，
                    // 再从 bytes 加载一份会分裂出第二套类型身份（热更代码里 as/强转即 InvalidCastException）
                    if (_config.PlayMode == EPlayMode.EditorSimulateMode && assemblyName != null)
                    {
                        var compiled = FindLoadedAssembly(assemblyName);
                        if (compiled != null)
                        {
                            _hotfixAssemblies.Add(compiled);
                            _loadedAssemblyNames.Add(compiled.GetName().Name);
                            _loadedAssemblyNames.Add(assemblyName);
                            continue;
                        }

                        // 编辑器里没有同名编译产物（例如只随包发布的外部业务 dll）→ 退回 bytes 加载
                    }
#endif

                    byte[] dllBytes = null;

                    // 与构建期生成清单时使用同一个地址口径；清单里也记录该地址，加载时逐条比对
                    string entryLocation = HotfixDllLocation.Resolve(entry);

                    if (!string.IsNullOrEmpty(entryLocation))
                    {
                        var handle = _package.LoadAssetAsync(entryLocation, typeof(TextAsset));
                        EOperationStatus status;
                        string lastError;
                        try
                        {
                            // 直接 await Provider 的 Task（完成即续，零帧延迟）；句柄失效时它返回 null，用轮询兜底
                            if (handle.Task is { } loadTask)
                                await loadTask;
                            else
                                await UniTask.WaitUntil(() => handle.IsDone, cancellationToken: token);

                            token.ThrowIfCancellationRequested();

                            status = handle.Status;
                            lastError = handle.LastError;
                            if (status == EOperationStatus.Succeed)
                            {
                                var textAsset = handle.GetAssetObject<TextAsset>();
                                dllBytes = textAsset != null ? textAsset.bytes : null;
                            }
                        }
                        finally
                        {
                            handle.Release();
                        }

                        if (status != EOperationStatus.Succeed)
                        {
                            Fail(LauncherErrorCode.AssemblyLoadFailed,
                                L($"热更程序集加载失败：{entryName}（{lastError}）",
                                    $"Hotfix assembly load failed: {entryName} ({lastError})"));
                            return;
                        }
                    }
                    else if (entry.FallbackAsset != null)
                    {
                        dllBytes = entry.FallbackAsset.bytes;
                    }

                    if (dllBytes == null || dllBytes.Length == 0)
                    {
                        Fail(LauncherErrorCode.AssemblyLoadFailed,
                            L($"热更程序集内容为空：{entryName}", $"Hotfix assembly is empty: {entryName}"));
                        return;
                    }

                    // 比对构建期下发的 SHA-256：不一致说明下载损坏 / 误替换 / 回源错文件，拒绝 Load
                    if (expectedHashes != null
                        && !VerifyHotfixAssemblyHash(assemblyName ?? entryName, entryLocation, expectedHashes,
                            dllBytes, out string integrityError))
                    {
                        Fail(LauncherErrorCode.HotfixIntegrityFailed, integrityError);
                        return;
                    }

                    try
                    {
                        var assembly = Assembly.Load(dllBytes);
                        _hotfixAssemblies.Add(assembly);
                        _loadedAssemblyNames.Add(assembly.GetName().Name);
                        if (assemblyName != null)
                            _loadedAssemblyNames.Add(assemblyName);
                    }
                    catch (Exception e)
                    {
                        Fail(LauncherErrorCode.AssemblyLoadFailed,
                            L($"热更程序集加载异常：{entryName} -> {e.Message}",
                                $"Hotfix assembly load threw: {entryName} -> {e.Message}"));
                        return;
                    }
                }
            }

            if (_hotfixAssemblies.Count == 0 && entries is { Length: > 0 })
            {
                Fail(LauncherErrorCode.AssemblyLoadFailed,
                    L("没有任何热更程序集被加载，请检查配置",
                        "No hotfix assembly was loaded; check the configuration"));
                return;
            }

            #endregion

            #region 6.5 进入游戏前确认（可选）

            if (_enterConfirm != null)
            {
                SetState(LauncherState.WaitingForConfirm);
                bool confirmed = false;
                try
                {
                    _enterConfirm.OnReadyToEnter(() => confirmed = true);
                }
                catch (Exception e)
                {
                    Fail(LauncherErrorCode.ConfirmFailed,
                        L($"ILauncherEnterConfirm.OnReadyToEnter 抛出异常：{e.Message}",
                            $"ILauncherEnterConfirm.OnReadyToEnter threw: {e.Message}"));
                    return;
                }

                // 与第 1 步 OnBoot 同一套轮询模式，并同样带超时兜底：
                // 用户永不点击确认或渠道 SDK 卡住时，Launcher 常驻不销毁、token 不会取消，无超时会永久停在等待态。
                float waited = 0f;
                float timeout = _config?.TimeoutSeconds ?? 0f;
                while (!confirmed)
                {
                    if (timeout > 0f)
                    {
                        waited += Time.unscaledDeltaTime;
                        if (waited >= timeout)
                        {
                            Fail(LauncherErrorCode.ConfirmFailed,
                                L($"ILauncherEnterConfirm 超时（{timeout}s），未收到进入确认",
                                  $"ILauncherEnterConfirm timed out ({timeout}s), no enter confirmation received"));
                            return;
                        }
                    }
                    await UniTask.NextFrame(token);
                }
            }

            #endregion

            #region 7. 调热更入口

            SetState(LauncherState.Invoking);
            var entryResult = new StepResult();
            await InvokeEntryStepAsync(entryResult);
            token.ThrowIfCancellationRequested();
            if (entryResult.Failed)
            {
                Fail(entryResult.Code, entryResult.Error);
                return;
            }

            #endregion

            #region 8. 完成

            SetState(LauncherState.Completed);

            #endregion
        }

        #endregion

        #region 步骤实现

        // 校验启动配置的必填项与联机地址 / Validate required launcher config fields and the host-mode URL
        private bool ValidateConfig(out string error)
        {
            error = null;

            if (_config == null)
            {
                error = L("LauncherConfig 未指定", "LauncherConfig not assigned");
                return false;
            }

            if (string.IsNullOrWhiteSpace(_config.PackageName))
            {
                error = L("PackageName 为空", "PackageName is empty");
                return false;
            }

            if (string.IsNullOrWhiteSpace(_config.EntryType))
            {
                error = L("EntryType 为空（需要热更入口类型的全名）",
                    "EntryType is empty (full type name of the hotfix entry required)");
                return false;
            }

            if (string.IsNullOrWhiteSpace(_config.EntryMethod))
            {
                error = L("EntryMethod 为空", "EntryMethod is empty");
                return false;
            }

            string innerUrl = EFC.Projects != null && EFC.Projects.ResourcesArea != null
                ? EFC.Projects.ResourcesArea.InnerUrl
                : string.Empty;

            if (_config.PlayMode != EPlayMode.HostPlayMode ||
                !string.IsNullOrWhiteSpace(innerUrl))
                return true;

            error = L("HostPlayMode 需要资源地址：请在 ProjectConfig.ResourcesArea 里填内网地址" +
                      "（该配置随包常驻 AOT，EFC 会在 AfterAssembliesLoaded 阶段加载它）",
                "HostPlayMode needs a resource address: set the intranet URL in ProjectConfig.ResourcesArea " +
                "(the config stays in AOT and is loaded by EFC at AfterAssembliesLoaded)");
            return false;
        }

        // 创建或复用 YooAsset 资源包 / Create or reuse the YooAsset resource package
        private bool TryCreatePackage(out string error)
        {
            error = null;

            if (!YooAssets.Initialized)
            {
                try
                {
                    YooAssets.Initialize();
                }
                catch (Exception e)
                {
                    error = L($"YooAssets 初始化失败：{e.Message}", $"YooAssets init failed: {e.Message}");
                    return false;
                }
            }

            _package = YooAssets.TryGetPackage(_config.PackageName);
            if (_package != null)
                return true;

            _package = YooAssets.CreatePackage(_config.PackageName);
            if (_package == null)
            {
                error = L($"创建资源包失败：{_config.PackageName}", $"Failed to create package: {_config.PackageName}");
                return false;
            }

            YooAssets.SetDefaultPackage(_package);
            return true;
        }

        // 按运行模式创建 YooAsset 初始化参数 / Build YooAsset init parameters for the current play mode
        private InitializeParameters CreateInitializeParameters()
        {
            switch (_config.PlayMode)
            {
#if UNITY_EDITOR
                case EPlayMode.EditorSimulateMode:
                {
                    var buildResult = EditorSimulateModeHelper.SimulateBuild(_config.PackageName);
                    return new EditorSimulateModeParameters
                    {
                        EditorFileSystemParameters =
                            FileSystemParameters.CreateDefaultEditorFileSystemParameters(buildResult
                                .PackageRootDirectory)
                    };
                }
#endif
                case EPlayMode.OfflinePlayMode:
                    return new OfflinePlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters()
                    };

                case EPlayMode.HostPlayMode:
                    string mainUrl = EFC.Projects != null && EFC.Projects.ResourcesArea != null
                        ? EFC.Projects.ResourcesArea.InnerUrl : string.Empty;
                    string standbyUrl = EFC.Projects != null && EFC.Projects.ResourcesArea != null
                        ? EFC.Projects.ResourcesArea.StandbyUrl : string.Empty;
                    return new HostPlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                        CacheFileSystemParameters = FileSystemParameters.CreateDefaultCacheFileSystemParameters(
                            new LauncherRemoteServices(mainUrl, standbyUrl))
                    };

                case EPlayMode.WebPlayMode:
                    return new WebPlayModeParameters
                    {
                        WebServerFileSystemParameters =
                            FileSystemParameters.CreateDefaultWebServerFileSystemParameters()
                    };

                case EPlayMode.CustomPlayMode:
                default:
                    throw new NotSupportedException(
                        L($"当前构建不支持运行模式 {_config.PlayMode}，请检查 LauncherConfig",
                            $"Play mode {_config.PlayMode} is not supported in this build; check LauncherConfig"));
            }
        }

        // 清单优先走热更资源（与服务端一同下发）；仅有随包兜底时用兜底。
        // 配了 Location 却加载失败不会回落兜底：那会把“远端清单缺失”静默降级成通过。
        // Load the integrity manifest from hot update resources first, then the bundled fallback.
        // A configured Location that fails does NOT fall back: that would silently pass a missing remote manifest.
        private async UniTask<(HotfixDllManifest manifest, string error)> LoadHotfixManifestAsync(
            CancellationToken token)
        {
            string json;

            if (!string.IsNullOrWhiteSpace(_config.HotfixManifestLocation))
            {
                var handle = _package.LoadAssetAsync(_config.HotfixManifestLocation, typeof(TextAsset));
                EOperationStatus status;
                string lastError;
                TextAsset asset = null;

                try
                {
                    if (handle.Task is { } loadTask)
                        await loadTask;
                    else
                        await UniTask.WaitUntil(() => handle.IsDone, cancellationToken: token);

                    token.ThrowIfCancellationRequested();

                    status = handle.Status;
                    lastError = handle.LastError;
                    if (status == EOperationStatus.Succeed)
                        asset = handle.GetAssetObject<TextAsset>();
                }
                finally
                {
                    handle.Release();
                }

                if (status != EOperationStatus.Succeed || asset == null)
                {
                    return (null, L(
                        $"热更 DLL 完整性清单加载失败：{_config.HotfixManifestLocation}（{lastError}）。" +
                        "清单缺失时拒绝加载热更程序集。",
                        $"Failed to load the hotfix DLL integrity manifest: {_config.HotfixManifestLocation} ({lastError}). " +
                        "Hotfix assemblies are not loaded without a manifest."));
                }

                json = asset.text;
            }
            else if (_config.HotfixManifestFallback != null)
            {
                json = _config.HotfixManifestFallback.text;
            }
            else
            {
                return (null, L(
                    "未配置热更 DLL 完整性清单（HotfixManifestLocation / HotfixManifestFallback 均为空），" +
                    "拒绝加载热更程序集。请执行 EF.Launcher/🧾 Generate Hotfix Dll Manifest。",
                    "No hotfix DLL integrity manifest is configured (HotfixManifestLocation / HotfixManifestFallback are both empty); " +
                    "hotfix assemblies are not loaded. Run EF.Launcher/🧾 Generate Hotfix Dll Manifest."));
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return (null, L("热更 DLL 完整性清单内容为空，拒绝加载热更程序集。",
                    "The hotfix DLL integrity manifest is empty; hotfix assemblies are not loaded."));
            }

            HotfixDllManifest manifest;
            try
            {
                manifest = JsonUtility.FromJson<HotfixDllManifest>(json);
            }
            catch (Exception e)
            {
                return (null, L($"热更 DLL 完整性清单无法解析：{e.Message}",
                    $"Failed to parse the hotfix DLL integrity manifest: {e.Message}"));
            }

            if (manifest == null || manifest.assemblies == null || manifest.assemblies.Length == 0)
            {
                return (null, L("热更 DLL 完整性清单为空或格式不正确，拒绝加载热更程序集。",
                    "The hotfix DLL integrity manifest is empty or malformed; hotfix assemblies are not loaded."));
            }

            if (manifest.version != HotfixDllManifest.CurrentVersion)
            {
                return (null, L(
                    $"热更 DLL 完整性清单版本不支持：{manifest.version}（期望 {HotfixDllManifest.CurrentVersion}）。",
                    $"Unsupported hotfix DLL integrity manifest version: {manifest.version} " +
                    $"(expected {HotfixDllManifest.CurrentVersion})."));
            }

            return (manifest, null);
        }

        // 清单条目 → 大小写不敏感的程序集名 → 条目（地址 + SHA-256）；重复名但内容冲突视为清单损坏
        // Build a case-insensitive assembly-name → entry map; duplicate names with conflicting data mean a corrupt manifest
        private static bool TryBuildHashLookup(HotfixDllManifest manifest,
            out Dictionary<string, HotfixDllHashEntry> lookup, out string error)
        {
            lookup = new Dictionary<string, HotfixDllHashEntry>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < manifest.assemblies.Length; i++)
            {
                var item = manifest.assemblies[i];
                if (item == null || string.IsNullOrWhiteSpace(item.name) || string.IsNullOrWhiteSpace(item.sha256))
                {
                    lookup = null;
                    error = L($"热更 DLL 完整性清单第 {i + 1} 项缺少 name / sha256，拒绝加载。",
                        $"Hotfix DLL integrity manifest entry #{i + 1} is missing name / sha256; refusing to load.");
                    return false;
                }

                string name = NormalizeAssemblyName(item.name);
                string hash = item.sha256.Trim();
                string location = item.location ?? string.Empty;
                if (name.Length == 0 || hash.Length != 64 || !IsHex(hash))
                {
                    lookup = null;
                    error = L($"热更 DLL 完整性清单第 {i + 1} 项格式不正确（name='{item.name}', sha256='{item.sha256}'）。",
                        $"Hotfix DLL integrity manifest entry #{i + 1} is malformed " +
                        $"(name='{item.name}', sha256='{item.sha256}').");
                    return false;
                }

                if (lookup.TryGetValue(name, out var existing))
                {
                    if (!string.Equals(existing.sha256, hash, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(existing.location, location, StringComparison.Ordinal))
                    {
                        lookup = null;
                        error = L($"热更 DLL 完整性清单里「{name}」出现冲突的地址或 SHA-256，拒绝加载。",
                            $"Hotfix DLL integrity manifest contains conflicting location or SHA-256 for '{name}'; refusing to load.");
                        return false;
                    }

                    continue;
                }

                lookup[name] = new HotfixDllHashEntry
                {
                    name = name,
                    location = location,
                    sha256 = hash.ToLowerInvariant(),
                };
            }

            error = null;
            return true;
        }

        // 校验热更程序集的 SHA-256 与清单一致，且地址匹配 / Verify the hotfix assembly SHA-256 and location against the manifest
        private static bool VerifyHotfixAssemblyHash(string assemblyName, string actualLocation,
            Dictionary<string, HotfixDllHashEntry> expectedEntries, byte[] dllBytes, out string error)
        {
            string key = NormalizeAssemblyName(assemblyName);
            if (!expectedEntries.TryGetValue(key, out var expected))
            {
                error = L(
                    $"热更 DLL 完整性清单缺少程序集「{assemblyName}」，拒绝加载" +
                    $"（实际地址='{actualLocation}'）。",
                    $"The hotfix DLL integrity manifest has no entry for assembly '{assemblyName}'; refusing to load " +
                    $"(actual location='{actualLocation}').");
                return false;
            }

            // 哈希必须属于“本次实际加载的地址”：防止清单按旧 Location 生成后，换地址仍拿旧哈希比对
            if (!string.Equals(expected.location ?? string.Empty, actualLocation ?? string.Empty,
                    StringComparison.Ordinal))
            {
                error = L(
                    $"热更程序集地址与完整性清单不一致：{assemblyName}，" +
                    $"清单条目地址='{expected.location}'，实际地址='{actualLocation}'，已拒绝加载。",
                    $"Hotfix assembly location does not match the integrity manifest: {assemblyName}, " +
                    $"manifest location='{expected.location}', actual location='{actualLocation}'; load refused.");
                return false;
            }

            string actual = ComputeSha256(dllBytes);
            if (!string.Equals(expected.sha256, actual, StringComparison.OrdinalIgnoreCase))
            {
                error = L(
                    $"热更程序集完整性校验失败：{assemblyName}（地址='{actualLocation}'），" +
                    $"期望 SHA-256={expected.sha256}，实际={actual}，已拒绝加载。",
                    $"Hotfix assembly integrity check failed: {assemblyName} (location='{actualLocation}'), " +
                    $"expected SHA-256={expected.sha256}, actual={actual}; load refused.");
                return false;
            }

            error = null;
            return true;
        }

        // 计算字节数组的小写十六进制 SHA-256 / Compute the lowercase hex SHA-256 of a byte array
        private static string ComputeSha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // 判断字符串是否全为十六进制字符 / Whether a string consists solely of hex characters
        private static bool IsHex(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                    return false;
            }

            return true;
        }

        // 编辑器模拟模式下，能直接拿到同名编译产物的条目不会走 bytes 加载，也就不需要清单
        // In editor simulate mode, entries using an already-compiled assembly skip bytes loading, so no integrity check
        private bool RequiresHotfixIntegrityCheck(HotUpdateDllEntry[] entries)
        {
            foreach (var entry in entries)
            {
                if (entry is not { Enabled: true })
                    continue;

                string assemblyName = ResolveAssemblyName(entry, null);
#if UNITY_EDITOR
                if (_config.PlayMode == EPlayMode.EditorSimulateMode
                    && !string.IsNullOrEmpty(assemblyName)
                    && FindLoadedAssembly(assemblyName) != null)
                {
                    continue;
                }
#endif

                return true;
            }

            return false;
        }

        // 补充 HybridCLR AOT 元数据，跳过已加载项；引用丢失视为配置错误
        // Supplement HybridCLR AOT metadata, skipping already-loaded items; lost references are config errors
        private bool TryLoadAotMetadata(out string error)
        {
            error = null;

            var assets = _config.AotMetadataDlls;
            if (assets == null || assets.Length == 0)
                return true;

            int missing = 0;
            int loaded = 0;

            foreach (var asset in assets)
            {
                if (asset == null)
                {
                    missing++;
                    continue;
                }

                // HybridCLR 对同一程序集二次 LoadMetadataForAOTAssembly 会返回非 OK：
                // 失败发生在元数据加载之后时（如热更 DLL 校验失败），后续每次重试都会被这里卡死。
                // 已补充过的程序集跳过，重试只补缺失的部分。
                if (_aotMetadataLoadedNames.Contains(asset.name))
                {
                    loaded++;
                    continue;
                }

                var code = RuntimeApi.LoadMetadataForAOTAssembly(asset.bytes, HomologousImageMode.SuperSet);
                if (code != LoadImageErrorCode.OK)
                {
                    error = L($"补充元数据失败：{asset.name}（{code}）",
                        $"Failed to load AOT metadata: {asset.name} ({code})");
                    return false;
                }

                _aotMetadataLoadedNames.Add(asset.name);
                loaded++;
            }

            if (missing <= 0) return true;

            // 配置了却引用丢失 = 配置错误。静默跳过会让「补元数据从未生效」变成隐形故障，
            // 后续只在热更代码踩到 AOT 泛型时以难以定位的方式崩掉。
            error = L($"AOT 元数据配置了 {assets.Length} 项，其中 {missing} 项引用丢失（常见于 .dll.bytes 重新导入后 .meta guid 变化）。" +
                      $"成功补充 {loaded} 项。请在 LauncherConfig 里重新绑定，或清空 AotMetadataDlls 以显式跳过。",
                $"AOT metadata has {assets.Length} entries, {missing} with a lost reference " +
                $"(often after .dll.bytes re-import changes the .meta guid). {loaded} loaded. " +
                "Rebind them in LauncherConfig, or clear AotMetadataDlls to skip explicitly.");
            return false;
        }

        // 反射调用热更入口。入口返回 IEnumerator / Task 时等它跑完再标 Completed，
        // 否则异步初始化的热更层（例如 OpenView().Forget()）会在启动界面还没退场时就被判为“已完成”。
        // Invoke the hotfix entry via reflection. IEnumerator / Task returns are awaited before marking Completed,
        // so async hotfix init is not treated as finished while the boot screen is still visible.
        private async UniTask InvokeEntryStepAsync(StepResult result)
        {
            Type type = FindType(_config.EntryType);
            if (type == null)
            {
                MarkFailed(result, LauncherErrorCode.EntryNotFound,
                    L($"找不到热更入口类型：{_config.EntryType}（需要命名空间全名，且对应程序集已加载）",
                        $"Hotfix entry type not found: {_config.EntryType} (needs a full namespace-qualified name, and its assembly loaded)"));
                return;
            }

            // 显式指定 Type.EmptyTypes：不指定时同名重载会抛 AmbiguousMatchException，
            // 被下面的 catch 吞成“调用失败”，真实原因（有重载）反而丢失
            var method = type.GetMethod(
                _config.EntryMethod,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                Type.EmptyTypes,
                null);

            if (method == null)
            {
                MarkFailed(result, LauncherErrorCode.EntryNotFound,
                    L($"找不到无参入口方法：{_config.EntryType}.{_config.EntryMethod}()，必须是无参 static 方法",
                        $"Parameterless entry method not found: {_config.EntryType}.{_config.EntryMethod}() (must be a parameterless static method)"));
                return;
            }

            object returned;
            try
            {
                returned = method.Invoke(null, null);
            }
            catch (TargetInvocationException e)
            {
                MarkFailed(result, LauncherErrorCode.EntryThrew,
                    L($"热更入口抛出异常：{e.InnerException ?? e}", $"Hotfix entry threw: {e.InnerException ?? e}"));
                return;
            }
            catch (Exception e)
            {
                MarkFailed(result, LauncherErrorCode.EntryThrew,
                    L($"热更入口调用失败：{e.Message}", $"Failed to invoke hotfix entry: {e.Message}"));
                return;
            }

            if (returned is IEnumerator routine)
            {
                // 交给 Unity 跑（保留 WaitForSeconds 等自定义 yield 的语义）；对象销毁时协程自然停止
                await routine.ToUniTask(this);
                return;
            }

            if (returned is Task task)
            {
                try
                {
                    await task;
                }
                catch (OperationCanceledException)
                {
                    MarkFailed(result, LauncherErrorCode.EntryThrew,
                        L("热更入口异步任务被取消", "Hotfix entry async task was canceled"));
                }
                catch (Exception e)
                {
                    MarkFailed(result, LauncherErrorCode.EntryThrew,
                        L($"热更入口异步任务失败：{e.Message}", $"Hotfix entry async task failed: {e.Message}"));
                }

                return;
            }

            if (returned != null)
            {
                // 启动器是 AOT 程序集，拿不到 UniTask 类型；只能提示，不能替它等
                Warn($"热更入口返回 {returned.GetType().Name}，启动器不会等待该类型。" +
                     "需要「初始化完成后再标启动完成」请返回 IEnumerator 或 Task。",
                    $"Hotfix entry returned {returned.GetType().Name}; the launcher will not await it. " +
                    "Return IEnumerator or Task to defer the Completed state until initialization finishes.");
            }
        }

        // 把失败信息写入载体，供异步步骤带回主流程 / Write failure details into the carrier for the async step
        private static void MarkFailed(StepResult result, LauncherErrorCode code, string message)
        {
            result.Failed = true;
            result.Code = code;
            result.Error = message;
        }

#if UNITY_EDITOR
        // 编辑器模拟模式按程序集名在当前域里找已编译版本
        // In editor simulate mode, find the already-compiled assembly by name in the current domain
        private static Assembly FindLoadedAssembly(string assemblyName)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var assembly in assemblies)
            {
                if (string.Equals(assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase))
                    return assembly;
            }

            return null;
        }
#endif

        // 在已加载热更程序集与当前域中查找类型 / Find a type in loaded hotfix assemblies and the current domain
        private Type FindType(string fullName)
        {
            foreach (var assembly in _hotfixAssemblies)
            {
                var type = assembly.GetType(fullName, false);
                if (type != null)
                    return type;
            }

            // 编辑器模拟模式：热更程序集本来就随工程编译，直接在当前域里找
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var assembly in assemblies)
            {
                var type = assembly.GetType(fullName, false);
                if (type != null)
                    return type;
            }

            return null;
        }

        // 条目 → 程序集名，用于跨次运行去重（解析口径与编辑器里的拓扑排序工具一致）
        // Resolve an entry to its assembly name for cross-run dedup (same rule as the editor topological-sort tool)
        private static string ResolveAssemblyName(HotUpdateDllEntry entry, string fallback)
        {
            string raw = string.IsNullOrWhiteSpace(entry.Name) ? entry.Location : entry.Name;
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;

            return NormalizeAssemblyName(raw);
        }

        // 去掉路径与 .dll / .bytes 后缀，得到用于哈希清单匹配的程序集名
        // Strip path and .dll / .bytes suffixes to get the assembly name used for manifest matching
        private static string NormalizeAssemblyName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            raw = raw.Trim();

            int slash = raw.LastIndexOfAny(new[] { '/', '\\' });
            if (slash >= 0 && slash + 1 < raw.Length)
                raw = raw[(slash + 1)..];

            if (raw.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase))
                raw = raw[..^6];
            if (raw.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                raw = raw[..^4];

            return raw.Trim();
        }

        #endregion

        #region 状态与反馈

        // Launcher 是通用包，不把展示文案下发给界面；
        // 订阅方按 state 自行解析本地化文本，换包不换文案。
        // Generic package: display text is not pushed to the view; subscribers resolve localized text by state.
        private void SetState(LauncherState state)
        {
            int id = (int)state;
            // 同状态不重复转移，避免 FSM 告警刷屏；界面仍收到通知
            if (_fsm.Current != id)
                _fsm.Transition(id);

            if (_view == null)
                return;

            try
            {
                _view.OnStateChanged(state);
            }
            catch (Exception e)
            {
                D.Exception(e);
            }
        }

        // 上报下载进度给界面（视图异常不影响启动流程）/ Report download progress to the view (view errors do not affect boot)
        private void ReportProgress(long currentCount, long totalCount, long currentBytes, long totalBytes)
        {
            if (_view == null)
                return;

            try
            {
                _view.OnProgress(currentCount, totalCount, currentBytes, totalBytes);
            }
            catch (Exception e)
            {
                D.Exception(e);
            }
        }

        // 记录失败、切换状态、诊断并广播错误码，必要时排程自动重试
        // Log the failure, switch state, diagnose, broadcast the error code, and schedule auto-retry if needed
        private void Fail(LauncherErrorCode code, string message)
        {
            D.Error($"{LogTag} {L("启动失败", "Boot failed")} [{code}] {message}");
            // 状态必须走 SetState：直接赋属性会让界面收不到 Failed，独立加载屏会停在上一阶段
            SetState(LauncherState.Failed);
            Diagnose();

            // 下发安全重试委托：界面在 OnError 里同步调用时 _running 仍为 true，
            // Retry 会直接 return 被静默吞掉；SafeRetry 被拦时记入请求，管线收口后自动执行
            BroadcastError(code, SafeRetry);

            // 自动重试不能在此时直接调 Retry()：其一 _running 仍为 true 会被拦下；
            // 其二管线尚未收口。先记下请求，待 finally 复位 _running 后再统一排程。
            if (_config != null && _config.AutoRetryOnFailure)
                _autoRetryRequested = true;
        }

        // 安全重试：管线仍在收尾时被 Retry 拦下则记入请求队列（复用自动重试通道），
        // RunPipelineAsync 的 finally 复位 _running 后会统一排程，界面的同步重试不再被静默忽略
        // Safe retry: when Retry is blocked during pipeline teardown, queue the request via the auto-retry channel;
        // RunPipelineAsync's finally schedules it after resetting _running, so a synchronous UI retry is never silently dropped
        private void SafeRetry()
        {
            if (_running)
            {
                _autoRetryRequested = true;
                return;
            }

            Retry();
        }

        // 错误码只下发给 ILauncherView，界面抛异常不影响启动流程。
        // 诊断详情只在 D.Error 里输出，不下发给界面（界面按 code 自行解析展示文案）。
        // Only the error code is sent to the view; view exceptions do not affect boot.
        // Diagnostic details go to D.Error only (the view resolves display text from the code).
        private void BroadcastError(LauncherErrorCode code, Action retry)
        {
            if (_view == null)
                return;

            try
            {
                _view.OnError(code, retry);
            }
            catch (Exception e)
            {
                D.Exception(e);
            }
        }

        // 失败现场一次打全，避免靠猜：版本、状态、已加载程序集、重试次数、耗时、Core 是否就绪
        // Log the full failure context at once: version, state, loaded assemblies, retries, elapsed, Core readiness
        private void Diagnose()
        {
            float elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - _startTime);
            D.Log($"{LogTag} {L("诊断", "Diagnose")} | {L("版本", "Version")}={Application.version} " +
                  $"{L("状态", "State")}={_fsm.CurrentName} " +
                  $"{L("已加载热更程序集", "Hotfix assemblies")}={_hotfixAssemblies.Count} " +
                  $"{L("重试", "Retries")}={_retryCount} {L("耗时", "Elapsed")}={elapsed:0.0}s " +
                  $"CoreReady={EFC.Projects}");
        }

        // 按 EFC.Projects 的语言配置择一：AutoLanguage 开启时跟随系统语言（与 PreferenceManager.IsZh 同口径）。
        // 仅用于日志文案；配置缺失时不当作中文，回落英文，避免因为一句日志把启动流程炸掉。
        // Pick the log language from EFC.Projects, following the system language when AutoLanguage is on.
        // Log text only; missing config falls back to English so a log line can never break the boot flow.
        private static bool IsZh()
        {
            var language = EFC.Projects != null && !EFC.Projects.AutoLanguage
                ? EFC.Projects.DisplayLanguage
                : Application.systemLanguage;
            return language is SystemLanguage.Chinese
                or SystemLanguage.ChineseSimplified
                or SystemLanguage.ChineseTraditional;
        }

        // 中英双语文案择一输出 / Select the Chinese or English message based on the current language
        private static string L(string zh, string en) => IsZh() ? zh : en;

        // 输出带 LogTag 的双语警告 / Emit a bilingual warning prefixed with LogTag
        private void Warn(string zh, string en)
        {
            D.Warning($"{LogTag} {L(zh, en)}");
        }

        // 解析契约实现：Inspector 显式引用优先，未指定时回退到自身/子物体自动查找。
        // 接口无法被 Unity 序列化，字段用 MonoBehaviour 承载，这里转型成接口。
        // Resolve a contract implementation: explicit Inspector reference first, else auto-discover on self/children.
        // Interfaces cannot be serialized by Unity, so fields are MonoBehaviours cast to the interface here.
        private T ResolveRef<T>(MonoBehaviour explicitRef, string fieldName) where T : class
        {
            if (explicitRef != null)
            {
                if (explicitRef is T typed)
                    return typed;

                Warn($"{fieldName} 引用的组件 [{explicitRef.GetType().Name}] 未实现 {typeof(T).Name}，已忽略，改用自动查找。",
                    $"{fieldName} references component [{explicitRef.GetType().Name}] that does not implement {typeof(T).Name}; ignored, falling back to auto-discovery.");
            }

            return FindComponent<T>();
        }

        // 在自身与子物体上查找首个实现 T 的组件 / Find the first component implementing T on self or children
        private T FindComponent<T>() where T : class
        {
            var behaviours = GetComponentsInChildren<MonoBehaviour>(true);
            foreach (var mono in behaviours)
            {
                if (mono is T target)
                    return target;
            }

            return null;
        }

        #endregion
    }
}