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

        private void ViewDestroy(IUiView uiView, List<IUiView> viewList)
        {
            if (uiView == null) return;

            // 父面板销毁前，级联销毁其名下所有子面板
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
        /// 彻底销毁一个子面板（不走缓存，用于父级联销毁）
        /// </summary>
        private void DestroyChildView(IUiView child)
        {
            if (child == null) return;
            _childContainerDic.Remove(child);
            _childParentDic.Remove(child);
            RemoveFromChildCache(child);
            if (null == child.View || null == child.View.gameObject) return;
            child.Quit();
            child.Dispose();
            DestroyObj(child.View.gameObject);
        }

        /// <summary>
        /// 从子面板缓存池中移除指定实例
        /// </summary>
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
        /// <para>子面板模式（isChild=true）跳过入栈与类型容器 SetParent，避免与全局生命周期双重管理。</para>
        /// </summary>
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
        /// 关闭视窗：调用 IUiDisable.Disable()（如实现）、SetActive false、缓存或销毁
        /// </summary>
        /// <param name="callDisable">是否调用无参 Disable()。参数化 CloseView 已调用带参 Disable，
        /// 此时须传 false，避免同一次关闭触发两个钩子。</param>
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

            if (!uiView.Binding.AutoDestroy || immediateDestroy || _viewStackDic[UIViewType.Cache].Contains(uiView))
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