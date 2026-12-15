/*
 * ================================================
 * Describe:         承载UI系统的逻辑编写.
 * Author:           Alvin8412
 * CreationTime:     2026-04-03 22:11:25
 * ModifyAuthor:     Alvin5100
 * ModifyTime:       2026-12-08 15:16:24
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
            //  未处于用户接管模式时自动挂 MainCamera；指定路径由 SetRenderCamera 负责
            if (!_cameraModeManual)
                AttachUICameraTo(Camera.main);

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

            // EventSystem 供给：current 为空（无活动实例，含未 OnEnable 场景）才自建并挂自身层级，
            // 随 UiManager 生命周期销毁；场景自带实例只认不拿、不设 parent，随场景卸载。
            // 外来实例出现后的让位（含列表尾部滞留的兜底扫描）与重建由 IUpdate.Update 逐帧维护
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                GameObject ownedEventSystem = new GameObject("EventSystem");
                ownedEventSystem.AddComponent<UnityEngine.EventSystems.EventSystem>();
                ownedEventSystem.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                ownedEventSystem.transform.SetParent(transform, false);
                _ownedEventSystem = ownedEventSystem;
            }

            _autoDestroyDic = new Dictionary<IUiView, float>();
            _childViewDic = new Dictionary<IUiView, ChildViewCollection>();
            _childCacheDic = new Dictionary<Type, List<IUiView>>();
            _childContainerDic = new Dictionary<IUiView, RectTransform>();
            _childParentDic = new Dictionary<IUiView, IUiView>();

            // 预置实例缺失时 MonoSingleton 会新建空 GameObject，序列化字段不赋值，
            // 给 Resources 一条兜底路径（仍为 null 时由动画入口提示一次）。
            // 注意：Resources 下恰好存在该资产时，原本"没配动画"的项目会开始播放动画。
            if (animationConfig == null)
                animationConfig = Resources.Load<UiAnimationConfig>("UiAnimationConfig");
        }

        void IUpdate.Update(float elapse, float realElapse)
        {
            // 上一帧标记的重建：DestroyObj 延迟到帧末，同帧重建会让场景里同时存在两个 EventSystem
            // （EventSystem.current 可能仍指向待销毁的旧实例，导致一帧输入异常），因此延后一帧
            if (_pendingEventSystemRebuild)
            {
                _pendingEventSystemRebuild = false;
                if (!UnityEngine.EventSystems.EventSystem.current)
                    RebuildOwnedEventSystem();
            }

            if (_ownedEventSystem && _ownedEventSystem.activeInHierarchy)
            {
                var current = UnityEngine.EventSystems.EventSystem.current;
                if (!current)
                {
                    DestroyObj(_ownedEventSystem);
                    _ownedEventSystem = null;
                    _pendingEventSystemRebuild = true;
                }
                else if (current.gameObject != _ownedEventSystem)
                {
                    DestroyObj(_ownedEventSystem);
                    _ownedEventSystem = null;
                }
                else if (Time.unscaledTime - _eventSystemScanTime >= EventSystemScanInterval)
                {
                    // 节流扫描：current 仍指向自建（或为空）时，确认没有其他活动实例滞留列表尾部
                    _eventSystemScanTime = Time.unscaledTime;
                    var others = UnityEngine.Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>(
                        UnityEngine.FindObjectsSortMode.None);
                    if (others.Length > 1)
                    {
                        DestroyObj(_ownedEventSystem);
                        _ownedEventSystem = null;
                    }
                }
            }
            else
            {
                // 自建已失活/被销毁：清理残留引用，再由 current 判定是否需要重建
                if (_ownedEventSystem)
                {
                    DestroyObj(_ownedEventSystem);
                    _ownedEventSystem = null;
                }

                if (!UnityEngine.EventSystems.EventSystem.current)
                    _pendingEventSystemRebuild = true;
            }

            //  用户接管模式：只做幂等挂载（覆盖渲染器晚就绪）；指定相机被销毁则清标记回退自动
            if (_cameraModeManual)
            {
                if (_renderCamera)
                    AttachUICameraTo(_renderCamera);
                else
                {
                    _cameraModeManual = false;
                    _renderCamera = null;
                }
            }
            if (!_cameraModeManual)
            {
                Camera main = Camera.main;
                if (!main)
                {
                    if (!_mainCameraMissingReported)
                    {
                        D.Error("[ UI ] Render camera is null and Camera.main is not found. Call SetRenderCamera to assign one.");
                        _mainCameraMissingReported = true;
                    }
                }
                else
                {
                    _mainCameraMissingReported = false;
                    if (main != _renderCamera)
                    {
                        DetachUICamera();
                        AttachUICameraTo(main);
                    }
                }
            }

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

            // 槽位重定位可能让已处理过的实例再次落到待处理槽位，用它保证一帧只 Update 一次
            _updatedViewBuffer.Clear();
            foreach (var uiViews in _viewStackDic)
            {
                for (int i = uiViews.Value.Count - 1; i >= 0; i--)
                {
                    var uiView = uiViews.Value[i];
                    if (!uiView.View || !uiView.View.gameObject)
                    {
                        _viewStackDic[uiViews.Key].RemoveAt(i);
                        _autoDestroyDic.Remove(uiView);
                        //  外部销毁不走 ViewDestroy，同步释放 prefab 句柄防引用计数滞留
                        ReleasePrefabHandle(uiView);
                        continue;
                    }

                    if (uiViews.Key != UIViewType.Cache)
                    {
                        // 已 SetActive(false) 但仍在栈中的视图不应再收到 Update（与 Cache 栈口径一致）
                        if (uiView.View.gameObject.activeSelf && _updatedViewBuffer.Add(uiView))
                            uiView.Update(elapse, realElapse);
                        // 槽位不变式重定位：比对“当前槽位是否还是本视图”，覆盖计数不变但内容位移的
                        // 净零变更（同帧关 N 开 N）；自身被移除则回退到栈末（for 的 i-- 推进后从新
                        // 栈顶继续处理剩余视图，栈空时自然终止）；上方已处理视图因位移跳过一次 Update
                        if (i >= uiViews.Value.Count || !ReferenceEquals(uiViews.Value[i], uiView))
                        {
                            int newIndex = uiViews.Value.IndexOf(uiView);
                            i = newIndex < 0 ? uiViews.Value.Count : newIndex;
                        }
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
            // 外层同样必须走快照：子面板 Update 内可能 AddChild 到其他父级或 CloseView 父级，
            // 直接枚举 Dictionary.ValueCollection 会让 MoveNext 抛 InvalidOperationException。
            _childCollectionBuffer.Clear();
            _childCollectionBuffer.AddRange(_childViewDic.Values);
            foreach (var collection in _childCollectionBuffer)
            {
                // 快照遍历：child.Update 内可能移除子面板，故遍历缓存快照（增删时由 ChildViewCollection 失效）
                var children = collection.GetAllSnapshot();
                for (int i = children.Length - 1; i >= 0; i--)
                {
                    var child = children[i];
                    if (!child.View || !child.View.gameObject)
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

        // 重建框架自建 EventSystem：输入模块与层级同 Init，供让位后场景实例消失或自建失活时补位 / Rebuild the framework-owned EventSystem (same input module and hierarchy as Init) to fill in after a scene instance disappears or the owned one deactivates
        private void RebuildOwnedEventSystem()
        {
            // UiManager 自身失活时重建出来的 ES 同样处于失活层级，下一帧又会被清理 → 每帧销毁重建循环
            if (!gameObject.activeInHierarchy)
                return;

            var rebuilt = new GameObject("EventSystem");
            rebuilt.AddComponent<UnityEngine.EventSystems.EventSystem>();
            rebuilt.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            rebuilt.transform.SetParent(transform, false);
            _ownedEventSystem = rebuilt;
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
            _childCollectionBuffer.Clear();
            _childCacheDic?.Clear();
            _childCacheDic = null;
            _childContainerDic?.Clear();
            _childContainerDic = null;
            _childParentDic?.Clear();
            _childParentDic = null;

            //  先恢复 SafeArea 容器锚点并移除适配器，再销毁相机，避免当帧 Canvas 引用已销毁相机
            if (_safeAreaFitter)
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

            _renderCamera = null;
            _cameraModeManual = false;
            _mainCameraMissingReported = false;
            // 与 _mainCameraMissingReported 同口径：Quit→再 Init 后重新提示/重新判定，避免沿用上一轮状态
            _pendingEventSystemRebuild = false;
            _animationConfigMissingReported = false;
        }

        private static string GetAssetPath(string viewName)
        {
            // 框架未运行（Instance 为 null）或编辑态无工程配置（EFC.Projects 恒 null）时回退到裸视图名，避免同步 NRE
            if (!EFC.IsRunning || EFC.Projects == null)
                return viewName;

            return AssetsManager.Instance.CurrentSystemType == AssetsSystemType.Default
                ? EFC.Projects.AppConst.UIPrefabsPath + viewName
                : viewName;
        }

        // ============================== UI 相机挂载 ==============================
        //  Overlay 相机只有被挂进相机的相机栈才会渲染。默认跟随 Camera.main；用户可通过
        //  SetRenderCamera 指定渲染相机，指定后不再自动跟随，清空后回退到 Camera.main。

        //  当前渲染目标相机（自动找到的 MainCamera 或用户指定的） / Current render-target camera (auto-found MainCamera or user-assigned)
        private Camera _renderCamera;

        //  是否处于用户接管模式：true 时停止自动寻找 MainCamera / Whether the user has taken over; when true, stop auto-finding MainCamera
        private bool _cameraModeManual;

        //  MainCamera 缺失只报一次，恢复后重置，避免每帧刷屏 / Report a missing MainCamera once, reset on recovery, to avoid per-frame log spam
        private bool _mainCameraMissingReported;

        /// <summary>
        /// 设置 UI 相机的渲染目标：从旧相机栈剥离后挂到新相机。
        /// 设置后框架停止自动跟随 MainCamera；传入 null 恢复自动跟随。
        /// <para>Sets the render camera for the UI overlay camera: detaches from the previous camera stack and attaches to the new one. Once set, the framework stops following MainCamera; pass null to resume auto-follow.</para>
        /// </summary>
        /// <param name="target">渲染目标相机，null 表示恢复自动跟随<para>Target render camera; null resumes auto-follow</para></param>
        public void SetRenderCamera(Camera target)
        {
            DetachUICamera();

            _renderCamera = target;
            _cameraModeManual = target != null;
            if (_cameraModeManual)
                AttachUICameraTo(target);
        }

        // 从当前渲染相机栈剥离；渲染器未就绪导致未挂载时也安全 / Detach from the current render camera stack; safe even when not attached because the renderer was not ready
        private void DetachUICamera()
        {
            if (!UICamera || !_renderCamera)
                return;
            UniversalAdditionalCameraData data = _renderCamera.GetUniversalAdditionalCameraData();
            data.cameraStack.Remove(UICamera);
        }

        // 挂载到指定相机（渲染器未就绪时跳过，Update 每帧幂等重试） / Attach to the given camera (skip if renderer not ready; Update retries idempotently each frame)
        private void AttachUICameraTo(Camera target)
        {
            if (!UICamera || !target)
                return;

            UniversalAdditionalCameraData targetData = target.GetUniversalAdditionalCameraData();
            if (null == targetData.scriptableRenderer)
                return;

            if (!targetData.cameraStack.Contains(UICamera))
                targetData.cameraStack.Add(UICamera);
        }

        // ============================== 设计分辨率适配 ==============================
        //  Screen Space - Camera 画布的 scaleFactor≠1 时不再铺满相机视锥，
        //  故保持画布 scaleFactor 恒为 1，由 DesignScale 节点做等效 ScaleWithScreenSize(Expand)
        //  适配：scale = S = min(screen/design)；rect 对称收窄到 screen/S（子树的布局真源，
        //  子节点锚点按父 rect 本地尺寸测量）；localScale = S。子树按设计坐标系布局，
        //  渲染时经 S 缩放铺满屏幕。缩放不能挂在 SafeArea 上（其锚点/offset 由 SafeAreaFitter 管理）。

        //  设计缩放节点（UIRoot 的子、SafeArea 的父） / Design-scale node (child of UIRoot, parent of SafeArea)
        private RectTransform _designScaleRect;

        //  上次应用缩放时的屏幕尺寸（仅变化时重算） / Screen size at the last scale application (recompute only on change)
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

        //  分辨率变化时重算设计缩放 / Recompute the design scale when resolution changes
        private void RefreshDesignScale()
        {
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            if (screen == _lastDesignScaleScreen)
                return;
            if (_designScaleRect != null)
                ApplyDesignScale(_designScaleRect);
        }

        //  设计缩放系数：min(screen/design) / Design scale factor: min(screen/design)
        private float ComputeDesignScale()
        {
            Vector2 design = ReadDesignResolution();
            if (design.x <= 0f || design.y <= 0f)
                return 1f;
            return Mathf.Min(Screen.width / design.x, Screen.height / design.y);
        }

        //  设计基准分辨率真源：ProjectConfig.AppConst；未配置或值非法时回落屏幕宽高（不缩放） / Source of truth for design resolution: ProjectConfig.AppConst; unconfigured or invalid values fall back to screen size (no scaling)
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