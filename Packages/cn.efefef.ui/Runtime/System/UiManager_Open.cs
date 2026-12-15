/*
 * ================================================
 * Describe:         UI视窗打开相关公开方法
 * Author:           Alvin8412
 * CreationTime:     2026-07-01 18:35:20
 * ModifyAuthor:     Alvin5100
 * ModifyTime:       2026-12-08 15:16:24
 * ScriptVersion:    0.3
 * ================================================
 */

using System;
using Cysharp.Threading.Tasks;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        /// <summary>
        /// 打开视窗, 通过<see cref="UIViewType"/>区分展示逻辑
        /// <para>Open the view and distinguish the display logic through <see cref="UIViewType"/>.</para>
        /// </summary>
        public UniTask<TView> OpenView<TView>() where TView : IUiView, new()
        {
            return OpenViewCore<TView>(null);
        }

        /// <summary>
        /// 打开视窗，并传递参数, 通过<see cref="UIViewType"/>区分展示逻辑
        /// <para>Open the view and pass the parameters, and distinguish the display logic through <see cref="UIViewType"/>.</para>
        /// <para>参数刷新(Enable)在视窗启用后、入场动画开始前执行, 面板出现首帧即为最新数据</para>
        /// </summary>
        public UniTask<TView> OpenView<TView, Targs1>(Targs1 args1)
            where TView : IUiView, IUiEnable<Targs1>, new()
        {
            return OpenViewCore<TView>(view => view.Enable(args1));
        }

        /// <inheritdoc cref="OpenView{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenView<TView, Targs1, Targs2>(Targs1 args1, Targs2 args2)
            where TView : IUiView, IUiEnable<Targs1, Targs2>, new()
        {
            return OpenViewCore<TView>(view => view.Enable(args1, args2));
        }

        /// <inheritdoc cref="OpenView{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3>(Targs1 args1, Targs2 args2, Targs3 args3)
            where TView : IUiView, IUiEnable<Targs1, Targs2, Targs3>, new()
        {
            return OpenViewCore<TView>(view => view.Enable(args1, args2, args3));
        }

        /// <inheritdoc cref="OpenView{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3, Targs4>(Targs1 args1, Targs2 args2, Targs3 args3,
            Targs4 args4)
            where TView : IUiView, IUiEnable<Targs1, Targs2, Targs3, Targs4>, new()
        {
            return OpenViewCore<TView>(view => view.Enable(args1, args2, args3, args4));
        }

        /// <inheritdoc cref="OpenView{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3, Targs4, Targs5>(Targs1 args1, Targs2 args2,
            Targs3 args3, Targs4 args4, Targs5 args5)
            where TView : IUiView, IUiEnable<Targs1, Targs2, Targs3, Targs4, Targs5>, new()
        {
            return OpenViewCore<TView>(view => view.Enable(args1, args2, args3, args4, args5));
        }

        /// <summary>
        /// 打开已有视窗实例
        /// <para>Open an existing view instance</para>
        /// </summary>
        public async UniTask<bool> OpenView(IUiView uiView)
        {
            if (uiView == null || !IsExclusiveViewType(uiView.Binding.ViewType))
                return false;
            if (uiView.Binding.IsChild)
            {
                D.Error($"[ UiManager ] {uiView.GetType().Name} is marked IsChild and cannot be opened via OpenView; use AddChild instead.");
                return false;
            }

            if (InViewList(uiView, UIViewType.Cache))
            {
                _viewStackDic[UIViewType.Cache].Remove(uiView);
                // 与 TryRecoverFromCache 保持一致：Cache 复用前复位 Transform，
                // 否则关闭动画残留的滑出位置/缩放会让界面不可见或错位。
                ResetViewTransform(uiView);
            }
            else if (!InViewList(uiView, uiView.Binding.ViewType))
                return false;

            await ViewEnableWithAnim(uiView);
            ViewCloseByTypeExcept(uiView.Binding.ViewType, uiView);
            // 快速“关→开”交错时以最新动画为准；按实际状态返回，避免返回成功但视图已被旧关闭流程关掉
            return uiView.View != null && uiView.View.gameObject != null && uiView.View.gameObject.activeSelf;
        }

        /// <summary>
        /// 视窗叠加显示方法。不关闭同类视窗，支持多实例叠加。
        /// <para>Overlay display method. Does not close similar windows, supports multiple instances.</para>
        /// </summary>
        public UniTask<TView> OpenViewOverlay<TView>() where TView : IUiView, new()
        {
            return OpenViewOverlayCore<TView>(null);
        }

        /// <summary>
        /// 视窗叠加显示方法，并传递参数。不关闭同类视窗，支持多实例叠加。
        /// <para>Overlay display method, and pass the parameters. Does not close similar windows, supports multiple instances.</para>
        /// <para>参数刷新(Enable)在视窗启用后、入场动画开始前执行, 面板出现首帧即为最新数据</para>
        /// </summary>
        public UniTask<TView> OpenViewOverlay<TView, Targs1>(Targs1 args1)
            where TView : IUiView, IUiEnable<Targs1>, new()
        {
            return OpenViewOverlayCore<TView>(view => view.Enable(args1));
        }

        /// <inheritdoc cref="OpenViewOverlay{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2>(Targs1 args1, Targs2 args2)
            where TView : IUiView, IUiEnable<Targs1, Targs2>, new()
        {
            return OpenViewOverlayCore<TView>(view => view.Enable(args1, args2));
        }

        /// <inheritdoc cref="OpenViewOverlay{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3>(Targs1 args1, Targs2 args2, Targs3 args3)
            where TView : IUiView, IUiEnable<Targs1, Targs2, Targs3>, new()
        {
            return OpenViewOverlayCore<TView>(view => view.Enable(args1, args2, args3));
        }

        /// <inheritdoc cref="OpenViewOverlay{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3, Targs4>(Targs1 args1, Targs2 args2,
            Targs3 args3, Targs4 args4)
            where TView : IUiView, IUiEnable<Targs1, Targs2, Targs3, Targs4>, new()
        {
            return OpenViewOverlayCore<TView>(view => view.Enable(args1, args2, args3, args4));
        }

        /// <inheritdoc cref="OpenViewOverlay{TView, Targs1}(Targs1)"/>
        public UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3, Targs4, Targs5>(Targs1 args1, Targs2 args2,
            Targs3 args3, Targs4 args4, Targs5 args5)
            where TView : IUiView, IUiEnable<Targs1, Targs2, Targs3, Targs4, Targs5>, new()
        {
            return OpenViewOverlayCore<TView>(view => view.Enable(args1, args2, args3, args4, args5));
        }

        #region Open Core - 打开流程核心

        /// <summary>
        /// 打开视窗核心流程: 查活跃/恢复缓存/创建 → 启用并播放入场动画 → 排他收尾
        /// <para><paramref name="enableAction"/> 在视窗启用后、入场动画开始前执行(用于传参刷新数据), 保证面板首帧即为最新数据</para>
        /// </summary>
        private async UniTask<TView> OpenViewCore<TView>(Action<TView> enableAction) where TView : IUiView, new()
        {
            // 子面板标记接口：实例化前零成本拦截，避免白 Load + Instantiate
            if (RejectChildType<TView>())
                return default;

            IUiView openView;

            if (TryFindActive<TView>(out var activeView, out var foundType) && IsExclusiveViewType(foundType))
            {
                var casted = (TView)activeView;
                await ViewEnableWithAnim(activeView, () => enableAction?.Invoke(casted));
                ViewCloseByTypeExcept(foundType, activeView);
                return (TView)activeView;
            }

            if (!TryRecoverFromCache<TView>(out openView))
                openView = ViewCreate<TView>();

            if (openView == null)
            {
                D.Error($"[ UiManager ] OpenView<{typeof(TView).Name}> failed: ViewCreate returned null");
                return default;
            }

            if (RejectIfChild(openView, typeof(TView).Name) || RejectIfCacheType(openView, typeof(TView).Name))
                return default;

            var target = (TView)openView;
            await ViewEnableWithAnim(openView, () => enableAction?.Invoke(target));

            if (IsExclusiveViewType(openView.Binding.ViewType))
                ViewCloseByTypeExcept(openView.Binding.ViewType, openView);

            return (TView)openView;
        }

        /// <summary>
        /// 叠加打开视窗核心流程: 恢复缓存/创建 → 启用并播放入场动画
        /// <para><paramref name="enableAction"/> 在视窗启用后、入场动画开始前执行(用于传参刷新数据)</para>
        /// </summary>
        private async UniTask<TView> OpenViewOverlayCore<TView>(Action<TView> enableAction) where TView : IUiView, new()
        {
            // 子面板标记接口：实例化前零成本拦截
            if (RejectChildType<TView>())
                return default;

            if (!TryRecoverFromCache<TView>(out var uiView))
                uiView = ViewCreate<TView>();

            if (uiView == null)
            {
                D.Error($"[ UiManager ] OpenViewOverlay<{typeof(TView).Name}> failed: ViewCreate returned null");
                return default;
            }

            if (RejectIfChild(uiView, typeof(TView).Name) || RejectIfCacheType(uiView, typeof(TView).Name))
                return default;

            var target = (TView)uiView;
            await ViewEnableWithAnim(uiView, () => enableAction?.Invoke(target));
            return (TView)uiView;
        }

        /// <summary>
        /// 通过标记接口在实例化前判定是否为子面板，零成本拒绝（不触发 prefab 加载）
        /// <para>Reject child views before instantiation via the marker interface, with zero prefab load.</para>
        /// </summary>
        /// <returns>true 表示已拒绝<para>True if rejected</para></returns>
        private bool RejectChildType<TView>() where TView : IUiView
        {
            if (!typeof(IUiChildView).IsAssignableFrom(typeof(TView)))
                return false;
            D.Error($"[ UiManager ] {typeof(TView).Name} implements IUiChildView and cannot be opened via OpenView; use AddChild instead.");
            return true;
        }

        /// <summary>
        /// 若视窗被标记为子面板则拒绝独立打开，并销毁刚创建的实例
        /// <para>Reject independent opening of a child view and destroy the just-created instance.</para>
        /// </summary>
        /// <returns>true 表示已拒绝<para>True if rejected</para></returns>
        private bool RejectIfChild(IUiView uiView, string viewName)
        {
            if (uiView.Binding == null || !uiView.Binding.IsChild)
                return false;
            D.Error($"[ UiManager ] {viewName} is marked IsChild and cannot be opened via OpenView; use AddChild instead.");
            DiscardCreatedView(uiView);

            return true;
        }

        /// <summary>
        /// 主视图路径拒绝 ViewType == Cache 的预制体：Cache 容器恒为 inactive，且入 Cache 栈后没有倒计时条目，
        /// 下一帧就会被销毁，打开表现为"闪一下就没了"且无任何日志。
        /// <para>Reject main-view opening of a Cache-typed prefab: the Cache container is always inactive and the
        /// view would be destroyed on the next frame without any log.</para>
        /// </summary>
        /// <returns>true 表示已拒绝<para>True if rejected</para></returns>
        private bool RejectIfCacheType(IUiView uiView, string viewName)
        {
            if (uiView.Binding == null || uiView.Binding.ViewType != UIViewType.Cache)
                return false;
            D.Error(
                $"[ UiManager ] {viewName} is configured as UIViewType.Cache and cannot be opened as a main view; set another UIViewType on its UiBinding.");
            DiscardCreatedView(uiView);

            return true;
        }

        /// <summary>
        /// 丢弃尚未入栈的实例：退出、销毁 GameObject 并释放 prefab 句柄（句柄已在 ViewCreate 登记，
        /// 不释放会让引用计数随每次拒绝泄漏）。
        /// <para>Discards an instance that has not been pushed: quits, destroys the GameObject and releases the prefab handle.</para>
        /// </summary>
        private void DiscardCreatedView(IUiView uiView)
        {
            if (uiView == null)
                return;

            _autoDestroyDic.Remove(uiView);

            if (uiView.View != null && uiView.View.gameObject != null)
            {
                uiView.Quit();
                uiView.Dispose();
                DestroyObj(uiView.View.gameObject);
            }

            ReleasePrefabHandle(uiView);
        }

        #endregion
    }
}