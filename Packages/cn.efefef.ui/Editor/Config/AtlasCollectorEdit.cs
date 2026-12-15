/*
 * ================================================
 * Describe:        This script is used to edit the sprite collect.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-04-01 16:05:44
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-09 16:28
 * ScriptVersion:   0.1
 * ===============================================
 */

using System.Collections.Generic;
using System.IO;
using EasyFramework.Edit.Windows.ConfigPanel;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;
using Application = UnityEngine.Application;

namespace EasyFramework.Edit.SpriteTools
{
    /// <summary>
    /// 图集收集器的自定义 Inspcetor 编辑器。
    /// </summary>
    [CustomEditor(typeof(AtlasCollector))]
    public class AtlasCollectorEdit : Editor
    {
        //  覆盖已有图集是不可撤销的资产级操作，默认关闭；用户的选择跨 Inspector 重建保留
        private const string AllOverwritePrefKey = "EF.Ui.AtlasCollector.AllOverwrite";

        bool _atlas;
        bool _allOverwrite;
        string _frameworkAtlasFolder;
        AtlasCollector _target;
        SerializedProperty _atlasFolder;
        SerializedProperty _targetObjects;
        private void OnEnable()
        {
            _target = (AtlasCollector)target;
            _atlasFolder = serializedObject.FindProperty("_atlasFolder");
            _targetObjects = serializedObject.FindProperty("_objects");
            _frameworkAtlasFolder = UiBindingConfig.Instance.AtlasFolder;

            _allOverwrite = EditorPrefs.GetBool(AllOverwritePrefKey, false);
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(_targetObjects, true);

            ShowObjectsAndAtlas();

            if (GUILayout.Button(LC.Combine("Ui.CreateAtlas") + " (Repack)", GUILayout.Width(130f)))
            {
                Pack();
            }

            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);

            SelectPath();

            CrateTheAtlas();

            if (!GUI.changed)
            {
                return;
            }
            serializedObject.ApplyModifiedProperties();
        }

        #region Select Path
        void SelectPath()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(LC.Combine("Ui.AtlasPath"), GUILayout.Width(130f));
            EditorGUILayout.LabelField(new GUIContent(_atlasFolder.stringValue));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            {
                if (GUILayout.Button(LC.Combine("SelectPath")))
                {
                    string path = EditorUtility.OpenFolderPanel(LC.Combine("SelectPath"), Application.dataPath, "");
                    if (string.IsNullOrEmpty(path))
                    {
                        if (string.IsNullOrEmpty(_atlasFolder.stringValue))
                            _atlasFolder.stringValue = _frameworkAtlasFolder;
                    }
                    else
                        _atlasFolder.stringValue = Utility.Path.GetPathInAssetsFolder(path) + "/";
                }
                if (GUILayout.Button(LC.Combine("Ui.DefaultPath")))
                {
                    _atlasFolder.stringValue = _frameworkAtlasFolder;
                }
            }
            EditorGUILayout.EndHorizontal();
        }
        #endregion

        #region Show Atlas
        void ShowObjectsAndAtlas()
        {
            _atlas = EditorGUILayout.Foldout(_atlas, LC.Combine("Atlas") + $"  ({_target.Atlas.Count})");
            if (_atlas)
            {
                EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
                for (int i = 0; i < _target.Atlas.Count; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    if (_target.Atlas[i])
                    {
                        EditorGUILayout.LabelField(_target.Atlas[i].name, GUILayout.MinWidth(30f), GUILayout.MaxWidth(150f));
                        //  类型必须是 SpriteAtlas：按 Sprite 传入会类型不匹配，字段恒显示 None，返回值也被丢弃
                        EditorGUI.BeginChangeCheck();
                        SpriteAtlas picked = (SpriteAtlas)EditorGUILayout.ObjectField(_target.Atlas[i], typeof(SpriteAtlas), false);
                        if (EditorGUI.EndChangeCheck() && picked != _target.Atlas[i])
                        {
                            _target.Atlas[i] = picked;
                            EditorUtility.SetDirty(_target);
                        }

                        if (GUILayout.Button("X"))
                        {
                            if (EditorUtility.DisplayDialog(LC.Combine("Delete"), LC.Format("Ui.ConfirmDeleteAtlas", _target.Atlas[i].name), LC.Combine("Ok")))
                            {
                                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(_target.Atlas[i]));
                                ClearAtlasWithIndex(i);
                                EditorUtility.SetDirty(_target);
                                serializedObject.Update();
                                EditorApplication.delayCall += AssetDatabase.Refresh;
                            }
                        }
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(LC.Combine("Ui.ClearAll")))
            {
                ClearAllAtlas();
                EditorUtility.SetDirty(_target);
                serializedObject.Update();
                EditorApplication.delayCall += AssetDatabase.Refresh;
            }

            if (GUILayout.Button(LC.Combine("DeleteAll")))
            {
                bool delete = EditorUtility.DisplayDialog(LC.Combine("DeleteAll"),
                    LC.Format("Ui.DeleteAllAtlasHint", _target.Atlas.Count),
                    LC.Combine("Ok"), LC.Combine("Cancel"));
                // 资产级删除不可 Ctrl+Z：必须先确认；空槽位要跳过（GetAssetPath(null) 返回空串）
                if (delete)
                {
                    for (int i = _target.Atlas.Count - 1; i >= 0; i--)
                    {
                        if (!_target.Atlas[i]) continue;
                        AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(_target.Atlas[i]));
                    }

                    ClearAllAtlas();
                    EditorUtility.SetDirty(_target);
                    serializedObject.Update();
                    EditorApplication.delayCall += AssetDatabase.Refresh;
                }
            }
            EditorGUILayout.EndHorizontal();
        }
        #endregion

        #region Crate Atlas
        void CrateTheAtlas()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            bool overwrite = EditorGUILayout.ToggleLeft(LC.Combine("Overwrite"), _allOverwrite, GUILayout.MaxWidth(100f));
            if (EditorGUI.EndChangeCheck())
            {
                _allOverwrite = overwrite;
                EditorPrefs.SetBool(AllOverwritePrefKey, _allOverwrite);
            }

            if (GUILayout.Button(LC.Combine("Ui.CreateAtlas")))
            {
                CreateAtlas();
            }
            EditorGUILayout.EndHorizontal();
        }
        void CreateAtlas()
        {
            //  校验必须在清空列表之前：否则路径没配好时点一次按钮，收集好的图集列表就没了
            if (string.IsNullOrEmpty(_atlasFolder.stringValue))
            {
                EditorUtility.DisplayDialog(LC.Combine("Hints"), LC.Combine("Ui.SelectAtlasFolder"), LC.Combine("Ok"));
                return;
            }

            if (_target.TargetObjects.Find(obj => obj is SpriteAtlas) != null)
            {
                EditorUtility.DisplayDialog(LC.Combine("Hints"), LC.Combine("SC_AtlasExistInCollection"), LC.Combine("Ok"));
                return;
            }

            ClearAllAtlas();

            // 确保图集输出目录存在
            string atlasDir = ToAbsolutePath(_atlasFolder.stringValue.TrimEnd('/'));
            if (!Directory.Exists(atlasDir))
            {
                Directory.CreateDirectory(atlasDir);
                AssetDatabase.Refresh();
            }

            //创建图集
            SpriteAtlasTextureSettings textureSet = new SpriteAtlasTextureSettings
            {
                readable = false,
                generateMipMaps = false,
                sRGB = true,
                filterMode = FilterMode.Bilinear,
            };
            SpriteAtlasPackingSettings packSet = new SpriteAtlasPackingSettings
            {
                blockOffset = 1,
                enableRotation = false,
                enableTightPacking = false,
                enableAlphaDilation = true,
                padding = 8,
            };

            //  只烘焙本次新建的图集：选了「不覆盖」就等于不碰已有图集，自动烘焙也不该重打它们的包
            var createdThisRun = new List<SpriteAtlas>();
            for (int i = 0; i < _target.TargetObjects.Count; i++)
            {
                string assetPath = Utility.Path.GetRegularPath(Path.Combine(_atlasFolder.stringValue, _target.TargetObjects[i].name + "Atlas.spriteatlas"));
                if (!_allOverwrite && File.Exists(ToAbsolutePath(assetPath)))
                {
                    bool overwrite = EditorUtility.DisplayDialog(LC.Combine("Hints"), _target.TargetObjects[i].name + LC.Combine("SC_AtlasExistAlsoOverwrite"), LC.Combine("Ok"), LC.Combine("Cancel"));
                    if (!overwrite)
                    {
                        //  不覆盖：复用磁盘上已有的图集，按实例判重避免同一资产被重复登记
                        SpriteAtlas existing = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(assetPath);
                        if (existing == null)
                        {
                            //  同名文件不是图集资产（被别的类型占用或图集文件损坏）：不能静默跳过，否则用户以为已生成
                            UnityEngine.Debug.LogWarning(LC.Tr(
                                "[ UiManager ] [ AtlasCollectorEdit ] {0} 已存在同名文件但不是可用的图集资产，已跳过：{1}",
                                "[ UiManager ] [ AtlasCollectorEdit ] A file named {0} already exists but is not a usable SpriteAtlas asset; skipped: {1}",
                                _target.TargetObjects[i].name, assetPath));
                        }
                        else if (!_target.Atlas.Contains(existing))
                        {
                            _target.Atlas.Add(existing);
                        }

                        continue;
                    }
                }

                SpriteAtlas sa = new SpriteAtlas();
                sa.SetPackingSettings(packSet);
                sa.SetTextureSettings(textureSet);

                AssetDatabase.CreateAsset(sa, assetPath);

                sa.Add(new[] { _target.TargetObjects[i] });
                _target.Atlas.Add(sa);
                createdThisRun.Add(sa);
                AssetDatabase.SaveAssets();
            }

            // 创建完成后自动烘焙（复用的图集不动，需要时点 Repack）
            if (createdThisRun.Count > 0)
            {
                SpriteAtlasUtility.PackAtlases(createdThisRun.ToArray(), BuildTarget.NoTarget);
            }

            EditorUtility.SetDirty(_target);
            serializedObject.Update();
            AssetDatabase.SaveAssets();
            EditorApplication.delayCall += AssetDatabase.Refresh;
        }
        #endregion

        #region Pack Atlas
        public void Pack()
        {
            if (_target.Atlas.Count == 0)
            {
                EditorUtility.DisplayDialog(LC.Combine("Hints"), "No atlas to pack.", LC.Combine("Ok"));
                return;
            }

            SpriteAtlasUtility.PackAtlases(_target.Atlas.ToArray(), BuildTarget.NoTarget);
            EditorUtility.SetDirty(_target);
            serializedObject.Update();
            AssetDatabase.SaveAssets();
            EditorApplication.delayCall += AssetDatabase.Refresh;
        }
        #endregion

        #region Common Tools
        //  资产相对路径（Assets/...）按编辑器进程当前目录解析，CWD 不是工程根时会判定 / 写到工程外；
        //  文件系统操作一律以工程根拼成绝对路径，AssetDatabase 仍用资产相对路径
        static string ToAbsolutePath(string assetPath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            return string.IsNullOrEmpty(projectRoot) ? assetPath : Path.Combine(projectRoot, assetPath);
        }

        #region Atlas
        void ClearAtlasWithIndex(int index)
        {
            _target.Atlas.RemoveAt(index);
        }

        void ClearAllAtlas()
        {
            for (int i = _target.Atlas.Count - 1; i >= 0; i--)
            {
                ClearAtlasWithIndex(i);
            }
        }
        #endregion
        #endregion
    }
}
