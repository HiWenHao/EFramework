/*
 * ================================================
 * Describe:        自定义内容输入窗口
 * Author:          Alvin8412
 * CreationTime:    2026-04-29 14:30:29
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-05-30 09:55:00
 * ScriptVersion:   1.0
 * ===============================================
 */

using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using EasyFramework.Edit.Windows;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 自定义内容输入窗口，通过静态方法 <see cref="ShowWindow"/> 打开 <br/>支持 Enter与Escape的快捷操作。
    /// </summary>
    public class CustomInputWindow : EditorWindowBase
    {
        private const float MinWidth = 300f;        // 窗口最小宽度
        private const float RowHeight = 40f;        // 单个输入行高度
        private const float HeaderHeight = 50f;     // 顶部 + 按钮区固定高度

        // 序列化后域重载不会丢输入框状态（否则重载后 _argCount==0，窗口直接空白）
        [SerializeField] private int _argCount;             // 当前窗口参数个数
        [SerializeField] private string[] _inputTips;       // 各输入框提示文本
        [SerializeField] private string[] _inputTextArray;  // 各输入框当前内容

        private static CustomInputWindow _window;   // 单例引用，同时只允许一个输入窗口

        // 确认回调是 Action，无法序列化（域重载即丢），按窗口实例 ID 存在静态注册表里；
        // 域重载后注册表为空，OnEnable 据此判定窗口已失去业务上下文
        private static readonly Dictionary<int, Action<string[]>> ConfirmCallbacks = new();

        #region 初始化

        // 创建并显示窗口，设置尺寸和位置。已有窗口时聚焦返回
        private static void ShowSelf(string title, int count)
        {
            if (_window != null)
            {
                _window.Focus();
                return;
            }

            _window = GetWindow<CustomInputWindow>(true, title);
            // 基类的安全 GetWindow 在刷新/编译期间返回 null，需判空避免空引用
            if (_window == null)
                return;

            _window.titleContent = new GUIContent(title);
            _window.ShowUtility();

            var size = new Vector2(MinWidth, HeaderHeight + count * RowHeight);
            _window.minSize = size;
            _window.maxSize = size;

            Rect rect = _window.position;
            rect.position = GUIUtility.GUIToScreenPoint(new Vector2(600, 200f));
            _window.position = rect;
            _window.Focus();
        }

        // 初始化输入框数量和提示文本
        private void Init(int argCount, string[] inputTips)
        {
            _argCount = argCount;
            _inputTips = new string[_argCount];
            _inputTextArray = new string[_argCount];

            for (int i = 0; i < _argCount; i++)
            {
                _inputTips[i] = inputTips != null && i < inputTips.Length ? inputTips[i] : string.Empty;
            }
        }

        // 登记确认回调（按窗口实例 ID），Confirm 时取回
        private void RegisterConfirm(Action<string[]> callback)
        {
            ConfirmCallbacks[GetInstanceID()] = callback;
        }

        /// <inheritdoc/>
        protected override void OnEnable()
        {
            base.OnEnable();

            // 域重载后窗口实例与序列化字段都还在，但回调已随静态注册表清空：此时 Confirm 只会静默关闭。
            // 延后一帧关闭并提示（不在 OnEnable 内直接 Close）；期间若被重新打开并登记了回调则放弃关闭。
            if (_argCount > 0 && !ConfirmCallbacks.ContainsKey(GetInstanceID()))
                EditorApplication.delayCall += CloseOrphanedWindow;
        }

        private void CloseOrphanedWindow()
        {
            // 窗口可能已在延后期间被销毁（Unity 假空），此时不能再调 Close
            if (this == null || ConfirmCallbacks.ContainsKey(GetInstanceID())) return;

            D.Warning(LC.Combine("Core.InputWindowCallbackLost"));
            Close();
        }

        #region 清理

        // 窗口销毁时释放所有引用，避免内存泄漏
        private void OnDestroy()
        {
            ConfirmCallbacks.Remove(GetInstanceID());
            _inputTips = null;
            _inputTextArray = null;
            _window = null;
        }

        #endregion

        #endregion

        #region GUI

        // 绘制输入框、确认/取消按钮，处理键盘快捷键
        protected override void OnSmartGUI()
        {
            EditorGUILayout.Space(10);

            for (int i = 0; i < _argCount; i++)
            {
                EditorGUILayout.LabelField(_inputTips[i], EditorStyles.boldLabel);
                _inputTextArray[i] = EditorGUILayout.TextField(_inputTextArray[i]);
            }

            EditorGUILayout.Space(10);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();

            if (GUILayout.Button(LC.Combine("Confirm"), GUILayout.Width(80)))
            {
                Confirm();
            }

            if (GUILayout.Button(LC.Combine("Cancel"), GUILayout.Width(80)))
            {
                Close();
            }

            EditorGUILayout.EndHorizontal();

            var current = Event.current;
            if (current.type != EventType.KeyDown) return;
            switch (current.keyCode)
            {
                case KeyCode.Return or KeyCode.KeypadEnter:
                    current.Use();
                    Confirm();
                    break;
            }
        }

        // 触发确认回调并关闭窗口
        private void Confirm()
        {
            if (!ConfirmCallbacks.TryGetValue(GetInstanceID(), out var callback))
            {
                // 回调已丢（域重载）：明确提示而不是静默关闭
                D.Warning(LC.Combine("Core.InputWindowCallbackLost"));
                Close();
                return;
            }

            callback?.Invoke(_inputTextArray);
            Close();
        }

        #endregion

        #region 静态入口

        /// <summary>
        /// 打开单参数输入窗口
        /// </summary>
        /// <param name="title">窗口标题</param>
        /// <param name="tips">输入框提示文本数组</param>
        /// <param name="onConfirm">确认回调，参数为用户输入的第一个字符串</param>
        public static void ShowWindow(string title, string[] tips, Action<string> onConfirm)
        {
            ShowSelf(title, 1);
            if (_window == null) return;
            _window.Init(1, tips);
            _window.RegisterConfirm(args => onConfirm?.Invoke(args[0]));
        }

        /// <summary>
        /// 打开双参数输入窗口
        /// </summary>
        /// <param name="title">窗口标题</param>
        /// <param name="tips">输入框提示文本数组</param>
        /// <param name="onConfirm">确认回调，参数为用户输入的两个字符串</param>
        public static void ShowWindow(string title, string[] tips, Action<string, string> onConfirm)
        {
            ShowSelf(title, 2);
            if (_window == null) return;
            _window.Init(2, tips);
            _window.RegisterConfirm(args => onConfirm?.Invoke(args[0], args[1]));
        }

        /// <summary>
        /// 打开三参数输入窗口
        /// </summary>
        /// <param name="title">窗口标题</param>
        /// <param name="tips">输入框提示文本数组</param>
        /// <param name="onConfirm">确认回调，参数为用户输入的三个字符串</param>
        public static void ShowWindow(string title, string[] tips, Action<string, string, string> onConfirm)
        {
            ShowSelf(title, 3);
            if (_window == null) return;
            _window.Init(3, tips);
            _window.RegisterConfirm(args => onConfirm?.Invoke(args[0], args[1], args[2]));
        }

        /// <summary>
        /// 打开四参数输入窗口
        /// </summary>
        /// <param name="title">窗口标题</param>
        /// <param name="tips">输入框提示文本数组</param>
        /// <param name="onConfirm">确认回调，参数为用户输入的四个字符串</param>
        public static void ShowWindow(string title, string[] tips, Action<string, string, string, string> onConfirm)
        {
            ShowSelf(title, 4);
            if (_window == null) return;
            _window.Init(4, tips);
            _window.RegisterConfirm(args => onConfirm?.Invoke(args[0], args[1], args[2], args[3]));
        }

        #endregion
    }
}