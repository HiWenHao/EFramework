/*
 * ================================================
 * Describe:         关闭视窗并向前驱页面传递参数。
 * Author:           Alvin5100
 * CreationTime:     2026-07-02 16:10:00
 * ModifyAuthor:     Alvin5100
 * ModifyTime:       2026-12-08 15:16:24
 * ScriptVersion:    0.7
 * ================================================
 */

using System;
using Cysharp.Threading.Tasks;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        /// <summary>
        /// 关闭 TCloseView 视窗，当 TCloseView 处于 Page 栈顶时，才会同时向实现对应的 <see cref="IUiEnable"/> 接口的 TEnableView 传递参数。
        /// <para>Close the TCloseView window. Only when TCloseView is at the top of the Page stack will
        /// <br/>parameters be passed simultaneously to the corresponding TEnableView that implements the <see cref="IUiEnable"/> interface.</para>
        /// </summary>
        public UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs>(TArgs args)
            where TCloseView : IUiView
            where TEnableView : IUiView, IUiEnable<TArgs>
            => CloseAndNotifyCore<TCloseView, TEnableView>(p => ((TEnableView)p).Enable(args));

        /// <inheritdoc cref="CloseViewAndNotify{TCloseView, TEnableView, TArgs}(TArgs)"/>
        public UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2>(TArgs1 a1, TArgs2 a2)
            where TCloseView : IUiView
            where TEnableView : IUiView, IUiEnable<TArgs1, TArgs2>
            => CloseAndNotifyCore<TCloseView, TEnableView>(p => ((TEnableView)p).Enable(a1, a2));

        /// <inheritdoc cref="CloseViewAndNotify{TCloseView, TEnableView, TArgs}(TArgs)"/>
        public UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3>(TArgs1 a1, TArgs2 a2, TArgs3 a3)
            where TCloseView : IUiView
            where TEnableView : IUiView, IUiEnable<TArgs1, TArgs2, TArgs3>
            => CloseAndNotifyCore<TCloseView, TEnableView>(p => ((TEnableView)p).Enable(a1, a2, a3));

        /// <inheritdoc cref="CloseViewAndNotify{TCloseView, TEnableView, TArgs}(TArgs)"/>
        public UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3, TArgs4>(
            TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4)
            where TCloseView : IUiView
            where TEnableView : IUiView, IUiEnable<TArgs1, TArgs2, TArgs3, TArgs4>
            => CloseAndNotifyCore<TCloseView, TEnableView>(p => ((TEnableView)p).Enable(a1, a2, a3, a4));

        /// <inheritdoc cref="CloseViewAndNotify{TCloseView, TEnableView, TArgs}(TArgs)"/>
        public UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(
            TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4, TArgs5 a5)
            where TCloseView : IUiView
            where TEnableView : IUiView, IUiEnable<TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>
            => CloseAndNotifyCore<TCloseView, TEnableView>(p => ((TEnableView)p).Enable(a1, a2, a3, a4, a5));

        /// <summary>
        /// 关闭 TCloseView 并对前驱执行 typed 注入的统一流程。
        /// <para>Unified flow that closes TCloseView and performs typed injection into its predecessor</para>
        /// </summary>
        private async UniTask CloseAndNotifyCore<TCloseView, TEnableView>(Action<IUiView> inject)
            where TCloseView : IUiView
            where TEnableView : IUiView
        {
            // 子面板不在 Page 栈里、没有"前驱页面"可回传：只查主栈，命中子面板会走主视图关闭路径
            // （推入 Cache 栈却仍留在子面板索引里 → 双重登记），因此这里显式不回退查子面板
            if (!TryFindActiveView<TCloseView>(out var uiView, includeChildren: false))
            {
                // 签名是 UniTask（无 bool），不提示的话调用方无法区分"视图没开"与"关掉了"
                D.Warning(
                    $"[ UiManager ] CloseViewAndNotify<{typeof(TCloseView).Name}, {typeof(TEnableView).Name}>: " +
                    $"no visible [{typeof(TCloseView).Name}] to close; nothing was notified.");
                return;
            }

            bool predecessorWasActive = false;
            if (TryGetPredecessor(uiView, out var predecessor))
            {
                predecessorWasActive = predecessor.View &&
                                       predecessor.View.gameObject &&
                                       predecessor.View.gameObject.activeSelf;
                //  恢复前驱不置顶：当前视图还在播放关闭动画，前驱置顶会遮挡动画
                ViewEnable(predecessor, bringToFront: false);
                if (predecessor is TEnableView)
                    inject(predecessor);
                else
                {
                    string enableName = typeof(TEnableView).Name;
                    D.Error(
                        $"[ UiManager ] CloseViewAndNotify<{typeof(TCloseView).Name}, {enableName}>: " +
                        $"But the predecessor is [ {predecessor.GetType().Name} ], not [ {enableName} ]. " +
                        "TEnableView must be the immediate Page predecessor of TCloseView.");
                }
            }

            if (await ViewCloseWithAnim(uiView, false, false)
                || predecessorWasActive || predecessor == null)
                return;

            // 关闭被重开取消：回滚关闭前为展示而启用的前驱，避免两个同类视图同时可见
            RollbackPredecessor(predecessor);
            D.Warning(
                $"[ UiManager ] CloseViewAndNotify<{typeof(TCloseView).Name}, {typeof(TEnableView).Name}>: " +
                $"the close of [{typeof(TCloseView).Name}] was canceled by a reopen; the predecessor was rolled back.");
        }
    }
}