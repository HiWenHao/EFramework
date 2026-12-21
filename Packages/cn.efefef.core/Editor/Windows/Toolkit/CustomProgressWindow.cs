/*
 * ================================================
 * Describe:        自定义进度窗口，用于展示批量操作的执行进度。
 * Author:          Alvin8412
 * CreationTime:    2026-04-15 18:02:04
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 17:10:00
 * ScriptVersion:   0.7
 * ===============================================
 */

using System;
using EasyFramework.Edit.Windows;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 自定义进度窗口，展示批量操作的执行进度。
    /// 绿色段 = 已确认完成，蓝色段 = 呼吸中的处理尾巴。
    /// <para>用法：<see cref="ShowWindow"/> 打开 → <see cref="UpdateInfo"/> 更新进度 → <see cref="CloseWindow"/> 关闭。</para>
    /// <para>同时只允许存在一个进度窗口；支持取消按钮回调。</para>
    /// </summary>
    public class CustomProgressWindow : EditorWindowBase
    {
        #region 静态常量

        /// <summary>静态单例引用，同时只允许一个进度窗口。</summary>
        private static CustomProgressWindow _window;

        private const float PingPongSpeed = 0.55f;  // 呼吸动画速度（往返周期约 3.6s）
        private const float LerpCatchSpeed = 6f;    // 显示进度追真实进度的 lerp 速度
        private const float TailAmplitude = 0.16f;  // 固定呼吸振幅（条宽的 16%）
        private const float ConfirmSpeed = 0.5f;    // 绿色确认追赶速度（units/sec）
        private const float PingPongMin = 0.04f;    // 纯呼吸模式最低位置
        private const float PingPongMax = 0.98f;    // 纯呼吸模式最高位置

        private const float WindowMaxWidth = 450f;
        private const float WindowMaxHeight = 160f;
        private const float WindowMinWidth = 380f;
        private const float WindowMinHeight = 130f;

        private static readonly string[] AnimDots =
        {
            "*-------", "-*------", "--*-----", "---*----",
            "----*---", "-----*--", "------*-", "-------*",
            "------*-", "-----*--", "----*---", "---*----",
            "--*-----", "-*------",
        };

        #endregion

        #region 实例字段

        private int _totalCount;            // 总任务数
        private int _currentCount;          // 当前已完成数（由 UpdateInfo 写入）
        private float _realProgress;        // 真实进度（currentCount / totalCount）
        private float _confirmedProgress;   // 绿色段视觉位置（平滑追赶 _realProgress）
        private float _displayProgress;     // 蓝色尾巴右边缘位置
        private bool _isInternalProcessing; // 是否正在处理中
        private bool _hasRealProgress;      // 是否有真实进度上报

        private double _lastRepaintTime;    // 上一帧时间戳
        private double _animStartTime;      // 动画起始时间戳
        private float _breathAlpha;         // 蓝色尾巴当前 alpha（0.45↔1.0 脉冲）
        private Action<bool> _cancelCallback; // 取消按钮回调

        #endregion

        #region 生命周期

        /// <summary>
        /// 每帧 Tick
        /// 蓝尾在 [confirmed, confirmed+amplitude] 间摆动，空间压缩时等比例加速保持视觉速度恒定。
        /// </summary>
        private void OnEditorTick()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = (float)(now - _lastRepaintTime);
            _lastRepaintTime = now;
            if (dt > 0.1f) dt = 0.1f;

            if (_hasRealProgress)
            {
                // 绿色段平滑追赶真实进度
                float confirmStep = ConfirmSpeed * dt;
                _confirmedProgress = Mathf.MoveTowards(_confirmedProgress, _realProgress, confirmStep);

                // 蓝尾可用空间 & 有效振幅
                float available = 1f - _confirmedProgress;
                float effectiveAmplitude = Mathf.Min(TailAmplitude, available);

                // 速度补偿：空间压缩时等比例加速 PingPong 频率
                float speedScale = TailAmplitude / Mathf.Max(effectiveAmplitude, 0.01f);
                float adjustedSpeed = PingPongSpeed * speedScale;
                float breath = Mathf.PingPong((float)(now * adjustedSpeed), 1f);

                // 蓝尾右边缘（永不超过 1.0）
                float target = _confirmedProgress + breath * effectiveAmplitude;
                float step = Mathf.Max(LerpCatchSpeed * dt, 0.01f);
                _displayProgress = Mathf.MoveTowards(_displayProgress, target, step);

                // alpha 脉冲：振幅充足时正常呼吸，压缩时减弱避免闪烁
                float breathForAlpha = Mathf.PingPong((float)(now * PingPongSpeed), 1f);
                float alphaScale = Mathf.Clamp01(effectiveAmplitude / TailAmplitude);
                _breathAlpha = Mathf.Lerp(0.45f, 0.45f + 0.55f * alphaScale, breathForAlpha);
            }
            else
            {
                // 纯呼吸模式：全蓝在 4%~92% 间摆动
                float breath = Mathf.PingPong((float)(now * PingPongSpeed), 1f);
                float target = Mathf.Lerp(PingPongMin, PingPongMax, breath);
                float step = Mathf.Max(LerpCatchSpeed * dt, 0.01f);
                _displayProgress = Mathf.MoveTowards(_displayProgress, target, step);
                _breathAlpha = Mathf.Lerp(0.45f, 1f, breath);
            }

            Repaint();
        }

        private void OnDestroy()
        {
            // 走到这里说明不是 CloseWindow 关的（那条路径已先 Cleanup）：用户直接关窗 / 域重载 / 退出编辑器，
            // 任务都没有正常完成，按"用户取消"通知业务
            Cleanup(true);
        }

        /// <summary>
        /// ESC 按下时走与「取消」按钮一致的逻辑：先触发取消回调再关闭，避免基类默认的裸 Close 跳过回调。
        /// <para>On Escape, run the same path as the Cancel button: invoke the cancel callback then close,
        /// instead of the base's default bare Close which would skip the callback.</para>
        /// </summary>
        protected override void OnEscapePressed()
        {
            CloseWindow(true);
        }

        #endregion

        #region GUI 绘制

        /// <summary>
        /// 绘制状态行：本地化文本 + 计数 + 动画点序列。
        /// </summary>
        private void DrawStatusLine()
        {
            double elapsed = EditorApplication.timeSinceStartup - _animStartTime;
            // C04-233：elapsed 为负（时钟回拨）时余数也是负 → AnimDots[dotIdx] 越界；归一到 [0, Length)
            int dotIdx = (int)(elapsed * 6.0) % AnimDots.Length;
            if (dotIdx < 0)
                dotIdx += AnimDots.Length;

            string status;
            if (_hasRealProgress && _totalCount > 0)
                status = $"  {LC.Combine("PleaseWaitMoment")}  {_currentCount} / {_totalCount} {AnimDots[dotIdx]}";
            else
                status = $"  {LC.Combine("PleaseWaitMoment")}  {AnimDots[dotIdx]}";

            EditorGUILayout.LabelField(status, GUIUtils.ProgressStatusLabel, GUILayout.Height(20));
        }

        /// <summary>
        /// 绘制双色进度条。绿色段 = 已确认进度，蓝色段 = 呼吸尾巴。
        /// </summary>
        private void DrawProgressBar()
        {
            Rect r = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.Height(18));
            float barW = r.width;

            EditorGUI.DrawRect(r, GUIUtils.ProgressBg);

            float confirmedDisplay = Mathf.Clamp01(_confirmedProgress);

            // 近完成 → 全绿，无蓝尾
            if (_hasRealProgress && confirmedDisplay >= 0.995f)
            {
                EditorGUI.DrawRect(new Rect(r.x, r.y, barW, r.height), GUIUtils.ProgressGreen);
                EditorGUI.DrawRect(new Rect(r.x, r.y, barW, 1.5f), GUIUtils.ProgressGreenGlow);
                EditorGUI.DrawRect(new Rect(r.x, r.y, barW, 1.5f), GUIUtils.ProgressHighlight);
            }
            else
            {
                float filledW = barW * Mathf.Clamp01(_displayProgress);

                if (filledW > 0f)
                {
                    float confirmedW = _hasRealProgress ? barW * confirmedDisplay : 0f;

                    // 绿色段
                    if (confirmedW > 0f)
                    {
                        EditorGUI.DrawRect(new Rect(r.x, r.y, confirmedW, r.height), GUIUtils.ProgressGreen);
                        EditorGUI.DrawRect(new Rect(r.x, r.y, confirmedW, 1.5f), GUIUtils.ProgressGreenGlow);
                    }

                    // 蓝色段
                    float tailW = filledW - confirmedW;
                    if (tailW > 0f)
                    {
                        Color tailColor = GUIUtils.ProgressBlue;
                        tailColor.a = _breathAlpha;
                        EditorGUI.DrawRect(new Rect(r.x + confirmedW, r.y, tailW, r.height), tailColor);

                        Color hlColor = GUIUtils.ProgressBlueGlow;
                        hlColor.a = _breathAlpha * 0.6f;
                        EditorGUI.DrawRect(new Rect(r.x + confirmedW, r.y, tailW, 1.5f), hlColor);
                    }

                    // 整条顶部高光
                    EditorGUI.DrawRect(new Rect(r.x, r.y, filledW, 1.5f), GUIUtils.ProgressHighlight);
                }
            }

            // 边框
            DrawProgressBarBorder(r, barW);
        }

        private static void DrawProgressBarBorder(Rect r, float barW)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, barW, 1f), GUIUtils.ProgressBorder);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1f, barW, 1f), GUIUtils.ProgressBorder);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 1f, r.height), GUIUtils.ProgressBorder);
            EditorGUI.DrawRect(new Rect(r.xMax - 1f, r.y, 1f, r.height), GUIUtils.ProgressBorder);
        }

        protected override void OnSmartGUI()
        {
            GUILayout.Space(18);
            DrawStatusLine();
            GUILayout.Space(18);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(10);
            DrawProgressBar();
            GUILayout.Space(10);
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(12);

            if (_cancelCallback != null)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(LC.Combine("Cancel"), GUILayout.Width(100), GUILayout.Height(24)))
                    CloseWindow(true);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }

            GUILayout.FlexibleSpace();
        }

        #endregion

        #region 清理

        /// <summary>
        /// 清理窗口状态并通知业务。
        /// <para>Cleans up window state and notifies the business callback.</para>
        /// </summary>
        /// <param name="userCancelled">true = 用户取消（取消按钮 / ESC / 直接关窗）；false = 任务正常完成后由 <see cref="CloseWindow()"/> 关闭
        /// <para>true when the user cancelled (Cancel button / ESC / closing the window directly); false when the task completed normally</para></param>
        private void Cleanup(bool userCancelled)
        {
            if (!_isInternalProcessing)
                return;

            _displayProgress = 0f;
            _confirmedProgress = 0f;
            _realProgress = 0f;
            _hasRealProgress = false;
            _isInternalProcessing = false;
            _cancelCallback?.Invoke(userCancelled);
            _cancelCallback = null;
            EditorApplication.update -= OnEditorTick;
        }

        #endregion

        #region 公开 API

        /// <summary>
        /// 打开进度窗口。同时只允许存在一个，已有窗口在运行中时返回 false。
        /// </summary>
        /// <param name="title">窗口标题</param>
        /// <param name="cancelCallback">窗口关闭回调；参数 <c>true</c> = 用户取消（取消按钮 / ESC / 直接关窗），
        /// <c>false</c> = 任务正常完成后由 <see cref="CloseWindow()"/> 关闭
        /// <para>Window-closed callback; <c>true</c> when the user cancelled (Cancel button / ESC / closing the window
        /// directly), <c>false</c> when the task completed normally and <see cref="CloseWindow()"/> closed it</para></param>
        /// <returns>true 表示成功打开；false 表示已有窗口运行中</returns>
        public static bool ShowWindow(string title, Action<bool> cancelCallback)
        {
            if (_window != null && _window._isInternalProcessing)
            {
                _window.Focus();
                return false;
            }

            _window = GetWindow<CustomProgressWindow>(true, title);
            if (_window == null)
                return false;

            EditorApplication.update += _window.OnEditorTick;
            _window._cancelCallback = cancelCallback;
            _window._isInternalProcessing = true;
            _window._realProgress = 0f;
            _window._confirmedProgress = 0f;
            _window._displayProgress = 0f;
            _window._hasRealProgress = false;
            _window._lastRepaintTime = EditorApplication.timeSinceStartup;
            _window._animStartTime = EditorApplication.timeSinceStartup;

            Rect mainPos = EditorGUIUtility.GetMainWindowPosition();
            _window.position = new Rect(
                mainPos.x + (mainPos.width - WindowMaxWidth) * 0.5f,
                mainPos.y + (mainPos.height - WindowMaxHeight) * 0.15f,
                WindowMaxWidth, WindowMaxHeight);
            _window.maxSize = new Vector2(WindowMaxWidth, WindowMaxHeight);
            _window.minSize = new Vector2(WindowMinWidth, WindowMinHeight);
            // C04-233：GetWindow<T>(true, title) 已显示窗口，原 ShowUtility() 是重复调用，去掉
            return true;
        }

        /// <summary>
        /// 更新进度信息。
        /// </summary>
        /// <param name="currentCount">当前已完成数量</param>
        /// <param name="totalCount">全部任务数量，0 表示切回纯呼吸模式</param>
        public static void UpdateInfo(int currentCount, int totalCount)
        {
            if (_window == null)
                return;

            _window._totalCount = totalCount;
            _window._currentCount = currentCount > totalCount ? totalCount : currentCount;
            // 进度必须基于裁剪后的计数，避免 currentCount > totalCount 时进度超过 100%
            _window._realProgress = totalCount > 0 ? (float)_window._currentCount / totalCount : 0f;
            _window._hasRealProgress = totalCount > 0;
        }

        /// <summary>
        /// 关闭进度窗口。
        /// <para>Closes the progress window.</para>
        /// </summary>
        /// <param name="userCancelled">true = 用户取消（取消按钮 / ESC）；默认 false 表示任务正常完成。
        /// 该值会原样传给 <see cref="ShowWindow"/> 的回调，用于区分"用户取消"与"任务完成"
        /// <para>true when the user cancelled; false (default) means the task completed normally.
        /// The value is passed as-is to the <see cref="ShowWindow"/> callback</para></param>
        public static void CloseWindow(bool userCancelled = false)
        {
            if (_window == null)
                return;

            // 先清理状态再关闭，避免 OnDestroy → Cleanup 期间 _window 仍指向旧实例
            _window.Cleanup(userCancelled);
            _window.Close();
            _window = null;
        }

        #endregion
    }
}