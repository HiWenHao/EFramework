/*
 * ================================================
 * Describe:        This script is used to builder with editor.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-02-13 16:46:15
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-05-28 16:35:35
 * ScriptVersion:   0.4
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EasyFramework.Ui;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// Ui builder with editor.
    /// </summary>
    [CustomEditor(typeof(UiBinding))]
    public class UiBindingEditor : Editor
    {
        /// <summary> 绑定行中 名字 与 拖拽区 的最小宽度 </summary>
        private const float BindRowFieldMinWidth = 80f;

        private UiBinding _builder;
        private UiBindingConfig _setting;
        private Vector2 _bindListScrollPos;
        private List<string> _tempFiledNames;
        private List<string> _tempComponentTypeNames;
        private Dictionary<string, int> _componentsName;
        private bool _programmaticChangePending;

        private void OnEnable()
        {
            _builder = (UiBinding)target;
            _setting = UiBindingConfig.Instance;

            _builder.Namespace = string.IsNullOrEmpty(_builder.Namespace)
                ? ConfigManager.Project.ScriptNamespace
                : _builder.Namespace;
            if (_builder.CreatePrefab)
                _builder.PrefabPath = string.IsNullOrEmpty(_builder.PrefabPath)
                    ? UiBindingConfig.Instance.UIPrefabPath
                    : _builder.PrefabPath;
            _builder.ScriptPath = string.IsNullOrEmpty(_builder.ScriptPath)
                ? UiBindingConfig.Instance.UICodePath
                : _builder.ScriptPath;

            _tempFiledNames = new List<string>();
            _tempComponentTypeNames = new List<string>();
            _componentsName = new Dictionary<string, int>();

            _builder.SortByType =
                EditorPrefs.GetInt(ConfigManager.Project.AppConst.AppPrefix + "UiBindSortType", 1) == 1;
            _builder.SortByNameLength =
                EditorPrefs.GetInt(ConfigManager.Project.AppConst.AppPrefix + "UiBindSortName", 1) == 1;
            _builder.PackUpBindList = true;

            serializedObject.ApplyModifiedProperties();
        }

        private void OnDisable()
        {
            _tempFiledNames.Clear();
            _componentsName.Clear();
            _tempComponentTypeNames.Clear();
            _setting = null;
            _tempFiledNames = null;
            _componentsName = null;
            _tempComponentTypeNames = null;
        }

        public override void OnInspectorGUI()
        {
            EditorGUI.BeginChangeCheck();
            serializedObject.Update();

            _programmaticChangePending = false;

            DrawSetting();

            DrawAutoBind();

            DrawKvData();

            DrawStartBind();

            bool guiChanged = EditorGUI.EndChangeCheck();
            if (!guiChanged && !_programmaticChangePending)
                return;
            if (!target || !serializedObject.targetObject)
                return;

            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
        }

        #region Draw. 绘制编辑器内容

        private void DrawSetting()
        {
            EditorGUILayout.BeginHorizontal();
            _builder.Namespace =
                EditorGUILayout.TextField(LC.Combine("ScriptNamespace"), _builder.Namespace);
            if (GUILayout.Button(LC.Combine("Ui.DefaultSettings")))
                _builder.Namespace = ConfigManager.Project.ScriptNamespace;
            EditorGUILayout.EndHorizontal();

            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.TextField(LC.Combine("Ui.ScriptClassName"), _builder.gameObject.name);
            EditorGUI.EndDisabledGroup();

            _builder.Describe =
                EditorGUILayout.TextField(LC.Combine("Ui.ScriptDescription"), _builder.Describe);
            EditorGUILayout.Space(6f, true);

            _builder.AutoDestroy =
                EditorGUILayout.Toggle(LC.Combine("Ui.AutoDestroy"), _builder.AutoDestroy);
            if (_builder.AutoDestroy)
            {
                _builder.AutoDestroyCountdown =
                    EditorGUILayout.FloatField(LC.Combine("Ui.DestroyCountdown"),
                        _builder.AutoDestroyCountdown);
                EditorGUILayout.Space(6f, true);
            }

            // 子面板标记：由 UiManager.AddChild 创建，禁止 OpenView 独立打开
            _builder.IsChild = EditorGUILayout.Toggle(LC.Combine("Ui.IsChild"), _builder.IsChild);
            if (_builder.IsChild)
                EditorGUILayout.HelpBox(LC.Combine("Ui.IsChildTip"), MessageType.Info);
            EditorGUILayout.Space(6f, true);

            _builder.ViewType = (UIViewType)EditorGUILayout.EnumPopup("UI" + LC.Combine("Type"), _builder.ViewType);
            if (_builder.ViewType is UIViewType.Cache)
                _builder.ViewType = UIViewType.Page;

            // UI类型下方的两个动画相关字段：动画类型 + 关闭时是否重播动画
            _builder.ViewAnimationType = (UiViewAnimationType)EditorGUILayout.EnumPopup(
                LC.Combine("Ui.AnimatType"), _builder.ViewAnimationType);
            _builder.CloseViewReverseAnimation = EditorGUILayout.ToggleLeft(
                "  " + LC.Combine("Ui.WhenCloseView") + ", " + LC.Combine("Ui.ReversePlayAnimat"),
                _builder.CloseViewReverseAnimation);

            EditorGUILayout.Space(12f, true);

            EditorGUI.BeginChangeCheck();
            _builder.CreatePrefab = EditorGUILayout.Toggle(
                _builder.CreatePrefab
                    ? LC.Combine("Ui.PrefabSavePath")
                    : LC.Combine("Ui.CreatePrefab"),
                _builder.CreatePrefab);
            if (EditorGUI.EndChangeCheck())
            {
                if (_builder.CreatePrefab && string.IsNullOrEmpty(_builder.PrefabPath))
                    _builder.PrefabPath = UiBindingConfig.Instance.UIPrefabPath;
                Repaint();
                EditorUtility.SetDirty(_builder);
            }

            EditorGUILayout.BeginHorizontal();
            if (_builder.CreatePrefab)
            {
                if (string.IsNullOrEmpty(_builder.PrefabPath))
                    _builder.PrefabPath = UiBindingConfig.Instance.UIPrefabPath;

                EditorGUILayout.LabelField(_builder.PrefabPath, GUILayout.ExpandWidth(true));
                DrawSettingSelectPath(false);
            }
            else
            {
                GUILayout.FlexibleSpace();
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(12f, true);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(LC.Combine("Ui.CodeSavePath"));
            DrawSettingSelectPath(true);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField(_builder.ScriptPath);
        }

        private void DrawSettingSelectPath(bool isCodePath)
        {
            if (GUILayout.Button(LC.Combine("SelectPath"), GUILayout.Width(100)))
            {
                string folder = Path.Combine(Application.dataPath,
                    isCodePath ? _builder.ScriptPath : _builder.PrefabPath);
                if (!Directory.Exists(folder)) folder = Application.dataPath;
                string path = EditorUtility.OpenFolderPanel(LC.Combine("SelectPath"), folder, "");
                if (!string.IsNullOrEmpty(path))
                {
                    string assetPath = AbsoluteToAssetPath(path);
                    if (!string.IsNullOrEmpty(assetPath))
                    {
                        if (isCodePath)
                            _builder.ScriptPath = assetPath + "/";
                        else
                            _builder.PrefabPath = assetPath + "/";
                        EditorUtility.SetDirty(_builder);
                    }
                    else
                    {
                        D.Warning(LC.Tr(
                            "[ UiManager ] [ UiBindingEditor ] 所选路径 '{0}' 不在 Assets 目录内",
                            "[ UiManager ] [ UiBindingEditor ] Selected path '{0}' is not inside the Assets folder.",
                            path));
                    }
                }

                Repaint();
            }

            if (!GUILayout.Button(LC.Combine("Ui.DefaultSettings"), GUILayout.Width(100))) return;
            if (isCodePath)
                _builder.ScriptPath = UiBindingConfig.Instance.UICodePath;
            else
                _builder.PrefabPath = UiBindingConfig.Instance.UIPrefabPath;
            EditorUtility.SetDirty(_builder);
            Repaint();
        }

        private void DrawAutoBind()
        {
            EditorGUILayout.Space(12f);
            EditorGUILayout.BeginHorizontal();
            _builder.SortByType =
                EditorGUILayout.Toggle(LC.Combine("Ui.SortByType"), _builder.SortByType);
            _builder.SortByNameLength =
                EditorGUILayout.Toggle(LC.Combine("Ui.SortByNameLength"),
                    _builder.SortByNameLength);
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button(LC.Combine("Ui.AutoBindComponent")))
            {
                AutoBindComponent();
            }
        }

        private void DrawKvData()
        {
            _builder.PackUpBindList = EditorGUILayout.BeginFoldoutHeaderGroup(_builder.PackUpBindList,
                _builder.PackUpBindList ? LC.Combine("Ui.CloseList") : LC.Combine("Ui.OpenList"));

            if (_builder.PackUpBindList)
            {
                EditorGUILayout.BeginVertical("box");
                int bindCount = _builder.BindDatas.Count;
                int visibleRows = bindCount < 10 ? 10 : Mathf.Min(bindCount, 25);
                float rowH = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                _bindListScrollPos = EditorGUILayout.BeginScrollView(
                    _bindListScrollPos, GUILayout.Height(visibleRows * rowH));

                int needDeleteIndex = -1;
                for (int i = 0; i < _builder.BindDatas.Count; i++)
                {
                    var bindData = _builder.BindDatas[i];

                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField($"{i}", GUILayout.Width(20));
                    bool isEnabled = !bindData.Disabled;
                    bool toggled = EditorGUILayout.Toggle(isEnabled, GUILayout.Width(20));
                    if (toggled != isEnabled)
                    {
                        Undo.RecordObject(_builder, "Toggle BindData Enabled");
                        _builder.BindDatas[i].Disabled = !toggled;
                    }

                    EditorGUI.BeginChangeCheck();
                    string editedName = EditorGUILayout.TextField(bindData.ScriptName, GUILayout.ExpandWidth(true),
                        GUILayout.MinWidth(BindRowFieldMinWidth));
                    if (EditorGUI.EndChangeCheck())
                    {
                        string filtered = FilterIdentifier(editedName);
                        if (filtered != bindData.ScriptName)
                        {
                            Undo.RecordObject(_builder, "Rename BindData ScriptName");
                            _builder.BindDatas[i].ScriptName = filtered;
                        }
                    }

                    EditorGUI.BeginChangeCheck();
                    Component newCom = (Component)EditorGUILayout.ObjectField(
                        bindData.BindCom, typeof(Component), true, GUILayout.ExpandWidth(true),
                        GUILayout.MinWidth(BindRowFieldMinWidth));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(_builder, "Set BindCom (ObjectField)");
                        _builder.BindDatas[i].BindCom = newCom;
                        if (newCom != null)
                        {
                            _builder.BindDatas[i].RealName = newCom.gameObject.name;
                            // 拖拽绑定后：按用户规则重写字段名（缩写_对象名 / 缩写_原后缀 / 缩写_非法原值）
                            _builder.BindDatas[i].ScriptName = GenerateScriptName(
                                newCom.GetType().Name, newCom.gameObject.name, bindData.ScriptName);
                        }
                    }

                    DrawBindComponentPopup(i);

                    if (GUILayout.Button("X", GUILayout.Width(22))) needDeleteIndex = i;

                    EditorGUILayout.EndHorizontal();
                }

                if (needDeleteIndex != -1)
                {
                    Undo.RecordObject(_builder, "Remove BindData");
                    _builder.BindDatas.RemoveAt(needDeleteIndex);
                    _programmaticChangePending = true;
                    serializedObject.Update();
                }

                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();

                var nameIssues = ValidateScriptNames(_builder.BindDatas);
                if (nameIssues.Count > 0)
                    EditorGUILayout.HelpBox(string.Join("\n", nameIssues), MessageType.Warning);

                if (GUILayout.Button("+ " + LC.Combine("Ui.AddEmptyElement"), GUILayout.Height(24)))
                {
                    Undo.RecordObject(_builder, "Add empty BindData");
                    _builder.BindDatas.Add(new UiBinding.BindData());
                    _programmaticChangePending = true;
                    serializedObject.Update();
                }
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        /// <summary>
        /// 最右侧组件 Popup：列出目标子物体上的所有组件，点选切换绑定。
        /// 下拉项与当前 BindCom 每帧重新对齐避免错位；同类组件用 #序号 去重。
        /// </summary>
        private void DrawBindComponentPopup(int index)
        {
            var bindData = _builder.BindDatas[index];

            GameObject targetGo = bindData.BindCom != null
                ? bindData.BindCom.gameObject
                : FindChildByName(_builder.transform, bindData.RealName);

            var options = new List<string> { "None" };
            var components = new List<Component> { null };
            int selected = bindData.BindCom == null ? 0 : -1;

            if (targetGo != null)
            {
                var comps = targetGo.GetComponents<Component>();

                var totalByType = new Dictionary<string, int>();
                foreach (var c in comps)
                {
                    if (c == null || c is UiBinding) continue;
                    string t = c.GetType().Name;
                    totalByType[t] = totalByType.TryGetValue(t, out int v) ? v + 1 : 1;
                }

                var seenByType = new Dictionary<string, int>();
                foreach (var c in comps)
                {
                    if (c == null || c is UiBinding) continue;
                    string t = c.GetType().Name;
                    int n = seenByType.GetValueOrDefault(t, 0);
                    seenByType[t] = n + 1;
                    string label = totalByType[t] > 1 ? $"{t} #{n + 1}" : t;
                    options.Add(label);
                    components.Add(c);
                    if (c == bindData.BindCom) selected = components.Count - 1;
                }
            }

            if (selected < 0 && bindData.BindCom != null)
            {
                options.Insert(1, $"{bindData.BindCom.GetType().Name} (外部引用)");
                components.Insert(1, bindData.BindCom);
                selected = 1;
            }

            EditorGUI.BeginChangeCheck();
            int newSelected = EditorGUILayout.Popup(selected, options.ToArray(), GUILayout.Width(100));
            if (!EditorGUI.EndChangeCheck() || newSelected < 0 || newSelected >= components.Count) return;
            Undo.RecordObject(_builder, "Set BindCom (popup)");
            _builder.BindDatas[index].BindCom = components[newSelected];
            if (components[newSelected] == null) return;
            _builder.BindDatas[index].RealName = components[newSelected].gameObject.name;
            // 下拉选择后：按用户规则重写字段名（缩写_对象名 / 缩写_原后缀 / 缩写_非法原值）
            _builder.BindDatas[index].ScriptName = GenerateScriptName(
                components[newSelected].GetType().Name, components[newSelected].gameObject.name, bindData.ScriptName);
        }

        /// <summary>
        /// 按名称在层级中递归查找子物体（与自动绑定的命名规则匹配；存在同名时返回首个匹配）。
        /// </summary>
        private static GameObject FindChildByName(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;

            var direct = root.Find(name);
            if (direct != null) return direct.gameObject;

            foreach (Transform child in root)
            {
                var found = FindChildByName(child, name);
                if (found != null) return found;
            }

            return null;
        }

        #region ScriptName 校验. 字段名合法性（生成代码的 C# 标识符）

        /// <summary> C# 关键字集合（字段名命中则生成代码无法编译） </summary>
        private static readonly HashSet<string> CsharpKeywords = new HashSet<string>
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
            "continue", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false",
            "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
            "internal",
            "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
            "private",
            "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
            "static",
            "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
            "unsafe",
            "ushort", "using", "virtual", "void", "volatile", "while", "var", "nameof"
        };

        /// <summary>
        /// 实时过滤用户输入，仅保留合法标识符字符（字母/数字/下划线，首字符须为字母或下划线）。
        /// 非法字符在输入时即被丢弃，避免生成不可编译代码。
        /// </summary>
        private static string FilterIdentifier(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            for (int k = 0; k < raw.Length; k++)
            {
                char c = raw[k];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' ||
                          (k > 0 && c >= '0' && c <= '9');
                if (ok) sb.Append(c);
            }

            return sb.ToString();
        }

        /// <summary> 判断是否为合法 C# 标识符（与 FilterIdentifier 规则一致） </summary>
        private static bool IsValidIdentifier(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            char first = name[0];
            if (!(first == '_' || (first >= 'a' && first <= 'z') || (first >= 'A' && first <= 'Z'))) return false;
            for (int k = 1; k < name.Length; k++)
            {
                char c = name[k];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'))
                    return false;
            }

            return true;
        }

        /// <summary> 命名空间过滤后仍为空时的兜底值（保证生成代码可编译） </summary>
        private const string FallbackNamespace = "EasyFramework.Ui";

        /// <summary>
        /// 将命名空间过滤为可编译的 C# 命名空间：按 '.' 分段，每段仅保留字母/数字/下划线，
        /// 丢弃空段（如默认值 "PleaseModifyTheNamespace." 的尾点）与前导数字，命中关键字时补 '_'；
        /// 全部无效时回退为 <see cref="FallbackNamespace"/>。
        /// </summary>
        private static string FilterNamespace(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return FallbackNamespace;

            var result = new StringBuilder(raw.Length);
            string[] segments = raw.Split('.');
            foreach (var str in segments)
            {
                string segment = FilterIdentifier(str);
                int start = 0;
                while (start < segment.Length && segment[start] >= '0' && segment[start] <= '9')
                    start++;
                if (start > 0)
                    segment = segment[start..];
                if (segment.Length == 0) continue;
                if (CsharpKeywords.Contains(segment))
                    segment += "_";

                if (result.Length > 0) result.Append('.');
                result.Append(segment);
            }

            return result.Length > 0 ? result.ToString() : FallbackNamespace;
        }

        /// <summary>
        /// 校验所有绑定字段名，返回会导致生成代码编译失败的问题列表（空/重复/关键字/非法字符）。
        /// 既用于列表底部的红色 HelpBox 警告，也在点击「创建」时作为最后一道防呆——
        /// 若存在任意问题则跳过代码/预制件生成并打印 error，避免产出编译不过的脚本。
        /// </summary>
        private static List<string> ValidateScriptNames(List<UiBinding.BindData> datas)
        {
            var issues = new List<string>();
            var seen = new Dictionary<string, int>();
            for (int idx = 0; idx < datas.Count; idx++)
            {
                string name = datas[idx].ScriptName;
                if (string.IsNullOrEmpty(name))
                {
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("NameIsEmpty")}, {LC.Combine("Ui.GeneratedCodeCompileError")}");
                    continue;
                }

                if (CsharpKeywords.Contains(name))
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("Ui.NameIs")} C# {LC.Combine("Ui.KeywordCompileError")}");
                if (!IsValidIdentifier(name))
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("NameIllegalChars")}, {LC.Combine("Ui.FirstCharLetterOrUnderscore")}");
                if (seen.TryGetValue(name, out int first))
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("Ui.NameAnd")} {first} {LC.Combine("Ui.DuplicateRowCompileError")}");
                else
                    seen[name] = idx;
            }

            return issues;
        }

        /// <summary>
        /// 将组件类型名映射为 _rulePrefixes 中的缩写前缀（如 Image→Img、Button→Btn、TextMeshProUGUI→Tmp）；
        /// 不在规则表中则退化为合法化的类型名。
        /// </summary>
        private string GetPrefixAbbreviation(string componentTypeName)
        {
            if (_setting != null)
            {
                foreach (var rule in _setting.RulePrefixes)
                {
                    if (rule.FullName == componentTypeName)
                        return FilterIdentifier(rule.Prefix);
                }
            }

            return FilterIdentifier(componentTypeName);
        }

        /// <summary>
        /// 选定组件后，按用户规则重写 ScriptName：
        /// ① ScriptName 为空        → 组件类型缩写_对象名（对象名实时过滤为合法标识符）；
        /// ② ScriptName 非空且合法   → 仅把首个“_”之前的前缀替换为组件类型缩写，保留“_”之后的自定义部分；
        /// ③ ScriptName 非空但不合法 → 组件类型缩写_原（不合法）ScriptName。
        /// 命名只由所选组件类型 + 物体名决定，不做强去重；重名由底部 ValidateScriptNames 红色 HelpBox 提示。
        /// </summary>
        private string GenerateScriptName(string componentTypeName, string objectName, string currentScriptName)
        {
            string prefix = GetPrefixAbbreviation(componentTypeName);

            // ① 空：缩写_对象名
            if (string.IsNullOrEmpty(currentScriptName))
            {
                string objPart = FilterIdentifier(objectName);
                return string.IsNullOrEmpty(objPart) ? prefix : prefix + "_" + objPart;
            }

            // ② 合法：替换首个“_”之前的旧前缀，保留其后自定义部分
            if (IsValidIdentifier(currentScriptName))
            {
                int idx = currentScriptName.IndexOf('_');
                string rest = idx >= 0 ? currentScriptName.Substring(idx + 1) : currentScriptName;
                return string.IsNullOrEmpty(rest) ? prefix : prefix + "_" + rest;
            }

            // ③ 不合法：缩写_原值（保留用户输入，交由校验提示）
            return prefix + "_" + currentScriptName;
        }

        #endregion

        private void DrawStartBind()
        {
            EditorGUILayout.Space(24f);
            EditorGUILayout.Space(12f);

            var originalColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightGreen;
            bool createClicked = GUILayout.Button(LC.Combine("Ui.BindCreate"), GUILayout.Height(25.0f));
            GUI.contentColor = originalColor;

            if (!createClicked) return;
            var nameIssues = ValidateScriptNames(_builder.BindDatas);
            if (nameIssues.Count > 0)
            {
                foreach (var issue in nameIssues)
                {
                    D.Error(LC.Tr(
                        "[ UiManager ] [ UiBindingEditor ] 生成已终止，字段名问题 → {0}",
                        "[ UiManager ] [ UiBindingEditor ] Generation aborted, field name issue → {0}",
                        issue));
                }

                return;
            }

            if (!GenAutoBindCode())
                return;
            if (_builder.CreatePrefab) CreateOrModifyPrefab();
            EditorApplication.delayCall += AssetDatabase.Refresh;
        }

        #endregion

        /// <summary>
        /// 将绝对路径安全转换为 Unity Assets 路径（以 "Assets/" 开头）
        /// </summary>
        private static string AbsoluteToAssetPath(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath)) return null;

            string normalizedInput = Path.GetFullPath(absolutePath).Replace('\\', '/');
            string normalizedDataPath = Path.GetFullPath(Application.dataPath).Replace('\\', '/');

            if (normalizedInput.StartsWith(normalizedDataPath, StringComparison.OrdinalIgnoreCase))
            {
                return "Assets" + normalizedInput[normalizedDataPath.Length..];
            }

            return null;
        }

        #region Bind. 绑定数据内容

        private void AutoBindComponent()
        {
            if (Application.isPlaying)
                return;

            Undo.RecordObject(_builder, "Auto Bind Components");
            _builder.BindDatas.Clear();
            _componentsName.Clear();
            Transform[] children = _builder.gameObject.GetComponentsInChildren<Transform>(true);
            foreach (Transform child in children)
            {
                if (child == _builder.transform) continue;

                // 跳过属于其他 UiBinding 子物体的控件
                UiBinding autoSelf = child.gameObject.GetComponent<UiBinding>();
                UiBinding autoParent = child.gameObject.GetComponentInParent<UiBinding>(true);
                if (autoSelf == null && autoParent != null && autoParent != _builder) continue;

                _tempFiledNames.Clear();
                _tempComponentTypeNames.Clear();
                if (!IsValidBind(child, _tempFiledNames, _tempComponentTypeNames)) continue;

                for (int i = 0; i < _tempFiledNames.Count; i++)
                {
                    Component com = child.GetComponent(_tempComponentTypeNames[i]);
                    if (com == null)
                        D.Error(LC.Tr(
                            "[ UiManager ] [ UiBindingEditor ] {0}上不存在{1}的组件",
                            "[ UiManager ] [ UiBindingEditor ] Component {1} not found on {0}",
                            child.name, _tempComponentTypeNames[i]));
                    else AddBindData(child.name, _tempFiledNames[i], com);
                }
            }

            _programmaticChangePending = true;
            serializedObject.Update();
        }

        private void AddBindData(string rectName, string filedName, Component needBindingComponent)
        {
            int bindingCount = _builder.BindDatas.Count;
            List<string> nameList = new List<string>();
            for (int i = 0; i < bindingCount; i++)
            {
                string elementName = _builder.BindDatas[i].ScriptName;
                if (elementName == filedName)
                {
                    D.Error(LC.Tr(
                        "[ UiManager ] [ UiBindingEditor ] 有重复名字！请检查后重新生成！Name:{0}",
                        "[ UiManager ] [ UiBindingEditor ] Duplicate name! Please check and regenerate. Name: {0}",
                        rectName));
                    return;
                }

                nameList.Add(elementName);
            }

            string componentsName = needBindingComponent.GetType().Name;
            List<string> comNameList = new List<string>();
            if (_builder.SortByType && _builder.SortByNameLength)
            {
                if (!_componentsName.TryAdd(componentsName, bindingCount))
                {
                    foreach (var item in _componentsName.Keys) comNameList.Add(item);
                    int indexOf = comNameList.IndexOf(componentsName) + 1;
                    for (int i = indexOf; i < comNameList.Count; i++) ++_componentsName[comNameList[i]];
                    int endIndex = indexOf >= comNameList.Count
                        ? _builder.BindDatas.Count
                        : _componentsName[comNameList[indexOf]] - 1;
                    bindingCount = EditorUtils.GetIndexWithLengthSort(filedName.Length, nameList,
                        _componentsName[comNameList[indexOf - 1]], endIndex);
                }
            }
            else if (_builder.SortByType && !_builder.SortByNameLength)
            {
                if (!_componentsName.TryAdd(componentsName, bindingCount))
                {
                    bindingCount = ++_componentsName[componentsName];
                    foreach (var item in _componentsName.Keys) comNameList.Add(item);
                    for (int i = comNameList.IndexOf(componentsName) + 1; i < comNameList.Count; i++)
                        ++_componentsName[comNameList[i]];
                }
            }
            else if (!_builder.SortByType && _builder.SortByNameLength)
                bindingCount = EditorUtils.GetIndexWithLengthSort(filedName.Length, nameList, 0, nameList.Count);
            else
                bindingCount = nameList.Count;

            _builder.BindDatas.Insert(bindingCount, new UiBinding.BindData
            {
                BindCom = needBindingComponent,
                RealName = rectName,
                ScriptName = filedName,
            });
        }

        private bool IsValidBind(Transform trans, List<string> filedNames, List<string> componentTypeNames)
        {
            string[] strArray = trans.name.Split('_');
            if (strArray.Length == 1) return false;

            bool isFind = false;
            string filedName = strArray[^1];
            filedName = EditorUtils.RemovePunctuation(filedName).Trim();

            for (int i = 0; i < strArray.Length - 1; i++)
            {
                string prefixes = strArray[i];
                foreach (RulePrefixes autoBindRulePrefix in _setting.RulePrefixes)
                {
                    if (!autoBindRulePrefix.Prefix.Equals(prefixes)) continue;
                    filedNames.Add($"{prefixes}_{filedName}");
                    componentTypeNames.Add(autoBindRulePrefix.FullName);
                    isFind = true;
                    break;
                }

                if (!isFind)
                    D.Warning(LC.Tr(
                        "[ UiManager ] [ UiBindingEditor ] {0}的命名中{1}不存在对应的组件类型，绑定失败",
                        "[ UiManager ] [ UiBindingEditor ] No component type matches the prefix {1} in the name of {0}, binding failed",
                        trans.name, prefixes));
            }

            return isFind;
        }

        #endregion

        #region Create prefab file. 生成预制件文件

        private void CreateOrModifyPrefab()
        {
            string fullPath = Path.Combine(Application.dataPath, _builder.PrefabPath, $"{_builder.name}.prefab");
            fullPath = fullPath.Replace("Assets/Assets", "Assets");
            fullPath = fullPath.Replace("Assets\\Assets", "Assets");

            // 覆盖已有预制件会丢失其上全部手动调整：先确认，再留一份 .bak 备份
            if (File.Exists(fullPath))
            {
                if (!EditorUtility.DisplayDialog(
                        LC.Combine("Ui.OverwritePrefabTitle"),
                        LC.Format("Ui.OverwritePrefabConfirm", fullPath),
                        LC.Combine("Ui.OverwriteAction"),
                        LC.Combine("Cancel")))
                    return;

                try
                {
                    FileToolkit.BackupFile(fullPath);
                }
                catch (Exception e)
                {
                    D.Error(LC.Format("Ui.PrefabBackupFailed", fullPath, e.Message));
                    return;
                }
            }

            string dir = Path.GetDirectoryName(fullPath);
            if (!Directory.Exists(dir) && dir != null) Directory.CreateDirectory(dir);
            PrefabUtility.SaveAsPrefabAssetAndConnect(_builder.gameObject, fullPath, InteractionMode.UserAction);
            AssetDatabase.SaveAssets();
        }

        #endregion

        #region Create code file. 生成代码文件

        private const string StrChangeTime = "* ModifyTime:";
        private const string StrChangeAuthor = "* ModifyAuthor:";
        private const string ButtonEventsStart = "#region Button invoke event. Do not change here.不要更改这行 -- Auto";
        private const string ButtonEventsEnd = "#endregion button invoke event. Do not change here.不要更改这行 -- Auto";

        private const string ScriptExplain =
            "    //-----The script is auto generated. Please do not make any changes-----";

        /// <summary>
        /// Gen auto bind code on the basis of special scriptName.
        /// 基于特殊名称生成自动绑定代码
        /// </summary>
        /// <returns>是否成功生成；存量 Logic 命名空间不一致等会导致终止并返回 false</returns>
        private bool GenAutoBindCode()
        {
            string codePath = !string.IsNullOrEmpty(_builder.ScriptPath)
                ? _builder.ScriptPath
                : UiBindingConfig.Instance.UICodePath;

            string className = _builder.name;
            if (!IsValidIdentifier(className) || CsharpKeywords.Contains(className))
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] 预制件名 [{0}] 不是合法的 C# 类名，已终止生成。",
                    "[ UiManager ] [ UiBindingEditor ] Prefab name [{0}] is not a valid C# class name; generation aborted.",
                    className));
                return false;
            }

            string viewPath = Path.Combine(codePath, "UiView", $"{className}");
            string logicPath = Path.Combine(codePath, "UiViewLogic", $"{className}");

            if (!Directory.Exists(viewPath))
                Directory.CreateDirectory(viewPath);
            if (!Directory.Exists(logicPath))
                Directory.CreateDirectory(logicPath);

            // 修复：使用同步列表存储其他组件信息，避免 Dictionary 遍历顺序不确定导致的字段绑定错位
            var buttonScriptNames = new List<string>(); // Button 的字段名 (ScriptName)
            var buttonProScriptNames = new List<string>();
            var otherScriptNames = new List<string>(); // 其他组件的字段名
            var otherTypeNames = new List<string>(); // 其他组件的类型名 (如 "Text", "Image")

            foreach (var bindingData in _builder.BindDatas)
            {
                if (bindingData.BindCom == null || bindingData.Disabled) continue;
                Type type = bindingData.BindCom.GetType();
                if (type == typeof(ButtonPro))
                {
                    buttonProScriptNames.Add(bindingData.ScriptName);
                }
                else if (type == typeof(UnityEngine.UI.Button))
                {
                    buttonScriptNames.Add(bindingData.ScriptName);
                }
                else
                {
                    otherScriptNames.Add(bindingData.ScriptName);
                    otherTypeNames.Add(type.Name);
                }
            }

            viewPath = Path.Combine(viewPath, $"{className}.cs");
            logicPath = Path.Combine(logicPath, $"{className}Logic.cs");

            List<string> usingNamespaces = new List<string>();

            string[] baseNamespaces =
            {
                "UnityEngine",
                "UnityEngine.UI",
                "EasyFramework",
                "EasyFramework.Ui"
            };
            foreach (string ns in baseNamespaces)
            {
                if (!usingNamespaces.Contains(ns))
                    usingNamespaces.Add(ns);
            }

            foreach (var bindingData in _builder.BindDatas)
            {
                if (bindingData.BindCom == null || bindingData.Disabled) continue;
                Type type = bindingData.BindCom.GetType();
                string ns = type.Namespace;
                if (!string.IsNullOrEmpty(ns) && !usingNamespaces.Contains(ns))
                    usingNamespaces.Add(ns);
            }

            bool hasTMPro = false;
            foreach (var bindingData in _builder.BindDatas)
            {
                if (bindingData.BindCom == null || bindingData.Disabled) continue;
                if (bindingData.BindCom.GetType().Name == "TextMeshProUGUI")
                {
                    hasTMPro = true;
                    break;
                }
            }

            if (hasTMPro && !usingNamespaces.Contains("TMPro"))
                usingNamespaces.Add("TMPro");

            StringBuilder commonSb = new StringBuilder();
            commonSb.AppendLine(EditorInfoToolkit.GetFileHead(_builder.Describe));
            commonSb.AppendLine();
            foreach (string ns in usingNamespaces)
            {
                commonSb.AppendLine($"using {ns};");
            }

            commonSb.AppendLine();
            string rawNamespace =
                !string.IsNullOrEmpty(_builder.Namespace) ? _builder.Namespace : ConfigManager.Project?.ScriptNamespace;
            string commonNamespace = FilterNamespace(rawNamespace);
            if (!string.IsNullOrEmpty(rawNamespace) && commonNamespace != rawNamespace)
                D.Warning(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] 命名空间 [{0}] 含不支持的字符，已自动过滤为 [{1}]",
                    "[ UiManager ] [ UiBindingEditor ] Namespace [{0}] contains unsupported characters; filtered to [{1}]",
                    rawNamespace, commonNamespace));

            // 存量 Logic 预检：命名空间不一致直接终止生成，且必须在写 View 文件之前拦截，
            // 否则会留下“View 已改写、Logic 仍旧命名空间”的必然编译失败半成品。
            List<string> existingLogicLines = null;
            if (File.Exists(logicPath))
            {
                existingLogicLines = new List<string>(File.ReadAllLines(logicPath));
                if (!EnsureLogicHeader(existingLogicLines, commonNamespace, logicPath))
                    return false;

                // 标记区必须成对存在：View 会为每个按钮生成 onClick.AddListener(OnClickXxx)，
                // 若 Logic 缺标记则补写逻辑会静默跳过，留下必然编译失败的半成品。
                if (!HasButtonEventsRegion(existingLogicLines, logicPath))
                    return false;
            }

            commonSb.AppendLine($"namespace {commonNamespace}");
            commonSb.AppendLine("{");

            // ========== 生成 View 文件 ==========
            // 子面板实现 IUiChildView 标记接口，供 OpenView 在实例化前零成本拦截
            string viewInterface = _builder.IsChild ? nameof(IUiChildView) : nameof(IUiView);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(ScriptExplain);
            sb.AppendLine($"    public partial class {className} : {viewInterface}");
            sb.AppendLine("    {");
            sb.AppendLine("        uint IUiView.SerialId { get; set; }");
            sb.AppendLine("        public UiBinding Binding { get; private set; }");
            sb.AppendLine("        public RectTransform View { get; private set; }");
            sb.AppendLine();
            for (int i = 0; i < otherScriptNames.Count; i++)
                sb.AppendLine($"        private {otherTypeNames[i]} {otherScriptNames[i]};");
            sb.AppendLine();
            foreach (var scriptName in buttonScriptNames)
                sb.AppendLine($"        private Button {scriptName};");
            sb.AppendLine();
            foreach (var scriptName in buttonProScriptNames)
                sb.AppendLine($"        private ButtonPro {scriptName};");
            sb.AppendLine();
            sb.AppendLine("        void IUiView.Bind(RectTransform uiViewRect, UiBinding binding)");
            sb.AppendLine("        {");
            sb.AppendLine("            View = uiViewRect;");
            sb.AppendLine("            Binding = binding;");

            for (int i = 0; i < otherScriptNames.Count; i++)
                sb.AppendLine(
                    $"            {otherScriptNames[i]} = Binding.Resolve<{otherTypeNames[i]}>(nameof({otherScriptNames[i]}));");

            foreach (var btnName in buttonScriptNames)
            {
                sb.AppendLine(
                    $"            {btnName} = Binding.Resolve<Button>(nameof({btnName}));");
                sb.AppendLine(
                    $"            {btnName}.onClick.AddListener(OnClick{btnName});");
            }

            foreach (var btnProName in buttonProScriptNames)
            {
                sb.AppendLine(
                    $"            {btnProName} = Binding.Resolve<ButtonPro>(nameof({btnProName}));");
                sb.AppendLine(
                    $"            {btnProName}.onClick.AddListener(OnClick{btnProName});");
            }

            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        void IUiView.Dispose()");
            sb.AppendLine("        {");
            foreach (var scriptName in buttonScriptNames)
            {
                sb.AppendLine($"            {scriptName}?.onClick.RemoveListener(OnClick{scriptName});");
                sb.AppendLine($"            {scriptName} = null;");
            }

            foreach (var scriptName in buttonProScriptNames)
            {
                sb.AppendLine($"            {scriptName}?.onClick.RemoveListener(OnClick{scriptName});");
                sb.AppendLine($"            {scriptName} = null;");
            }

            foreach (var scriptName in otherScriptNames)
            {
                sb.AppendLine($"            {scriptName} = null;");
            }

            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine(ScriptExplain);
            sb.AppendLine("}");
            File.WriteAllText(viewPath, commonSb + sb.ToString(), Encoding.UTF8);

            // ========== 生成/更新 Logic 文件 ==========
            sb.Clear();
            if (!File.Exists(logicPath))
            {
                // 首次创建 Logic 文件
                sb.AppendLine("    /// <summary>");
                sb.AppendLine($"    /// {_builder.Describe}");
                sb.AppendLine("    /// </summary>");
                sb.AppendLine($"    public partial class {className}");
                sb.AppendLine("    {");
                sb.AppendLine("        void IUiView.Awake()");
                sb.AppendLine("        {");
                sb.AppendLine("        }");
                sb.AppendLine();
                sb.AppendLine("        void IUiView.Quit()");
                sb.AppendLine("        {");
                sb.AppendLine("        }");
                sb.AppendLine();
                sb.AppendLine("        " + ButtonEventsStart);
                foreach (var scriptName in buttonProScriptNames)
                {
                    sb.AppendLine();
                    sb.AppendLine($"        private void OnClick{scriptName}()");
                    sb.AppendLine("        {");
                    sb.AppendLine($"            D.Log(\"OnClick:  {scriptName}\");");
                    sb.AppendLine("        }");
                }

                foreach (var scriptName in buttonScriptNames)
                {
                    sb.AppendLine();
                    sb.AppendLine($"        private void OnClick{scriptName}()");
                    sb.AppendLine("        {");
                    sb.AppendLine($"            D.Log(\"OnClick:  {scriptName}\");");
                    sb.AppendLine("        }");
                }

                sb.AppendLine();
                sb.AppendLine("        " + ButtonEventsEnd);
                sb.AppendLine("    }");
                sb.AppendLine("}");
                File.WriteAllText(logicPath, commonSb + sb.ToString(), Encoding.UTF8);
            }
            else
            {
                // 已在写 View 文件前完成命名空间校验与 using 补齐
                List<string> logicList = existingLogicLines ?? new List<string>(File.ReadAllLines(logicPath));

                int endIndex = -1;
                for (int i = logicList.Count - 1; i >= 0; i--)
                {
                    if (!logicList[i].Contains(ButtonEventsEnd)) continue;
                    endIndex = i;
                    break;
                }

                if (endIndex != -1)
                {
                    // 合并所有按钮的字段名（用于去重）
                    var allButtonScriptNames = new List<string>();
                    allButtonScriptNames.AddRange(buttonProScriptNames);
                    allButtonScriptNames.AddRange(buttonScriptNames);
                    foreach (var btnScript in allButtonScriptNames)
                    {
                        bool alreadyExists = false;
                        foreach (var line in logicList)
                        {
                            if (!line.Contains($"private void OnClick{btnScript}()"))
                                continue;

                            alreadyExists = true;
                            break;
                        }

                        if (alreadyExists) continue;

                        string newEvent =
                            $"        private void OnClick{btnScript}()\n        {{\n            D.Log(\"OnClick:  {btnScript}\");\n        }}\n";
                        logicList.Insert(endIndex, newEvent);
                        endIndex++; // 插入后索引后移
                    }
                }

                ChangeFileHead(logicList);
                File.WriteAllLines(logicPath, logicList);
            }

            return true;
        }

        /// <summary>
        /// 存量 Logic 文件头校正：缺失时在顶层 using 区追加 <c>using EasyFramework.Ui;</c>（只插入一行，
        /// 不改用户代码），并校验命名空间是否与本次生成结果一致；不一致返回 false 终止生成并报错。
        /// </summary>
        private static bool EnsureLogicHeader(List<string> lines, string expectedNamespace, string logicPath)
        {
            const string uiUsing = "using EasyFramework.Ui;";
            bool hasUiUsing = false;
            int lastTopLevelUsingIndex = -1;
            int firstTopLevelNamespaceIndex = -1;
            int conditionalDepth = 0;
            string existingNamespace = null;

            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].Trim();
                // 当前行是否位于 #if 条件块内（#if 行本身按块外处理）
                bool inConditional = conditionalDepth > 0;

                if (trimmed.StartsWith("#if", StringComparison.Ordinal))
                    conditionalDepth++;
                else if (trimmed.StartsWith("#endif", StringComparison.Ordinal))
                    conditionalDepth = Math.Max(0, conditionalDepth - 1);

                if (inConditional) continue;

                if (trimmed.StartsWith(uiUsing, StringComparison.Ordinal))
                    hasUiUsing = true;
                if (trimmed.StartsWith("using ", StringComparison.Ordinal))
                    lastTopLevelUsingIndex = i;
                if (firstTopLevelNamespaceIndex < 0 && trimmed.StartsWith("namespace ", StringComparison.Ordinal))
                {
                    firstTopLevelNamespaceIndex = i;
                    string ns = trimmed["namespace ".Length..].TrimStart();
                    int cut = ns.IndexOfAny(new[] { '{', ';', ' ', '\t' });
                    existingNamespace = cut >= 0 ? ns[..cut] : ns;
                }
            }

            if (existingNamespace != null && existingNamespace != expectedNamespace)
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] 生成已终止：存量 Logic [{0}] 的命名空间 [{1}] 与本次生成结果 [{2}] 不一致。请统一命名空间后重试，或删除该 Logic 文件重新生成。",
                    "[ UiManager ] [ UiBindingEditor ] Generation aborted: namespace [{1}] in existing Logic [{0}] differs from the generated namespace [{2}]. Unify the namespace and retry, or delete the Logic file and regenerate.",
                    logicPath, existingNamespace, expectedNamespace));
                return false;
            }

            if (!hasUiUsing)
            {
                // 只插入到顶层 using 区：有顶层 using 就追加在其后，否则放在顶层 namespace 之前，
                // 不会落进 #if UNITY_EDITOR 之类的条件块，避免 Player 构建 CS0246
                int insertIndex = lastTopLevelUsingIndex >= 0
                    ? lastTopLevelUsingIndex + 1
                    : firstTopLevelNamespaceIndex >= 0
                        ? firstTopLevelNamespaceIndex
                        : 0;
                lines.Insert(insertIndex, uiUsing);
            }

            return true;
        }

        /// <summary>
        /// 存量 Logic 的按钮事件标记区必须成对存在（Start 与 End 都在，且 End 在 Start 之后）。
        /// 缺失或顺序颠倒时返回 false 并报错，供调用方在写 View 文件之前终止整次生成。
        /// </summary>
        private static bool HasButtonEventsRegion(List<string> lines, string logicPath)
        {
            int startIndex = -1;
            int endIndex = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (startIndex < 0 && lines[i].Contains(ButtonEventsStart)) startIndex = i;
                if (lines[i].Contains(ButtonEventsEnd)) endIndex = i;
            }

            if (startIndex >= 0 && endIndex > startIndex) return true;

            D.Error(LC.Format("Ui.LogicButtonEventsRegionBroken", logicPath, startIndex, endIndex));
            return false;
        }

        private void ChangeFileHead(List<string> strList)
        {
            for (int i = 0; i < strList.Count; i++)
            {
                if (strList[i].Contains(StrChangeAuthor))
                {
                    strList[i] = $" {StrChangeAuthor}    {EditorInfoToolkit.GetAuthorName()}";
                    continue;
                }

                if (!strList[i].Contains(StrChangeTime)) continue;
                strList[i] = $" {StrChangeTime}      {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
                return;
            }
        }

        #endregion
    }
}