/*
 * ================================================
 * Describe:      UiManager 内部数据结构 — 单个父面板下的子面板集合：
 *                保序列表 + 按类型索引，支持增删并在类型分组清空时自动移除索引。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 15:16:24
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace EasyFramework.Ui
{
    internal sealed class ChildViewCollection
    {
        // 全部子面板（按添加顺序，仅内部可改） / All child views (in add order, internally mutable only)
        private readonly List<IUiView> _all = new List<IUiView>();

        // All 的只读包装（缓存；ReadOnlyCollection 含 Contains 实例方法，保持调用点兼容） / Read-only wrapper of All (cached; ReadOnlyCollection exposes a Contains instance method to keep call sites compatible)
        private ReadOnlyCollection<IUiView> _allReadOnly;

        public ReadOnlyCollection<IUiView> All => _allReadOnly ??= _all.AsReadOnly();

        // 按类型分组索引 / Index grouped by type
        public readonly Dictionary<Type, List<IUiView>> ByType = new Dictionary<Type, List<IUiView>>();

        // All 的快照缓存：每帧 Update 遍历用，增删时失效，稳态零分配 / Cached snapshot of All for per-frame Update iteration; invalidated on add/remove, zero allocation at steady state
        private IUiView[] _allSnapshot;

        /// <summary>
        /// 获取 All 的只读快照（增删之间复用同一数组）。
        /// <para>Gets a cached snapshot of All; reused between add/remove operations.</para>
        /// </summary>
        public IUiView[] GetAllSnapshot() => _allSnapshot ??= _all.ToArray();

        // 添加一个子面板 / Add a child view
        public void Add(IUiView child)
        {
            _all.Add(child);
            _allSnapshot = null;
            Type type = child.GetType();
            if (!ByType.TryGetValue(type, out var list))
                ByType[type] = list = new List<IUiView>();
            list.Add(child);
        }

        // 移除一个子面板 / Remove a child view
        public void Remove(IUiView child)
        {
            _all.Remove(child);
            _allSnapshot = null;
            Type type = child.GetType();
            if (!ByType.TryGetValue(type, out var list)) return;
            list.Remove(child);
            if (list.Count == 0)
                ByType.Remove(type);
        }
    }
}