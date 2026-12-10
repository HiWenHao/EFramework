/*
 * ================================================
 * Describe:        用来做资源重命名工具
 * Author:          Shaofei.Cui
 * CreationTime:    2026-05-26-11:30:59
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-06-01 17:31:26
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Windows.AssetRename
{
    /// <summary>
    /// 资产重命名工具面板 - Asset rename tool panel
    /// </summary>
    internal class AssetRenameWindow : EditorWindowBase
    {
        /// <summary> 资产信息 </summary>
        private class AssetInfo
        {
            public string Path; //路径
            public string Name; //名字
            public string Extension; //扩展名
            public Type AssetType; //资产类型
            public string PreviewName; //预览名称
            public Texture2D Icon; //图标
            public bool IsValid; //预览名称是否可用于重命名
            public string InvalidReason; //不合规原因
        }

        private enum RenameMode
        {
            Prefix,
            Suffix,
            Replace,
            Sequence
        }

        private Vector2 _scrollPos;
        private readonly List<AssetInfo> _assetList = new();

        // 点击 X 只登记待删下标，真正移除延后到下一次 Layout 事件（原因见 ApplyPendingRemove 注释）
        private int _pendingRemoveIndex = -1;

        // 上次重命名的 (新路径, 原名)，供"还原上次重命名"使用
        private readonly List<(string path, string oldName)> _lastRenames = new();

        private RenameMode _mode = RenameMode.Prefix;
        private string _addText = "";
        private string _findText = "";
        private string _replaceText = "";
        private int _seqStart = 0;
        private int _seqStep = 1;
        private int _seqPadding = 2;

        // Colors
        private static readonly Color TagTextureColor = new Color(0.3f, 0.75f, 0.4f);
        private static readonly Color TagMaterialColor = new Color(0.3f, 0.55f, 0.9f);
        private static readonly Color TagPrefabColor = new Color(0.9f, 0.6f, 0.2f);
        private static readonly Color TagAudioColor = new Color(0.65f, 0.4f, 0.85f);
        private static readonly Color TagScriptableObjColor = new Color(0.2f, 0.75f, 0.8f);
        private static readonly Color TagShaderColor = new Color(0.85f, 0.4f, 0.7f);
        private static readonly Color TagAnimColor = new Color(0.9f, 0.85f, 0.2f);
        private static readonly Color TagDefaultColor = new Color(0.55f, 0.55f, 0.55f);

        [MenuItem(MenuItemToolkit.Tools + "✏️ Assets Rename", false, MenuItemToolkit.ToolsPriority + 3)]
        private static void OpenWindow()
        {
            var window = GetWindow<AssetRenameWindow>(false, LC.Combine("Core.AssetsRenameTool"));
            // 基类的安全 GetWindow 在刷新/编译期间返回 null，需判空避免空引用
            if (window == null)
                return;

            window.minSize = new Vector2(560, 350);
            window.Show();
        }

        private void OnSelectionChange()
        {
            AddSelectedAssets();
            Repaint();
        }

        protected override void OnSmartGUI()
        {
            // 必须先于任何控件绘制执行：移除条目会让列表行数变化（详见 ApplyPendingRemove 注释）
            ApplyPendingRemove();

            DrawToolbar();
            EditorGUILayout.Space(4);
            DrawRenameOptions();
            EditorGUILayout.Space(4);
            DrawAssetList();
            EditorGUILayout.Space(4);
            DrawBottomButtons();
        }

        protected override void ResetWindowState()
        {
            // 错误覆盖层重试：丢弃可能已损坏的列表与待处理下标，按当前选中项重建
            _pendingRemoveIndex = -1;
            RefreshAssetList();
        }

        #region Toolbar

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button(LC.Combine("Core.RefreshSelect"), EditorStyles.toolbarButton, GUILayout.Width(180)))
            {
                RefreshAssetList();
            }

            if (GUILayout.Button(LC.Combine("Clear"), EditorStyles.toolbarButton, GUILayout.Width(80)))
            {
                _assetList.Clear();
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label($"{LC.Combine("Select")} {LC.Combine("Count")}: {_assetList.Count}",
                EditorStyles.miniLabel, GUILayout.Width(100));
            EditorGUILayout.EndHorizontal();
        }

        #endregion

        #region Rename Options

        private void DrawRenameOptions()
        {
            EditorGUILayout.BeginVertical("HelpBox");

            EditorGUILayout.LabelField(LC.Combine("Core.RenameOption"), EditorStyles.boldLabel);

            var newMode = (RenameMode)EditorGUILayout.Popup(LC.Combine("Mode"), (int)_mode,
                new[]
                {
                    LC.Combine("Prefix"),
                    LC.Combine("Suffix"),
                    LC.Combine("Replace"),
                    LC.Combine("Sequence")
                });
            if (newMode != _mode)
            {
                _mode = newMode;
                UpdatePreviewNames();
            }

            switch (_mode)
            {
                case RenameMode.Prefix:
                case RenameMode.Suffix:
                    EditorGUI.BeginChangeCheck();
                    _addText = EditorGUILayout.TextField(LC.Combine("Text"), _addText);
                    if (EditorGUI.EndChangeCheck())
                        UpdatePreviewNames();
                    break;

                case RenameMode.Replace:
                    EditorGUI.BeginChangeCheck();
                    _findText = EditorGUILayout.TextField(LC.Combine("Replace"), _findText);
                    _replaceText = EditorGUILayout.TextField(LC.Combine("Artw_ReplaceTo"), _replaceText);
                    if (EditorGUI.EndChangeCheck())
                        UpdatePreviewNames();
                    break;

                case RenameMode.Sequence:
                    EditorGUI.BeginChangeCheck();
                    _addText = EditorGUILayout.TextField(LC.Combine("Prefix"), _addText);
                    _seqStart = EditorGUILayout.IntField(LC.Combine("Start"), _seqStart);
                    _seqStep = EditorGUILayout.IntField(LC.Combine("Step"), _seqStep);
                    _seqPadding = EditorGUILayout.IntField(LC.Combine("Padding"), _seqPadding);
                    if (EditorGUI.EndChangeCheck())
                    {
                        _seqPadding = Mathf.Max(1, _seqPadding);
                        _seqStep = Mathf.Max(1, _seqStep);
                        UpdatePreviewNames();
                    }

                    break;
            }

            EditorGUILayout.EndVertical();
        }

        #endregion

        #region Asset List

        private void DrawAssetList()
        {
            EditorGUILayout.BeginVertical("HelpBox");
            EditorGUILayout.LabelField(LC.Combine("Core.AssetList"), EditorStyles.boldLabel);

            float itemHeight = EditorGUIUtility.singleLineHeight + 6f;
            float viewHeight = Mathf.Min(_assetList.Count, 20) * itemHeight + 4f;
            if (_assetList.Count == 0)
                viewHeight = 40f;

            if (_assetList.Count == 0)
            {
                EditorGUILayout.HelpBox(LC.Combine("Artw_SelectAssetsHint"), MessageType.Info);
                EditorGUILayout.EndVertical();
                return;
            }

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos, GUILayout.Height(viewHeight));

            for (int i = 0; i < _assetList.Count; i++)
            {
                var item = _assetList[i];
                EditorGUILayout.BeginHorizontal(GUILayout.Height(itemHeight));

                // Icon
                if (item.Icon != null)
                    GUILayout.Label(item.Icon, GUILayout.Width(20), GUILayout.Height(20));
                else
                    GUILayout.Label("", GUILayout.Width(20));

                // Original name
                GUILayout.Label(item.Name, item.Name != item.PreviewName ? GUIUtils.OldNameStyle() : EditorStyles.label,
                    GUILayout.Width(140));

                // Arrow & preview name
                if (item.Name != item.PreviewName)
                {
                    GUILayout.Label("→", EditorStyles.miniLabel, GUILayout.Width(16));
                    // 不合规的预览名在预览阶段就标红，并附带原因提示
                    GUI.color = item.IsValid ? Color.white : Color.red;
                    GUILayout.Label(new GUIContent(item.PreviewName, item.InvalidReason),
                        GUIUtils.PreviewNameStyle(), GUILayout.Width(240));
                    GUI.color = Color.white;
                }

                GUILayout.FlexibleSpace();

                // Type tag
                DrawTypeTag(item.AssetType);

                // Remove button
                if (GUILayout.Button("X", GUIUtils.RemoveBtnStyle(), GUILayout.Width(20), GUILayout.Height(18)))
                    _pendingRemoveIndex = i;

                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        /// <summary>
        /// 执行被延后的条目移除。
        /// <para>Executes the deferred list-item removal.</para>
        /// <para>
        /// IMGUI 中 Layout 事件负责计算并缓存控件矩形，Repaint / MouseUp 复用同一份布局结果；
        /// 在点击按钮的同一次 GUI pass 内 RemoveAt 会让控件数量变化，Unity 判定 GUILayout 不匹配
        /// 并抛 <c>ExitGUIException</c> / <c>Mismatched LayoutGroup</c>。
        /// 因此点击只登记下标，真正移除等到下一次 Layout 事件执行。
        /// </para>
        /// </summary>
        private void ApplyPendingRemove()
        {
            if (_pendingRemoveIndex < 0) return;

            if (Event.current.type != EventType.Layout)
            {
                Repaint();
                return;
            }

            int index = _pendingRemoveIndex;
            _pendingRemoveIndex = -1;
            if (index >= _assetList.Count) return;

            _assetList.RemoveAt(index);
            UpdatePreviewNames();
        }

        private void DrawTypeTag(Type type)
        {
            var tagName = GetTypeName(type);
            var tagColor = GetTypeColor(type);

            var prevBg = GUI.backgroundColor;
            GUI.backgroundColor = tagColor;

            GUILayout.Label(tagName, GUIUtils.TagStyle(), GUILayout.Width(70), GUILayout.Height(18));

            GUI.backgroundColor = prevBg;
        }

        private string GetTypeName(Type type)
        {
            if (type == typeof(Texture2D) || type == typeof(Texture) || type.IsSubclassOf(typeof(Texture)))
                return "Texture";
            if (type == typeof(Material))
                return "Material";
            if (type == typeof(GameObject) || type == typeof(Component))
                return "Prefab";
            if (type == typeof(AudioClip))
                return "Audio";
            if (type.IsSubclassOf(typeof(ScriptableObject)) || type == typeof(ScriptableObject))
                return "ScriptObj";
            if (type == typeof(Shader))
                return LC.Combine("Shader");
            if (type == typeof(AnimationClip) || type.Name == "AnimatorController")
                return "Anim";
            if (type.Name.EndsWith("Controller") || type.Name.EndsWith("Animator"))
                return "Anim";
            return type.Name.Length > 10 ? type.Name[..7] + ".." : type.Name;
        }

        private Color GetTypeColor(Type type)
        {
            if (type == typeof(Texture2D) || type == typeof(Texture) || type.IsSubclassOf(typeof(Texture)))
                return TagTextureColor;
            if (type == typeof(Material))
                return TagMaterialColor;
            if (type == typeof(GameObject) || type == typeof(Component))
                return TagPrefabColor;
            if (type == typeof(AudioClip))
                return TagAudioColor;
            if (type.IsSubclassOf(typeof(ScriptableObject)) || type == typeof(ScriptableObject))
                return TagScriptableObjColor;
            if (type == typeof(Shader))
                return TagShaderColor;
            if (type == typeof(AnimationClip) || type.Name == "AnimatorController" || type.Name.EndsWith("Controller"))
                return TagAnimColor;
            return TagDefaultColor;
        }

        #endregion

        #region Bottom Buttons

        private void DrawBottomButtons()
        {
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button(LC.Combine("Core.PreviewRename"), GUILayout.Height(28)))
            {
                UpdatePreviewNames();
            }

            EditorGUI.BeginDisabledGroup(_assetList.Count == 0);
            if (GUILayout.Button(LC.Combine("Core.ApplyRename"), GUILayout.Height(28)))
            {
                ApplyRename();
            }

            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(_lastRenames.Count == 0);
            if (GUILayout.Button(LC.Combine("Artw_RevertLastRename"), GUILayout.Height(28)))
            {
                RevertLastRename();
            }

            EditorGUI.EndDisabledGroup();

            EditorGUILayout.EndHorizontal();
        }

        #endregion

        #region Apply Rename

        private void ApplyRename()
        {
            // 预建字典统计 (dir, previewName) 出现次数，O(n) 替代 O(n²)
            var nameCounts = new Dictionary<(string dir, string name), int>();
            foreach (var item in _assetList)
            {
                if (item.Name == item.PreviewName) continue;
                var key = (Path.GetDirectoryName(item.Path), item.PreviewName);
                nameCounts.TryGetValue(key, out int count);
                nameCounts[key] = count + 1;
            }

            // 1. 预览名不合规的行直接禁止执行（预览阶段已标红）
            var invalid = new List<AssetInfo>();
            foreach (var item in _assetList)
            {
                if (item.Name == item.PreviewName) continue;
                if (!item.IsValid) invalid.Add(item);
            }

            if (invalid.Count > 0)
            {
                D.Error(LC.Format("Artw_InvalidPreviewNames",
                    invalid.Count, string.Join(", ", invalid.Take(5).Select(a => a.Name))));
                return;
            }

            // 2. 冲突检测：列表内部重名 + 磁盘上同目录已存在的资产
            var conflicts = new List<AssetInfo>();
            var pending = new List<AssetInfo>();
            foreach (var item in _assetList)
            {
                if (item.Name == item.PreviewName) continue;

                string dir = Path.GetDirectoryName(item.Path);
                if (nameCounts.TryGetValue((dir, item.PreviewName), out int count) && count > 1)
                {
                    conflicts.Add(item);
                    continue;
                }

                string newPath = (Path.Combine(dir, item.PreviewName + item.Extension)).Replace("\\", "/");
                if (File.Exists(newPath))
                {
                    conflicts.Add(item);
                    continue;
                }

                pending.Add(item);
            }

            if (pending.Count == 0)
            {
                D.Warning(LC.Format("Artw_NothingToRename", conflicts.Count));
                return;
            }

            // 3. 资产重命名不可 Ctrl+Z：执行前必须由用户确认完整映射表
            var preview = new StringBuilder();
            int shown = 0;
            foreach (var item in pending)
            {
                if (shown++ >= 30)
                {
                    preview.AppendLine(LC.Format("Artw_MoreOmitted", pending.Count - 30));
                    break;
                }

                preview.AppendLine($"{item.Name}  →  {item.PreviewName}");
            }

            if (!EditorUtility.DisplayDialog(
                    LC.Combine("Core.ApplyRename"),
                    LC.Format("Artw_ConfirmRename", pending.Count, preview, conflicts.Count),
                    LC.Combine("Rename"), LC.Combine("Cancel")))
                return;

            int success = 0;
            int failed = 0;
            _lastRenames.Clear();

            try
            {
                // 批量包裹：避免每个资产各自触发一次完整导入流程
                AssetDatabase.StartAssetEditing();

                foreach (var item in pending)
                {
                    string dir = Path.GetDirectoryName(item.Path);
                    string newPath = (Path.Combine(dir, item.PreviewName + item.Extension)).Replace("\\", "/");

                    string error = AssetDatabase.RenameAsset(item.Path, item.PreviewName);
                    if (string.IsNullOrEmpty(error))
                    {
                        // 记录 (新路径, 旧名) 供"还原上次重命名"使用
                        _lastRenames.Add((newPath, item.Name));
                        item.Name = item.PreviewName;
                        item.Path = newPath;
                        success++;
                    }
                    else
                    {
                        D.Error($"{LC.Combine("Artw_RenameFailed")}: {item.Name} → {item.PreviewName}, {error}");
                        failed++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            foreach (var item in conflicts)
                D.Warning($"{LC.Combine("Artw_RenameConflictSkip")}: {item.Name} → {item.PreviewName}");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (success > 0 || failed > 0)
            {
                D.Log(
                    $"{LC.Combine("Rename")} {LC.Combine("Complete")}: {LC.Combine("Success")} {success}, {LC.Combine("Failed")} {failed}");
            }
            else
            {
                D.Log(LC.Combine("Artw_NoNeedRename"));
            }

            RefreshAssetList();
        }

        /// <summary>
        /// 把上次重命名逐个改回原名；失败的条目只告警并保留记录，便于手工处理。
        /// </summary>
        private void RevertLastRename()
        {
            if (_lastRenames.Count == 0) return;

            if (!EditorUtility.DisplayDialog(
                    LC.Combine("Artw_RevertLastRename"),
                    LC.Format("Artw_ConfirmRevert", _lastRenames.Count),
                    LC.Combine("Artw_Revert"), LC.Combine("Cancel")))
                return;

            int success = 0;
            int failed = 0;
            var remaining = new List<(string path, string oldName)>();

            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (var (path, oldName) in _lastRenames)
                {
                    string error = AssetDatabase.RenameAsset(path, oldName);
                    if (string.IsNullOrEmpty(error))
                        success++;
                    else
                    {
                        D.Error(LC.Format("Artw_RevertFailed", path, oldName, error));
                        failed++;
                        remaining.Add((path, oldName));
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            _lastRenames.Clear();
            _lastRenames.AddRange(remaining);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            D.Log(LC.Format("Artw_RevertFinished", success, failed));

            RefreshAssetList();
        }

        #endregion

        #region Preview & Refresh

        private void RefreshAssetList()
        {
            _assetList.Clear();
            AddSelectedAssets();
        }

        private void AddSelectedAssets()
        {
            var selected = Selection.GetFiltered<UnityEngine.Object>(SelectionMode.Assets);
            var existingPaths = new HashSet<string>(_assetList.Select(a => a.Path));

            foreach (var obj in selected)
            {
                var assetPath = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(assetPath)) continue;
                if (AssetDatabase.IsValidFolder(assetPath)) continue;
                if (existingPaths.Contains(assetPath)) continue;

                var info = new AssetInfo
                {
                    Path = assetPath,
                    Name = Path.GetFileNameWithoutExtension(assetPath),
                    Extension = Path.GetExtension(assetPath),
                    AssetType = obj != null ? obj.GetType() : typeof(UnityEngine.Object),
                    Icon = AssetPreview.GetMiniThumbnail(obj)
                };
                if (info.Icon == null && obj != null)
                    info.Icon = EditorGUIUtility.ObjectContent(obj, info.AssetType).image as Texture2D;

                info.PreviewName = info.Name;
                _assetList.Add(info);
                existingPaths.Add(assetPath);
            }

            UpdatePreviewNames();
        }

        private void UpdatePreviewNames()
        {
            for (int i = 0; i < _assetList.Count; i++)
            {
                var item = _assetList[i];
                switch (_mode)
                {
                    case RenameMode.Prefix:
                        item.PreviewName = _addText + item.Name;
                        break;
                    case RenameMode.Suffix:
                        item.PreviewName = item.Name + _addText;
                        break;
                    case RenameMode.Replace:
                        if (!string.IsNullOrEmpty(_findText))
                            item.PreviewName = item.Name.Replace(_findText, _replaceText);
                        else
                            item.PreviewName = item.Name;
                        break;
                    case RenameMode.Sequence:
                        int seqNum = _seqStart + i * _seqStep;
                        item.PreviewName = _addText + seqNum.ToString("D" + _seqPadding);
                        break;
                }

                item.IsValid = ValidatePreviewName(item.PreviewName, out string reason);
                item.InvalidReason = reason;
            }
        }

        /// <summary>
        /// 预览名称合法性校验：非法字符 / 路径分隔符 / ".." / 空串 / 超长都会让重命名把资产移到
        /// 意外位置或直接失败，因此在预览阶段就拦下并标红。
        /// </summary>
        private static bool ValidatePreviewName(string name, out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(name))
            {
                reason = LC.Combine("Artw_ReasonEmpty");
                return false;
            }

            if (name.Length > 200)
            {
                reason = LC.Combine("Artw_ReasonTooLong");
                return false;
            }

            if (name.Contains(".."))
            {
                reason = LC.Combine("Artw_ReasonDotDot");
                return false;
            }

            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0)
            {
                reason = LC.Combine("Artw_ReasonPathSeparator");
                return false;
            }

            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                reason = LC.Combine("Artw_ReasonIllegalChars");
                return false;
            }

            return true;
        }

        #endregion
    }
}
