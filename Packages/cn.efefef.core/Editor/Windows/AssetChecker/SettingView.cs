/*
 * ================================================
 * Describe:      This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-06-06 15:29:47
 * ModifyAuthor:  Xiaohei.Wang(Wenhao)
 * ModifyTime:    2024-06-06 15:29:47
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    internal class SettingView<T> where T : SettingBase, new()
    {
        private string _filePath;
        private Vector2 _scrollPos = Vector2.zero;

        internal List<T> Settings;

        // 点击 X 只登记待删下标，真正移除延后到下一次 Layout 事件（原因见 ApplyPendingRemove 注释）
        private int _pendingRemoveIndex = -1;
        private T _pendingFolderRemoveSetting;
        private int _pendingFolderRemoveIndex = -1;

        public SettingView()
        {
            Settings = new List<T>();
        }

        internal void OnGUI()
        {
            // 必须先于任何控件绘制执行：移除条目会让控件数量变化（详见 ApplyPendingRemove 注释）
            ApplyPendingRemove();

            EditorGUILayout.Separator();
            GUILayout.Label(LC.Combine("Core.ConfigQuerySettings"));

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(LC.Combine("Core.ClearConfigFile"), "ButtonLeft", GUILayout.Width(120)))
            {
                ClearSettingFile();
            }

            if (GUILayout.Button(LC.Combine("Core.LoadConfigFile"), "ButtonRight", GUILayout.Width(120)))
            {
                string selectedPath = EditorUtility.OpenFilePanel(LC.Combine("Open"), Application.dataPath, "xml");
                if (File.Exists(selectedPath) && TryLoadSettings(selectedPath, out List<T> loaded))
                {
                    Settings.Clear();
                    Settings.AddRange(loaded);
                    _filePath = selectedPath;
                }
            }

            GUILayout.EndHorizontal();

            if (Settings != null)
            {
                _scrollPos = GUILayout.BeginScrollView(_scrollPos, "PopupCurveEditorBackground");
                for (int i = 0; i < Settings.Count; i++)
                {
                    GUILayout.Space(5);
                    DrawSetting(Settings[i]);
                    EditorGUILayout.Separator();
                }

                GUILayout.EndScrollView();
            }

            EditorGUILayout.Separator();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(LC.Combine("Core.SaveConfigFile")))
            {
                if (string.IsNullOrEmpty(_filePath))
                {
                    string filePath = EditorUtility.SaveFilePanel(LC.Combine("Save"), Application.dataPath,
                        "new checker file", "xml");
                    _filePath = filePath.Replace(Application.dataPath, "Assets");
                }

                if (!string.IsNullOrEmpty(_filePath))
                    SaveSettingRule(_filePath);
                EditorApplication.delayCall += AssetDatabase.Refresh;
            }

            if (GUILayout.Button(LC.Combine("Core.AddConfig")))
            {
                T msb = new T();
                msb.Folder.Add("Assets");
                Settings.Add(msb);
            }

            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// 清空规则文件：仅允许工程内资产，移动前二次确认；取消时内存与磁盘都不变。
        /// </summary>
        private void ClearSettingFile()
        {
            if (!TryGetProjectAssetPath(_filePath, out string assetPath))
            {
                EditorUtility.DisplayDialog(
                    LC.Tr("无法清空规则文件", "Cannot Clear Rule File"),
                    LC.Tr("仅支持清空工程 Assets 目录下的规则文件。",
                        "Only rule files under the project Assets folder can be cleared."),
                    LC.Tr("确定", "OK"));
                return;
            }

            if (!EditorUtility.DisplayDialog(
                    LC.Tr("清空规则文件", "Clear Rule File"),
                    LC.Tr("将把 {0} 移入回收站，并清空当前列表。是否继续？",
                        "This will move {0} to the trash and clear the current list. Continue?", assetPath),
                    LC.Tr("清空", "Clear"), LC.Tr("取消", "Cancel")))
                return;

            if (AssetDatabase.MoveAssetToTrash(assetPath))
            {
                Settings.Clear();
                _filePath = null;
                EditorApplication.delayCall += AssetDatabase.Refresh;
            }
            else
            {
                D.Error($"[SettingView] Failed to clear rule file: {assetPath}");
            }
        }

        /// <summary>
        /// 读取规则文件；解析失败时返回 false 且不修改当前 Settings。
        /// </summary>
        private bool TryLoadSettings(string filePath, out List<T> settings)
        {
            settings = null;
            try
            {
                XmlDocument xmlDoc = new XmlDocument();
                xmlDoc.LoadXml(File.ReadAllText(filePath));

                XmlNode rootEle = xmlDoc.SelectSingleNode("Configs");
                if (rootEle == null)
                {
                    D.Error($"[SettingView] Missing <Configs> root: {filePath}");
                    return false;
                }

                var loaded = new List<T>();
                foreach (XmlNode childNode in rootEle.ChildNodes)
                {
                    if (childNode is not XmlElement childEle) continue;

                    T msb = new T();
                    msb.Read(childEle);
                    loaded.Add(msb);
                }

                settings = loaded;
                return true;
            }
            catch (Exception e)
            {
                // 坏文件不能清空已有规则：保留旧 Settings 供用户继续编辑
                D.Error($"[SettingView] Load rule file failed: {filePath}, {e.Message}");
                return false;
            }
        }

        private static bool TryGetProjectAssetPath(string path, out string assetPath)
        {
            assetPath = null;
            if (string.IsNullOrEmpty(path))
                return false;

            try
            {
                // 先解析为绝对路径，避免 ".." 或相对路径绕过 Assets 边界
                string fullPath = Path.GetFullPath(path).Replace('\\', '/');
                string dataPath = Path.GetFullPath(Application.dataPath).Replace('\\', '/');
                if (!fullPath.StartsWith(dataPath + "/", StringComparison.OrdinalIgnoreCase))
                    return false;

                string relative = "Assets" + fullPath.Substring(dataPath.Length);
                if (relative.Equals("Assets", StringComparison.OrdinalIgnoreCase))
                    return false; // 禁止清空整个 Assets 根

                assetPath = relative;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 保存设置配置
        /// </summary>
        private void SaveSettingRule(string filePath)
        {
            XmlDocument xmlDoc = new XmlDocument();

            XmlElement rootEle = xmlDoc.CreateElement("Configs");
            for (int i = 0; i < Settings.Count; i++)
            {
                T msb = Settings[i];
                XmlElement ele = xmlDoc.CreateElement("Setting");
                msb.Write(xmlDoc, ele);
                rootEle.AppendChild(ele);
            }

            xmlDoc.AppendChild(rootEle);
            xmlDoc.Save(filePath);
        }

        /// <summary>
        /// 绘制配置设置信息
        /// </summary>
        private void DrawSetting(T modelSetting)
        {
            GUILayout.BeginVertical();
            {
                GUILayout.BeginHorizontal();
                modelSetting.IsUnfold = EditorGUILayout.Foldout(modelSetting.IsUnfold, modelSetting.AssetDesc);

                GUILayout.FlexibleSpace();
                if (GUILayout.Button("X", GUILayout.Width(30)))
                {
                    int index = Settings.IndexOf(modelSetting);
                    if (index >= 0 && EditorUtility.DisplayDialog(
                            LC.Combine("Core.DeleteRuleTitle"),
                            LC.Format("Core.DeleteRuleConfirm", modelSetting.AssetDesc),
                            LC.Combine("Delete"), LC.Combine("Cancel")))
                        _pendingRemoveIndex = index;
                }

                GUILayout.EndHorizontal();

                if (modelSetting.IsUnfold)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(30);
                    GUILayout.Label(LC.Combine("Core.AssetsDescription"), GUILayout.Width(120F));
                    modelSetting.AssetDesc = GUILayout.TextField(modelSetting.AssetDesc);
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    {
                        GUILayout.Space(30);
                        if (GUILayout.Button(LC.Combine("Core.FileCatalog"), GUILayout.Width(120F)))
                            modelSetting.Folder.Add(string.Empty);

                        GUILayout.BeginVertical();
                        for (int i = modelSetting.Folder.Count - 1; i >= 0; i--)
                        {
                            GUILayout.BeginHorizontal();
                            modelSetting.Folder[i] = GUILayout.TextField(modelSetting.Folder[i]);
                            if (GUILayout.Button("...", GUILayout.Width(30f)))
                            {
                                string path = EditorUtility.OpenFolderPanel(LC.Combine("SelectPath"),
                                    Application.dataPath, "");
                                string rep = path.Replace(Application.dataPath, "Assets");
                                if (!modelSetting.Folder.Contains(rep))
                                    modelSetting.Folder[i] = rep;
                            }

                            if (GUILayout.Button("X", GUILayout.Width(30f)))
                            {
                                _pendingFolderRemoveSetting = modelSetting;
                                _pendingFolderRemoveIndex = i;
                            }

                            GUILayout.EndHorizontal();
                        }

                        GUILayout.EndVertical();
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    {
                        GUILayout.Space(30);
                        modelSetting.OnGUI();
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();
        }

        /// <summary>
        /// 执行被延后的条目移除。
        /// <para>Executes the deferred item removals.</para>
        /// <para>
        /// IMGUI 中 Layout 事件负责计算并缓存控件矩形，Repaint / MouseUp 复用同一份布局结果；
        /// 在点击按钮的同一次 GUI pass 内移除条目会让控件数量变化，Unity 判定 GUILayout 不匹配
        /// 并抛 <c>ExitGUIException</c> / <c>Mismatched LayoutGroup</c>。
        /// 因此点击只登记下标，真正移除等到下一次 Layout 事件执行。
        /// </para>
        /// </summary>
        private void ApplyPendingRemove()
        {
            if (_pendingRemoveIndex < 0 && _pendingFolderRemoveIndex < 0) return;
            if (Event.current.type != EventType.Layout) return;

            if (_pendingFolderRemoveIndex >= 0)
            {
                T setting = _pendingFolderRemoveSetting;
                int folderIndex = _pendingFolderRemoveIndex;
                _pendingFolderRemoveSetting = null;
                _pendingFolderRemoveIndex = -1;
                if (setting != null && folderIndex < setting.Folder.Count)
                    setting.Folder.RemoveAt(folderIndex);
            }

            if (_pendingRemoveIndex >= 0)
            {
                int index = _pendingRemoveIndex;
                _pendingRemoveIndex = -1;
                if (index < Settings.Count)
                    Settings.RemoveAt(index);
            }
        }
    }
}