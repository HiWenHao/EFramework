/*
 * ================================================
 * Describe:        通用工具GUI函数放这里，方便引擎开发者直接调用
 * Author:          Alvin8412
 * CreationTime:    2026-07-14 18:26:44
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-16 18:25:00
 * ScriptVersion:   0.2
 * ================================================
 */

using System.IO;
using EasyFramework.Edit.Windows;
using UnityEngine;
using UnityEditor;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 编辑器下GUI相关工具包
    /// </summary>
    public static class EditorGuiToolkit
    {
        private const float MaxWidth = 220f;
        private const float CopyPathWidth = 40f;
        private const float OpenPathWidth = 40f;
        private const float PathSelectWidth = 140f;
        private const string AssetsRoot = "Assets";

        // C06-041：GUIUtils.ColorText 每次 new GUIStyle；此文件在每次重绘里调用它 → 固定白色标签样式缓存一次
        // 复核补记（2026-12-21）：缓存必须跟随皮肤 —— Editor 主题切换或上下文 skin 变化后沿用旧样式会显示陈旧字体/背景
        private static GUIStyle _whiteLabelStyle;
        private static GUISkin _whiteLabelSkin;

        private static GUIStyle WhiteLabelStyle
        {
            get
            {
                GUISkin skin = GUI.skin;
                if (_whiteLabelStyle == null || !ReferenceEquals(_whiteLabelSkin, skin))
                {
                    _whiteLabelStyle = GUIUtils.ColorText(textColor: Color.white);
                    _whiteLabelSkin = skin;
                }
                return _whiteLabelStyle;
            }
        }

        /// <summary>
        /// 选择 Assets 目录下的文件夹
        /// </summary>
        /// <param name="label">选择框上方的提示文本</param>
        /// <param name="selectPath">选择的地址</param>
        /// <param name="showCopy">显示复制按钮</param>
        /// <param name="showOpen">显示打开按钮</param>
        /// <returns>本次是否成功重新选择了 Assets 内的文件夹</returns>
        public static bool SelectionFolderPathInAssets(string label, ref string selectPath, bool showCopy = true, bool showOpen = true)
        {
            EditorGUILayout.LabelField(label, WhiteLabelStyle);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(selectPath);

            string initialDir = Application.dataPath;
            if (!string.IsNullOrEmpty(selectPath))
            {
                string rel = selectPath;
                if (rel.StartsWith(AssetsRoot + "/"))
                    rel = rel[(AssetsRoot + "/").Length..];
                else if (rel.Equals(AssetsRoot))
                    rel = "";

                if (!string.IsNullOrEmpty(rel))
                    initialDir = Path.Combine(Application.dataPath, rel.TrimEnd('/', '\\'));
            }

            bool changed = SelectPathButton(initialDir, out string picked, PathSelectWidth);
            if (changed && string.IsNullOrEmpty(picked))
                changed = false; // 取消选择不算成功
            if (changed)
            {
                string dataPath = Application.dataPath.Replace('\\', '/');
                string normalized = picked.Replace('\\', '/');
                if (!normalized.StartsWith(dataPath + "/", System.StringComparison.OrdinalIgnoreCase)
                    && !normalized.Equals(dataPath, System.StringComparison.OrdinalIgnoreCase))
                {
                    D.Warning(LC.Tr(
                        "[ EditorGuiToolkit ] 选择的文件夹不在 Assets 目录下，已忽略：{0}",
                        "[ EditorGuiToolkit ] Selected folder is outside Assets, ignored: {0}",
                        picked));
                    changed = false; // 越界路径被忽略，不应报告为已更改
                }
                else
                {
                    selectPath = AssetsRoot + normalized[dataPath.Length..].TrimEnd('/') + "/";
                    EditorCommands.SaveAssets();
                    EditorCommands.Refresh();
                }
            }

            if (showCopy) CopyButton(LC.Combine("Copy"), selectPath);
            if (showOpen) OpenFolderButton(selectPath);

            EditorGUILayout.EndHorizontal();
            return changed;
        }

        /// <summary>
        /// 选择 Assets 目录下的文件夹并写回 SerializedProperty（配置面板专用重载）
        /// <para>Pick a folder under Assets and write it back to a SerializedProperty (config-panel overload).</para>
        /// </summary>
        /// <param name="label">提示文本<para>Label above the row.</para></param>
        /// <param name="property">目标字符串字段<para>The target string property.</para></param>
        /// <returns>用户确认了新路径返回 true<para>True when a new path was picked.</para></returns>
        public static bool SelectionFolderPath(string label, SerializedProperty property)
        {
            // 配置字段改名后 FindConfigProperty 返回 null，cn.efefef.ui 的 EFUiBindingConfigPanel
            // 会直接把它传进来 —— 在工具方法内部兜住，避免 NRE 打断整个配置面板绘制
            if (property == null)
            {
                EditorGUILayout.HelpBox(LC.Combine("Core.ConfigFieldMissing"), MessageType.Warning);
                return false;
            }

            EditorGUILayout.LabelField(label, WhiteLabelStyle);
            EditorGUILayout.BeginHorizontal();
            // DelayedTextField 原返回值被丢弃，手动键入的内容无法写回字段
            string edited = EditorGUILayout.DelayedTextField(property.stringValue);
            bool changed = false;
            if (edited != property.stringValue)
            {
                property.stringValue = edited;
                changed = true;
            }
            if (GUILayout.Button(LC.Combine("SelectPath"), GUILayout.Width(PathSelectWidth)))
            {
                // 配置值是 "Assets/..." 资源路径，直接 Combine 会拼出 Assets/Assets 重复段；
                // 先剥离 Assets 前缀并校验，再决定初始目录。
                string folder = Application.dataPath;
                string rel = property.stringValue?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(rel))
                {
                    if (Path.IsPathRooted(rel))
                    {
                        folder = rel;
                    }
                    else
                    {
                        if (rel.StartsWith(AssetsRoot + "/", System.StringComparison.OrdinalIgnoreCase))
                            rel = rel[(AssetsRoot + "/").Length..];
                        else if (rel.Equals(AssetsRoot, System.StringComparison.OrdinalIgnoreCase))
                            rel = string.Empty;

                        if (!string.IsNullOrEmpty(rel))
                            folder = Path.Combine(Application.dataPath, rel.TrimEnd('/'));
                    }
                }
                if (!Directory.Exists(folder))
                    folder = Application.dataPath;

                string picked = EditorUtility.OpenFolderPanel(LC.Combine("SelectPath"), folder, "");
                if (!string.IsNullOrEmpty(picked))
                {
                    string dataPath = Application.dataPath.Replace('\\', '/');
                    string normalized = picked.Replace('\\', '/');
                    if (normalized.Equals(dataPath, System.StringComparison.OrdinalIgnoreCase))
                    {
                        property.stringValue = AssetsRoot + "/";
                        changed = true;
                    }
                    else if (normalized.StartsWith(dataPath + "/", System.StringComparison.OrdinalIgnoreCase))
                    {
                        property.stringValue = AssetsRoot + normalized[dataPath.Length..].TrimEnd('/') + "/";
                        changed = true;
                    }
                    else
                        D.Warning(LC.Tr("[ EditorGuiToolkit ] 选择的文件夹不在 Assets 目录下，已忽略：{0}",
                            "[ EditorGuiToolkit ] Selected folder is outside Assets, ignored: {0}", picked));
                }
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
            return changed;
        }

        /// <summary>
        /// 随意选择任意文件夹，selectPath 使用绝对路径。
        /// </summary>
        /// <param name="label">选择框上方的提示文本</param>
        /// <param name="selectPath">选择的地址</param>
        /// <param name="showCopy">显示复制按钮</param>
        /// <param name="showOpen">显示打开按钮</param>
        /// <returns>本次是否成功重新选择了文件夹</returns>
        public static bool SelectionFolderPath(string label, ref string selectPath, bool showCopy = true, bool showOpen = true)
        {
            // selectPath 为 null 时 Path.IsPathRooted 抛 ArgumentNullException；统一归一成空串
            selectPath ??= string.Empty;
            EditorGUILayout.LabelField(label, WhiteLabelStyle);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(selectPath);

            string initialDir = Path.IsPathRooted(selectPath) ? selectPath : "";

            bool changed = SelectPathButton(initialDir, out string picked, showCopy ? PathSelectWidth : MaxWidth);
            if (changed && string.IsNullOrEmpty(picked))
                changed = false; // 取消选择不算成功
            else if (changed)
            {
                selectPath = picked.Replace('\\', '/');
            }

            if (showCopy) CopyButton(LC.Combine("Copy"), selectPath);
            if (showOpen) OpenFolderButton(selectPath);

            EditorGUILayout.EndHorizontal();
            return changed;
        }

        /// <summary>
        /// 在系统文件管理器中打开指定路径：文件夹显示其内容，文件则定位并选中
        /// <para>Open a path in the OS file manager: show a folder's contents, or reveal a file.</para>
        /// </summary>
        /// <param name="absolutePath">文件或文件夹的绝对路径 / Absolute path of a file or folder</param>
        /// <param name="width">按钮宽度 / Button width</param>
        public static void OpenFolderButton(string absolutePath, float width = OpenPathWidth)
        {
            if (GUILayout.Button(LC.Combine("Open"), GUILayout.Width(width)))
            {
                if (string.IsNullOrEmpty(absolutePath))
                {
                    D.Warning(LC.Tr(
                        "[ EditorGuiToolkit ] 路径为空，无法打开文件夹。",
                        "[ EditorGuiToolkit ] Folder path is empty; cannot open."));
                }
                else if (File.Exists(absolutePath))
                {
                    // 文件直接定位：打开所在目录并高亮该文件
                    EditorUtility.RevealInFinder(absolutePath);
                }
                else
                {
                    EditorCommands.OpenFolder(absolutePath);
                }
            }
        }

        /// <summary>
        /// GUI 路径选择按钮
        /// </summary>
        /// <param name="folder">已有路径</param>
        /// <param name="selectPath">被选择的路径</param>
        /// <param name="width">按钮宽度</param>
        /// <returns></returns>
        public static bool SelectPathButton(string folder, out string selectPath, float width)
        {
            if (GUILayout.Button(LC.Combine("SelectPath"), GUILayout.Width(width)))
            {
                selectPath = EditorUtility.OpenFolderPanel(LC.Combine("SelectPath"), folder, "");
                return true;
            }

            selectPath = string.Empty;
            return false;
        }

        /// <summary>
        /// GUI 复制按钮
        /// </summary>
        /// <param name="label">按钮文本</param>
        /// <param name="selectPath">要复制的文本</param>
        /// <param name="width">按钮宽度</param>
        public static void CopyButton(string label, string selectPath, float width = CopyPathWidth)
        {
            if (!GUILayout.Button(label, GUILayout.Width(width)))
                return;

            if (!string.IsNullOrEmpty(selectPath))
                EditorGUIUtility.systemCopyBuffer = selectPath;
        }
    }
}