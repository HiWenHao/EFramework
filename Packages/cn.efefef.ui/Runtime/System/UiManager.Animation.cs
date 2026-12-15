/*
 * ================================================
 * Describe:      UiManager 分部类 — 视窗动画：计算滑入偏移、播放入场/退场 UniTask 动画，
 *                并提供带动画的视图启用与关闭入口。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 15:16:24
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        #region Animation - 动画相关

        // 每个视图的当前动画取消源：弱键表避免视图销毁后残留引用。
        // 关闭视图时取消入场动画，避免开/关两个 UniTask 并发写同一 RectTransform。 / Cancel the open animation on close to avoid two UniTasks writing the same RectTransform concurrently
        private static readonly ConditionalWeakTable<IUiView, CancellationTokenSource> ViewAnimationCts = new();

        /// <summary>
        /// 开始视图动画：先取消并移除该视图未完成的旧动画，再注册新的取消源。
        /// <para>Starts a view animation: cancels and removes any in-flight animation, then registers a new CTS.</para>
        /// </summary>
        /// <param name="uiView">目标视图<para>The target view</para></param>
        /// <returns>本次动画的取消源<para>The CTS for this animation</para></returns>
        private static CancellationTokenSource BeginViewAnimation(IUiView uiView)
        {
            // 同一视图的新动画开始时，先取消未完成的旧动画
            if (ViewAnimationCts.TryGetValue(uiView, out var old))
            {
                old.Cancel();
                old.Dispose();
                ViewAnimationCts.Remove(uiView);
            }

            var cts = new CancellationTokenSource();
            ViewAnimationCts.Add(uiView, cts);
            return cts;
        }

        /// <summary>
        /// 结束视图动画：仅当注册表中仍是本次 CTS 时才移除（避免误清后来替换的新动画）。
        /// <para>Ends a view animation: removes the CTS only if it is still the registered one (never clears a newer animation).</para>
        /// </summary>
        /// <param name="uiView">目标视图<para>The target view</para></param>
        /// <param name="cts">本次动画的取消源<para>The CTS of this animation</para></param>
        private static void EndViewAnimation(IUiView uiView, CancellationTokenSource cts)
        {
            // 只清理自己那一份：若期间已被新动画替换，不能误 dispose 新 CTS
            if (!ViewAnimationCts.TryGetValue(uiView, out var current) || !ReferenceEquals(current, cts)) return;
            ViewAnimationCts.Remove(uiView);
            current.Dispose();
        }

        /// <summary>
        /// 关闭动画被取消时恢复关闭前记录的姿态（anchoredPosition/localScale），而不是粗暴归零。
        /// 若已有更新的动画（如重开的入场动画）正在接管该视图，则交由该动画收尾，避免同帧写冲突。
        /// <para>When the close animation is canceled, restore the pre-close pose (anchoredPosition/localScale) instead of resetting to zero.</para>
        /// <para>If a newer animation (e.g. a reopen's open animation) has taken over the view, let it finish to avoid same-frame write conflicts</para>
        /// </summary>
        private static void RestoreTransformIfNoActiveAnimation(IUiView uiView, Vector2 anchoredPosition,
            Vector3 localScale, CancellationTokenSource closingCts)
        {
            if (!uiView?.View || !uiView.View.gameObject)
                return;

            // 当前有另一个动画在写同一视图时不再插手
            if (ViewAnimationCts.TryGetValue(uiView, out var current) && !ReferenceEquals(current, closingCts))
                return;

            uiView.View.anchoredPosition = anchoredPosition;
            uiView.View.localScale = localScale;
        }

        /// <summary>
        /// 依据父节点尺寸计算滑入起始偏移量
        /// <para>Computes the slide-in start offset from the parent's size.</para>
        /// </summary>
        /// <param name="type">动画类型<para>The animation type</para></param>
        /// <param name="rect">对应的 UI 面板实例对象<para>The UI panel RectTransform</para></param>
        /// <returns>起始偏移量<para>The start offset</para></returns>
        private static Vector2 GetSlideOffset(UiViewAnimationType type, RectTransform rect)
        {
            Vector2 parentSize = ((RectTransform)rect.parent).rect.size;
            return type switch
            {
                UiViewAnimationType.SlideFromLeft => new Vector2(-parentSize.x, 0),
                UiViewAnimationType.SlideFromRight => new Vector2(parentSize.x, 0),
                UiViewAnimationType.SlideFromTop => new Vector2(0, parentSize.y),
                UiViewAnimationType.SlideFromBottom => new Vector2(0, -parentSize.y),
                _ => Vector2.zero,
            };
        }

        /// <summary>
        /// 播放入场动画（从起始位置/缩放 → 归位）
        /// <para>Plays the open animation (from start position/scale → settled state).</para>
        /// </summary>
        /// <param name="rect">目标 RectTransform<para>The target RectTransform</para></param>
        /// <param name="type">动画类型<para>The animation type</para></param>
        /// <param name="duration">动画时长（秒）<para>Animation duration in seconds</para></param>
        /// <param name="curve">缓动曲线，为 null 时线性<para>Easing curve; linear when null</para></param>
        /// <param name="token">取消令牌<para>Cancellation token</para></param>
        private static async UniTask AnimateOpen(RectTransform rect, UiViewAnimationType type, float duration,
            AnimationCurve curve, CancellationToken token)
        {
            if (duration <= 0f) return;

            float elapsed = 0f;
            Vector2 startPos = rect.anchoredPosition;
            Vector3 startScale = rect.localScale;
            Vector2 endPos = Vector2.zero;
            Vector3 endScale = Vector3.one;

            while (elapsed < duration)
            {
                // 取消时静默退出：关闭动画已接管该 RectTransform，旧动画不能再写终值
                if (rect == null || token.IsCancellationRequested) return;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float curveValue = curve?.Evaluate(t) ?? t;

                if (type == UiViewAnimationType.Scale)
                    rect.localScale = Vector3.Lerp(startScale, endScale, curveValue);
                else
                    rect.anchoredPosition = Vector2.Lerp(startPos, endPos, curveValue);

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            if (token.IsCancellationRequested) return;
            if (type == UiViewAnimationType.Scale)
                rect.localScale = Vector3.one;
            else
                rect.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// 播放退场动画（从归位 → 滑出/缩小）
        /// <para>Plays the close animation (from settled state → slide out / shrink).</para>
        /// </summary>
        /// <param name="rect">目标 RectTransform<para>The target RectTransform</para></param>
        /// <param name="type">动画类型<para>The animation type</para></param>
        /// <param name="duration">动画时长（秒）<para>Animation duration in seconds</para></param>
        /// <param name="curve">缓动曲线，为 null 时线性<para>Easing curve; linear when null</para></param>
        /// <param name="token">取消令牌<para>Cancellation token</para></param>
        private static async UniTask AnimateClose(RectTransform rect, UiViewAnimationType type, float duration,
            AnimationCurve curve, CancellationToken token)
        {
            if (duration <= 0f) return;

            float elapsed = 0f;
            Vector2 startPos = rect.anchoredPosition;
            Vector3 startScale = rect.localScale;
            Vector2 endPos = startPos;
            Vector3 endScale;

            if (type == UiViewAnimationType.Scale)
            {
                // Scale 退场只缩放，位置保持当前值（原实现强制归零会跳变）
                endScale = Vector3.zero;
            }
            else
            {
                endPos = GetSlideOffset(type, rect);
                endScale = Vector3.one;
            }

            while (elapsed < duration)
            {
                if (rect == null || token.IsCancellationRequested) return;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float curveValue = curve?.Evaluate(t) ?? t;

                if (type == UiViewAnimationType.Scale)
                    rect.localScale = Vector3.Lerp(startScale, endScale, curveValue);
                else
                    rect.anchoredPosition = Vector2.Lerp(startPos, endPos, curveValue);

                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }

        /// <summary>
        /// 启用视窗并播放入场动画
        /// <para>Enables a view and plays its open animation.</para>
        /// </summary>
        /// <param name="uiView">目标视窗<para>The target view</para></param>
        /// <param name="beforeAnim">视窗启用后、入场动画开始前执行的回调（用于刷新面板数据），可为 null
        /// <br/>Callback after enabling and before the open animation (e.g. refresh panel data); may be null</param>
        /// <param name="isChild">是否为子面板模式<para>Whether this is a child view</para></param>
        private async UniTask ViewEnableWithAnim(IUiView uiView, Action beforeAnim = null, bool isChild = false)
        {
            var type = uiView.Binding.ViewAnimationType;
            // 无论是否播放动画，都要先取消该视图在飞的动画（可能来自上一次 Open/Close）
            var cts = BeginViewAnimation(uiView);
            // 先缓存 token：beforeAnim 回调可能重入关闭同一视图，触发 BeginViewAnimation
            // 取消并 Dispose 当前 cts；回调之后再访问 cts.Token 会抛 ObjectDisposedException。
            var token = cts.Token;
            try
            {
                if (type == UiViewAnimationType.None || animationConfig is null)
                {
                    // 配了动画却没有配置资产：整套动画子系统静默失效，提示一次（否则接入期只表现为"没有动画"）
                    if (type != UiViewAnimationType.None && !_animationConfigMissingReported)
                    {
                        _animationConfigMissingReported = true;
                        D.Warning("[ UiManager ] View [" + uiView.GetType().Name +
                                  "] requests an animation but no UiAnimationConfig is assigned; call SetUiAnimationConfig or place one at Resources/UiAnimationConfig.");
                    }

                    ViewEnable(uiView, isChild);
                    beforeAnim?.Invoke();
                    return;
                }

                animationConfig.GetDurationAndCurve(uiView.Binding.ViewType, out var duration, out var curve);
                if (duration > 0f)
                {
                    // 先 ViewEnable 完成换父（如从 Cache 容器回到显示容器），GetSlideOffset 才能按
                    // 显示容器的尺寸计算滑入偏移；否则沿用旧父节点尺寸会导致滑入距离不匹配。
                    ViewEnable(uiView, isChild);

                    if (type == UiViewAnimationType.Scale)
                        uiView.View.localScale = Vector3.zero;
                    else
                        uiView.View.anchoredPosition = GetSlideOffset(type, uiView.View);

                    beforeAnim?.Invoke();
                    await AnimateOpen(uiView.View, type, duration, curve, token);
                }
                else
                {
                    ViewEnable(uiView, isChild);
                    beforeAnim?.Invoke();
                }
            }
            catch (Exception e)
            {
                // 业务 Enable / beforeAnim 抛异常：视图已入栈、已激活，并被钉在入场动画起始姿态
                // （0 缩放 / 屏外偏移），而动画从未启动、OpenViewCore 的排他收尾也不会执行
                // → 界面卡在一个不可见的视图上，且后续 OpenView 同类型视窗会被它挡住。
                // 仅当本次 CTS 仍是注册中的那一个时才回滚：回调里重入开/关同一视图会注册新 CTS，
                // 此时视图已由新流程接管，回滚会与之打架。
                if (ViewAnimationCts.TryGetValue(uiView, out var current) && ReferenceEquals(current, cts))
                {
                    try
                    {
                        RollbackFailedViewEnable(uiView, isChild);
                    }
                    catch (Exception rollbackError)
                    {
                        // 回滚本身失败不能掩盖原始异常
                        D.Error("[ UiManager ] Rollback after failed Enable of [" + uiView.GetType().Name +
                                "] threw: " + rollbackError.Message);
                    }
                }

                D.Error("[ UiManager ] Enable of [" + uiView.GetType().Name + "] threw: " + e.Message);
                throw;
            }
            finally
            {
                EndViewAnimation(uiView, cts);
            }
        }

        /// <summary>
        /// 打开链路失败回滚：把已入栈、已激活、被钉在入场动画起始姿态的视图收回到未打开状态。
        /// <para>Rolls back a failed open: returns the pushed/activated view pinned at the open-animation start pose to the closed state.</para>
        /// </summary>
        /// <param name="uiView">目标视窗<para>The target view</para></param>
        /// <param name="isChild">是否为子面板模式<para>Whether this is a child view</para></param>
        private void RollbackFailedViewEnable(IUiView uiView, bool isChild)
        {
            if (uiView == null || uiView.View == null || uiView.View.gameObject == null) return;

            // 复位入场动画起始姿态（0 缩放 / 屏外偏移），否则回缓存或复用后界面不可见
            ResetViewTransform(uiView);

            // callDisable 传 false：Enable 已抛异常，再触发 Disable 可能二次抛出并掩盖原始异常
            if (isChild)
                CloseChildView(uiView, false);
            else
                ViewClose(uiView, true, false, false);
        }

        /// <summary>
        /// 播放退场动画后关闭视窗（仅在 reverseOnClose 为 true 时播放）
        /// <para>Plays the close animation then closes the view (only when reverseOnClose is true).</para>
        /// </summary>
        /// <param name="uiView">目标视窗<para>The target view</para></param>
        /// <param name="immediateDestroy">是否立即销毁<para>Whether to destroy immediately</para></param>
        /// <param name="onlyDisable">是否仅停用<para>Whether to only deactivate</para></param>
        /// <param name="callDisable">是否调用无参 Disable()<para>Whether to call the parameterless Disable()</para></param>
        /// <returns>是否真的执行了关闭；动画被重新打开取消时返回 false
        /// <para>Whether the close actually ran; false when canceled by a reopen</para></returns>
        private async UniTask<bool> ViewCloseWithAnim(IUiView uiView, bool immediateDestroy, bool onlyDisable,
            bool callDisable = true)
        {
            var type = uiView.Binding.ViewAnimationType;
            // 关闭时先取消入场动画，避免两个任务并发写 RectTransform
            var cts = BeginViewAnimation(uiView);
            var token = cts.Token; // 与 ViewEnableWithAnim 一致：提前缓存，避免重入时读到已 Dispose 的 CTS.Token
            try
            {
                if (type == UiViewAnimationType.None || !uiView.Binding.CloseViewReverseAnimation ||
                    animationConfig is null)
                    return ViewClose(uiView, immediateDestroy, onlyDisable, callDisable);

                animationConfig.GetDurationAndCurve(uiView.Binding.ViewType, out float duration,
                    out AnimationCurve curve);
                if (uiView.View is not null && uiView.View.gameObject.activeSelf && duration > 0f)
                {
                    // 记录关闭动画开始前的姿态，取消时按其恢复（页面可能有锚点偏移/非居中布局）
                    Vector2 startPosition = uiView.View.anchoredPosition;
                    Vector3 startScale = uiView.View.localScale;
                    await AnimateClose(uiView.View, type, duration, curve, token);
                    // 关闭动画期间被“重新打开”取消：以最新 token 为准，本次关闭作废。
                    // 否则会把刚重新启用的视图隐藏/销毁，而 OpenView 已经返回成功。
                    if (token.IsCancellationRequested)
                    {
                        RestoreTransformIfNoActiveAnimation(uiView, startPosition, startScale, cts);
                        return false;
                    }
                }

                return ViewClose(uiView, immediateDestroy, onlyDisable, callDisable);
            }
            finally
            {
                EndViewAnimation(uiView, cts);
            }
        }

        #endregion

        /// <summary>
        /// 设置UI动画配置
        /// <para>Set UI animation config</para>
        /// </summary>
        /// <param name="config">动画配置<para>The animation config</para></param>
        public void SetUiAnimationConfig(UiAnimationConfig config)
        {
            animationConfig = config;
        }
    }
}