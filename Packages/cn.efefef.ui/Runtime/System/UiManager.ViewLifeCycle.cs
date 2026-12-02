/*
 * ================================================
 * Describe:      UiManager 分部类 — 视窗生命周期：从资源加载创建 View、启用/关闭视图、
 *                管理自动销毁与缓存回收，并负责子面板的彻底销毁。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-30 20:21
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using EasyFramework.Managers.Assets;
using UnityEngine;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        #region View Life Cycle - 视窗生命周期

        /// <summary>
        /// 创建并绑定 View：加载 prefab、实例化、设父节点与布局、绑定 <see cref="IUiView"/> 并唤醒。
        /// <para>Creates and binds a view: loads the prefab, instantiates it, sets parent and layout, binds the <see cref="IUiView"/>, and wakes it up.</para>
        /// </summary>
        /// <typeparam name="T">View 类型，须实现 <see cref="IUiView"/> 且可无参构造<para>View type, must implement <see cref="IUiView"/> with a parameterless constructor</para></typeparam>
        /// <returns>创建好的 View，失败返回 null<para>The created view, or null on failure</para></returns>
        private IUiView ViewCreate<T>() where T : IUiView, new()
        {
            IUiView uiView = new T();

            string viewName = uiView.GetType().Name;

            AssetHandle<GameObject> prefabHandle = AssetsManager.Instance.Load<GameObject>(GetAssetPath(viewName));
            if (prefabHandle is not { IsValid: true })
            {
                prefabHandle?.Dispose();
                D.Exception($"[ UiManager ] UI Prefab [ {viewName} ] not found in YooAsset or Resources.");
                return null;
            }

            GameObject uiObj = Instantiate(prefabHandle.Asset);
            prefabHandle.Dispose();
            UiBinding prefabBinding = uiObj.GetComponent<UiBinding>();
            if (prefabBinding == null)
            {
                D.Error(
                    $"[ UiManager ] UI Prefab [ {viewName} ] not have component < UiBinding >, Please add a UiBinding component.");
                DestroyObj(uiObj);
                return null;
            }

            RectTransform rect = uiObj.GetComponent<RectTransform>();
            rect.SetParent(_viewParentDic[prefabBinding.ViewType]);
            uiObj.name = viewName;
            rect.anchorMax = Vector2.one;
            rect.anchorMin = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            rect.localPosition = Vector3.zero;

            uiView.Bind(rect, prefabBinding);
            uiView.SerialId = ++_serialId;
            uiView.Awake();
            return uiView;
        }

        /// <summary>
        /// 销毁 View：级联销毁子面板、清理缓存登记、退出并释放，最后销毁 GameObject。
        /// <para>Destroys a view: cascades child destruction, clears cache registration, quits and disposes, then destroys the GameObject.</para>
        /// </summary>
        /// <param name="uiView">要销毁的 View<para>The view to destroy</para></param>
        /// <param name="viewList">该 View 所属的列表，为 null 时跳过移除<para>List owning the view; skipped when null</para></param>
        private void ViewDestroy(IUiView uiView, List<IUiView> viewList)
        {
            if (uiView == null) return;

            // 父面板销毁前，级联销毁其名下所有子面板
            // Cascade-destroy all child views before destroying the parent
            if (_childViewDic.TryGetValue(uiView, out var collection))
            {
                var children = new List<IUiView>(collection.All);
                for (int i = 0; i < children.Count; i++)
                    DestroyChildView(children[i]);
                _childViewDic.Remove(uiView);
            }

            viewList?.Remove(uiView);
            _autoDestroyDic.Remove(uiView);

            if (null == uiView.View || null == uiView.View.gameObject) return;
            uiView.Quit();
            uiView.Dispose();
            DestroyObj(uiView.View.gameObject);
        }

        /// <summary>
        /// 彻底销毁一个子面板（不走缓存，用于父级联销毁与缓存倒计时到期）
        /// <para>Thoroughly destroys a child view (bypasses cache; used for parent cascade and cache expiry).</para>
        /// </summary>
        /// <param name="child">要销毁的子面板<para>The child view to destroy</para></param>
        private void DestroyChildView(IUiView child)
        {
            if (child == null) return;
            _childContainerDic.Remove(child);
            _childParentDic.Remove(child);
            _autoDestroyDic.Remove(child);
            RemoveFromChildCache(child);
            if (null == child.View || null == child.View.gameObject) return;
            child.Quit();
            child.Dispose();
            DestroyObj(child.View.gameObject);
        }

        /// <summary>
        /// 从子面板缓存池中移除指定实例，分组空时一并移除索引。
        /// <para>Removes a child view from the cache pool; drops the type index when its group is empty.</para>
        /// </summary>
        /// <param name="child">要移除的子面板<para>The child view to remove</para></param>
        private void RemoveFromChildCache(IUiView child)
        {
            Type type = child.GetType();
            if (!_childCacheDic.TryGetValue(type, out var cache)) return;
            cache.Remove(child);
            if (cache.Count == 0)
                _childCacheDic.Remove(type);
        }

        /// <summary>
        /// 启用视窗：加入栈、设 parent、SetActive、调用 IUiEnable.Enable()（如实现）
        /// <para>Enables a view: push to stack, set parent, SetActive, and call IUiEnable.Enable() if implemented.</para>
        /// <para>子面板模式（isChild=true）跳过入栈与类型容器 SetParent，避免与全局生命周期双重管理。
        /// <br/>Child mode (isChild=true) skips stack push and typed-container SetParent to avoid double lifecycle management.</para>
        /// </summary>
        /// <param name="uiView">要启用的 View<para>The view to enable</para></param>
        /// <param name="isChild">是否为子面板模式<para>Whether this is a child view</para></param>
        /// <returns>是否成功启用<para>Whether the view was enabled</para></returns>
        private bool ViewEnable(IUiView uiView, bool isChild = false)
        {
            if (null == uiView || null == uiView.View)
                return false;

            if (!isChild)
            {
                if (!_viewStackDic[uiView.Binding.ViewType].Contains(uiView))
                    _viewStackDic[uiView.Binding.ViewType].Add(uiView);

                if (!uiView.View.parent.Equals(_viewParentDic[uiView.Binding.ViewType]))
                    uiView.View.transform.SetParent(_viewParentDic[uiView.Binding.ViewType], false);
            }

            _autoDestroyDic.Remove(uiView);

            uiView.View.gameObject.SetActive(true);
            if (uiView is IUiEnable enable)
                enable.Enable();

            return true;
        }

        /// <summary>
        /// 关闭后是否回缓存：勾选 AutoDestroy 表示进缓存并开始销毁倒计时，未勾选表示立即销毁。
        /// 父子两条关闭路径共用本判定，避免语义再次反转。
        /// <para>Whether the view should be cached after closing. AutoDestroy means cache + destroy
        /// countdown; otherwise the view is destroyed immediately. Shared by both close paths.</para>
        /// </summary>
        /// <param name="uiView">要判定的 View<para>The view to check</para></param>
        /// <returns>关闭后是否回缓存<para>Whether the view is cached after closing</para></returns>
        private static bool ShouldCacheOnClose(IUiView uiView) => uiView.Binding.AutoDestroy;

        /// <summary>
        /// 关闭视窗：调用 IUiDisable.Disable()（如实现）、SetActive false、缓存或销毁
        /// <para>Closes a view: calls IUiDisable.Disable() if implemented, SetActive false, then caches or destroys it.</para>
        /// </summary>
        /// <param name="uiView">要关闭的 View<para>The view to close</para></param>
        /// <param name="immediateDestroy">是否立即销毁（绕过缓存）<para>Whether to destroy immediately (bypass cache)</para></param>
        /// <param name="onlyDisable">是否仅停用、不缓存不销毁<para>Whether to only deactivate without caching or destroying</para></param>
        /// <param name="callDisable">是否调用无参 Disable()。参数化 CloseView 已调用带参 Disable，
        /// 此时须传 false，避免同一次关闭触发两个钩子。
        /// <br/>Whether to call the parameterless Disable(). Parameterized CloseView already called the typed
        /// Disable; pass false here to avoid firing two hooks for one close.</param>
        /// <returns>是否成功关闭<para>Whether the view was closed</para></returns>
        private bool ViewClose(IUiView uiView, bool immediateDestroy, bool onlyDisable, bool callDisable = true)
        {
            if (null == uiView || null == uiView.View || null == uiView.View.gameObject)
                return false;

            if (uiView.View.gameObject.activeSelf)
            {
                if (callDisable && uiView is IUiDisable disable)
                    disable.Disable();
                uiView.View.gameObject.SetActive(false);
            }

            if (onlyDisable)
                return true;

            if (!ShouldCacheOnClose(uiView) || immediateDestroy || _viewStackDic[UIViewType.Cache].Contains(uiView))
            {
                List<IUiView> ownerList = _viewStackDic[UIViewType.Cache].Contains(uiView)
                    ? _viewStackDic[UIViewType.Cache]
                    : _viewStackDic[uiView.Binding.ViewType];
                ViewDestroy(uiView, ownerList);
                return true;
            }

            _autoDestroyDic[uiView] = uiView.Binding.AutoDestroyCountdown;
            _viewStackDic[UIViewType.Cache].Add(uiView);
            _viewStackDic[uiView.Binding.ViewType].Remove(uiView);
            uiView.View.transform.SetParent(_viewParentDic[UIViewType.Cache], false);

            return true;
        }

        #endregion
    }
}