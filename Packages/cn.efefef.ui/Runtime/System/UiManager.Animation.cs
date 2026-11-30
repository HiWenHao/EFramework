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
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        #region Animation - 动画相关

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
            AnimationCurve curve)
        {
            if (duration <= 0f) return;

            float elapsed = 0f;
            Vector2 startPos = rect.anchoredPosition;
            Vector3 startScale = rect.localScale;
            Vector2 endPos = Vector2.zero;
            Vector3 endScale = Vector3.one;

            while (elapsed < duration)
            {
                if (rect == null) return;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float curveValue = curve?.Evaluate(t) ?? t;

                if (type == UiViewAnimationType.Scale)
                    rect.localScale = Vector3.Lerp(startScale, endScale, curveValue);
                else
                    rect.anchoredPosition = Vector2.Lerp(startPos, endPos, curveValue);

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            if (type == UiViewAnimationType.Scale)
                rect.localScale = Vector3.one;
            else
                rect.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// 播放退场动画（从归位 → 滑出/缩小）
        /// </summary>
        private static async UniTask AnimateClose(RectTransform rect, UiViewAnimationType type, float duration,
            AnimationCurve curve)
        {
            if (duration <= 0f) return;

            float elapsed = 0f;
            Vector2 startPos = Vector2.zero;
            Vector3 startScale = Vector3.one;
            Vector2 endPos;
            Vector3 endScale;

            if (type == UiViewAnimationType.Scale)
            {
                endPos = Vector2.zero;
                endScale = Vector3.zero;
            }
            else
            {
                endPos = GetSlideOffset(type, rect);
                endScale = Vector3.one;
            }

            while (elapsed < duration)
            {
                if (rect == null) return;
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
            if (type == UiViewAnimationType.None || animationConfig is null)
            {
                ViewEnable(uiView, isChild);
                beforeAnim?.Invoke();
                return;
            }

            animationConfig.GetDurationAndCurve(uiView.Binding.ViewType, out var duration, out var curve);
            if (duration > 0f)
            {
                if (type == UiViewAnimationType.Scale)
                    uiView.View.localScale = Vector3.zero;
                else
                    uiView.View.anchoredPosition = GetSlideOffset(type, uiView.View);

                ViewEnable(uiView, isChild);
                beforeAnim?.Invoke();
                await AnimateOpen(uiView.View, type, duration, curve);
            }
            else
            {
                ViewEnable(uiView, isChild);
                beforeAnim?.Invoke();
            }
        }

        /// <summary>
        /// 播放退场动画后关闭视窗（仅在 reverseOnClose 为 true 时播放）
        /// </summary>
        private async UniTask ViewCloseWithAnim(IUiView uiView, bool immediateDestroy, bool onlyDisable)
        {
            var type = uiView.Binding.ViewAnimationType;
            if (type == UiViewAnimationType.None || !uiView.Binding.CloseViewReverseAnimation ||
                animationConfig is null)
            {
                ViewClose(uiView, immediateDestroy, onlyDisable);
                return;
            }

            animationConfig.GetDurationAndCurve(uiView.Binding.ViewType, out float duration, out AnimationCurve curve);
            if (uiView.View is not null && uiView.View.gameObject.activeSelf && duration > 0f)
                await AnimateClose(uiView.View, type, duration, curve);
            ViewClose(uiView, immediateDestroy, onlyDisable);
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