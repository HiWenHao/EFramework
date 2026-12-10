/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-10-16 10:16:59
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-10 15:40:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// 资源开关面板
    /// </summary>
    internal class AssetsSwitch : EFConfigPanelBase
    {
        const string ASSETSINFO = "Description/AssetsInfo.json";
        const string EXAMPLEFOLDER = "ExampleGame";

        int _managerIndex;
        int _managerCount;
        Vector2 _managersPos;
        Vector2 _managersDesPos;

        int pluginsIndex;
        int _pluginsCount;
        Vector2 _pluginsPos;

        string _assetsPath;
        Vector2 _allPostation;
        AssetsInformation _assets;
        
        public override string Name => LC.Combine("Core.AssetsConfigSwitch");

        public override void OnEnable(string assetsPath)
        {
            _assetsPath = assetsPath;
            if (string.IsNullOrEmpty(_assetsPath))
            {
                D.Error("[AssetsSwitch] assetsPath is null or empty, panel cannot load config.");
                return;
            }

            string configPath = Path.Combine(_assetsPath, ASSETSINFO);
            try
            {
                if (!File.Exists(configPath))
                {
                    D.Error($"[AssetsSwitch] Config not found: {configPath}");
                    return;
                }

                _assets = JsonUtility.FromJson<AssetsInformation>(File.ReadAllText(configPath));
                _pluginsCount = _assets?.Plugins?.Count ?? 0;
                _managerCount = _assets?.Managers?.Count ?? 0;
            }
            catch (Exception e)
            {
                D.Error($"[AssetsSwitch] Load config failed: {e.Message}");
                _assets = null;
                _pluginsCount = 0;
                _managerCount = 0;
            }
        }

        protected override void OnPanelGUI()
        {
            // OnEnable 加载失败时 _assets 为 null，绘制端必须早退，否则解引用崩溃
            if (_assets == null)
            {
                EditorGUILayout.HelpBox("AssetsInfo.json 加载失败，面板不可用。请检查配置路径与文件内容。",
                    MessageType.Warning);
                return;
            }

            //  ScrollView
            _allPostation = EditorGUILayout.BeginScrollView(_allPostation);
            // Managers
            FoldoutHeaderGroup(ref _assets.ManagerListSwitch, ref _managersPos, ref _managerIndex, _managerCount,
                managers: _assets.Managers, null);

            // Plugins
            FoldoutHeaderGroup(ref _assets.PluginsListSwitch, ref _pluginsPos, ref pluginsIndex, _pluginsCount,
                managers: null, _assets.Plugins);

            #region Example

            EditorGUILayout.BeginHorizontal();
            // 接收返回值并写回，否则开关无法点击
            // Write the returned value back, otherwise the toggle cannot be switched
            _assets.ExampleSwitch = EditorGUILayout.ToggleLeft(LC.Combine("Core.ExampleProject"), _assets.ExampleSwitch);
            if (GUILayout.Button(LC.Combine(_assets.ExampleSwitch ? "Unload" : "Import"), GUILayout.Width(160f)))
            {
                string examplePath = Path.Combine(Application.dataPath, EXAMPLEFOLDER);
                if (_assets.ExampleSwitch)
                {
                    // 删除示例工程前必须二次确认：取消时磁盘与配置保持不变
                    if (EditorUtility.DisplayDialog(
                            LC.Tr("卸载示例工程", "Unload Example Project"),
                            LC.Tr("将删除 {0} 及其 .meta 文件，此操作无法撤销。是否继续？",
                                "This will delete {0} and its .meta file. This cannot be undone. Continue?",
                                examplePath),
                            LC.Tr("删除", "Delete"), LC.Tr("取消", "Cancel")))
                    {
                        if (DeleteAssetFolder(examplePath))
                        {
                            _assets.ExampleSwitch = false;
                            SaveAssetsInfo();
                        }
                    }
                }
                else
                {
                    string sourcePath = Path.Combine(_assetsPath, EXAMPLEFOLDER);
                    if (!Directory.Exists(sourcePath))
                    {
                        D.Error($"[AssetsSwitch] Example source not found: {sourcePath}");
                    }
                    // 导入会写入/覆盖目标目录，同样先确认
                    else if (EditorUtility.DisplayDialog(
                                 LC.Tr("导入示例工程", "Import Example Project"),
                                 LC.Tr("将把 {0} 复制到 {1}，同名文件会被覆盖。是否继续？",
                                     "This will copy {0} to {1} and overwrite files with the same name. Continue?",
                                     sourcePath, examplePath),
                                 LC.Tr("导入", "Import"), LC.Tr("取消", "Cancel")))
                    {
                        EditorUtils.CopyFolder(sourcePath, examplePath);
                        _assets.ExampleSwitch = true;
                        SaveAssetsInfo();
                    }
                }
            }

            EditorGUILayout.EndHorizontal();

            #endregion


            EditorGUILayout.EndScrollView();

            #region Confirm

            GUILayout.FlexibleSpace();
            //EditorGUILayout.BeginHorizontal();
            ////if (GUILayout.Button(LC.Combine(new string[] { "Reset", "Current", "Config" })))
            ////{

            ////}
            //if (GUILayout.Button(LC.Combine(new string[] { "Confirm", "Config" })))
            //{

            //}
            //EditorGUILayout.EndHorizontal();

            #endregion
        }

        public override void OnDestroy()
        {
            SaveAssetsInfo();
        }

        #region Managers and Plugins

        void FoldoutHeaderGroup(ref bool mySwitch, ref Vector2 pos, ref int index, int count,
            List<ManagerInfo> managers = null, List<PluginsInfo> plugins = null)
        {
            mySwitch = EditorGUILayout.BeginFoldoutHeaderGroup(mySwitch,
                managers == null ? LC.Combine("PluginsSwitch") : LC.Combine("ManagersSwitch"));
            if (mySwitch)
            {
                EditorGUILayout.BeginHorizontal(GUIUtils.ScrollViewBackground());

                //Left List
                pos = EditorGUILayout.BeginScrollView(pos, GUILayout.Width(130f), GUILayout.Height(255f));
                for (int i = 0; i < count; i++)
                {
                    if (null != managers)
                        LeftItemButton(i, managers[i], ref index);

                    if (null != plugins)
                        LeftItemButton(i, plugins[i], ref index);
                }

                EditorGUILayout.EndScrollView();

                //Right Contents：列表为空时 index=0 会越界
                if (managers != null && managers.Count > 0)
                    ItemShowPanel(managers[Mathf.Clamp(index, 0, managers.Count - 1)], true);

                if (plugins != null && plugins.Count > 0)
                    ItemShowPanel(plugins[Mathf.Clamp(index, 0, plugins.Count - 1)], false);


                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.Space();
        }

        void LeftItemButton(int index, InfoBase info, ref int outIndex)
        {
            GUIStyle textButtonStyle = new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleLeft,
            };
            bool isLoad = info.IsLoad;
            textButtonStyle.normal.textColor = isLoad ? Color.white : new Color(0.8f, 0.3f, 0.3f);
            if (GUILayout.Button($"{(isLoad ? "√" : "X")}  {info.Name}", textButtonStyle, GUILayout.Width(120f)))
            {
                outIndex = index;
            }
        }

        void ItemShowPanel(InfoBase info, bool isManager)
        {
            EditorGUILayout.BeginVertical();

            #region Title

            EditorGUILayout.LabelField(info.Name, new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 24
            }, GUILayout.Height(35f));
            GUILayout.Box(GUIContent.none, GUILayout.Height(3.0f), GUILayout.ExpandWidth(true));
            EditorGUILayout.Space();

            #endregion

            #region Body

            EditorGUILayout.BeginHorizontal();
            GUILayout.Box(GUIContent.none, GUILayout.Width(3.0f), GUILayout.ExpandHeight(true));
            EditorGUILayout.BeginVertical();

            // 描述可能为空集合（配置缺字段），空集合时显示空文本而不是越界
            // Des may be empty when the config misses fields; show empty text instead of indexing out of range
            string description = info.Des != null && info.Des.Count > 0 ? info.Des[0] : string.Empty;
            EditorGUILayout.TextArea(description, "CN Message");

            if (isManager)
            {
                GUILayout.Box(GUIContent.none, GUILayout.Height(2.0f), GUILayout.ExpandWidth(true));
                ManagerInfo _manager = (ManagerInfo)info;
                _managersDesPos = EditorGUILayout.BeginScrollView(_managersDesPos, GUILayout.Height(100f));
                // Rely 可能为 null（配置缺字段），空集合时跳过绘制
                // Rely may be null when the config misses fields; skip drawing in that case
                if (_manager.Rely != null)
                {
                    for (int i = 0; i < _manager.Rely.Count; i++)
                    {
                        EditorGUILayout.LabelField(_manager.Rely[i], GUILayout.Width(150f));
                    }
                }

                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            #endregion

            GUILayout.Box(GUIContent.none, GUILayout.Height(3.0f), GUILayout.ExpandWidth(true));
            bool isLoad = info.IsLoad;
            if (GUILayout.Button(isLoad ? LC.Combine("Unload") : LC.Combine("Import"), GUILayout.MinWidth(100f)))
            {
                string path = Path.Combine(
                    Application.dataPath,
                    isManager ? "EasyFramework/Scripts/Runtime/Managers" : "EasyFramework/ThirdPartyAssets",
                    info.Name);

                string sourcePath = isLoad
                    ? null
                    : Path.Combine(_assetsPath, isManager ? "Scripts" : "Plugins", info.Name);

                bool confirmed;
                if (isLoad)
                {
                    // 卸载会递归删除资源目录及 .meta，取消时不做任何磁盘改动
                    confirmed = EditorUtility.DisplayDialog(
                        LC.Tr("卸载资源", "Unload Asset"),
                        LC.Tr("将删除 {0} 及其 .meta 文件，此操作无法撤销。是否继续？",
                            "This will delete {0} and its .meta file. This cannot be undone. Continue?", path),
                        LC.Tr("删除", "Delete"), LC.Tr("取消", "Cancel"));
                }
                else if (!Directory.Exists(sourcePath))
                {
                    D.Error($"[AssetsSwitch] Source not found: {sourcePath}");
                    confirmed = false;
                }
                else if (!TryGetAssetPath(path, out _))
                {
                    // info.Name 来自可被替换的 AssetsInfo.json：目标必须落在 Assets 内，否则可越界写入
                    D.Error(LC.Format("Core.AssetsSwitchPathRejected", path, Application.dataPath));
                    confirmed = false;
                }
                else if (!IsInsideRoot(sourcePath, _assetsPath))
                {
                    // 源必须落在配置根内（该根在 Packages/ 下，不能用 Assets 边界判定）
                    D.Error(LC.Format("Core.AssetsSwitchPathRejected", sourcePath, _assetsPath));
                    confirmed = false;
                }
                else
                {
                    // 导入会写入/覆盖目标目录，同样先确认
                    confirmed = EditorUtility.DisplayDialog(
                        LC.Tr("导入资源", "Import Asset"),
                        LC.Tr("将把 {0} 复制到 {1}，同名文件会被覆盖。是否继续？",
                            "This will copy {0} to {1} and overwrite files with the same name. Continue?",
                            sourcePath, path),
                        LC.Tr("导入", "Import"), LC.Tr("取消", "Cancel"));
                }

                if (confirmed)
                {
                    bool actionSucceeded = true;
                    if (isLoad)
                    {
                        actionSucceeded = DeleteAssetFolder(path);
                        if (!actionSucceeded)
                            D.Error($"[AssetsSwitch] Delete failed: {path}");
                    }
                    else
                    {
                        EditorUtils.CopyFolder(sourcePath, path);
                    }

                    if (actionSucceeded)
                    {
                        // 源码改写失败时不得翻转 IsLoad / 落盘，否则配置与磁盘分叉
                        bool monoSucceeded = true;
                        if (isManager)
                        {
                            string monoPath = Path.Combine(Application.dataPath,
                                "EasyFramework/Scripts/Runtime/EF.Start.cs");
                            ManagerInfo manager = (ManagerInfo)info;
                            if (File.Exists(monoPath))
                            {
                                string[] lines = File.ReadAllLines(monoPath);
                                // MonoIndex 可能因源码改动而失效；load/unload 前校验索引与行前缀，
                                // 避免注释掉错误行或误删正常代码的前两个字符
                                if (manager.MonoIndex >= 0 && manager.MonoIndex < lines.Length)
                                {
                                    string line = lines[manager.MonoIndex];
                                    if (!IsSafeToToggleComment(lines, manager.MonoIndex))
                                    {
                                        D.Error(LC.Format("Core.AssetsSwitchLineUnsafe",
                                            monoPath, manager.MonoIndex, line));
                                        monoSucceeded = false;
                                    }
                                    else if (isLoad && !line.TrimStart().StartsWith("//"))
                                    {
                                        lines[manager.MonoIndex] = "//" + line;
                                    }
                                    else if (!isLoad && line.TrimStart().StartsWith("//"))
                                    {
                                        int commentAt = line.IndexOf("//", StringComparison.Ordinal);
                                        lines[manager.MonoIndex] = commentAt >= 0
                                            ? line.Remove(commentAt, 2) : line;
                                    }

                                    if (monoSucceeded)
                                    {
                                        // 原地改源码不可撤销：先留一份 .bak
                                        FileToolkit.BackupFile(monoPath);
                                        File.WriteAllLines(monoPath, lines);
                                    }
                                }
                                else
                                {
                                    D.Error($"[AssetsSwitch] MonoIndex {manager.MonoIndex} out of range in {monoPath}");
                                    monoSucceeded = false;
                                }
                            }
                        }

                        if (monoSucceeded)
                        {
                            info.IsLoad = !isLoad;
                            SaveAssetsInfo();
                        }
                    }
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.EndVertical();
        }

        #endregion

        // 仅允许删除工程内 Assets 下的资源，避免把任意绝对路径交给删除接口
        static bool DeleteAssetFolder(string fullPath)
        {
            if (!TryGetAssetPath(fullPath, out string assetPath))
            {
                D.Error($"[AssetsSwitch] Refusing to delete path outside Assets: {fullPath}");
                return false;
            }

            if (!AssetDatabase.IsValidFolder(assetPath))
            {
                D.Error($"[AssetsSwitch] Asset folder not found: {assetPath}");
                return false;
            }

            // AssetDatabase.DeleteAsset 会同步处理 .meta，且受 Unity 资产管理约束
            return AssetDatabase.DeleteAsset(assetPath);
        }

        static bool TryGetAssetPath(string path, out string assetPath)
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
                    return false; // 禁止删除整个 Assets 根

                assetPath = relative;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 路径是否严格位于指定根目录内（解析绝对路径后比较，防止 ".." 越界）。
        /// </summary>
        static bool IsInsideRoot(string path, string root)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root))
                return false;

            try
            {
                string fullPath = Path.GetFullPath(path).Replace('\\', '/');
                string fullRoot = Path.GetFullPath(root).Replace('\\', '/').TrimEnd('/');
                return fullPath.StartsWith(fullRoot + "/", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 目标行能否安全地前置 / 移除 "//"：空行、预处理指令、块注释行、处于未闭合块注释内的行一律拒绝。
        /// <para>判定偏保守：只要无法确认安全就拒绝，宁可不改也不吞掉后续代码。</para>
        /// </summary>
        static bool IsSafeToToggleComment(string[] lines, int index)
        {
            if (lines == null || index < 0 || index >= lines.Length) return false;

            string trimmed = lines[index].TrimStart();
            if (trimmed.Length == 0) return false;
            if (trimmed.StartsWith("#", StringComparison.Ordinal)) return false;
            if (trimmed.StartsWith("/*", StringComparison.Ordinal) ||
                trimmed.StartsWith("*", StringComparison.Ordinal) ||
                trimmed.StartsWith("*/", StringComparison.Ordinal))
                return false;

            // 目标行之前若存在未闭合的块注释，则该行处于块注释内，前置 // 会吞掉后续整片代码
            bool inBlockComment = false;
            for (int i = 0; i < index; i++)
            {
                string line = lines[i];
                int pos = 0;
                while (pos < line.Length)
                {
                    if (!inBlockComment)
                    {
                        int open = line.IndexOf("/*", pos, StringComparison.Ordinal);
                        if (open < 0) break;
                        inBlockComment = true;
                        pos = open + 2;
                    }
                    else
                    {
                        int close = line.IndexOf("*/", pos, StringComparison.Ordinal);
                        if (close < 0) break;
                        inBlockComment = false;
                        pos = close + 2;
                    }
                }
            }

            return !inBlockComment;
        }

        void SaveAssetsInfo()
        {
            if (string.IsNullOrEmpty(_assetsPath) || _assets == null)
                return; // 配置未成功加载时不得用 null 覆盖写回

            // 落点仍是包内目录：Git UPM / registry 安装时该物理路径不存在，embedded 安装时可能只读，
            // 两者都会让写入抛异常（DirectoryNotFoundException / UnauthorizedAccessException）。
            // 这里只做校验与兜底，不改落点（改落点 + 用户覆盖合并属 F-218 方案①，另行决策）。
            // The target is still inside the package: with Git UPM / registry installs the physical path does not
            // exist, and with embedded installs it may be read-only; both make the write throw. This only validates
            // and guards; changing the location (option ①) is a separate decision.
            if (!Directory.Exists(_assetsPath))
            {
                D.Error(LC.Format("Core.AssetsSwitchDirMissing", _assetsPath));
                return;
            }

            string configPath = Path.Combine(_assetsPath, ASSETSINFO);
            try
            {
                // 与项目其它语言/配置文件一致，写无 BOM 的 UTF-8
                File.WriteAllText(configPath, JsonUtility.ToJson(_assets), new System.Text.UTF8Encoding(false));
                AssetDatabase.Refresh();
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Core.AssetsSwitchSaveFailed", configPath, e.Message));
            }
        }
    }
}
