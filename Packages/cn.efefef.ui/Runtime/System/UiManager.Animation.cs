/*
 * ================================================
 * Describe:      UiManager 分部类 — 视窗动画：计算滑入偏移、播放入场/退场 UniTask 动画，
 *                并提供带动画的视图启用与关闭入口。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-30 20:21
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
        // 关闭视图时取消入场动画，避免开/关两个 UniTask 并发写同一 RectTransform。
        private static readonly ConditionalWeakTable<IUiView, CancellationTokenSource> ViewAnimationCts = new();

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

        private static void EndViewAnimation(IUiView uiView, CancellationTokenSource cts)
        {
            // 只清理自己那一份：若期间已被新动画替换，不能误 dispose 新 CTS
            if (ViewAnimationCts.TryGetValue(uiView, out var current) && ReferenceEquals(current, cts))
            {
                ViewAnimationCts.Remove(uiView);
                current.Dispose();
            }
        }

        /// <summary>
        /// 依据父节点计算滑入起始偏移量
        /// </summary>
        /// <param name="type">动画类那个</param>
        /// <param name="rect">对应的UI面板实例对象</param>
        /// <returns>起始偏移量</returns>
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
        /// </summary>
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
        /// </summary>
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
        /// </summary>
        /// <param name="uiView">目标视窗</param>
        /// <param name="beforeAnim">在视窗启用后、入场动画开始前执行的回调(用于刷新面板数据), 可为null</param>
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
            finally
            {
                EndViewAnimation(uiView, cts);
            }
        }

        /// <summary>
        /// 播放退场动画后关闭视窗（仅在 reverseOnClose 为 true 时播放）
        /// </summary>
        private async UniTask ViewCloseWithAnim(IUiView uiView, bool immediateDestroy, bool onlyDisable,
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
                {
                    ViewClose(uiView, immediateDestroy, onlyDisable, callDisable);
                    return;
                }

                animationConfig.GetDurationAndCurve(uiView.Binding.ViewType, out float duration, out AnimationCurve curve);
                if (uiView.View is not null && uiView.View.gameObject.activeSelf && duration > 0f)
                    await AnimateClose(uiView.View, type, duration, curve, token);
                ViewClose(uiView, immediateDestroy, onlyDisable, callDisable);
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
        /// <param name="config">动画配置</param>
        public void SetUiAnimationConfig(UiAnimationConfig config)
        {
            animationConfig = config;
        }
    }
}