/*
 * ================================================
 * Describe:      EF配置面板 - 可通过快捷键 Alt + E 快速打开
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-10-10 14:39:19
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:25:00
 * ScriptVersion: 0.2
 * ===============================================
 */

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// EF配置面板 - 可通过快捷键 Alt + E 快速打开  
    /// </summary>
    public class EFConfigsPanel : EditorWindowBase
    {
        private int _panelIndex = -1;
        private string _assetsPath;
        private Vector2 _scrollPositionL;

        // 持续重绘面板（跑马灯等动画）统一节流到约 30fps
        private const double ContinuousRepaintInterval = 1.0 / 30.0;
        private double _lastContinuousRepaint;

        private static EFConfigsPanel _window;
        private List<EFConfigPanelBase> _settings;
        private Dictionary<Type, int> _priorityCache;

        [MenuItem(MenuItemToolkit.Settings, priority = MenuItemToolkit.SettingPriority)]
        private static void OpenWindow()
        {
            Open<EFProjectConfigPanel>();
        }

        /// <summary>
        /// 窗口启用时挂载持续重绘驱动，与基类的刷新监控回调并列。
        /// <para>Hook the continuous-repaint driver on enable, alongside the base refresh monitor.</para>
        /// </summary>
        protected override void OnEnable()
        {
            base.OnEnable();
            EditorApplication.update -= DriveContinuousRepaint; // 防御域重载后重复订阅
            EditorApplication.update += DriveContinuousRepaint;
        }

        /// <summary>
        /// 窗口禁用时摘掉持续重绘驱动，避免窗口关闭后继续请求重绘。
        /// <para>Unhook the continuous-repaint driver on disable so a closed window stops requesting repaints.</para>
        /// </summary>
        protected override void OnDisable()
        {
            EditorApplication.update -= DriveContinuousRepaint;
            base.OnDisable();
        }

        protected override void LoadWindowData()
        {
            if (null != _settings)
                return;

            // 初始化配置根路径，避免传给子面板的 _assetsPath 恒为 null
            // （子面板经 OnEnable(_assetsPath) 拿到该根路径，再拼自己的配置文件）
            var projectRoot = Directory.GetParent(Application.dataPath);
            _assetsPath = projectRoot != null
                ? Path.Combine(projectRoot.FullName, "Packages", "cn.efefef.core", "Editor Resources")
                : Path.Combine("Packages", "cn.efefef.core", "Editor Resources");

            // 包实体不在 Packages/ 下（Git UPM / registry 安装）时，依赖该目录读写的子面板会整体失效。
            // 这里只提示，不改落点。
            // When the package is not physically under Packages/ (Git UPM / registry install), sub-panels that
            // read or write this directory fail entirely. Only warn here; the location itself is unchanged.
            if (!Directory.Exists(_assetsPath))
                D.Warning(LC.Format("Core.ConfigsPanelPathMissing", _assetsPath));

            _settings = new List<EFConfigPanelBase>();
            _priorityCache = new Dictionary<Type, int>();
            var allTypesWithAttr = TypeCache.GetTypesWithAttribute<EFConfigPanelAttribute>();

            foreach (Type oneType in allTypesWithAttr)
            {
                if (oneType.IsAbstract || !typeof(EFConfigPanelBase).IsAssignableFrom(oneType))
                    continue;

                // 特性可被继承：靠继承拿到特性的派生类会被当成独立面板重复实例化
                if (oneType.GetCustomAttribute<EFConfigPanelAttribute>(false) == null)
                    continue;

                if (oneType.GetConstructor(Type.EmptyTypes) == null)
                {
                    D.Warning($"{oneType.Name} 缺少无参构造函数，跳过实例化");
                    continue;
                }

                // 单个面板构造抛异常不能中断整个列表构建，否则设置窗口会变成空窗
                try
                {
                    Insert(_settings, Activator.CreateInstance(oneType) as EFConfigPanelBase);
                }
                catch (Exception e)
                {
                    D.Error(LC.Format("Core.ConfigPanelCreateFailed", oneType.Name, e.Message));
                }
            }

            if (_settings.Count == 0)
                return; // 工程中没有任何 [EFConfigPanel] 子类时不索引访问

            _panelIndex = _panelIndex == -1 ? 0 : Mathf.Clamp(_panelIndex, 0, _settings.Count - 1);
            _settings[_panelIndex].LoadWindowData();
        }

        protected override void OnSmartGUI()
        {
            if (IsRefreshing)
                return;

            if (_settings == null || _settings.Count == 0)
                return; // 无可用面板时避免下面按 _panelIndex 索引越界

            // 域重载后列表长度可能变化，钳制一次即可覆盖下面所有 _settings[_panelIndex] 访问
            // Domain reload may shrink the list; clamp once for every indexed access below
            _panelIndex = Mathf.Clamp(_panelIndex, 0, _settings.Count - 1);

            HandlePanelSwitchKeys();

            EditorGUILayout.BeginHorizontal();

            #region Left menu

            _scrollPositionL = EditorGUILayout.BeginScrollView(_scrollPositionL, GUILayout.Width(140f),
                GUILayout.Height(position.height));
            EditorGUILayout.Space();
            int length = _settings.Count;
            for (int i = 0; i < length; i++)
            {
                DrawButton(i, _settings[i]);
            }

            EditorGUILayout.EndScrollView();

            #endregion

            GUILayout.Box(GUIContent.none, "hostview", GUILayout.Width(10f));

            #region Right contents

            EditorGUILayout.BeginVertical("hostview");

            #region Title

            EditorGUILayout.LabelField(_settings[_panelIndex].Name, GUIUtils.Title(), GUILayout.Height(35f));
            GUILayout.Box(GUIContent.none, GUILayout.Height(3.0f), GUILayout.ExpandWidth(true));
            EditorGUILayout.Space();

            #endregion

            _settings[_panelIndex].OnGUI();
            EditorGUILayout.EndVertical();

            #endregion

            EditorGUILayout.EndHorizontal();
        }

        /// <summary>
        /// 方向键切换面板：窗口聚焦时按 ↑ / ↓ 在 _settings 列表中上移 / 下移（到两端即停）；
        /// 文本框编辑期间不拦截，方向键仍归输入控件。
        /// <para>Arrow-key panel switching: while the window is focused, ↑ / ↓ move up / down the _settings list
        /// (stopping at both ends). The keys are not intercepted while a text field is being edited.</para>
        /// </summary>
        private void HandlePanelSwitchKeys()
        {
            var evt = Event.current;
            if (evt is not { type: EventType.KeyDown })
                return;
            if (evt.keyCode != KeyCode.UpArrow && evt.keyCode != KeyCode.DownArrow)
                return;

            if (EditorGUIUtility.editingTextField)
                return;

            int target = evt.keyCode == KeyCode.UpArrow ? _panelIndex - 1 : _panelIndex + 1;
            evt.Use();

            if (target < 0 || target >= _settings.Count || target == _panelIndex)
                return;

            _panelIndex = target;
            _settings[target].OnEnable(_assetsPath);
        }

        private void OnDestroy()
        {
            if (null == _settings)
                return;
            int length = _settings.Count;
            for (int i = 0; i < length; i++)
            {
                if (null == _settings[i])
                    continue;
                _settings[i].OnDestroy();
            }

            _priorityCache.Clear();
            _priorityCache = null;

            _settings.Clear();
            _settings = null;
        }

        /// <summary>
        /// 由全局 update 回调驱动重绘：与 OnGUI 的鼠标事件解耦，窗口静止时动画仍持续。
        /// <para>Drive repaint from the global update callback: decoupled from OnGUI mouse events, so animation continues while idle.</para>
        /// </summary>
        private void DriveContinuousRepaint()
        {
            if (_settings == null || _settings.Count == 0)
                return;
            if (_panelIndex < 0 || _panelIndex >= _settings.Count)
                return;
            if (IsRefreshing || !_settings[_panelIndex].NeedsContinuousRepaint)
                return;

            double now = EditorApplication.timeSinceStartup;
            double elapsed = now - _lastContinuousRepaint;
            if (elapsed < ContinuousRepaintInterval)
                return;

            // 累积推进而非 now 重置，消除 update 频率与阈值同量级时的边界降频；
            // 后台停留导致 elapsed 远大于阈值时钳位到 now，避免恢复可见瞬间连续补帧
            _lastContinuousRepaint = elapsed > ContinuousRepaintInterval * 2.0
                ? now
                : _lastContinuousRepaint + ContinuousRepaintInterval;
            Repaint();
        }

        private void DrawButton(int index, EFConfigPanelBase configPanel)
        {
            bool selected = index == _panelIndex;
            if (selected) GUI.backgroundColor = GUIUtils.SelectedButtonColor;
            bool clicked = GUILayout.Button(configPanel.Name);
            if (selected) GUI.backgroundColor = Color.white;

            if (!clicked) return;

            _panelIndex = index;
            configPanel.OnEnable(_assetsPath);
        }

        private int GetOrder(EFConfigPanelBase configPanel)
        {
            Type type = configPanel.GetType();

            if (_priorityCache.TryGetValue(type, out int cached))
                return cached;
            var attr = type.GetCustomAttribute<EFConfigPanelAttribute>(true);
            int order = attr?.Priority ?? -1;
            _priorityCache[type] = order;
            return order;
        }

        // 按 Priority 插入到列表中（小的在前）
        private void Insert<T>(List<T> list, T item)
        {
            int priority = GetOrder(item as EFConfigPanelBase);
            int index = 0;
            for (; index < list.Count; index++)
            {
                if (priority < GetOrder(list[index] as EFConfigPanelBase))
                    break;
            }

            list.Insert(index, item);
        }

        /// <summary>
        /// 打开页面
        /// </summary>
        public static void Open<T>() where T : EFConfigPanelBase
        {
            if (!ConfigManager.Project)
            {
                // 原文案是「已创建成功，请重新打开」，与「尚未创建」的实际情形语义相反
                D.Error(LC.Format("Core.ConfigAssetMissingLog", nameof(ProjectConfig)));
                return;
            }

            if (null == _window)
            {
                _window = CreateInstance<EFConfigsPanel>(); // GetWindow<EFConfigsPanel>(false, "EF Settings");
                _window.titleContent = new GUIContent("EF " + LC.Combine("Config"));
                _window.minSize = new Vector2(650.0f, 350.0f);
                _window.Show();
                _window.Focus();
            }

            // Show() 触发 OnEnable 后，若因刷新状态未完成加载则 _settings 仍为 null
            if (_window._settings == null)
                return;

            Type type = typeof(T);
            foreach (var configPanel in _window._settings)
            {
                if (configPanel.GetType() != type) continue;
                _window._panelIndex = _window._settings.IndexOf(configPanel);
                configPanel.OnEnable(_window._assetsPath);
                break;
            }
        }
    }
}

#endif