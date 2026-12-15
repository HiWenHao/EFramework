/*
 * ================================================
 * Describe:      UiManager 分部类 — 视图栈查询与辅助：排他类型判断、前驱页面查找、
 *                按类型批量关闭、缓存恢复与类型查找，并提供 GetView 查询入口。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 15:16:24
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using UnityEngine;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        #region Internal helper - 内部助手

        /// <summary>
        /// 判断是否为"排他型"视窗类型（同类型仅允许一个活跃实例）
        /// <para>Whether the view type is exclusive (only one active instance of that type is allowed)</para>
        /// </summary>
        private static bool IsExclusiveViewType(UIViewType type) =>
            type is UIViewType.Page or UIViewType.BottomPermanent or UIViewType.TopPermanent;

        /// <summary>
        /// 获取 Page 栈中 <paramref name="uiView"/> 的前驱页面（仅当 uiView 是栈顶且存在前驱时返回）
        /// </summary>
        private bool TryGetPredecessor(IUiView uiView, out IUiView predecessor)
        {
            predecessor = null;
            if (uiView.Binding.ViewType != UIViewType.Page)
                return false;

            var pageStack = _viewStackDic[UIViewType.Page];
            int idx = pageStack.IndexOf(uiView);
            if (idx != pageStack.Count - 1 || idx <= 0)
                return false;

            predecessor = pageStack[idx - 1];
            return true;
        }

        /// <summary>
        /// 关闭指定类型栈顶的非 <paramref name="exceptView"/> 视窗, 用于新面板入场动画完成后清理紧邻的旧面板，不影响下方页面栈。
        /// </summary>
        private void ViewCloseByTypeExcept(UIViewType uiViewType, IUiView exceptView)
        {
            List<IUiView> views = _viewStackDic[uiViewType];
            int index = views.Count - 1;
            if (index < 0) return;
            if (views[index] == exceptView) index--;
            if (index < 0) return;
            var closeView = views[index];
            if (closeView == exceptView) return;

            bool needCache = closeView.Binding is { ViewType: UIViewType.TopPermanent or UIViewType.BottomPermanent };
            ViewClose(closeView, false, !needCache);
        }

        /// <summary>
        /// 关闭某个类型的全部视窗
        /// <para>Close all views of a given type</para>
        /// </summary>
        private void ViewCloseAllWithType(UIViewType uiViewType, bool immediateDestroy, bool keepFirstView)
        {
            var uiViews = _viewStackDic[uiViewType];
            for (int i = uiViews.Count - 1; i >= 0; i--)
            {
                if (i == 0 && keepFirstView)
                {
                    ViewEnable(uiViews[i]);
                    continue;
                }

                ViewClose(uiViews[i], immediateDestroy, false);
            }
        }

        /// <summary>
        /// 判断视窗是否存在列表中
        /// <para>Whether a view exists in the list</para>
        /// </summary>
        private bool InViewList<T>(out IUiView uiView, UIViewType viewType)
        {
            var targetType = typeof(T);
            foreach (IUiView view in _viewStackDic[viewType])
            {
                if (view.GetType() != targetType)
                    continue;

                uiView = view;
                return true;
            }

            uiView = null;
            return false;
        }

        /// <summary>
        /// 判断视窗实例是否存在列表中（按引用比较：同类型的另一个实例不算）
        /// <para>Whether this exact view instance exists in the list (reference compare; another instance of the same type does not count).</para>
        /// </summary>
        private bool InViewList(IUiView uiView, UIViewType viewType)
        {
            List<IUiView> views = _viewStackDic[viewType];
            for (int i = 0; i < views.Count; i++)
            {
                if (ReferenceEquals(views[i], uiView))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 视图是否处于可见状态（GameObject 未被销毁且自身激活）
        /// <para>Whether the view is visible (GameObject alive and active).</para>
        /// </summary>
        private static bool IsViewActive(IUiView uiView) =>
            uiView != null && uiView.View != null && uiView.View.gameObject != null &&
            uiView.View.gameObject.activeSelf;

        /// <summary>
        /// 尝试从 Cache 中恢复同类型视窗，恢复成功则从 Cache 列表移除。
        /// <para>Try to recover a same-type view from the cache; on success, remove it from the cache list</para>
        /// </summary>
        private bool TryRecoverFromCache<T>(out IUiView uiView) where T : IUiView
        {
            if (InViewList<T>(out uiView, UIViewType.Cache))
            {
                _viewStackDic[UIViewType.Cache].Remove(uiView);

                // Cache 复用前必须复位 Transform：关闭动画可能把 anchoredPosition/localScale
                // 留在滑出位置或缩小态，复用后若不复位会导致界面不可见或错位。
                // 复位早于 ViewEnableWithAnim 设置动画起始偏移，不会被覆盖。
                ResetViewTransform(uiView);

                return true;
            }

            uiView = null;
            return false;
        }

        /// <summary>
        /// 复位从 Cache 恢复的视窗 Transform，避免关闭动画残留的滑出位置/缩放态导致界面错位。
        /// <para>Reset the transform of a view recovered from cache; closing animations may leave
        /// offset position or scale behind.</para>
        /// </summary>
        internal static void ResetViewTransform(IUiView uiView)
        {
            if (uiView?.View == null) return;
            uiView.View.anchoredPosition = Vector2.zero;
            uiView.View.localScale = Vector3.one;
        }

        /// <summary>
        /// 遍历所有活跃类型，查找指定类型的视窗
        /// <para>Scan all active types to find a view of the given type</para>
        /// </summary>
        private bool TryFindActive<T>(out IUiView uiView, out UIViewType foundType) where T : IUiView
        {
            for (int i = 0; i < ActiveViewTypes.Length; i++)
            {
                UIViewType type = ActiveViewTypes[i];
                if (!InViewList<T>(out uiView, type)) continue;

                foundType = type;
                return true;
            }

            uiView = null;
            foundType = default;
            return false;
        }

        #endregion

        /// <summary>
        /// 获取已打开的视窗
        /// <para>Get an already-opened view</para>
        /// </summary>
        /// <typeparam name="T">View type. <para>视窗类型</para></typeparam>
        public T GetView<T>() where T : IUiView
        {
            foreach (var kvp in _viewStackDic)
            {
                if (kvp.Key == UIViewType.Cache) continue;
                if (InViewList<T>(out var uiView, kvp.Key))
                    return (T)uiView;
            }

            return default;
        }
    }
}