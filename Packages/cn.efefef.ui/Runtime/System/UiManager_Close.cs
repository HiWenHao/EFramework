/*
 * ================================================
 * Describe:         UI视窗关闭相关公开方法
 * Author:           Alvin8412
 * CreationTime:     2026-07-02 13:39:11
 * ModifyAuthor:     Alvin5100
 * ModifyTime:       2026-12-08 15:16:24
 * ScriptVersion:    0.4
 * ================================================
 */

using Cysharp.Threading.Tasks;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        /// <summary>
        /// 关闭UI视窗
        /// <para>Close the view.</para>
        /// </summary>
        public async UniTask<bool> CloseView<T>()
            where T : IUiView
        {
            if (!TryFindActiveView<T>(out var uiView))
                return false;

            return await CloseView(uiView);
        }

        /// <summary>
        /// 关闭UI视窗，并传递参数
        /// <para>Close the view and pass the parameters.</para>
        /// </summary>
        public async UniTask<bool> CloseView<T, TArgs1>(TArgs1 args1)
            where T : IUiView, IUiDisable<TArgs1>
        {
            if (!TryFindActiveView<T>(out var uiView))
                return false;

            (uiView as IUiDisable<TArgs1>).Disable(args1);
            return await CloseViewCore(uiView, true);
        }

        /// <inheritdoc cref="CloseView{T, TArgs1}(TArgs1)"/>
        public async UniTask<bool> CloseView<T, TArgs1, TArgs2>(TArgs1 args1, TArgs2 args2)
            where T : IUiView, IUiDisable<TArgs1, TArgs2>
        {
            if (!TryFindActiveView<T>(out var uiView))
                return false;

            (uiView as IUiDisable<TArgs1, TArgs2>).Disable(args1, args2);
            return await CloseViewCore(uiView, true);
        }

        /// <inheritdoc cref="CloseView{T, TArgs1}(TArgs1)"/>
        public async UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3>(TArgs1 args1, TArgs2 args2, TArgs3 args3)
            where T : IUiView, IUiDisable<TArgs1, TArgs2, TArgs3>
        {
            if (!TryFindActiveView<T>(out var uiView))
                return false;

            (uiView as IUiDisable<TArgs1, TArgs2, TArgs3>).Disable(args1, args2, args3);
            return await CloseViewCore(uiView, true);
        }

        /// <inheritdoc cref="CloseView{T, TArgs1}(TArgs1)"/>
        public async UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 args1, TArgs2 args2,
            TArgs3 args3, TArgs4 args4)
            where T : IUiView, IUiDisable<TArgs1, TArgs2, TArgs3, TArgs4>
        {
            if (!TryFindActiveView<T>(out var uiView))
                return false;

            (uiView as IUiDisable<TArgs1, TArgs2, TArgs3, TArgs4>).Disable(args1, args2, args3, args4);
            return await CloseViewCore(uiView, true);
        }

        /// <inheritdoc cref="CloseView{T, TArgs1}(TArgs1)"/>
        public async UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 args1, TArgs2 args2,
            TArgs3 args3, TArgs4 args4, TArgs5 args5)
            where T : IUiView, IUiDisable<TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>
        {
            if (!TryFindActiveView<T>(out var uiView))
                return false;

            (uiView as IUiDisable<TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>).Disable(args1, args2, args3, args4, args5);
            return await CloseViewCore(uiView, true);
        }

        /// <summary>
        /// 关闭视窗实例
        /// <para>Close the view instance.</para>
        /// </summary>
        /// <param name="uiView">要被关闭的视窗<para>The view to close</para></param>
        /// <returns>是否真的执行了关闭；关闭动画被重新打开取消时返回 false<para>Whether the close actually ran; false when canceled by a reopen</para></returns>
        public async UniTask<bool> CloseView(IUiView uiView)
            => await CloseViewCore(uiView, false);

        /// <summary>
        /// 关闭视窗的内部实现。带标志版本不公开，避免外部误传 true 却未自行调用带参 Disable
        /// 导致两个钩子都不触发。
        /// <para>Internal implementation of view closing. The flagged overload is private to prevent callers from passing true without invoking the typed Disable,</para>
        /// <para>which would leave both hooks unfired</para>
        /// </summary>
        private async UniTask<bool> CloseViewCore(IUiView uiView, bool disableAlreadyCalled)
        {
            if (null == uiView)
                return false;

            // 子面板不进全局栈：走子面板专用关闭路径（回子缓存），否则复用会失效
            if (uiView.Binding.IsChild && _childParentDic.ContainsKey(uiView))
            {
                // 关闭动画被重新打开取消时返回 false，调用方可据此区分“已关闭”与“关闭作废”
                return await CloseChildWithAnim(uiView, !disableAlreadyCalled);
            }

            bool predecessorWasActive = false;
            if (TryGetPredecessor(uiView, out var predecessor))
            {
                predecessorWasActive =
                    predecessor.View != null && predecessor.View.gameObject != null &&
                    predecessor.View.gameObject.activeSelf;
                //  恢复前驱不置顶：当前视图还在播放关闭动画，前驱置顶会遮挡动画
                ViewEnable(predecessor, bringToFront: false);
            }

            bool closed = await ViewCloseWithAnim(uiView, false, false, !disableAlreadyCalled);
            if (!closed && !predecessorWasActive)
            {
                // 关闭被重开取消：回滚关闭前为展示而启用的前驱，避免两个同类视图同时可见
                RollbackPredecessor(predecessor);
            }

            return closed;
        }

        /// <summary>
        /// 关闭被重新打开取消时，回滚关闭前为展示而启用的前驱视图（隐藏并触发 Disable 钩子），
        /// 恢复“关闭前只有被关闭视图可见”的状态。
        /// <para>When a close is canceled by a reopen, roll back the predecessor enabled for display (hide it and fire the Disable hook),</para>
        /// <para>restoring the state where only the closing view was visible before the close</para>
        /// </summary>
        private static void RollbackPredecessor(IUiView predecessor)
        {
            if (predecessor == null || predecessor.View == null || predecessor.View.gameObject == null)
                return;

            // 打开流程的 ViewCloseByTypeExcept 可能已经把它关掉；此处只处理仍可见的情况，避免重复触发 Disable
            if (!predecessor.View.gameObject.activeSelf)
                return;

            if (predecessor is IUiDisable disable)
                disable.Disable();
            predecessor.View.gameObject.SetActive(false);
        }

        /// <summary>
        /// 关闭全部视窗
        /// <para>Close all views.</para>
        /// </summary>
        /// <param name="immediateDestroy">立即销毁被关闭的视窗<para>Whether to destroy the closed view immediately</para></param>
        public async UniTask CloseAllView(bool immediateDestroy = false)
        {
            foreach (var uiViews in _viewStackDic)
                ViewCloseAllWithType(uiViews.Key, immediateDestroy, false);

            await UniTask.CompletedTask;
        }

        /// <summary>
        /// 某一类型视窗返回到首页
        /// <para>Returns the first view of the specified type.</para>
        /// </summary>
        /// <param name="uiViewType">视窗类型<para>The view type</para></param>
        public async UniTask BackToFirstViewWithType(UIViewType uiViewType)
        {
            ViewCloseAllWithType(uiViewType, false, true);
            await UniTask.CompletedTask;
        }

        /// <summary>
        /// 在所有活跃视窗栈中按类型查找实例
        /// <para>Searches for an instance by type across all active view stacks.</para>
        /// </summary>
        private bool TryFindActiveView<T>(out IUiView uiView) where T : IUiView
        {
            var allViewTypes = System.Enum.GetValues(typeof(UIViewType));
            for (int i = allViewTypes.Length - 1; i >= 0; i--)
            {
                UIViewType viewType = (UIViewType)allViewTypes.GetValue(i);
                if (viewType == UIViewType.Cache || !InViewList<T>(out uiView, viewType))
                    continue;
                return true;
            }

            uiView = null;
            return false;
        }
    }
}