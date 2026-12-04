/*
 * ================================================
 * Describe:      可Dispose的泛型订阅令牌，Dispose时移除自身
 * Author:        Alvin5100
 * CreationTime:  2026-05-07 17:15:01
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-11-18 14:02:00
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
        private readonly EventManager _owner;
        private readonly Type _eventType;
        private readonly EfEventHandler<T> _handler;
        private readonly EfEventAsyncHandler<T> _asyncHandler;
        private bool _disposed;

        // 供 Publish 快照执行时跳过已被注销的处理器（同一次发布中前面处理器注销了后面的）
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
