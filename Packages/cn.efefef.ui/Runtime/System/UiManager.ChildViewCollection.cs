/*
 * ================================================
 * Describe:      UiManager 内部数据结构 — 单个父面板下的子面板集合：
 *                保序列表 + 按类型索引，支持增删并在类型分组清空时自动移除索引。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-30 20:21
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;

namespace EasyFramework.Ui
{
    internal sealed class ChildViewCollection
    {
        // 全部子面板（按添加顺序）
        public readonly List<IUiView> All = new List<IUiView>();

        // 按类型分组索引
        public readonly Dictionary<Type, List<IUiView>> ByType = new Dictionary<Type, List<IUiView>>();

        // 添加一个子面板
        public void Add(IUiView child)
        {
            All.Add(child);
            Type type = child.GetType();
            if (!ByType.TryGetValue(type, out var list))
                ByType[type] = list = new List<IUiView>();
            list.Add(child);
        }

        // 移除一个子面板
        public void Remove(IUiView child)
        {
            All.Remove(child);
            Type type = child.GetType();
            if (!ByType.TryGetValue(type, out var list)) return;
            list.Remove(child);
            if (list.Count == 0)
                ByType.Remove(type);
        }
    }
}