/*
 * ================================================
 * Describe:         承载UI系统的逻辑编写.
 * Author:           Alvin8412
 * CreationTime:     2026-04-03 22:11:25
 * ModifyAuthor:     Alvin8412
 * ModifyTime:       2026-07-02
 * ScriptVersion:    0.3
 * ===============================================
 */

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using EasyFramework.Managers.Assets;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        // 缓存正交相机上次使用的屏幕高度，仅在分辨率变化时重算，避免每帧赋值
        private int _lastOrthoScreenHeight;

        void ISingleton.Init()
        {
            UICamera = new GameObject("UICamera").AddComponent<Camera>();
            UICamera.orthographic = true;
            UICamera.orthographicSize = Screen.height / 2.0f;
            _lastOrthoScreenHeight = Screen.height;
            UICamera.farClipPlane = 200.0f;
            UICamera.cullingMask = 1 << LayerMask.NameToLayer("UI");
            UICamera.clearFlags = CameraClearFlags.Depth;
            UICamera.transform.SetParent(transform, false);

            UniversalAdditionalCameraData ucd = UICamera.GetUniversalAdditionalCameraData();
            ucd.renderType = CameraRenderType.Overlay;
            if (null != Camera.main)
            {
                UniversalAdditionalCameraData ucdMain = Camera.main.GetUniversalAdditionalCameraData();
                if (null != ucdMain.scriptableRenderer)
                    ucdMain.cameraStack.Add(UICamera);
            }

            GameObject root = new GameObject("UIRoot");
            root.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceCamera;
            root.GetComponent<Canvas>().worldCamera = UICamera;
            root.layer = 5;
            CanvasScaler cs = root.AddComponent<CanvasScaler>();
            cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            cs.referenceResolution = new Vector2(Screen.width, Screen.height);
            cs.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            root.transform.SetParent(transform, false);

            //  安全区容器：作为 UIRoot 的子节点，所有视窗挂在它下面，随安全区收缩
            GameObject safeAreaRoot = new GameObject("SafeArea");
            RectTransform safeRect = safeAreaRoot.AddComponent<RectTransform>();
            safeRect.SetParent(root.transform, false);
            safeRect.anchorMin = Vector2.zero;
            safeRect.anchorMax = Vector2.one;
            safeRect.offsetMin = Vector2.zero;
            safeRect.offsetMax = Vector2.zero;
            _uiRootRect = safeRect;
            ApplySafeArea();

            int typeCount = System.Enum.GetValues(typeof(UIViewType)).Length;
            _viewStackDic = new Dictionary<UIViewType, List<IUiView>>();
            _viewParentDic = new Dictionary<UIViewType, Transform>(typeCount);
            for (int i = 0; i < typeCount; i++)
            {
                UIViewType viewType = (UIViewType)i;
                Transform trans = new GameObject($"ViewType{i}-{viewType}").transform;
                trans.SetParent(safeRect);
                trans.gameObject.SetActive(i != 0);
                trans.gameObject.layer = LayerMask.NameToLayer("UI");
                RectTransform rect = trans.gameObject.AddComponent<RectTransform>();
                rect.sizeDelta = Vector2.zero;
                rect.anchorMax = Vector3.one;
                rect.anchorMin = Vector3.zero;
                rect.localPosition = Vector3.zero;

                _viewParentDic.Add(viewType, rect);
                _viewStackDic.Add(viewType, new List<IUiView>());

                if (i == 0) continue;
                Canvas cv = rect.gameObject.AddComponent<Canvas>();
                rect.gameObject.AddComponent<CanvasGroup>();
                cv.overrideSorting = true;
                cv.sortingOrder = i * 1000;
                // 所有非 Cache 层都要射线检测：Cache(i==0) 已在上面 continue。
                // 原条件 i != typeCount-1 排除了 Popup（枚举最后一项），导致弹窗内按钮不可点击。
                rect.gameObject.AddComponent<GraphicRaycaster>();
            }

            GameObject eventSystem = UnityEngine.EventSystems.EventSystem.current?.gameObject;
            if (!eventSystem)
            {
                eventSystem = new GameObject("EventSystem");
                eventSystem.AddComponent<UnityEngine.EventSystems.EventSystem>();
                eventSystem.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            }

            eventSystem.transform.parent = transform;

            _autoDestroyDic = new Dictionary<IUiView, float>();
            _childViewDic = new Dictionary<IUiView, ChildViewCollection>();
            _childCacheDic = new Dictionary<Type, List<IUiView>>();
            _childContainerDic = new Dictionary<IUiView, RectTransform>();
            _childParentDic = new Dictionary<IUiView, IUiView>();
        }

        void IUpdate.Update(float elapse, float realElapse)
        {
            // 分辨率/窗口尺寸变化时同步正交相机视野（1 像素 = 1 世界单位），避免缩放后视野不对
            if (UICamera != null && _lastOrthoScreenHeight != Screen.height)
            {
                _lastOrthoScreenHeight = Screen.height;
                UICamera.orthographicSize = Screen.height / 2.0f;
            }

            foreach (var uiViews in _viewStackDic)
            {
                for (int i = uiViews.Value.Count - 1; i >= 0; i--)
                {
                    var uiView = uiViews.Value[i];
                    if (uiView.View == null || uiView.View.gameObject == null)
                    {
                        _viewStackDic[uiViews.Key].RemoveAt(i);
                        _autoDestroyDic.Remove(uiView);
                        continue;
                    }

                    if (uiViews.Key != UIViewType.Cache)
                    {
                        uiView.Update(elapse, realElapse);
                        continue;
                    }

                    if (_autoDestroyDic.TryGetValue(uiView, out float remaining))
                    {
                        // 与子面板缓存倒计时统一：使用 timeScale 无关的真实时间，暂停时同样到期
                        remaining -= realElapse;
                        _autoDestroyDic[uiView] = remaining;
                        if (remaining > 0.0f)
                            continue;
                        ViewDestroy(uiView, uiViews.Value);
                    }
                    else
                    {
                        ViewDestroy(uiView, uiViews.Value);
                    }
                }
            }

            // 子面板不进全局栈，单独轮询其 Update
            foreach (var collection in _childViewDic.Values)
            {
                // 快照遍历：child.Update 内可能移除子面板，故遍历缓存快照（增删时由 ChildViewCollection 失效）
                var children = collection.GetAllSnapshot();
                for (int i = children.Length - 1; i >= 0; i--)
                {
                    var child = children[i];
                    if (child.View == null || child.View.gameObject == null)
                        continue;
                    child.Update(elapse, realElapse);
                }
            }

            // 子面板缓存的销毁倒计时（子面板不进 Cache 栈，需单独推进）
            // 用 realElapse 与 UI 动画的 unscaledDeltaTime 对齐，暂停（timeScale=0）时仍按真实时间到期
            UpdateChildCacheAutoDestroy(realElapse);
        }

        void ISingleton.Quit()
        {
            CloseAllView(true).Forget();

            // 全局 View 销毁时会级联销毁其子面板；此处兜底清理可能残留的游离子面板（父已不在栈中）
            if (_childViewDic != null)
            {
                foreach (var collection in _childViewDic.Values)
                {
                    // 用快照遍历：DestroyChildView 会修改 child 相关字典与 collection.All
                    var children = new List<IUiView>(collection.All);
                    for (int i = children.Count - 1; i >= 0; i--)
                    {
                        DestroyChildView(children[i]);
                    }
                }
            }

            _viewStackDic?.Clear();
            _viewStackDic = null;
            _viewParentDic?.Clear();
            _viewParentDic = null;
            _autoDestroyDic?.Clear();
            _autoDestroyDic = null;

            _childViewDic?.Clear();
            _childViewDic = null;
            _childCacheDic?.Clear();
            _childCacheDic = null;
            _childContainerDic?.Clear();
            _childContainerDic = null;
            _childParentDic?.Clear();
            _childParentDic = null;

            //  先恢复 SafeArea 容器锚点并移除适配器，再销毁相机，避免当帧 Canvas 引用已销毁相机
            if (_safeAreaFitter != null)
            {
                _safeAreaFitter.Restore();
                DestroyObj(_safeAreaFitter);
                _safeAreaFitter = null;
            }

            _uiRootRect = null;

            if (UICamera != null)
            {
                DestroyObj(UICamera.gameObject);
                UICamera = null;
            }
        }

        private static string GetAssetPath(string viewName)
        {
            return AssetsManager.Instance.CurrentSystemType == AssetsSystemType.Default
                ? EFC.Projects.AppConst.UIPrefabsPath + viewName
                : viewName;
        }

        private static void DestroyObj(Object obj)
        {
            Destroy(obj);
        }
    }
}