/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-10-16 10:16:59
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-04-01 16:47:08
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
                if (_assets.ExampleSwitch)
                {
                    string path = Path.Combine(Application.dataPath, EXAMPLEFOLDER);
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, true);
                        File.Delete(path + ".meta");
                    }

                    _assets.ExampleSwitch = false;
                }
                else
                {
                    string sorPath = Path.Combine(_assetsPath, EXAMPLEFOLDER);
                    string desPath = Path.Combine(Application.dataPath, EXAMPLEFOLDER);
                    EditorUtils.CopyFolder(sorPath, desPath);

                    _assets.ExampleSwitch = true;
                }

                SaveAssetsInfo();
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

                if (isLoad)
                {
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, true);
                        File.Delete(path + ".meta");
                    }
                }
                else
                {
                    string sorPath = Path.Combine(_assetsPath, isManager ? "Scripts" : "Plugins", info.Name);
                    EditorUtils.CopyFolder(sorPath, path);
                }

                if (isManager)
                {
                    string monoPath = Path.Combine(Application.dataPath,
                        "EasyFramework/Scripts/Runtime/EF.Start.cs");
                    ManagerInfo _manager = (ManagerInfo)info;
                    if (File.Exists(monoPath))
                    {
                        string[] lines = File.ReadAllLines(monoPath);
                        // MonoIndex 可能因源码改动而失效；load/unload 前校验索引与行前缀，
                        // 避免注释掉错误行或误删正常代码的前两个字符
                        if (_manager.MonoIndex >= 0 && _manager.MonoIndex < lines.Length)
                        {
                            string line = lines[_manager.MonoIndex];
                            if (isLoad && !line.TrimStart().StartsWith("//"))
                                lines[_manager.MonoIndex] = "//" + line;
                            else if (!isLoad && line.TrimStart().StartsWith("//"))
                            {
                                int commentAt = line.IndexOf("//");
                                lines[_manager.MonoIndex] = commentAt >= 0
                                    ? line.Remove(commentAt, 2) : line;
                            }

                            File.WriteAllLines(monoPath, lines);
                        }
                        else
                            D.Error($"[AssetsSwitch] MonoIndex {_manager.MonoIndex} out of range in {monoPath}");
                    }
                }

                info.IsLoad = !isLoad;
                SaveAssetsInfo();
            }

            EditorGUILayout.Space();
            EditorGUILayout.EndVertical();
        }

        #endregion

        void SaveAssetsInfo()
        {
            if (string.IsNullOrEmpty(_assetsPath) || _assets == null)
                return; // 配置未成功加载时不得用 null 覆盖写回

            string configPath = Path.Combine(_assetsPath, ASSETSINFO);
            // 与项目其它语言/配置文件一致，写无 BOM 的 UTF-8
            File.WriteAllText(configPath, JsonUtility.ToJson(_assets), new System.Text.UTF8Encoding(false));
            AssetDatabase.Refresh();
        }
    }
}
