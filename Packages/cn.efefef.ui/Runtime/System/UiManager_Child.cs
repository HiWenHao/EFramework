/*
 * ================================================
 * Describe:         UI子面板相关公开方法（AddChild / 查询 / 删除 / 刷新）
 *                   子面板复用 UiBinding 强类型绑定，生命周期由父面板托管。
 * Author:          Alvin8412
 * CreationTime:    2026-11-20
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:21:01
 * ScriptVersion:   0.1
 * ================================================
 */

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.Ui
{
    /// <summary>
    /// UI 系统子面板扩展：动态创建/查询/移除子面板，复用 UiBinding 强类型绑定
    /// <para>Child-view extension: create/query/remove child views reusing UiBinding strong-typed binding.</para>
    /// </summary>
    public partial class UiManager
    {
        // 父面板下默认的子面板容器节点名 / Default child-view container node name under a parent view
        private const string ChildViewsNodeName = "ChildViews";

        #region AddChild - 添加子面板

        /// <summary>
        /// 在父面板下添加子面板（无参）
        /// <para>Add a child view under the parent (no arguments).</para>
        /// </summary>
        public UniTask<TChild> AddChild<TParent, TChild>()
            where TParent : IUiView
            where TChild : IUiChildView, new()
        {
            return AddChildCore<TParent, TChild>(null);
        }

        /// <summary>
        /// 在父面板下添加子面板，并传递参数
        /// <para>Add a child view under the parent with one argument.</para>
        /// </summary>
        public UniTask<TChild> AddChild<TParent, TChild, TArgs1>(TArgs1 a1)
            where TParent : IUiView
            where TChild : IUiChildView, IUiEnable<TArgs1>, new()
        {
            return AddChildCore<TParent, TChild>(view => view.Enable(a1));
        }

        /// <inheritdoc cref="AddChild{TParent, TChild, TArgs1}(TArgs1)"/>
        public UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2>(TArgs1 a1, TArgs2 a2)
            where TParent : IUiView
            where TChild : IUiChildView, IUiEnable<TArgs1, TArgs2>, new()
        {
            return AddChildCore<TParent, TChild>(view => view.Enable(a1, a2));
        }

        /// <inheritdoc cref="AddChild{TParent, TChild, TArgs1}(TArgs1)"/>
        public UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3>(TArgs1 a1, TArgs2 a2, TArgs3 a3)
            where TParent : IUiView
            where TChild : IUiChildView, IUiEnable<TArgs1, TArgs2, TArgs3>, new()
        {
            return AddChildCore<TParent, TChild>(view => view.Enable(a1, a2, a3));
        }

        /// <inheritdoc cref="AddChild{TParent, TChild, TArgs1}(TArgs1)"/>
        public UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 a1, TArgs2 a2,
            TArgs3 a3,
            TArgs4 a4)
            where TParent : IUiView
            where TChild : IUiChildView, IUiEnable<TArgs1, TArgs2, TArgs3, TArgs4>, new()
        {
            return AddChildCore<TParent, TChild>(view => view.Enable(a1, a2, a3, a4));
        }

        /// <inheritdoc cref="AddChild{TParent, TChild, TArgs1}(TArgs1)"/>
        public UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 a1, TArgs2 a2,
            TArgs3 a3, TArgs4 a4, TArgs5 a5)
            where TParent : IUiView
            where TChild : IUiChildView, IUiEnable<TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>, new()
        {
            return AddChildCore<TParent, TChild>(view => view.Enable(a1, a2, a3, a4, a5));
        }

        /// <summary>
        /// 添加子面板核心流程：定位父级与容器 → 复用或创建 → 挂载登记 → 启用
        /// <para>Locate parent/container → reuse or create → attach/register → enable.</para>
        /// </summary>
        private async UniTask<TChild> AddChildCore<TParent, TChild>(Action<TChild> enableAction)
            where TParent : IUiView
            where TChild : IUiChildView, new()
        {
            TParent parent = GetView<TParent>();
            if (parent == null || parent.View == null)
            {
                D.Error(
                    $"[ UiManager ] AddChild<{typeof(TParent).Name}, {typeof(TChild).Name}> failed: no active parent view.");
                return default;
            }

            RectTransform container = FindChildContainer(parent.View);
            IUiView childView = RentChildView<TChild>();
            if (childView == null)
            {
                D.Error(
                    $"[ UiManager ] AddChild<{typeof(TParent).Name}, {typeof(TChild).Name}> failed: could not create child view.");
                return default;
            }

            childView.View.SetParent(container, false);
            StretchToParent(childView.View);

            if (!_childViewDic.TryGetValue(parent, out var collection))
                _childViewDic[parent] = collection = new ChildViewCollection();
            collection.Add(childView);
            _childContainerDic[childView] = container;
            _childParentDic[childView] = parent;

            var target = (TChild)childView;
            await ViewEnableWithAnim(childView, () => enableAction?.Invoke(target), true);

            if (_childParentDic == null || !_childParentDic.ContainsKey(childView))
                return default;

            return target;
        }

        /// <summary>
        /// 查找父面板下的 ChildViews 容器，缺失则回退到父根节点并警告
        /// <para>Find the ChildViews container; fall back to the parent root with a warning if missing.</para>
        /// </summary>
        private RectTransform FindChildContainer(RectTransform parentView)
        {
            Transform node = parentView.Find(ChildViewsNodeName);
            if (node is RectTransform rect)
                return rect;
            D.Warning(
                $"[ UiManager ] ChildViews node not found under [{parentView.name}]; child views will attach to the root.");
            return parentView;
        }

        /// <summary>
        /// 将 RectTransform 拉伸铺满父容器
        /// <para>Stretch the RectTransform to fill its parent.</para>
        /// </summary>
        private static void StretchToParent(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            rect.anchoredPosition = Vector2.zero;
            // Scale 退场动画会把 localScale 缩到 0；回缓存复用时必须复位，否则子面板不可见。
            rect.localScale = Vector3.one;
        }

        /// <summary>
        /// 复用缓存子面板或新建一个
        /// <para>Reuse a cached child view or create a new one.</para>
        /// </summary>
        private IUiView RentChildView<TChild>() where TChild : IUiChildView, new()
        {
            Type type = typeof(TChild);
            while (_childCacheDic.TryGetValue(type, out var cache) && cache.Count > 0)
            {
                IUiView cached = cache[^1];
                cache.RemoveAt(cache.Count - 1);
                if (cache.Count == 0)
                    _childCacheDic.Remove(type);

                // 缓存期间可能被业务 Destroy(gameObject)：失效实例直接走销毁清理（含句柄），继续取下一个
                if (cached == null || cached.View == null)
                {
                    DestroyChildView(cached);
                    continue;
                }

                return cached;
            }

            return ViewCreate<TChild>();
        }

        #endregion

        #region Query - 查询子面板

        /// <summary>
        /// 按类型取父面板下第一个子面板
        /// <para>Get the first child of a given type under the parent.</para>
        /// </summary>
        public TChild GetChild<TParent, TChild>()
            where TParent : IUiView
            where TChild : IUiChildView
        {
            return GetChild<TParent, TChild>(0);
        }

        /// <summary>
        /// 按类型与索引取父面板下的子面板
        /// <para>Get a child of a given type by index under the parent.</para>
        /// </summary>
        public TChild GetChild<TParent, TChild>(int index)
            where TParent : IUiView
            where TChild : IUiChildView
        {
            TParent parent = GetView<TParent>();
            if (parent == null || !_childViewDic.TryGetValue(parent, out var collection))
                return default;
            if (!collection.ByType.TryGetValue(typeof(TChild), out var list))
                return default;
            if (index < 0 || index >= list.Count)
                return default;
            return (TChild)list[index];
        }

        /// <summary>
        /// 按类型取父面板下全部子面板（返回副本）
        /// <para>Get all children of a given type (returns a copy).</para>
        /// </summary>
        public List<TChild> GetChildren<TParent, TChild>()
            where TParent : IUiView
            where TChild : IUiChildView
        {
            TParent parent = GetView<TParent>();
            var result = new List<TChild>();
            if (parent == null || !_childViewDic.TryGetValue(parent, out var collection) ||
                !collection.ByType.TryGetValue(typeof(TChild), out var list))
                return result;
            for (int i = 0; i < list.Count; i++)
            {
                result.Add((TChild)list[i]);
            }

            return result;
        }

        /// <summary>
        /// 取父面板下全部子面板（按添加顺序，返回副本）
        /// <para>Get all children under the parent in add order (returns a copy).</para>
        /// </summary>
        public List<IUiView> GetAllChildren<TParent>() where TParent : IUiView
        {
            TParent parent = GetView<TParent>();
            if (parent == null || !_childViewDic.TryGetValue(parent, out var collection))
                return new List<IUiView>();
            return new List<IUiView>(collection.All);
        }

        /// <summary>
        /// 按类型分组取父面板下全部子面板（返回副本）
        /// <para>Get all children grouped by type (returns a copy).</para>
        /// </summary>
        /// <remarks>
        /// 返回副本而非内部索引：直接暴露 collection.ByType 会让调用方 Clear/Remove 后
        /// All 与 ByType 失同步，GetChild / RemoveChild 随之失效。
        /// </remarks>
        public IReadOnlyDictionary<Type, List<IUiView>> GetChildrenByType<TParent>() where TParent : IUiView
        {
            TParent parent = GetView<TParent>();
            if (parent == null || !_childViewDic.TryGetValue(parent, out var collection))
                return new Dictionary<Type, List<IUiView>>();

            var copy = new Dictionary<Type, List<IUiView>>(collection.ByType.Count);
            foreach (var kvp in collection.ByType)
                copy[kvp.Key] = new List<IUiView>(kvp.Value);
            return copy;
        }

        /// <summary>
        /// 取子面板的父 View
        /// <para>Get the parent view of a child.</para>
        /// </summary>
        public TParent GetParentOf<TParent>(IUiView child) where TParent : IUiView
        {
            if (child != null && _childParentDic.TryGetValue(child, out var parent))
                return (TParent)parent;
            return default;
        }

        #endregion

        #region Remove / Refresh - 移除与刷新

        /// <summary>
        /// 移除指定子面板（按 AutoDestroy 决定回缓存倒计时或立即销毁）
        /// <para>Remove a child view (destroy countdown in cache or immediate destroy based on AutoDestroy).</para>
        /// </summary>
        /// <remarks>
        /// 走 <see cref="CloseChildWithAnim"/>：按子面板自身的 <c>ViewAnimationType</c> + <c>CloseViewReverseAnimation</c>
        /// + <c>UiAnimationConfig</c> 决定是否播放退场动画，动画播完才真正关闭；动画期间被重新打开取消时返回 false。
        /// </remarks>
        public async UniTask<bool> RemoveChild<TParent, TChild>(TChild child)
            where TParent : IUiView
            where TChild : IUiChildView
        {
            TParent parent = GetView<TParent>();
            if (parent == null || child == null ||
                !_childViewDic.TryGetValue(parent, out var collection) ||
                !collection.All.Contains(child))
                return false;

            return await CloseChildWithAnim(child);
        }

        /// <summary>
        /// 移除父面板下某类型的全部子面板
        /// <para>Remove all children of a given type under the parent.</para>
        /// </summary>
        /// <remarks>逐个播放退场动画后关闭（判定口径同 <see cref="RemoveChild{TParent,TChild}"/>），按添加顺序依次进行；动画期间被重新打开的子面板会放弃关闭并保留。</remarks>
        public async UniTask RemoveChildren<TParent, TChild>()
            where TParent : IUiView
            where TChild : IUiChildView
        {
            TParent parent = GetView<TParent>();
            if (parent != null && _childViewDic.TryGetValue(parent, out var collection) &&
                collection.ByType.TryGetValue(typeof(TChild), out var list))
            {
                var snapshot = new List<IUiView>(list);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    await CloseChildWithAnim(snapshot[i]);
                }
            }
        }

        /// <summary>
        /// 移除父面板下全部子面板
        /// <para>Remove all children under the parent.</para>
        /// </summary>
        /// <remarks>逐个播放退场动画后关闭（判定口径同 <see cref="RemoveChild{TParent,TChild}"/>），按添加顺序依次进行；动画期间被重新打开的子面板会放弃关闭并保留。</remarks>
        public async UniTask RemoveAllChild<TParent>() where TParent : IUiView
        {
            TParent parent = GetView<TParent>();
            if (parent != null && _childViewDic.TryGetValue(parent, out var collection))
            {
                var snapshot = new List<IUiView>(collection.All);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    await CloseChildWithAnim(snapshot[i]);
                }
            }
        }

        /// <summary>
        /// 子面板自行关闭（子面板 Logic 中调用）
        /// <para>Let a child view close itself (call from child Logic).</para>
        /// </summary>
        /// <remarks>
        /// 走 <see cref="CloseChildWithAnim"/>：按子面板自身的动画设置决定是否播放退场动画；动画期间被重新打开取消时返回 false。
        /// </remarks>
        public async UniTask<bool> RemoveSelf(IUiView child)
        {
            if (child == null || !_childParentDic.TryGetValue(child, out var parent))
                return false;
            if (!_childViewDic.TryGetValue(parent, out var collection) || !collection.All.Contains(child))
                return false;
            return await CloseChildWithAnim(child);
        }

        /// <summary>
        /// 主动刷新子面板数据（复用 IUiEnable 契约）
        /// <para>Refresh child view data (reuses the IUiEnable contract).</para>
        /// </summary>
        public void RefreshChild<TParent, TChild, TArgs1>(TChild child, TArgs1 a1)
            where TParent : IUiView
            where TChild : IUiChildView, IUiEnable<TArgs1>
        {
            TParent parent = GetView<TParent>();
            if (parent == null || child == null || !_childViewDic.TryGetValue(parent, out var collection))
                return;
            if (!collection.All.Contains(child))
                return;
            child.Enable(a1);
        }

        /// <summary>
        /// 播放退场动画后关闭子面板（供 CloseView(instance) 走子面板路径时调用）
        /// <para>Close a child after playing the exit animation (used by CloseView(instance) for child views).</para>
        /// </summary>
        /// <returns>是否真的执行了关闭；动画被重新打开取消、或子面板已不在子面板索引里时返回 false<para>Whether the close actually ran; false when canceled by a reopen or when the child is no longer registered</para></returns>
        private async UniTask<bool> CloseChildWithAnim(IUiView child, bool callDisable = true)
        {
            if (child == null)
                return false;

            // 已不在子面板索引里（被其它路径先关闭 / 父面板级联销毁）：放弃本次关闭。
            // 批量移除逐个 await 退场动画，期间外部可能先关掉后面的子面板；重复关闭会把同一实例二次登记进缓存。
            if (_childParentDic == null || !_childParentDic.ContainsKey(child))
                return false;

            if (child.Binding == null)
            {
                // Binding 缺失（手写 / 损坏的子面板）：动画与缓存判定都依赖它，直接销毁清理，
                // 否则实例永久残留在 _childParentDic 里，之后每次 CloseView 都恒返回 false。
                // 先从父面板集合里摘除：DestroyChildView 只清子面板索引，不动 _childViewDic[parent]。
                // 销毁后该实例不可再次关闭（再次 CloseView 会因已不在子面板索引里而走主栈路径并被拒绝）。
                D.Error(
                    $"[ UiManager ] {child.GetType().Name} 的 UiBinding 为空，无法走子面板关闭流程，已直接销毁清理。");
                if (_childParentDic.TryGetValue(child, out var parent) &&
                    _childViewDic.TryGetValue(parent, out var collection))
                    collection.Remove(child);
                DestroyChildView(child);
                return true;
            }

            var type = child.Binding.ViewAnimationType;
            // 与主视图路径一致：关闭前取消在飞动画，并纳入 per-view CTS 生命周期，
            // 避免签名变更后遗漏 token 参数导致编译失败。
            var cts = BeginViewAnimation(child);
            var token = cts.Token; // 提前缓存，避免重入时读到已 Dispose 的 CTS.Token
            bool cancelled = false;
            Vector2 startPosition = default;
            Vector3 startScale = default;
            try
            {
                if (type != UiViewAnimationType.None && child.Binding.CloseViewReverseAnimation &&
                    animationConfig is not null && child.View is not null && child.View.gameObject.activeSelf)
                {
                    animationConfig.GetDurationAndCurve(child.Binding.ViewType, out float duration, out var curve);
                    if (duration > 0f)
                    {
                        // 记录关闭动画开始前的姿态，取消时按其恢复
                        startPosition = child.View.anchoredPosition;
                        startScale = child.View.localScale;
                        await AnimateClose(child.View, type, duration, curve, token);
                    }
                    // 关闭动画期间被重新打开取消：以最新 token 为准，放弃本次关闭
                    cancelled = token.IsCancellationRequested;
                }
            }
            finally
            {
                EndViewAnimation(child, cts);
            }

            if (cancelled)
            {
                // 动画可能把 Transform 改到中间态；重开若无入场动画不会复位，恢复为关闭前姿态
                RestoreTransformIfNoActiveAnimation(child, startPosition, startScale, cts);
                return false;
            }

            // 动画期间子面板已不在索引里（父面板级联销毁 / 外部清理 / Quit 置空索引）：不再二次关闭
            if (_childParentDic == null || !_childParentDic.ContainsKey(child))
                return false;

            CloseChildView(child, callDisable);
            return true;
        }

        /// <summary>
        /// 关闭子面板：按 AutoDestroy 决定回缓存倒计时或彻底销毁，并清理登记
        /// <para>Close a child: cache with a destroy countdown or destroy immediately per AutoDestroy,
        /// then clean up registrations.</para>
        /// </summary>
        /// <param name="callDisable">是否调用无参 Disable()。带参 CloseView 已触发带参 Disable 时为 false。<para>Whether to call the parameterless Disable(); false when a parameterized CloseView already triggered Disable</para></param>
        private void CloseChildView(IUiView child, bool callDisable = true)
        {
            if (child == null) return;

            if (child.View != null && child.View.gameObject != null && child.View.gameObject.activeSelf)
            {
                if (callDisable && child is IUiDisable disable)
                    disable.Disable();
                child.View.gameObject.SetActive(false);
            }

            if (_childParentDic.TryGetValue(child, out var parent) &&
                _childViewDic.TryGetValue(parent, out var collection))
                collection.Remove(child);
            _childContainerDic.Remove(child);
            _childParentDic.Remove(child);

            if (!ShouldCacheOnClose(child))
            {
                DestroyChildView(child);
                return;
            }

            // 回缓存：挂到 Cache 容器等待下次 AddChild 复用，同时开始销毁倒计时（与主视图 Cache 口径一致）
            Type type = child.GetType();
            if (!_childCacheDic.TryGetValue(type, out var cache))
                _childCacheDic[type] = cache = new List<IUiView>();
            cache.Add(child);
            _autoDestroyDic[child] = child.Binding.AutoDestroyCountdown;
            if (child.View != null)
                child.View.SetParent(_viewParentDic[UIViewType.Cache], false);
        }

        /// <summary>
        /// 推进子面板缓存倒计时，到期彻底销毁。
        /// 判定口径与主视图 Cache 栈一致，时间基准使用真实帧间隔（与 UI 动画的 unscaledDeltaTime 对齐）。
        /// <para>Tick the destroy countdown of cached child views and destroy expired ones.
        /// Uses unscaled time to match UI animations.</para>
        /// </summary>
        /// <param name="unscaledElapse">真实帧间隔，与 UI 动画使用的 unscaledDeltaTime 一致<para>Real frame interval, matching the unscaledDeltaTime used by UI animations</para></param>
        private void UpdateChildCacheAutoDestroy(float unscaledElapse)
        {
            List<IUiView> expired = null;
            foreach (var cache in _childCacheDic.Values)
            {
                for (int i = cache.Count - 1; i >= 0; i--)
                {
                    IUiView child = cache[i];
                    if (_autoDestroyDic.TryGetValue(child, out float remaining))
                    {
                        remaining -= unscaledElapse;
                        _autoDestroyDic[child] = remaining;
                        if (remaining > 0.0f)
                            continue;
                    }

                    (expired ??= new List<IUiView>()).Add(child);
                }
            }

            if (expired == null) return;
            foreach (var view in expired)
                DestroyChildView(view);
        }

        #endregion
    }
}