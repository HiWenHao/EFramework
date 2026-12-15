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
using System.Text.RegularExpressions;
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

        /// <summary> 未命中前缀规则的节点汇总里最多列出的条数 </summary>
        private const int MaxUnmatchedShown = 10;

        private UiBinding _builder;
        private UiBindingConfig _setting;
        private Vector2 _bindListScrollPos;
        private List<string> _tempFiledNames;
        private List<string> _tempComponentTypeNames;
        private Dictionary<string, int> _componentsName;
        private bool _programmaticChangePending;

        //  组件下拉与按名查找的复用缓冲：每行每次 IMGUI 事件都重建会分配数组 / 列表 / 字典，大绑定表下明显卡顿
        private readonly List<Component> _popupRawComponents = new List<Component>();
        private readonly List<Component> _popupComponents = new List<Component>();
        private readonly List<string> _popupOptions = new List<string>();
        private readonly Dictionary<string, int> _popupTotalByType = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _popupSeenByType = new Dictionary<string, int>();
        private readonly Dictionary<string, GameObject> _childLookupCache = new Dictionary<string, GameObject>();
        private readonly List<string> _unmatchedBindNames = new List<string>();

        private static string SortByTypePrefKey => ConfigManager.Project.AppConst.AppPrefix + "UiBindSortType";
        private static string SortByNameLengthPrefKey => ConfigManager.Project.AppConst.AppPrefix + "UiBindSortName";
        private static string PackUpBindListPrefKey => ConfigManager.Project.AppConst.AppPrefix + "UiBindPackUpList";

        private static bool ReadBoolPref(string key, bool defaultValue)
            => EditorPrefs.GetInt(key, defaultValue ? 1 : 0) == 1;

        private static void WriteBoolPref(string key, bool value)
            => EditorPrefs.SetInt(key, value ? 1 : 0);

        private void OnEnable()
        {
            _builder = (UiBinding)target;
            _setting = UiBindingConfig.Instance;

            _tempFiledNames = new List<string>();
            _tempComponentTypeNames = new List<string>();
            _componentsName = new Dictionary<string, int>();

            //  排序与折叠是跨资产的偏好：只读不写 EditorPrefs 的话，Inspector 每次重建都会被重置回默认值
            _builder.SortByType = ReadBoolPref(SortByTypePrefKey, true);
            _builder.SortByNameLength = ReadBoolPref(SortByNameLengthPrefKey, true);
            _builder.PackUpBindList = ReadBoolPref(PackUpBindListPrefKey, true);

            //  自动填充的默认值属于序列化字段：不标脏的话 Prefab Stage 下不会落盘，内存值与资产值会长期不一致
            string namespaceValue = string.IsNullOrEmpty(_builder.Namespace)
                ? ConfigManager.Project.ScriptNamespace
                : _builder.Namespace;
            string prefabPathValue = _builder.CreatePrefab && string.IsNullOrEmpty(_builder.PrefabPath)
                ? UiBindingConfig.Instance.UIPrefabPath
                : _builder.PrefabPath;
            string scriptPathValue = string.IsNullOrEmpty(_builder.ScriptPath)
                ? UiBindingConfig.Instance.UICodePath
                : _builder.ScriptPath;

            if (namespaceValue != _builder.Namespace ||
                prefabPathValue != _builder.PrefabPath ||
                scriptPathValue != _builder.ScriptPath)
            {
                Undo.RecordObject(_builder, "Auto fill UI paths");
                _builder.Namespace = namespaceValue;
                _builder.PrefabPath = prefabPathValue;
                _builder.ScriptPath = scriptPathValue;
                EditorUtility.SetDirty(_builder);
            }

            //  先减后加：Inspector 重建时重复订阅会让缓存被清两次（无害但会产生多余回调）
            EditorApplication.hierarchyChanged -= ClearChildLookupCache;
            EditorApplication.hierarchyChanged += ClearChildLookupCache;
            Undo.undoRedoPerformed -= ClearChildLookupCache;
            Undo.undoRedoPerformed += ClearChildLookupCache;

            serializedObject.ApplyModifiedProperties();
        }

        private void OnDisable()
        {
            EditorApplication.hierarchyChanged -= ClearChildLookupCache;
            Undo.undoRedoPerformed -= ClearChildLookupCache;

            _tempFiledNames.Clear();
            _componentsName.Clear();
            _tempComponentTypeNames.Clear();
            _popupRawComponents.Clear();
            _popupComponents.Clear();
            _popupOptions.Clear();
            _popupTotalByType.Clear();
            _popupSeenByType.Clear();
            _childLookupCache.Clear();
            _unmatchedBindNames.Clear();
            _setting = null;
            _tempFiledNames = null;
            _componentsName = null;
            _tempComponentTypeNames = null;
        }

        private void ClearChildLookupCache()
        {
            _childLookupCache.Clear();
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
                //  与字段上的 [Min(0)] 保持一致：负数倒计时无意义
                _builder.AutoDestroyCountdown = Mathf.Max(0f,
                    EditorGUILayout.FloatField(LC.Combine("Ui.DestroyCountdown"),
                        _builder.AutoDestroyCountdown));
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
                //  配置值是 "Assets/..." 资产相对路径，直接与 dataPath 拼接会得到 Assets/Assets 重复段
                string folder = AssetPathToAbsolute(isCodePath ? _builder.ScriptPath : _builder.PrefabPath);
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
            EditorGUI.BeginChangeCheck();
            bool sortByType = EditorGUILayout.Toggle(LC.Combine("Ui.SortByType"), _builder.SortByType);
            bool sortByNameLength = EditorGUILayout.Toggle(LC.Combine("Ui.SortByNameLength"),
                _builder.SortByNameLength);
            if (EditorGUI.EndChangeCheck())
            {
                _builder.SortByType = sortByType;
                _builder.SortByNameLength = sortByNameLength;
                WriteBoolPref(SortByTypePrefKey, sortByType);
                WriteBoolPref(SortByNameLengthPrefKey, sortByNameLength);
            }
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button(LC.Combine("Ui.AutoBindComponent")))
            {
                AutoBindComponent();
            }
        }

        private void DrawKvData()
        {
            bool packUp = EditorGUILayout.BeginFoldoutHeaderGroup(_builder.PackUpBindList,
                _builder.PackUpBindList ? LC.Combine("Ui.CloseList") : LC.Combine("Ui.OpenList"));
            if (packUp != _builder.PackUpBindList)
            {
                _builder.PackUpBindList = packUp;
                WriteBoolPref(PackUpBindListPrefKey, packUp);
            }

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
                        string filtered = CodeGenGuard.SanitizeIdentifier(editedName);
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

                var nameIssues = ValidateScriptNames(_builder.BindDatas, _builder.gameObject.name);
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
        /// 下拉项与当前 BindCom 每次重绘重新对齐避免错位；同类组件用 #序号 去重。
        /// </summary>
        private void DrawBindComponentPopup(int index)
        {
            var bindData = _builder.BindDatas[index];

            GameObject targetGo = bindData.BindCom != null
                ? bindData.BindCom.gameObject
                : FindChildByNameCached(bindData.RealName);

            _popupOptions.Clear();
            _popupComponents.Clear();
            _popupOptions.Add("None");
            _popupComponents.Add(null);
            int selected = bindData.BindCom == null ? 0 : -1;

            if (targetGo != null)
            {
                //  非分配重载：避免每行每次 IMGUI 事件都分配一份组件数组
                _popupRawComponents.Clear();
                targetGo.GetComponents<Component>(_popupRawComponents);

                _popupTotalByType.Clear();
                foreach (var c in _popupRawComponents)
                {
                    if (c == null || c is UiBinding) continue;
                    string t = c.GetType().Name;
                    _popupTotalByType[t] = _popupTotalByType.TryGetValue(t, out int v) ? v + 1 : 1;
                }

                _popupSeenByType.Clear();
                foreach (var c in _popupRawComponents)
                {
                    if (c == null || c is UiBinding) continue;
                    string t = c.GetType().Name;
                    int n = _popupSeenByType.TryGetValue(t, out int seen) ? seen : 0;
                    _popupSeenByType[t] = n + 1;
                    _popupOptions.Add(_popupTotalByType[t] > 1 ? $"{t} #{n + 1}" : t);
                    _popupComponents.Add(c);
                    if (c == bindData.BindCom) selected = _popupComponents.Count - 1;
                }
            }

            if (selected < 0 && bindData.BindCom != null)
            {
                _popupOptions.Insert(1, $"{bindData.BindCom.GetType().Name} (外部引用)");
                _popupComponents.Insert(1, bindData.BindCom);
                selected = 1;
            }

            EditorGUI.BeginChangeCheck();
            int newSelected = EditorGUILayout.Popup(selected, _popupOptions.ToArray(), GUILayout.Width(100));
            if (!EditorGUI.EndChangeCheck() || newSelected < 0 || newSelected >= _popupComponents.Count) return;
            Undo.RecordObject(_builder, "Set BindCom (popup)");
            _builder.BindDatas[index].BindCom = _popupComponents[newSelected];
            if (_popupComponents[newSelected] == null) return;
            _builder.BindDatas[index].RealName = _popupComponents[newSelected].gameObject.name;
            // 下拉选择后：按用户规则重写字段名（缩写_对象名 / 缩写_原后缀 / 缩写_非法原值）
            _builder.BindDatas[index].ScriptName = GenerateScriptName(
                _popupComponents[newSelected].GetType().Name, _popupComponents[newSelected].gameObject.name, bindData.ScriptName);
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

        /// <summary>
        /// 带缓存的按名查找：层级递归在每行每次 IMGUI 事件都跑一遍会明显卡顿。
        /// 缓存命中时校验名字（节点改名后立即失效），层级变化与撤销重做时整体清空。
        /// </summary>
        private GameObject FindChildByNameCached(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            if (_childLookupCache.TryGetValue(name, out GameObject cached))
            {
                if (cached == null) return null;
                if (cached.name == name) return cached;
            }

            GameObject found = FindChildByName(_builder.transform, name);
            _childLookupCache[name] = found;
            return found;
        }

        #region ScriptName 校验. 字段名合法性（生成代码的 C# 标识符）

        // 标识符 / 命名空间的字符集、关键字与合法化规则统一走 core 的 CodeGenGuard，避免与其它生成器各写一份而漂移

        /// <summary> 命名空间过滤后仍为空时的兜底值（保证生成代码可编译） </summary>
        private const string FallbackNamespace = "EasyFramework.Ui";

        /// <summary>
        /// 校验所有绑定字段名，返回会导致生成代码编译失败的问题列表（空/重复/关键字/非法字符/与生成类成员重名）。
        /// 既用于列表底部的红色 HelpBox 警告，也在点击「创建」时作为最后一道防呆——
        /// 若存在任意问题则跳过代码/预制件生成并打印 error，避免产出编译不过的脚本。
        /// </summary>
        private static List<string> ValidateScriptNames(List<UiBinding.BindData> datas, string className)
        {
            var issues = new List<string>();
            var seen = new Dictionary<string, int>();

            //  生成类自身成员的保留名：字段与之重名会直接 CS0102 / CS0542
            var reserved = new HashSet<string>(StringComparer.Ordinal) { "Binding", "View" };
            if (!string.IsNullOrEmpty(className)) reserved.Add(className);

            //  按钮字段会在 Logic 里生成 OnClick{字段名} 方法，与之同名的非按钮字段同样撞名
            foreach (var data in datas)
            {
                if (data.Disabled || data.BindCom == null || string.IsNullOrEmpty(data.ScriptName)) continue;
                Type type = data.BindCom.GetType();
                if (type == typeof(ButtonPro) || type == typeof(UnityEngine.UI.Button))
                    reserved.Add("OnClick" + data.ScriptName);
            }

            for (int idx = 0; idx < datas.Count; idx++)
            {
                string name = datas[idx].ScriptName;
                if (string.IsNullOrEmpty(name))
                {
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("NameIsEmpty")}, {LC.Combine("Ui.GeneratedCodeCompileError")}");
                    continue;
                }

                if (CodeGenGuard.IsKeyword(name))
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("Ui.NameIs")} C# {LC.Combine("Ui.KeywordCompileError")}");
                if (!CodeGenGuard.IsIdentifierSyntax(name))
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("NameIllegalChars")}, {LC.Combine("Ui.FirstCharLetterOrUnderscore")}");
                if (reserved.Contains(name))
                    issues.Add($"{idx} {LC.Combine("Row")}: {LC.Combine("Ui.NameIs")} {name}," +
                               $" {LC.Tr("与生成类的成员重名，", "conflicts with a member of the generated class, ")}" +
                               $"{LC.Combine("Ui.GeneratedCodeCompileError")}"); 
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
                        return CodeGenGuard.SanitizeIdentifier(rule.Prefix);
                }
            }

            return CodeGenGuard.SanitizeIdentifier(componentTypeName);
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
                string objPart = CodeGenGuard.SanitizeIdentifier(objectName);
                return string.IsNullOrEmpty(objPart) ? prefix : prefix + "_" + objPart;
            }

            // ② 合法：替换首个“_”之前的旧前缀，保留其后自定义部分
            if (CodeGenGuard.IsIdentifierSyntax(currentScriptName))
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
            var nameIssues = ValidateScriptNames(_builder.BindDatas, _builder.gameObject.name);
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
        /// 将绝对路径安全转换为 Unity Assets 路径（以 "Assets/" 开头）；不在 Assets 目录内返回 null
        /// </summary>
        private static string AbsoluteToAssetPath(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath)) return null;

            string normalizedInput = Path.GetFullPath(absolutePath).Replace('\\', '/');
            string normalizedDataPath = Path.GetFullPath(Application.dataPath).Replace('\\', '/');

            if (!normalizedInput.StartsWith(normalizedDataPath, StringComparison.OrdinalIgnoreCase))
                return null;

            //  StartsWith 命中不代表在 Assets 内：工程根下的 AssetsBackup 之类兄弟目录会被误判成资产路径
            int len = normalizedDataPath.Length;
            if (normalizedInput.Length > len && normalizedInput[len] != '/')
                return null;

            return "Assets" + normalizedInput[len..];
        }

        /// <summary>
        /// 把资产相对路径（Assets/...）拼成以工程根为基准的绝对路径。
        /// 资产相对路径做文件系统 IO 会按编辑器进程当前目录解析，CWD 不是工程根时会判空或写到工程外。
        /// </summary>
        private static string AssetPathToAbsolute(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return Application.dataPath;

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            return string.IsNullOrEmpty(projectRoot) ? assetPath : Path.Combine(projectRoot, assetPath);
        }

        #region Bind. 绑定数据内容

        private void AutoBindComponent()
        {
            if (Application.isPlaying)
                return;

            Undo.RecordObject(_builder, "Auto Bind Components");
            _builder.BindDatas.Clear();
            _componentsName.Clear();
            _unmatchedBindNames.Clear();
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

            //  逐节点告警会在大层级下淹没控制台：汇总成一条，列出前几条明细
            if (_unmatchedBindNames.Count > 0)
            {
                int shown = Mathf.Min(_unmatchedBindNames.Count, MaxUnmatchedShown);
                string detail = string.Join(", ", _unmatchedBindNames.GetRange(0, shown));
                if (_unmatchedBindNames.Count > shown) detail += " …";
                D.Warning(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] {0} 个节点命名不符合前缀规则，已跳过绑定：{1}",
                    "[ UiManager ] [ UiBindingEditor ] {0} nodes do not follow the prefix naming rule and were skipped: {1}",
                    _unmatchedBindNames.Count, detail));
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
            if (strArray.Length == 1)
            {
                //  无下划线的节点不参与绑定：只进汇总列表，不逐节点刷警告
                _unmatchedBindNames.Add(trans.name);
                return false;
            }

            bool anyMatched = false;
            string filedName = strArray[^1];
            filedName = EditorUtils.RemovePunctuation(filedName).Trim();

            for (int i = 0; i < strArray.Length - 1; i++)
            {
                string prefixes = strArray[i];
                //  isFind 必须按段重置：否则一旦命中，后续不认识的段不再告警，告警与实际失败点对不上
                bool isFind = false;
                foreach (RulePrefixes autoBindRulePrefix in _setting.RulePrefixes)
                {
                    if (!autoBindRulePrefix.Prefix.Equals(prefixes)) continue;
                    filedNames.Add($"{prefixes}_{filedName}");
                    componentTypeNames.Add(autoBindRulePrefix.FullName);
                    isFind = true;
                    break;
                }

                if (isFind) anyMatched = true;
                else _unmatchedBindNames.Add($"{trans.name}({prefixes})");
            }

            return anyMatched;
        }

        #endregion

        #region Create prefab file. 生成预制件文件

        private void CreateOrModifyPrefab()
        {
            string assetPath = Path.Combine(_builder.PrefabPath, $"{_builder.name}.prefab").Replace('\\', '/');
            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] 生成已终止：预制件保存路径 [{0}] 不在 Assets 目录内。",
                    "[ UiManager ] [ UiBindingEditor ] Generation aborted: prefab save path [{0}] is not inside the Assets folder.",
                    assetPath));
                return;
            }

            //  文件系统操作一律用绝对路径；PrefabUtility 要的是资产相对路径
            string fullPath = AssetPathToAbsolute(assetPath);

            // 覆盖已有预制件会丢失其上全部手动调整：先确认，再留一份 .bak 备份
            if (File.Exists(fullPath))
            {
                if (!EditorUtility.DisplayDialog(
                        LC.Combine("Ui.OverwritePrefabTitle"),
                        LC.Format("Ui.OverwritePrefabConfirm", assetPath),
                        LC.Combine("Ui.OverwriteAction"),
                        LC.Combine("Cancel")))
                    return;

                try
                {
                    FileToolkit.BackupFile(fullPath);
                }
                catch (Exception e)
                {
                    D.Error(LC.Format("Ui.PrefabBackupFailed", assetPath, e.Message));
                    return;
                }
            }

            string dir = Path.GetDirectoryName(fullPath);
            if (!Directory.Exists(dir) && dir != null) Directory.CreateDirectory(dir);
            PrefabUtility.SaveAsPrefabAssetAndConnect(_builder.gameObject, assetPath, InteractionMode.UserAction);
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
            if (!CodeGenGuard.IsValidIdentifier(className))
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] 预制件名 [{0}] 不是合法的 C# 类名，已终止生成。",
                    "[ UiManager ] [ UiBindingEditor ] Prefab name [{0}] is not a valid C# class name; generation aborted.",
                    className));
                return false;
            }

            string viewDir = Path.Combine(codePath, "UiView", $"{className}");
            string logicDir = Path.Combine(codePath, "UiViewLogic", $"{className}");

            //  文件系统操作一律用绝对路径（资产相对路径依赖编辑器进程 CWD）；提示与 AssetDatabase 仍用资产路径
            string viewDirAbs = AssetPathToAbsolute(viewDir);
            string logicDirAbs = AssetPathToAbsolute(logicDir);

            if (!Directory.Exists(viewDirAbs))
                Directory.CreateDirectory(viewDirAbs);
            if (!Directory.Exists(logicDirAbs))
                Directory.CreateDirectory(logicDirAbs);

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

            string viewPath = Path.Combine(viewDir, $"{className}.cs");
            string logicPath = Path.Combine(logicDir, $"{className}Logic.cs");
            string viewPathAbs = Path.Combine(viewDirAbs, $"{className}.cs");
            string logicPathAbs = Path.Combine(logicDirAbs, $"{className}Logic.cs");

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
            string commonNamespace = CodeGenGuard.SanitizeNamespace(rawNamespace, FallbackNamespace);
            if (!string.IsNullOrEmpty(rawNamespace) && commonNamespace != rawNamespace)
                D.Warning(LC.Tr(
                    "[ UiManager ] [ UiBindingEditor ] 命名空间 [{0}] 含不支持的字符，已自动过滤为 [{1}]",
                    "[ UiManager ] [ UiBindingEditor ] Namespace [{0}] contains unsupported characters; filtered to [{1}]",
                    rawNamespace, commonNamespace));

            // 存量 Logic 预检：命名空间不一致直接终止生成，且必须在写 View 文件之前拦截，
            // 否则会留下“View 已改写、Logic 仍旧命名空间”的必然编译失败半成品。
            List<string> existingLogicLines = null;
            Encoding logicEncoding = null;
            string logicNewLine = "\r\n";
            bool logicTrailingNewLine = true;
            if (File.Exists(logicPathAbs))
            {
                existingLogicLines = ReadLinesKeepFormat(logicPathAbs, out logicEncoding, out logicNewLine,
                    out logicTrailingNewLine);
                if (existingLogicLines == null)
                {
                    D.Error(LC.Tr(
                        "[ UiManager ] [ UiBindingEditor ] 生成已终止：存量 Logic [{0}] 的编码无法识别（既不是 UTF-8 也不是带 BOM 的 UTF-16）或行尾混用，重新生成会改写其中的中文注释与格式。请先在 IDE 中把该文件另存为 UTF-8 并统一行尾。",
                        "[ UiManager ] [ UiBindingEditor ] Generation aborted: existing Logic [{0}] uses an unrecognized encoding (neither UTF-8 nor BOM-marked UTF-16) or mixes line endings; regenerating would rewrite its comments and formatting. Save the file as UTF-8 with consistent line endings in your IDE first.",
                        logicPath));
                    return false;
                }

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
            File.WriteAllText(viewPathAbs, commonSb + sb.ToString(), Encoding.UTF8);

            // ========== 生成/更新 Logic 文件 ==========
            sb.Clear();
            if (!File.Exists(logicPathAbs))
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
                File.WriteAllText(logicPathAbs, commonSb + sb.ToString(), Encoding.UTF8);
            }
            else
            {
                // 已在写 View 文件前完成命名空间校验与 using 补齐；此处只会走存量分支，编码与行尾已在预检时记录
                List<string> logicList = existingLogicLines;

                //  插入点取「第一个 Start 标记之后的第一个 End 标记」：用户复制过标记区时也不会把回调插到最靠后的那一处
                int startIndex = -1;
                int endIndex = -1;
                for (int i = 0; i < logicList.Count; i++)
                {
                    if (startIndex < 0)
                    {
                        if (logicList[i].Contains(ButtonEventsStart)) startIndex = i;
                        continue;
                    }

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
                        //  按方法声明判重（void OnClickX(）：用户把 private 改成 public 或加了空格，
                        //  都不会被当成"不存在"而重复插入一个同名方法（CS0111）
                        string declaration = $@"\bvoid\s+OnClick{Regex.Escape(btnScript)}\s*\(";
                        bool alreadyExists = false;
                        foreach (var line in logicList)
                        {
                            if (!Regex.IsMatch(line, declaration)) continue;
                            alreadyExists = true;
                            break;
                        }

                        if (alreadyExists) continue;

                        //  逐行插入：保持与文件其余部分相同的行尾（原来把整块塞进一个元素，行尾会混用 LF）
                        string[] newEvent =
                        {
                            string.Empty,
                            $"        private void OnClick{btnScript}()",
                            "        {",
                            $"            D.Log(\"OnClick:  {btnScript}\");",
                            "        }",
                        };
                        logicList.InsertRange(endIndex, newEvent);
                        endIndex += newEvent.Length; // 插入后索引后移
                    }
                }

                ChangeFileHead(logicList);
                WriteLinesKeepFormat(logicPathAbs, logicList, logicEncoding, logicNewLine, logicTrailingNewLine);
            }

            return true;
        }

        /// <summary>
        /// 读取 Logic 并记录原编码与行尾，供写回时原样还原。
        /// 整文件读写若不保留 BOM / 行尾 / 编码，会把用户手写的 Logic 改写成另一种格式（非 UTF-8 更是直接乱码）。
        /// </summary>
        /// <returns>
        /// 按行拆分的结果；编码无法识别、字节非法或行尾混用时返回 null，
        /// 调用方应终止生成而不是猜格式改写用户文件
        /// </returns>
        private static List<string> ReadLinesKeepFormat(string path, out Encoding encoding, out string newLine,
            out bool trailingNewLine)
        {
            newLine = null;
            trailingNewLine = false;
            byte[] bytes = File.ReadAllBytes(path);
            encoding = DetectEncoding(bytes, out int bomLength);
            if (encoding == null) return null;

            string text;
            try
            {
                text = encoding.GetString(bytes, bomLength, bytes.Length - bomLength);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                //  UTF-16 文件被截断成奇数字节时 GetString 抛 ArgumentException，同样按"无法安全保留"处理
                return null;
            }

            //  行尾混用的文件没法原样还原（统一成一种就是改写用户文件），按"无法安全保留"处理
            int crlf = text.Split(new[] { "\r\n" }, StringSplitOptions.None).Length - 1;
            string rest = text.Replace("\r\n", string.Empty);
            int lf = rest.Split('\n').Length - 1;
            int cr = rest.Split('\r').Length - 1;
            int kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
            if (kinds > 1) return null;

            newLine = crlf > 0 ? "\r\n" : (lf > 0 ? "\n" : (cr > 0 ? "\r" : "\r\n"));

            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            trailingNewLine = normalized.EndsWith("\n", StringComparison.Ordinal);
            if (trailingNewLine) normalized = normalized.Substring(0, normalized.Length - 1);

            return new List<string>(normalized.Split('\n'));
        }

        /// <summary>
        /// 按 BOM 判定编码；无 BOM 时严格按 UTF-8 校验。返回的实例都开启「非法字节抛异常」，
        /// 写回时的 BOM 行为与原文件一致（无 BOM 的 UTF-8 不会因为这次读写被加上 BOM）。
        /// </summary>
        private static Encoding DetectEncoding(byte[] bytes, out int bomLength)
        {
            bomLength = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                bomLength = 3;
                return new UTF8Encoding(true, true);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                bomLength = 2;
                return new UnicodeEncoding(false, true, true);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                bomLength = 2;
                return new UnicodeEncoding(true, true, true);
            }

            try
            {
                new UTF8Encoding(false, true).GetString(bytes);
                return new UTF8Encoding(false, true);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        private static void WriteLinesKeepFormat(string path, List<string> lines, Encoding encoding, string newLine,
            bool trailingNewLine)
        {
            string text = string.Join(newLine, lines);
            if (trailingNewLine) text += newLine;
            File.WriteAllText(path, text, encoding);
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