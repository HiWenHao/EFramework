/*
 * ================================================
 * Describe:         承载UI系统的逻辑编写.
 * Author:           Alvin8412
 * CreationTime:     2026-04-03 22:11:25
 * ModifyAuthor:     Alvin8412
 * ModifyTime:       2026-12-03 16:40:00
 * ScriptVersion:    0.5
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
        void ISingleton.Init()
        {
            UICamera = new GameObject("UICamera").AddComponent<Camera>();
            UICamera.orthographic = true;
            UICamera.orthographicSize = Screen.height / 2.0f;
            UICamera.farClipPlane = 200.0f;
            UICamera.cullingMask = 1 << LayerMask.NameToLayer("UI");
            UICamera.clearFlags = CameraClearFlags.Depth;
            UICamera.transform.SetParent(transform, false);

            UniversalAdditionalCameraData ucd = UICamera.GetUniversalAdditionalCameraData();
            ucd.renderType = CameraRenderType.Overlay;
            //  挂载时机不再只有初始化一次：主相机可能尚未存在（无 MainCamera 标签的启动场景），
            //  也可能在切场景后被替换，见 Update 中的变化检测
            TryAttachUICameraToMain();

            GameObject root = new GameObject("UIRoot");
            Canvas rootCanvas = root.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            rootCanvas.worldCamera = UICamera;
            root.layer = 5;
            //  适配不走 CanvasScaler：Screen Space - Camera 画布在 scaleFactor≠1 时不再铺满相机视锥，
            //  保持 scaleFactor 恒为 1，由 DesignScale 节点做等效 ScaleWithScreenSize(Expand) 适配
            CanvasScaler cs = root.AddComponent<CanvasScaler>();
            cs.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            root.transform.SetParent(transform, false);

            //  设计缩放节点：按设计分辨率收窄 rect 并整体缩放（见 ApplyDesignScale）
            GameObject designRoot = new GameObject("DesignScale");
            RectTransform designRect = designRoot.AddComponent<RectTransform>();
            designRect.SetParent(root.transform, false);
            designRect.anchorMin = Vector2.zero;
            designRect.anchorMax = Vector2.one;
            _designScaleRect = designRect;
            ApplyDesignScale(designRect);

            //  安全区容器：视窗挂在它下面，随安全区收缩
            GameObject safeAreaRoot = new GameObject("SafeArea");
            RectTransform safeRect = safeAreaRoot.AddComponent<RectTransform>();
            safeRect.SetParent(designRect, false);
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
                trans.SetParent(safeRect, false);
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
            //  主相机变化自愈：初始化时无主相机，或切场景/运行时替换主相机后重新挂载。
            //  Unity 对 Camera.main 有缓存，逐帧比较开销可忽略
            if (Camera.main != _attachedMainCamera)
                TryAttachUICameraToMain();

            // 正交视野锚点自愈：分辨率/窗口变化时把视野校正回 "世界 = 物理像素" 映射（screenH/2）。
            // 与期望值比较、不一致才赋值，避免每帧写入；视野不依赖 scaleFactor（见 Init 锚点注释）
            if (UICamera)
            {
                float target = Screen.height / 2f;
                if (!Mathf.Approximately(UICamera.orthographicSize, target))
                    UICamera.orthographicSize = target;
            }

            // 设计缩放跟随分辨率变化
            RefreshDesignScale();

            foreach (var uiViews in _viewStackDic)
            {
                for (int i = uiViews.Value.Count - 1; i >= 0; i--)
                {
                    var uiView = uiViews.Value[i];
                    if (uiView.View == null || uiView.View.gameObject == null)
                    {
                        _viewStackDic[uiViews.Key].RemoveAt(i);
                        _autoDestroyDic.Remove(uiView);
                        //  外部销毁不走 ViewDestroy，同步释放 prefab 句柄防引用计数滞留
                        ReleasePrefabHandle(uiView);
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
                    {
                        //  已随父级外部销毁，不走 DestroyChildView：此处摘除登记并释放句柄
                        collection.Remove(child);
                        _childContainerDic.Remove(child);
                        _childParentDic.Remove(child);
                        _autoDestroyDic.Remove(child);
                        ReleasePrefabHandle(child);
                        continue;
                    }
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
            _designScaleRect = null;

            foreach (var handle in _prefabHandles.Values)
                handle?.Dispose();
            _prefabHandles.Clear();

            if (UICamera)
            {
                DestroyObj(UICamera.gameObject);
                UICamera = null;
            }

            _attachedMainCamera = null;
        }

        private static string GetAssetPath(string viewName)
        {
            return AssetsManager.Instance.CurrentSystemType == AssetsSystemType.Default
                ? EFC.Projects.AppConst.UIPrefabsPath + viewName
                : viewName;
        }

        // ============================== UI 相机挂载 ==============================
        //  Overlay 相机只有被挂进主相机的相机栈才会渲染；主相机可能在初始化时尚未存在，
        //  或在切场景后被替换，因此挂载必须在运行期可重复执行（见 Update 中的变化检测）。

        //  当前已挂载 UI 相机的主相机缓存；与 Camera.main 不一致时触发重新挂载
        private Camera _attachedMainCamera;

        /// <summary>
        /// 将 UI Overlay 相机挂载到当前主相机的相机栈；未挂载时添加，已挂载或条件不满足时跳过。
        /// <para>Attach the UI overlay camera to the current main camera stack; skip if already attached or conditions are not met.</para>
        /// </summary>
        private void TryAttachUICameraToMain()
        {
            if (!UICamera)
                return;

            Camera main = Camera.main;
            if (!main)
                return;

            UniversalAdditionalCameraData mainData = main.GetUniversalAdditionalCameraData();
            //  渲染器未就绪（场景加载早期 URP 尚未初始化）时跳过，等下一次变化检测重试
            if (null == mainData.scriptableRenderer)
                return;

            if (!mainData.cameraStack.Contains(UICamera))
                mainData.cameraStack.Add(UICamera);

            _attachedMainCamera = main;
        }

        // ============================== 设计分辨率适配 ==============================
        //  Screen Space - Camera 画布的 scaleFactor≠1 时不再铺满相机视锥，
        //  故保持画布 scaleFactor 恒为 1，由 DesignScale 节点做等效 ScaleWithScreenSize(Expand)
        //  适配：scale = S = min(screen/design)；rect 对称收窄到 screen/S（子树的布局真源，
        //  子节点锚点按父 rect 本地尺寸测量）；localScale = S。子树按设计坐标系布局，
        //  渲染时经 S 缩放铺满屏幕。缩放不能挂在 SafeArea 上（其锚点/offset 由 SafeAreaFitter 管理）。

        //  设计缩放节点（UIRoot 的子、SafeArea 的父）
        private RectTransform _designScaleRect;

        //  上次应用缩放时的屏幕尺寸（仅变化时重算）
        private Vector2 _lastDesignScaleScreen;

        /// <summary>
        /// 按设计基准分辨率计算缩放并施加到 DesignScale 节点（rect 收窄 + 整体缩放）。
        /// <para>Computes the design scale and applies it to the DesignScale node (narrowed rect + uniform scale).</para>
        /// </summary>
        private void ApplyDesignScale(RectTransform designRect)
        {
            _lastDesignScaleScreen = new Vector2(Screen.width, Screen.height);

            float scale = ComputeDesignScale();
            designRect.localScale = Vector3.one * scale;

            //  rect 收窄到 screen/S（Expand 语义：内容完整可见，必要时留白）
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            Vector2 margin = (screen - screen / scale) * 0.5f;
            designRect.offsetMin = margin;
            designRect.offsetMax = -margin;
        }

        //  分辨率变化时重算设计缩放
        private void RefreshDesignScale()
        {
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            if (screen == _lastDesignScaleScreen)
                return;
            if (_designScaleRect != null)
                ApplyDesignScale(_designScaleRect);
        }

        //  设计缩放系数：min(screen/design)
        private float ComputeDesignScale()
        {
            Vector2 design = ReadDesignResolution();
            if (design.x <= 0f || design.y <= 0f)
                return 1f;
            return Mathf.Min(Screen.width / design.x, Screen.height / design.y);
        }

        //  设计基准分辨率真源：ProjectConfig.AppConst；未配置或值非法时回落屏幕宽高（不缩放）
        private static Vector2 ReadDesignResolution()
        {
            if (!EFC.Projects || EFC.Projects.AppConst == null)
                return new Vector2(Screen.width, Screen.height);

            float w = EFC.Projects.AppConst.UIDesignWidth;
            float h = EFC.Projects.AppConst.UIDesignHeight;
            //  非法值（0/负数/NaN）会算出 NaN 缩放，整块 UI 消失且无报错线索
            if (w <= 0f || h <= 0f || float.IsNaN(w) || float.IsNaN(h))
                return new Vector2(Screen.width, Screen.height);

            return new Vector2(w, h);
        }

        private static void DestroyObj(Object obj)
        {
            Destroy(obj);
        }
    }
}