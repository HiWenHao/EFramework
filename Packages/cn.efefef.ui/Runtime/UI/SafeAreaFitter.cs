/*
 * ================================================
 * Describe:        Adapts a RectTransform to the device safe area.
 * Author:          Alvin5100
 * CreationTime:    2026-11-23 18:45:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.1
 * ===============================================
 */

using UnityEngine;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 安全区适配器：把 RectTransform 的锚点限制在 Screen.safeArea 内，避开刘海、挖孔与手势条。
    /// <para>Fits a RectTransform into Screen.safeArea to avoid notches, cutouts and gesture bars.</para>
    /// </summary>
    /// <remarks>
    /// 只改锚点与偏移，不改缩放，因此子节点布局会自动跟随。
    /// 屏幕尺寸或安全区变化时（旋转屏幕、分屏）在 Update 中自动重新计算。
    /// 锚点按 Screen.safeArea / Screen 的比例换算，隐含假设父节点是全屏 Canvas 的直接子节点；
    /// 挂在嵌套面板或 WorldSpace Canvas 下时换算结果不正确。
    /// <para>Only anchors and offsets are changed, so child layouts follow automatically.
    /// Anchors are computed from Screen.safeArea / Screen ratios, which assumes the parent is a direct child of a
    /// full-screen Canvas; nested panels and WorldSpace canvases give wrong results.</para>
    /// </remarks>
    [AddComponentMenu("UI/Safe Area Fitter", 105)]
    [RequireComponent(typeof(RectTransform))]
    [DisallowMultipleComponent]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        /// <summary>是否随屏幕变化自动刷新 <para>Whether to refresh automatically on screen changes</para></summary>
        [SerializeField] private bool autoRefresh = true;

        //  全屏基准锚点：禁用或安全区无效时恢复为全屏拉伸 / Full-screen baseline anchors: restore to full-screen stretch when disabled or the safe area is invalid
        private static readonly Vector2 FullMinAnchor = Vector2.zero;
        private static readonly Vector2 FullMaxAnchor = Vector2.one;

        // 缓存的 RectTransform / Cached RectTransform
        private RectTransform _rect;
        // 上次应用时的屏幕尺寸 / Screen size at the last application
        private Vector2 _lastScreenSize;
        // 上次应用时的安全区矩形 / Safe-area rect at the last application
        private Rect _lastSafeArea;
        // 当前是否已应用安全区 / Whether the safe area is currently applied
        private bool _applied;
        // 首次应用前的原始锚点与偏移，Restore 用它还原设计师的布局 / Original anchors and offsets before the first apply, used by Restore
        private bool _hasOriginalLayout;
        private Vector2 _originalAnchorMin;
        private Vector2 _originalAnchorMax;
        private Vector2 _originalOffsetMin;
        private Vector2 _originalOffsetMax;

        private void Awake()
        {
            _rect = (RectTransform)transform;
        }

        private void OnEnable()
        {
            Apply();
        }

        private void OnDisable()
        {
            Restore();
        }

        private void Update()
        {
            if (!autoRefresh)
                return;

            //  仅在屏幕尺寸或安全区变化时重算，避免每帧写 Transform
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            if (screen == _lastScreenSize && Screen.safeArea == _lastSafeArea)
                return;

            Apply();
        }

        /// <summary>
        /// 立即按当前安全区刷新锚点。编辑期调用直接忽略，避免改写预制体 / 场景里设计师摆好的布局。
        /// <para>Immediately refreshes anchors according to the current safe area. Calls in the editor are ignored
        /// so that the layout authored in prefabs and scenes is never rewritten.</para>
        /// </summary>
        public void Apply()
        {
            //  编辑期挂载 / 勾选组件同样会触发 OnEnable，此时写锚点会污染资产并让原始布局缓存失去意义
            if (!Application.isPlaying)
                return;

            if (_rect == null)
                _rect = (RectTransform)transform;

            CacheOriginalLayout();

            Rect safe = Screen.safeArea;
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            _lastSafeArea = safe;
            _lastScreenSize = screen;

            //  非全屏或零尺寸时退回原始拉伸，避免除零
            if (screen.x <= 0f || screen.y <= 0f || safe.width <= 0f || safe.height <= 0f)
            {
                Restore();
                return;
            }

            Vector2 min = new Vector2(safe.xMin / screen.x, safe.yMin / screen.y);
            Vector2 max = new Vector2(safe.xMax / screen.x, safe.yMax / screen.y);
            _rect.anchorMin = min;
            _rect.anchorMax = max;
            _rect.offsetMin = Vector2.zero;
            _rect.offsetMax = Vector2.zero;
            _applied = true;
        }

        /// <summary>
        /// 恢复为首次应用前的锚点与偏移（未记录到原始布局时回退为全屏拉伸）。编辑期调用直接忽略。
        /// <para>Restores the anchors and offsets captured before the first apply (falls back to full-screen stretch).
        /// Calls in the editor are ignored.</para>
        /// </summary>
        public void Restore()
        {
            //  编辑期取消勾选 / 删除组件会触发 OnDisable，此时写回同样会标脏资产
            if (!Application.isPlaying)
                return;

            if (_rect == null || !_applied)
                return;

            if (_hasOriginalLayout)
            {
                _rect.anchorMin = _originalAnchorMin;
                _rect.anchorMax = _originalAnchorMax;
                _rect.offsetMin = _originalOffsetMin;
                _rect.offsetMax = _originalOffsetMax;
            }
            else
            {
                _rect.anchorMin = FullMinAnchor;
                _rect.anchorMax = FullMaxAnchor;
                _rect.offsetMin = Vector2.zero;
                _rect.offsetMax = Vector2.zero;
            }

            _applied = false;
        }

        //  首次应用前记录原始布局：Restore 不能硬编码全屏，否则会把设计师的布局永久改掉
        private void CacheOriginalLayout()
        {
            if (_hasOriginalLayout || _rect == null)
                return;

            _originalAnchorMin = _rect.anchorMin;
            _originalAnchorMax = _rect.anchorMax;
            _originalOffsetMin = _rect.offsetMin;
            _originalOffsetMax = _rect.offsetMax;
            _hasOriginalLayout = true;
        }
    }
}