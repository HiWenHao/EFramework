/*
 * ================================================
 * Describe:      This script is used to manages nodes that need refresh.
 * Author:        Alvin5100, AI
 * CreationTime:  2026-05-13 15:12:02
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 16:00:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using System.Collections.Generic;

namespace EasyFramework.RedDot
{
    /// <summary>
    /// 脏节点系统：管理需要刷新的节点集合
    /// <para>Dirty system - manages nodes that need refresh</para>
    /// </summary>
    public class RedDotDirtySystem
    {
        // 脏节点集合 / Dirty node set
        private readonly HashSet<RedDotNode> _dirtyNodes = new();
        // 复用缓冲，避免每帧 GC / Reused buffer to avoid per-frame GC
        private readonly List<RedDotNode> _processingBuffer = new();
        // 防止 Refresh 回调内重入 Flush 污染共享 buffer / Guards Flush re-entry from Refresh callbacks against buffer pollution
        private bool _isFlushing;

        /// <summary>
        /// 将节点标记为脏（需要刷新）
        /// <para>Mark node as dirty (needs refresh)</para>
        /// </summary>
        public void MarkDirty(RedDotNode node)
        {
            // U18-06：已释放节点不再入队——Dispose 流程中子节点 RemoveFromParent 会重新标脏，
            // 让刚 UnmarkDirty 的节点再次入队，Flush 又会访问已释放对象
            if (node == null || node.IsDisposed)
                return;
            _dirtyNodes.Add(node);
        }

        /// <summary>
        /// 从脏集合中移除节点（节点被注销/释放时调用，避免 Flush 访问已释放节点）
        /// <para>Unmark a node (called when the node is unregistered/disposed, so Flush never touches a disposed node).</para>
        /// </summary>
        public void UnmarkDirty(RedDotNode node)
        {
            if (node == null)
                return;
            _dirtyNodes.Remove(node);
        }

        /// <summary>
        /// 清空所有脏节点（生命周期退出时调用，避免残留已释放节点的引用）
        /// <para>Clear all dirty nodes (called on teardown to avoid retaining disposed nodes).</para>
        /// </summary>
        public void Clear()
        {
            _dirtyNodes.Clear();
            _processingBuffer.Clear();
        }

        /// <summary>
        /// 刷新所有脏节点
        /// <para>Flush all dirty nodes</para>
        /// </summary>
        public void Flush()
        {
            if (_isFlushing)
                return;

            if (_dirtyNodes.Count == 0)
                return;

            _isFlushing = true;
            try
            {
                _processingBuffer.Clear();
                foreach (var node in _dirtyNodes)
                    _processingBuffer.Add(node);
                _dirtyNodes.Clear();

                _processingBuffer.Sort((a, b) => b.Depth.CompareTo(a.Depth));

                foreach (var node in _processingBuffer)
                {
                    if (node.IsDisposed)
                        continue;

                    // U18-02：单个节点的 Refresh 回调抛异常不能丢弃缓冲区里剩余的脏节点——
                    // 逐节点隔离，异常记日志后继续处理（与 EFC.Update 逐项隔离策略一致）
                    try
                    {
                        node.Refresh();
                    }
                    catch (System.Exception e)
                    {
                        UnityEngine.Debug.LogError($"[RedDot] Refresh 节点 '{node.Key}' 抛异常：{e}");
                    }
                }
            }
            finally
            {
                _processingBuffer.Clear();
                _isFlushing = false;
            }
        }
    }
}