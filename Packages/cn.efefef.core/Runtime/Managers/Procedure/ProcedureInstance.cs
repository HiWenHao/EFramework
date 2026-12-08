/*
 * ================================================
 * Describe:        内部流程实例数据
 * Author:          Alvin5100
 * CreationTime:    2026-05-07 18:49:57
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 14:59:51
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace EasyFramework.Procedure
{
    /// <summary>
    /// 单流程实例
    /// <para>Single procedure instance</para>
    /// </summary>
    internal sealed class ProcedureInstance
    {
        /// <summary>
        /// 流程实例唯一标识符
        /// <para>Unique identifier of the procedure instance</para>
        /// </summary>
        public long Uid;

        /// <summary>
        /// 父流程实例 Uid
        /// <para>Uid of the parent procedure instance</para>
        /// </summary>
        public long ParentUid;

        /// <summary>
        /// 运行时版本，用于检测陈旧引用
        /// <para>Runtime version, used to detect stale references</para>
        /// </summary>
        public uint RuntimeVersion;

        /// <summary>
        /// 嵌套深度
        /// <para>Nesting depth</para>
        /// </summary>
        public int Depth;

        /// <summary>
        /// 退出排队标记（0 未排队，1 已排队）
        /// <para>Exit-queued flag (0 = not queued, 1 = queued)</para>
        /// </summary>
        public int ExitQueued;

        /// <summary>
        /// 是否已开始退出（0 未开始，1 已开始）
        /// <para>Whether exit has started (0 = not started, 1 = started)</para>
        /// </summary>
        public int ExitState;

        /// <summary>
        /// 流程的具体类型
        /// <para>Concrete type of the procedure</para>
        /// </summary>
        public Type ProcedureType;

        /// <summary>
        /// 当前状态
        /// <para>Current state</para>
        /// </summary>
        public ProcedureState State;

        /// <summary>
        /// 流程实例对象
        /// <para>Procedure instance object</para>
        /// </summary>
        public IProcedure Procedure;

        /// <summary>
        /// 退出异常
        /// <para>Exit exception</para>
        /// </summary>
        public Exception ExitException;

        /// <summary>
        /// 退出原因
        /// <para>Exit reason</para>
        /// </summary>
        public ProcedureExitType ExitReason;

        /// <summary>
        /// 关联的上下文
        /// <para>Associated context</para>
        /// </summary>
        public ProcedureContext Context;

        /// <summary>
        /// 生命周期取消令牌源
        /// <para>Lifecycle cancellation token source</para>
        /// </summary>
        public CancellationTokenSource LifecycleCts;

        /// <summary>
        /// 进入超时取消令牌源
        /// <para>Entry-timeout cancellation token source</para>
        /// </summary>
        public CancellationTokenSource EnterTimeoutCts;

        /// <summary>
        /// 完成通知源，供外部等待流程退出
        /// <para>Completion source for external waits on procedure exit</para>
        /// </summary>
        public UniTaskCompletionSource CompletionSource;

        /// <summary>
        /// 结果源（可选，用于返回详细结果）
        /// <para>Result source (optional, for detailed results)</para>
        /// </summary>
        public UniTaskCompletionSource<ProcedureResult> ResultSource;

        /// <summary>
        /// 是否已退出
        /// <para>Whether the instance has exited</para>
        /// </summary>
        public bool IsExited => ExitState != 0;

        /// <summary>
        /// 是否处于活动状态
        /// <para>Whether the instance is active</para>
        /// </summary>
        public bool IsActive => State == ProcedureState.Active;

        /// <summary>
        /// 重置实例状态供对象池复用
        /// <para>Resets instance state for object-pool reuse</para>
        /// </summary>
        public void Reset()
        {
            Uid = 0;
            ExitQueued = 0;
            ParentUid = 0;
            Depth = 0;
            ProcedureType = null;
            Procedure = null;
            Context = null;
            ExitState = 0;
            State = ProcedureState.None;

            try { LifecycleCts?.Cancel(); } catch { /* ignore */ }
            try { LifecycleCts?.Dispose(); } catch { /* ignore */ }
            LifecycleCts = null;

            try { EnterTimeoutCts?.Cancel(); } catch { /* ignore */ }
            try { EnterTimeoutCts?.Dispose(); } catch { /* ignore */ }
            EnterTimeoutCts = null;

            ExitReason = ProcedureExitType.Completed;
            ExitException = null;

            CompletionSource = null;
            ResultSource = null;
        }
    }
}