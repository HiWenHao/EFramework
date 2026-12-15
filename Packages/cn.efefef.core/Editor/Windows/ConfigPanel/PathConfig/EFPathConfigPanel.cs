/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-10-16 16:39:56
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:11:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// Please modify the description。
    /// </summary>
    [EFConfigPanel]
    internal class EFPathConfigPanel : EFSerializedConfigPanelBase<PathConfig>
    {
        // 注：图集 / UI预制件 / UI代码 三个路径已迁至 cn.efefef.ui 的 EFUiBindingConfigPanel
        // Note: atlas / UI-prefab / UI-code paths were moved to EFUiBindingConfigPanel in cn.efefef.ui
        private SerializedProperty _sublimePath;
        private SerializedProperty _notepadPath;
        private SerializedProperty _extractPath;

        public override string Name => LC.Combine("Core.PathConfig");

        public override void LoadWindowData()
        {
            //PathConfig pathConfig = EditorUtils.LoadSettingAtPath<PathConfig>();
            var pathConfig = ConfigManager.Path;
            if (pathConfig == null)
            {
                // new SerializedObject(null) 会抛 ArgumentNullException，整个设置窗口进错误覆盖层；
                // 重新加载时还要解绑，否则面板会继续编辑上一份资产
                UnbindConfig();
                _sublimePath = _notepadPath = _extractPath = null;
                D.Error(LC.Format("Core.ConfigAssetMissingLog", nameof(PathConfig)));
                return;
            }

            BindConfig(pathConfig);

            _sublimePath = FindConfigProperty("_sublimePath");
            _notepadPath = FindConfigProperty("_notepadPath");
            _extractPath = FindConfigProperty("_extractPath");
        }

        protected override void OnPanelGUI()
        {
            if (SerializedConfig == null)
            {
                EditorGUILayout.HelpBox(LC.Combine("Core.ConfigAssetMissing"), MessageType.Warning);
                return;
            }

            if (_extractPath == null || _sublimePath == null || _notepadPath == null)
            {
                // 字段改名后 FindConfigProperty 返回 null，下面的绘制会直接 NRE
                EditorGUILayout.HelpBox(LC.Combine("Core.ConfigFieldMissing"), MessageType.Warning);
                return;
            }

            SerializedConfig.Update();
            using var changeCheckScope = new EditorGUI.ChangeCheckScope();
            ScrollPosition = EditorGUILayout.BeginScrollView(ScrollPosition, GUIUtils.ScrollViewBackground());

            EditorGUILayout.LabelField(
                $"----- {LC.Combine("Core.InProjectPath")} -----",
                GUIUtils.ColorText(14, textColor: GUIUtils.LightGreen));
            EditorGuiToolkit.SelectionFolderPath(LC.Combine("Core.AnimatExtractPath"), _extractPath);

            EditorGUILayout.LabelField(
                $"----- {LC.Combine("Core.NonProjectPath")} -----",
                GUIUtils.ColorText(14, textColor: GUIUtils.LightRed));
            SelectionEXEPath("Sublime" + LC.Combine("Path"), new[] { "sublime_text" }, _sublimePath);
            SelectionEXEPath("Notepad" + LC.Combine("Path"), new[] { "notepad" }, _notepadPath);

            EditorGUILayout.EndScrollView();

            ApplyConfigIfChanged(changeCheckScope.changed, withoutUndo: true);
        }

        public override void OnDestroy()
        {
            FlushConfig();
        }

        void SelectionEXEPath(string label, string[] containsName, SerializedProperty property)
        {
            EditorGUILayout.LabelField(label, GUIUtils.ColorText(textColor: Color.white));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(property.stringValue);
            if (GUILayout.Button(LC.Combine("SelectPath"), GUILayout.Width(140f)))
            {
                // 已保存绝对路径时直接使用，Path.Combine 对绝对路径会以第二参数为准导致语义混乱
                // Use an already-rooted path as-is; Path.Combine would discard dataPath for rooted inputs
                string folder = Path.IsPathRooted(property.stringValue)
                    ? property.stringValue
                    : Path.Combine(Application.dataPath, property.stringValue);
                if (!Directory.Exists(folder))
                    folder = Application.dataPath;
                string path =
                    EditorUtility.OpenFilePanel(LC.Combine("SelectPath"), folder, "exe");
                if (!string.IsNullOrEmpty(path))
                {
                    bool exit = false;
                    for (int i = 0; i < containsName.Length; i++)
                    {
                        // 大小写不敏感：NOTEPAD++.EXE 这类写法不该被误判为非法
                        if (path.IndexOf(containsName[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            exit = true;
                            break;
                        }
                    }

                    if (exit)
                    {
                        property.stringValue = path;
                        // 代码直接改属性不会让 ChangeCheckScope 变脏，必须当场应用；
                        // 落盘交给 OnDestroy 的 FlushConfig，不在 GUI 回调里触发全工程刷新
                        ApplyAndMarkDirty();
                    }
                    else
                        EditorUtility.DisplayDialog(LC.Combine("Core.PathSelectError"),
                            LC.Combine("Core.PathSelectError"), LC.Combine("Ok"));
                }
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
        }
    }
}
