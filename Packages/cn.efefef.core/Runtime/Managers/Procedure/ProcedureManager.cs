/*
 * ================================================
 * Describe:        全局流程管理器 - 串行退出、安全并发
 * Author:          Alvin5100
 * CreationTime:    2026-05-07 18:49:57
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-10 14:46:44
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EasyFramework.Procedure;
using UnityEngine;

namespace EasyFramework
{
    /// <summary>
    /// 流程系统
    /// <para>Procedure system</para>
    /// </summary>
    [Manager(Order = 99750)]
    [Dependency(typeof(PoolManager))]
    [Dependency(typeof(EventManager))]
    public sealed class ProcedureManager : MonoSingleton<ProcedureManager>, ISingleton, IUpdate
    {
        [HeaderPro("最大嵌套深度限制", "Maximum nesting depth limit")] [SerializeField]
        // 最大嵌套深度 / Maximum nesting depth
        private int maxDepth = 100;

        [HeaderPro("链式同类型重复最大次数", "Maximum number of consecutive same type repetitions")] [SerializeField]
        // 链式同类型重复上限 / Consecutive same-type repetition limit
        private int maxChainRepeat = 5;

        [HeaderPro("进入流程默认超时时间（秒）", "Default timeout time for entering the process (seconds)")] [SerializeField]
        // 进入流程默认超时秒数 / Default procedure entry timeout in seconds
        private float defaultTimeoutSeconds = 300f;

        [HeaderPro("OnLeave 超时时间（秒）", "OnLeave timeout duration (seconds)")] [SerializeField]
        private float leaveTimeoutSeconds = 30f; // 
        
        private long _nextUid = 1;          // 下一个可用的流程 Uid
        private uint _runtimeVersionSeed;   // 递增版本号
        private int _processingExit;        // 是否正在处理退出队列（防止重入） 0 = 空闲，1 = 正在处理
        private bool _isClearing;           // 是否正在清空流程栈（Switch 期间）
        private SemaphoreSlim _switchLock;  // Switch 异步互斥：防止两次并发 Switch 交错产生双根流程
        private Stack<ProcedureInstance> _instanceStack;            // 流程实例栈（栈顶为当前活动流程）
        private Dictionary<Type, Func<IProcedure>> _factories;      // 类型 -> 工厂方法
        // 待退出的流程队列（项带入队时的 Uid / RuntimeVersion 快照，出队时用于识别陈旧项）
        // Pending-exit queue (each item carries the Uid / RuntimeVersion snapshot taken at enqueue time)
        private ConcurrentQueue<PendingExit> _pendingExits;

        // 待退出队列项：实例引用 + 入队时的身份快照。引用相等无法识别"同一对象被 Reset 回池后复用"，必须靠快照判断。
        // Pending-exit queue item: instance reference plus the identity snapshot taken at enqueue time.
        // Reference equality cannot detect "the same object was reset, pooled and reused"; the snapshot can.
        private readonly struct PendingExit
        {
            public readonly ProcedureInstance Inst;
            public readonly long Uid;
            public readonly uint RuntimeVersion;

            public PendingExit(ProcedureInstance inst)
            {
                Inst = inst;
                Uid = inst.Uid;
                RuntimeVersion = inst.RuntimeVersion;
            }
        }

        /// <summary>
        /// 是否开启调试日志（流程异常提示）
        /// <para>Whether to enable debug logs (procedure error notices)</para>
        /// </summary>
        public bool OpenDebug { get; set; } = true;

        /// <summary>
        /// 是否有正在运行的流程
        /// <para>Whether any procedure is running</para>
        /// </summary>
        public bool HasRunningProcedure => _instanceStack.Count > 0;

        /// <summary>
        /// 是否已暂停流程轮询
        /// <para>Whether procedure polling is paused</para>
        /// </summary>
        public bool IsPaused { get; private set; }

        void ISingleton.Init()
        {
            _instanceStack = new Stack<ProcedureInstance>();
            _factories = new Dictionary<Type, Func<IProcedure>>();
            _pendingExits = new ConcurrentQueue<PendingExit>();
            _switchLock = new SemaphoreSlim(1, 1);

            // 4096 远超实际并发流程数（受 maxDepth 100 限制），常驻内存浪费；128 足够覆盖极端嵌套
            PoolManager.Instance.CreateObjectPool(128, () => new ProcedureContext(), x => x.Reset());
            PoolManager.Instance.CreateObjectPool(128, () => new ProcedureInstance(), x => x.Reset());
        }

        //  驱动当前活动流程并处理待退出队列
        void IUpdate.Update(float elapse, float realElapse)
        {
            var inst = GetActiveInstance();
            if (inst is { IsActive: true })
            {
                try
                {
                    inst.Procedure.OnUpdate(elapse, realElapse);
                }
                catch (Exception e)
                {
                    Error(e);
                    RequestExit(inst, ProcedureExitType.Exception, e);
                }
            }

            if (Interlocked.CompareExchange(ref _processingExit, 1, 0) != 0)
                return;

            if (!_pendingExits.IsEmpty)
                ProcessPendingExits().Forget(Exception);
            else
                Interlocked.Exchange(ref _processingExit, 0); // 无需处理，恢复标记
        }

        void ISingleton.Quit()
        {
            // 注意：此处不走 IProcedure.OnLeave —— 它是异步 UniTask，而 ISingleton.Quit 是同步接口。
            // 同步退出无法安全等待异步 OnLeave（fire-and-forget 会让 OnLeave 访问已 Reset/回池的实例，
            // 阻塞等待又有主线程死锁风险）。退出路径改为直接完成 Context 归还、CompletionSource 与 Reset。
            // 需要退出时执行自定义清理的流程，应在 OnLeaveFinally 之外另行提供同步钩子。
            _pendingExits.Clear();
            _processingExit = 0;
            _isClearing = false;

            while (_instanceStack.Count > 0)
            {
                var inst = _instanceStack.Pop();
                CancelTimeoutSafe(inst);
                try
                {
                    if (inst.Context != null)
                    {
                        inst.Context.IsDisposed = true;
                        PoolManager.Instance.ReturnToPool(inst.Context);
                        inst.Context = null;
                    }
                }
                catch (Exception e)
                {
                    Error(e);
                }

                inst.CompletionSource?.TrySetResult();
                inst.ResultSource?.TrySetResult(new ProcedureResult(false, ProcedureExitType.Cancelled));
                if (inst.State != ProcedureState.None)
                {
                    inst.Reset();
                    PoolManager.Instance.ReturnToPool(inst);
                }
            }

            _instanceStack.Clear();
            _factories.Clear();

            // _switchLock 不在此处 Dispose：Quit 是同步的，可能在途 Switch 正持有锁，
            // Dispose 会与其 Release 竞态抛异常；SemaphoreSlim 无非托管资源，随宿主 GC 回收即可。
            _nextUid = 1;
        }

        #region 公开函数

        /// <summary>
        /// 注册流程类型
        /// <para>Register procedure type (using parameterless constructor)</para>
        /// </summary>
        /// <typeparam name="T">流程类型，必须有无参构造函数<para>Procedure type, must have a parameterless constructor</para></typeparam>
        public void Register<T>() where T : IProcedure, new()
        {
            _factories[typeof(T)] = () => new T();
        }

        /// <summary>
        /// 注册流程类型
        /// <para>Register procedure type (using custom factory delegate)</para>
        /// </summary>
        /// <param name="factory">创建流程实例的工厂方法</param>
        /// <typeparam name="T">流程类型<para>Procedure type</para></typeparam>
        public void Register<T>(Func<T> factory) where T : IProcedure
        {
            _factories[typeof(T)] = () => factory();
        }

        /// <summary>
        /// 启动一个新的根流程（先同步清空当前流程栈）
        /// <para>Start a new root procedure (clear current stack synchronously first)</para>
        /// </summary>
        /// <param name="parameters">启动参数对象，流程内部用 GetParams&lt;T&gt;() 读取 <para>Startup parameter object, read by the procedure via GetParams&lt;T&gt;()</para></param>
        /// <typeparam name="T">根流程类型 <para>Root procedure type</para></typeparam>
        /// <returns>异步操作，等待根流程完全结束后返回<para>Async operation that completes after the root procedure fully exits</para></returns>
        public async UniTask Switch<T>(object parameters = null) where T : IProcedure
        {
            // 串行化整个 Switch：两个并发调用若在 await 点交错，会各自清空栈并压入根流程，产生双根。
            await _switchLock.WaitAsync();
            try
            {
                _isClearing = true;
                // 抢占退出处理权，并清空待处理队列
                Interlocked.Exchange(ref _processingExit, 1);
                while (_pendingExits.TryDequeue(out _)) { } // 清空队列
                try
                {
                    while (_instanceStack.Count > 0)
                    {
                        var top = _instanceStack.Peek();
                        await PopAndResumeInternal(top, ProcedureExitType.Cancelled);
                    }
                }
                finally
                {
                    _isClearing = false;
                    Interlocked.Exchange(ref _processingExit, 0);
                    CleanupZombiesAtTop();
                }

                bool started = await StartProcedureInternal(typeof(T), parameters, 0, false, null);
                if (!started)
                    Error($"Switch to {typeof(T).Name} failed: procedure not registered or depth/chains limit exceeded. Stack is now empty.");
            }
            finally
            {
                _switchLock.Release();
            }
        }

        /// <summary>
        /// 暂停流程轮询（不影响直接调用流程生命周期方法）
        /// <para>Pause procedure polling without affecting direct lifecycle calls</para>
        /// </summary>
        public void Pause() => IsPaused = true;

        /// <summary>
        /// 恢复流程轮询
        /// <para>Resume procedure polling</para>
        /// </summary>
        public void Resume() => IsPaused = false;

        #endregion

        #region 内部函数

        /// <summary>
        /// 供 ProcedureContext 调用，启动子流程并等待其完全退出
        /// <para>Called by ProcedureContext to start a sub-procedure and wait for its full exit</para>
        /// </summary>
        /// <param name="parentCtx">父流程上下文</param>
        /// <param name="parameters">启动参数对象 <para>Startup parameter object</para></param>
        /// <typeparam name="T">子流程类型<para>Sub-procedure type</para></typeparam>
        /// <returns>异步操作，等待子流程完全退出<para>Async operation that waits for the sub-procedure to fully exit</para></returns>
        internal async UniTask StartSubProcedureAndWait<T>(ProcedureContext parentCtx, object parameters) where T : IProcedure
        {
            await StartSubProcedureAndWaitWithResult<T>(parentCtx, parameters);
        }

        // 带返回值版本
        // Variant that returns a result
        internal async UniTask<ProcedureResult> StartSubProcedureAndWaitWithResult<T>(ProcedureContext parentCtx, object parameters) where T : IProcedure
        {
            var parentInst = FindInstance(parentCtx.Uid);
            if (parentInst is not { ExitState: 0 })
            {
                Error("Parent procedure not found or already exited.");
                return new ProcedureResult(false, ProcedureExitType.Cancelled);
            }

            if (parentInst.State != ProcedureState.Active && parentInst.State != ProcedureState.Entering)
            {
                Error("Parent procedure is not active.");
                return new ProcedureResult(false, ProcedureExitType.Cancelled);
            }

            SuspendInstance(parentInst);

            var resultSource = new UniTaskCompletionSource<ProcedureResult>();
            bool started = await StartProcedureInternal(typeof(T), parameters, parentCtx.Uid, true, resultSource);

            // 子流程未启动（前置校验失败）时必须先恢复父流程，否则父流程永久 Suspended。
            // started=true 时父流程由子流程退出路径恢复，此处不得提前恢复。
            if (!started && parentInst.State == ProcedureState.Suspended)
            {
                parentInst.State = ProcedureState.Active;
                EventManager.Instance.Publish(new ProcedureResumeEvent(parentInst.Uid, parentInst.ProcedureType, parentInst.Depth));
            }

            // 启动成功 await 子流程结果；启动失败时 StartProcedureInternal 已 TrySetResult 写入真实错误码
            if (started || resultSource.Task.Status.IsCompleted())
                return await resultSource.Task;

            return new ProcedureResult(false, ProcedureExitType.NotRegistered);
        }

        /// <summary>
        /// 结束当前流程（主动退出），由上下文调用
        /// <para>End current procedure (voluntary exit), called by context</para>
        /// </summary>
        /// <param name="ctx">当前流程上下文</param>
        /// <returns>异步操作，返回是否成功退出<para>Async operation returning whether exit succeeded</para></returns>
        internal async UniTask<bool> EndProcedureInternal(ProcedureContext ctx)
        {
            var inst = GetActiveInstance();
            if (inst == null || inst.Uid != ctx.Uid)
            {
                Error("EndProcedure mismatch: not the active instance.");
                return false;
            }

            try { inst.LifecycleCts?.Cancel(); } catch { /* ignore */ }

            RequestExit(inst, ProcedureExitType.Completed);
            var completion = inst.CompletionSource;
            if (completion != null)
                await completion.Task;
            return true;
        }

        /// <summary>
        /// 根据 Uid 获取内部实例（供上下文检查释放状态）
        /// <para>Get internal instance by Uid (for context disposal check)</para>
        /// </summary>
        /// <param name="uid">实例 Uid</param>
        /// <returns>流程实例，可能为 null<para>Procedure instance, possibly null</para></returns>
        internal ProcedureInstance GetInstanceByUidInternal(long uid)
        {
            return FindInstance(uid);
        }

        #endregion

        #region 私有函数

        // 启动流程内部逻辑
        // Internal procedure-start logic
        private async UniTask<bool> StartProcedureInternal(
            Type targetType,
            object parameters,
            long parentUid,
            bool waitForExit,
            UniTaskCompletionSource<ProcedureResult> resultSource)
        {
            // 前置校验（深度、链式重复、注册检查）保持原样...
            int newDepth = parentUid == 0 ? 1 : (FindInstance(parentUid)?.Depth + 1 ?? 1);
            if (newDepth > maxDepth)
            {
                Error($"MaxDepth reached: {targetType.Name}");
                resultSource?.TrySetResult(new ProcedureResult(false, ProcedureExitType.DepthExceeded));
                return false;
            }

            if (parentUid != 0 && WouldExceedChainLimit(targetType, parentUid))
            {
                Error("Chain limit exceeded");
                resultSource?.TrySetResult(new ProcedureResult(false, ProcedureExitType.ChainRepeated));
                return false;
            }

            if (!_factories.TryGetValue(targetType, out var factory))
            {
                Error($"Unregistered Procedure: {targetType}");
                resultSource?.TrySetResult(new ProcedureResult(false, ProcedureExitType.NotRegistered));
                return false;
            }

            // 资源与状态
            bool pushed = false;
            long uid = 0;
            uint runtimeVersion = 0;
            ProcedureInstance inst = null;
            ProcedureContext ctx = null;

            try
            {
                // ------ 阶段1：创建与入栈（任何异常都视为未启动，需清理并返回 false）------
                inst = PoolManager.Instance.GetFromPool<ProcedureInstance>();
                inst.Uid = _nextUid++;
                inst.ParentUid = parentUid;
                inst.Depth = newDepth;
                inst.ProcedureType = targetType;
                inst.Procedure = factory(); // 可能异常
                inst.State = ProcedureState.Entering;
                inst.CompletionSource = new UniTaskCompletionSource();
                inst.ResultSource = resultSource;

                ctx = PoolManager.Instance.GetFromPool<ProcedureContext>();
                ctx.Uid = inst.Uid;
                ctx.ParentUid = parentUid;
                ctx.Depth = newDepth;
                inst.RuntimeVersion = ++_runtimeVersionSeed;
                ctx.RuntimeVersion = inst.RuntimeVersion;
                ctx.Params = parameters;
                inst.Context = ctx;

                inst.LifecycleCts = new CancellationTokenSource();
                inst.EnterTimeoutCts = new CancellationTokenSource();

                // 正式入栈
                _instanceStack.Push(inst);
                pushed = true;
                uid = inst.Uid;
                runtimeVersion = inst.RuntimeVersion;

                // ------ 阶段2：进入异步逻辑（已入栈，异常通过退出流程处理）------
                EventManager.Instance.Publish(new ProcedureEnterEvent(inst.Uid, parentUid, targetType, newDepth));

                TimeoutAsync(inst.Uid, inst.RuntimeVersion, inst.EnterTimeoutCts.Token).Forget(Exception);

                await inst.Procedure.OnEnter(ctx, inst.LifecycleCts.Token);

                //  await 期间实例可能已被退出回收并复用（ExitState 置位、Uid 归零或被新流程占用），
                //  陈旧续体不得再把复用对象置为 Active / 取消其超时
                if (IsStaleInstance(inst, uid, runtimeVersion))
                    return true;

                if (inst.ExitState == 0 && inst.State == ProcedureState.Entering)
                {
                    inst.State = ProcedureState.Active;
                    CancelTimeoutSafe(inst);
                    EventManager.Instance.Publish(new ProcedureActivateEvent(inst.Uid, targetType, newDepth));
                }
            }
            catch (OperationCanceledException e)
            {
                // 未入栈就取消（极端边缘情况），清理资源
                if (!pushed)
                {
                    CleanupResources(inst, ctx);
                    return false;
                }

                //  实例在 await 期间被回收复用：退出路径已接管，不得对复用后的对象发起退出
                if (IsStaleInstance(inst, uid, runtimeVersion))
                    return true;

                // 已入栈的取消：可能是超时或 LifecycleCts 取消，走正常退出流程
                var reason = inst.EnterTimeoutCts?.IsCancellationRequested == true
                    ? ProcedureExitType.Timeout
                    : ProcedureExitType.Cancelled;
                RequestExit(inst, reason, e);
                if (inst.CompletionSource != null)
                    await inst.CompletionSource.Task;
                return true;
            }
            catch (Exception e)
            {
                Error(e);
                // 未入栈异常（factory() / 池分配等），安全清理并通知调用方启动失败
                if (!pushed)
                {
                    CleanupResources(inst, ctx);
                    return false;
                }

                //  实例在 await 期间被回收复用：退出路径已接管，不得对复用后的对象发起退出
                if (IsStaleInstance(inst, uid, runtimeVersion))
                    return true;

                // 已入栈后异常（包含 OnEnter 异常），触发退出流程
                RequestExit(inst, ProcedureExitType.Exception, e);
                if (inst.CompletionSource != null)
                    await inst.CompletionSource.Task;
                return true; // 已入栈，退出流程会接管后续
            }

            // 等待子流程完全退出（如果调用方需要）
            if (waitForExit)
            {
                var completion = inst.CompletionSource;
                if (completion != null)
                    await completion.Task;
            }

            return true;
        }

        //  实例是否为陈旧引用：await 期间实例可能已被 Reset 回池并复用（Uid 归零或被新流程占用）。
        //  RuntimeVersion 为二次防线，防未来重置逻辑变更后 Uid 判断失效
        //  RuntimeVersion is a second line of defense in case Uid checks fail after future reset-logic changes
        private static bool IsStaleInstance(ProcedureInstance inst, long uid, uint runtimeVersion)
        {
            return inst == null || inst.Uid != uid || inst.RuntimeVersion != runtimeVersion;
        }

        // 辅助清理方法
        // Helper cleanup method
        private void CleanupResources(ProcedureInstance inst, ProcedureContext ctx)
        {
            if (ctx != null)
            {
                ctx.IsDisposed = true;
                PoolManager.Instance.ReturnToPool(ctx);
            }

            if (inst == null) return;
            inst.Reset();
            PoolManager.Instance.ReturnToPool(inst);
        }

        // 挂起指定实例（暂停更新）
        // Suspends an instance (pauses updates)
        private void SuspendInstance(ProcedureInstance inst)
        {
            if (inst.State != ProcedureState.Active && inst.State != ProcedureState.Entering)
                return;

            inst.State = ProcedureState.Suspended;
            CancelTimeoutSafe(inst);
            EventManager.Instance.Publish(new ProcedureSuspendEvent(inst.Uid, inst.ProcedureType, inst.Depth));
        }

        // 请求退出指定实例（加入待退出队列）
        // Requests exit of an instance (enqueues it for exit)
        private void RequestExit(ProcedureInstance inst, ProcedureExitType reason = ProcedureExitType.Completed, Exception exception = null)
        {
            if (inst == null) return;
            // Switch 正在清空全栈，期间入队没有意义：这些实例马上会被 Pop / Reset / 回池，残留的队列项会在对象被复用后被误消费（栈顶校验是引用相等，挡不住复用）。
            // While Switch is draining the whole stack, enqueueing is pointless: those instances are about to be
            // popped / reset / pooled, and a leftover item would be consumed after the object is reused
            // (the stack-top check is reference equality and cannot detect reuse).
            if (_isClearing) return;
            if (inst.ExitState != 0) return;
            if (Interlocked.Exchange(ref inst.ExitQueued, 1) == 1) return;

            var top = GetActiveInstance();
            if (inst != top)
            {
                Error($"Attempt to exit non-top procedure Uid={inst.Uid}, Type={inst.ProcedureType?.Name}. Request ignored.");
                Interlocked.Exchange(ref inst.ExitQueued, 0);
                return;
            }

            inst.ExitReason = reason;
            inst.ExitException = exception;

            try { inst.LifecycleCts?.Cancel(); } catch { /* ignore */ }

            _pendingExits.Enqueue(new PendingExit(inst));

            if (Interlocked.CompareExchange(ref _processingExit, 1, 0) == 0)
                ProcessPendingExits().Forget(Exception);
        }

        // 处理待退出队列
        // Processes the pending-exit queue
        private async UniTask ProcessPendingExits()
        {
            // _processingExit 已在调用前设置为 1
            try
            {
                while (_pendingExits.TryDequeue(out var pending))
                {
                    var inst = pending.Inst;
                    if (inst == null) continue;
                    // 出队时校验身份快照：await 期间实例可能已被 Switch / Quit 清栈并 Reset 回池，
                    // 复用后栈顶的引用相等校验会误通过，必须在这里丢弃陈旧项（降为 Warning，避免日志噪音）。
                    // Validate the snapshot on dequeue: while awaiting, the instance may have been reset / pooled
                    // by Switch or Quit, and after reuse the reference-equality stack check would wrongly pass.
                    // Drop stale items here (Warning instead of Error to avoid log noise).
                    if (IsStaleInstance(inst, pending.Uid, pending.RuntimeVersion))
                    {
                        D.Warning($"[ ProcedureSystem ] Dropping stale pending exit Uid={pending.Uid}, Type={inst.ProcedureType?.Name}.");
                        continue;
                    }

                    try
                    {
                        await PopAndResumeInternal(inst);
                    }
                    catch (Exception e)
                    {
                        Error(e);
                    }
                    // 循环继续，无需中断，因为可能有新入队的元素
                }
            }
            finally
            {
                Interlocked.Exchange(ref _processingExit, 0);

                // 处理期间又有新请求入队？立即再启动一次，避免依赖下一帧 Update
                if (!_pendingExits.IsEmpty && Interlocked.CompareExchange(ref _processingExit, 1, 0) == 0)
                    ProcessPendingExits().Forget(Exception);
            }
        }

        // 执行退出并清理实例（幂等，可处理已退出实例的回收）
        // Executes exit and recycles the instance (idempotent; handles already-exited instances)
        private async UniTask PopAndResumeInternal(ProcedureInstance inst, ProcedureExitType defaultReason = ProcedureExitType.Completed)
        {
            if (inst == null) return;

            // 栈顶校验（仅允许栈顶退出）
            if (_instanceStack.Count == 0 || _instanceStack.Peek() != inst)
            {
                Error($"FATAL: Attempt to exit non-top instance Uid={inst.Uid}, Type={inst.ProcedureType?.Name}. Exit denied.");
                return; // 拒绝，防止破坏栈结构
            }

            // 先将实例从栈中移除，再执行异步 OnLeave，避免清理僵尸实例时发生竞态
            _instanceStack.Pop();
            if (Interlocked.Exchange(ref inst.ExitState, 1) == 0)
            {
                inst.State = ProcedureState.Exiting;
                // 如果调用者指定了非 Completed 的原因（例如 Switch 时传入 Cancelled），应覆盖默认值
                if (defaultReason != ProcedureExitType.Completed)
                    inst.ExitReason = defaultReason;

                CancelTimeoutSafe(inst);
                EventManager.Instance.Publish(new ProcedureExitEvent(inst.Uid, inst.ProcedureType, inst.Depth));

                try
                {
                    inst.LifecycleCts?.Cancel();

                    using var leaveCts = new CancellationTokenSource();
                    leaveCts.CancelAfterSlim(TimeSpan.FromSeconds(leaveTimeoutSeconds));
                    try
                    {
                        // 使用 leaveCts.Token，让 OnLeave 能响应超时取消
                        await inst.Procedure.OnLeave(leaveCts.Token);
                    }
                    catch (OperationCanceledException) when (leaveCts.IsCancellationRequested)
                    {
                        Error($"OnLeave timeout for procedure UID={inst.Uid}, Type={inst.ProcedureType?.Name}. Force exiting.");
                    }
                    catch (OperationCanceledException)
                    {
                        // 正常取消（LifecycleCts 触发），无需额外处理
                    }
                }
                catch (Exception e)
                {
                    Error(e);
                }
                finally
                {
                    try { inst.LifecycleCts?.Dispose(); } catch { /* Ignore */ }
                    try { inst.EnterTimeoutCts?.Dispose(); } catch { /* Ignore */ }
                    inst.LifecycleCts = null;
                    inst.EnterTimeoutCts = null;
                }
            }

            // 实例已从栈中移除，下面进行资源回收和父流程恢复
            inst.CompletionSource?.TrySetResult();
            var result = new ProcedureResult(
                inst.ExitReason == ProcedureExitType.Completed,
                inst.ExitReason,
                inst.ExitException);
            inst.ResultSource?.TrySetResult(result);

            if (inst.Context != null)
            {
                inst.Context.IsDisposed = true;
                PoolManager.Instance.ReturnToPool(inst.Context);
                inst.Context = null;
            }

            if (inst.State != ProcedureState.None)
            {
                inst.Reset();
                PoolManager.Instance.ReturnToPool(inst);
            }

            if (!_isClearing && _instanceStack.Count > 0)
            {
                CleanupZombiesAtTop();
                if (_instanceStack.Count > 0)
                {
                    var parent = _instanceStack.Peek();
                    if (parent.ExitState == 0 && parent.State == ProcedureState.Suspended)
                    {
                        parent.State = ProcedureState.Active;
                        EventManager.Instance.Publish(new ProcedureResumeEvent(parent.Uid, parent.ProcedureType, parent.Depth));
                    }
                }
            }
        }

        // 清理栈顶已退出的僵尸实例
        // Cleans up exited zombie instances at the top of the stack
        private void CleanupZombiesAtTop()
        {
            while (_instanceStack.Count > 0)
            {
                var top = _instanceStack.Peek();
                if (top.IsExited)
                {
                    _instanceStack.Pop();
                    top.Reset();
                    PoolManager.Instance.ReturnToPool(top);
                }
                else
                {
                    break;
                }
            }
        }

        // 超时监控
        // Timeout monitor
        private async UniTask TimeoutAsync(long uid, uint version, CancellationToken token)
        {
            try
            {
                // 超时按真实时间计：timeScale=0（暂停）时流程仍应超时，避免永久挂起
                await UniTask.Delay(TimeSpan.FromSeconds(defaultTimeoutSeconds), ignoreTimeScale: true, cancellationToken: token);

                var inst = FindInstance(uid);
                if (inst == null) return;
                if (inst.RuntimeVersion != version) return;
                if (inst.ExitState != 0) return;
                if (inst.State != ProcedureState.Entering) return;

                // 超时：不再设置 Timeout 状态（已移除），而是直接发布事件并请求退出
                EventManager.Instance.Publish(new ProcedureTimeoutEvent(inst.Uid, inst.ProcedureType, inst.Depth));
                RequestExit(inst, ProcedureExitType.Timeout);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Error(e); }
        }

        // 安全取消超时
        // Safely cancels the timeout
        private void CancelTimeoutSafe(ProcedureInstance inst)
        {
            try { inst.EnterTimeoutCts?.Cancel(); }
            catch
            {
                // ignored
            }
        }

        // 检查链式重复限制
        // Checks the chain-repetition limit
        private bool WouldExceedChainLimit(Type targetType, long parentUid)
        {
            int count = 0;
            long uid = parentUid;
            while (uid != 0)
            {
                var inst = FindInstance(uid);
                if (inst == null || inst.ParentUid == uid) break; // 防止循环
                if (inst.ProcedureType == targetType) count++;
                uid = inst.ParentUid;
            }

            return count >= maxChainRepeat;
        }

        // 获取当前活动实例（栈顶）
        // Gets the current active instance (stack top)
        private ProcedureInstance GetActiveInstance()
        {
            CleanupZombiesAtTop();
            return _instanceStack.Count > 0 ? _instanceStack.Peek() : null;
        }

        // 在栈中按 Uid 查找实例（O(n)，n 很小）
        // Finds an instance by Uid in the stack (O(n), n is small)
        private ProcedureInstance FindInstance(long uid)
        {
            foreach (var inst in _instanceStack) // struct enumerator，零 GC
            {
                if (inst.Uid == uid)
                    return inst;
            }

            return null;
        }

        // 内部错误日志 / Internal error log
        private void Error(object message)
        {
            D.Error($"[ ProcedureSystem ] {message}");
        }

        // 内部异常日志 / Internal exception log
        // 收尾/后台任务的异常处理必须不可抛：D.Exception 在 SetThrowOnException(true) 时会抛，
        // 从 .Forget 的异常回调里逃逸会变成未处理异常。统一改用不可抛的 D.Error。
        // Exception handlers of fire-and-forget tasks must never throw: D.Exception throws when
        // SetThrowOnException(true), and escaping from a .Forget callback becomes an unhandled exception.
        private void Exception(object message)
        {
            D.Error($"[ ProcedureSystem ] {message}");
        }

        #endregion
    }
}