/*
 * ================================================
 * Describe:      可Dispose的泛型订阅令牌，Dispose时移除自身
 * Author:        Alvin5100
 * CreationTime:  2026-05-07 17:15:01
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:48:21
 * ScriptVersion: 0.2
 * ===============================================
 */

using System;
using System.Threading;

namespace EasyFramework.Events
{
    /// <summary>
    /// 可Dispose的泛型订阅令牌，Dispose时移除自身
    /// <para>Disposable generic subscription token that removes itself upon disposal</para>
    /// </summary>
    /// <typeparam name="T">事件类型<para>Event type</para></typeparam>
    internal sealed class EventSubscriptionToken<T> : IDisposable where T : struct
    {
        // 所属事件管理器 / Owning event manager
        private readonly EventManager _owner;
        // 事件类型 / Event type
        private readonly Type _eventType;
        // 同步处理器 / Synchronous handler
        private readonly EfEventHandler<T> _handler;
        // 异步处理器 / Asynchronous handler
        private readonly EfEventAsyncHandler<T> _asyncHandler;
        // 是否已释放 / Whether disposed
        private bool _disposed;

        // 供 Publish 快照执行时跳过已被注销的处理器（同一次发布中前面处理器注销了后面的）
        // Lets Publish snapshot execution skip handlers unsubscribed mid-dispatch (an earlier handler unsubscribed a later one)
        internal bool IsDisposed => Volatile.Read(ref _disposed);

        public EventSubscriptionToken(EventManager owner, Type eventType, EfEventHandler<T> handler)
        {
            _owner = owner;
            _eventType = eventType;
            _handler = handler;
            _asyncHandler = null;
        }

        public EventSubscriptionToken(EventManager owner, Type eventType, EfEventAsyncHandler<T> asyncHandler)
        {
            _owner = owner;
            _eventType = eventType;
            _handler = null;
            _asyncHandler = asyncHandler;
        }

        /// <summary>
        /// 移除对应处理器
        /// <para>Remove the corresponding handler</para>
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_owner == null)
                return;
            if (_handler != null)
                _owner.RemoveHandler<T>(_eventType, _handler);
            else if (_asyncHandler != null)
                _owner.RemoveAsyncHandler<T>(_eventType, _asyncHandler);
        }

        /// <summary>
        /// 使令牌失效，此后 Dispose 不再回查管理器（供批量取消与 Quit 调用）
        /// <para>Invalidate the token so subsequent Dispose will not query the manager (used by bulk cancellation and Quit)</para>
        /// </summary>
        internal void Invalidate()
        {
            _disposed = true;
        }
    }
}
