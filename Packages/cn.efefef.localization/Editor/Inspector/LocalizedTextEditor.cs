/*
 * ================================================
 * Describe:        LocalizedText 的 Inspector：key 下拉 + 搜索弹窗
 * Author:          Alvin5100
 * CreationTime:    2026-10-10 19:22:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-10-16 18:45:00
 * ScriptVersion:   0.8
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using EasyFramework.Edit;
using TMPro.EditorUtilities;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Localization.Edit
{
    // LocalizedText 专属 Inspector（结构：上方 key 选择行 + 预览行 + 动态文案区 + 下方 TMP 原面板）
    [CustomEditor(typeof(LocalizedText))]
    [CanEditMultipleObjects]
    internal class LocalizedTextEditor : TMP_EditorPanelUI
    {
        #region Fields

        // 目标对象（首个，用于读取与显示）
        private LocalizedText _target;

        // 全部选中对象（多选时逐个写入，避免「只改了第一个」的静默半生效）
        private LocalizedText[] _targets;

        // 缓存的 key 列表（按文件时间戳失效，避免每帧读盘）
        private static List<LocalizationKeyEntry> _cachedKeys;

        // 缓存对应的文件时间戳，用于变更检测
        private static DateTime _cachedStamp;

        #endregion

        #region Methods

        // 读取 key 清单（以文件最后写入时间为缓存键：文件未变则复用缓存，外部手改 JSON 也能自动生效）
        public static List<LocalizationKeyEntry> LoadKeys()
        {
            try
            {
                if (!File.Exists(LocalizationData.JsonPath)) return new List<LocalizationKeyEntry>();

                var stamp = File.GetLastWriteTimeUtc(LocalizationData.JsonPath);
                if (_cachedKeys != null && _cachedStamp == stamp) return _cachedKeys;

                // 读不出来（损坏 / 被占用）时 Load 已打错误日志：这里退化为空列表，Inspector 仍可用
                LocalizationKeyFile.Load(LocalizationData.JsonPath, out var file);
                _cachedKeys = file?.keys ?? new List<LocalizationKeyEntry>();
                _cachedStamp = stamp;
                return _cachedKeys;
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Localization.KeyManifestReadFailedMsg", e.Message));
                return new List<LocalizationKeyEntry>();
            }
        }

        // 使 key 缓存失效，强制下次 LoadKeys 重新读盘（面板保存 / 重新加载清单后调用）
        // 只丢弃引用、不清空内容：LoadKeys() 把缓存实例直接交给调用方（搜索窗每帧取用），
        // Clear() 会原地改写对方手里的列表
        public static void InvalidateCache()
        {
            _cachedKeys = null;
        }

        public override void OnInspectorGUI()
        {
            _target = target as LocalizedText;
            _targets = CollectTargets();
            if (_target == null)
            {
                base.OnInspectorGUI();
                return;
            }

            EditorGUILayout.Space(4f);

            DrawKeyRow(LoadKeys());

            EditorGUILayout.Space(4f);

            DrawPreviewRow();

            EditorGUILayout.Space(4f);

            DrawDynamicSection();

            EditorGUILayout.Space(4f);

            base.OnInspectorGUI();
        }

        // 收集全部 LocalizedText 目标（多选时 targets 里可能混有已销毁对象：
        // obj is LocalizedText 是托管类型判断，销毁后的 fake-null 也会通过，必须先用 Unity 的 == 过滤，
        // 否则后续写 text 会碰到原生成员抛 MissingReferenceException）
        private LocalizedText[] CollectTargets()
        {
            var list = new List<LocalizedText>(targets.Length);
            foreach (var obj in targets)
            {
                if (obj != null && obj is LocalizedText text) list.Add(text);
            }

            return list.ToArray();
        }

        // 绘制译文预览行（左侧语言下拉 + 中间只读译文框 + 右侧「应用」按钮（仅手动模式下显示）。
        // 译文经 EditorL10nPreview 从导表产物读取，与运行时同一数据源，因此所见即所得。
        // 未选 key / 语言表不存在 / 该词未翻译，三种情况给出不同提示——它们是三类完全不同的问题）
        private void DrawPreviewRow()
        {
            EditorGUILayout.BeginHorizontal();

            DrawLanguageDropdown();
            DrawPreviewValue();

            // 自动应用模式下不显示手动按钮（选择 key 时已自动写入，见 CommonRecord）
            if (!LocalizationData.AutoApplyOnKeySelected)
                DrawBakeTextButton();

            EditorGUILayout.EndHorizontal();
        }

        // 绘制「应用」按钮（把当前预览语言的译文写入 TMP 文本框，便于烘焙默认文案，如未接入运行时的
        // 纯静态展示场景；未选 key 或该词无译文时按钮禁用。运行时若 key 命中语言表，Refresh 仍会用
        // 译文覆盖 text，烘焙内容只影响编辑器显示与序列化默认值）
        private void DrawBakeTextButton()
        {
            // 只要有一个对象有译文就允许烘焙（多选时首个对象缺词不该连累其余对象）
            bool anyValue = false;
            foreach (var item in _targets)
            {
                var itemValue = item.HasKey ? EditorL10nPreview.Get(item.Key) : null;
                itemValue = ApplyPreviewFormat(itemValue, item);
                if (!string.IsNullOrEmpty(itemValue))
                {
                    anyValue = true;
                    break;
                }
            }

            using (new EditorGUI.DisabledScope(!anyValue))
            {
                if (!GUILayout.Button(LC.Combine("Apply"), GUILayout.Width(64f)))
                    return;
            }

            // 多选时逐个按各自 key 取译文烘焙（各对象的 key 可能不同；无译文的跳过，不清空已烘焙文案）
            foreach (var item in _targets)
            {
                var itemValue = item.HasKey ? EditorL10nPreview.Get(item.Key) : null;
                itemValue = ApplyPreviewFormat(itemValue, item);
                if (string.IsNullOrEmpty(itemValue)) continue;

                Undo.RecordObject(item, "Apply Text With Preview");
                item.text = itemValue;
                EditorUtility.SetDirty(item);

                // 预制体实例上直接改属性不会自动记 override，补记一次，避免重导入 / Apply 后改动被还原
                PrefabUtility.RecordPrefabInstancePropertyModifications(item);
            }
        }

        // Dynamic 文案辅助区（key 的 kind 为 Dynamic 时显示：清单中的占位符说明（note）+
        // 格式化参数编辑（序列化在组件上，支持 Undo 与预制体覆盖）。Static key 或 key 未登记时不绘制任何内容）
        private void DrawDynamicSection()
        {
            if (!_target.HasKey) return;

            var entry = FindEntry(_target.Key);
            if (entry == null || entry.kind != LocalizationKeyKind.Dynamic) return;

            var useEn = LC.IsEnglish;

            var tip = useEn
                ? $"Dynamic text: {entry.note}\nDuring runtime, parameters can be passed through \nI18NManager.Instance.GetFormat(key, args) or SetFormatArgs(args), " +
                  $"\nor parameters can be directly configured below."
                : $"动态文案：{entry.note}\n运行时通过 I18NManager.Instance.GetFormat(key, args) 或者 SetFormatArgs(args) 传参，或在下方直接配置参数";
            EditorGUILayout.HelpBox(tip, MessageType.Info);

            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("formatArgs"),
                new GUIContent(LC.Combine("Param")), true);
            serializedObject.ApplyModifiedProperties();
        }

        // 从 key 清单缓存中查找条目（未登记的 key 返回 null）
        private static LocalizationKeyEntry FindEntry(string keyName)
        {
            foreach (var entry in LoadKeys())
            {
                if (string.Equals(entry.name, keyName, StringComparison.Ordinal))
                    return entry;
            }

            return null;
        }

        // 按组件的格式化参数套用占位符（与运行时 LocalizedText.Refresh 行为一致；无参数 / 值不含占位符时原样返回，格式化失败返回原文）
        private static string ApplyPreviewFormat(string value, LocalizedText source)
        {
            if (string.IsNullOrEmpty(value)
                || source.FormatArgs.Count == 0
                || value.IndexOf('{') < 0)
            {
                return value;
            }

            try
            {
                var args = new object[source.FormatArgs.Count];
                for (var i = 0; i < args.Length; i++)
                {
                    args[i] = source.FormatArgs[i];
                }

                return string.Format(value, args);
            }
            catch (FormatException)
            {
                return value;
            }
        }

        // 绘制预览语言下拉（语言集合来自语言表文件名自动发现，与运行时可选语言天然一致；还没导过表的全新工程回落到默认集合。
        // 双模式：编辑态显示/写入预览语言（EditorPrefs 持久化）；Play 模式显示运行时当前语言，
        // 变更经 SwitchLanguage 直接切换——全场景 LocalizedText 即时刷新，预览与场景文本永远同源。
        // 自动应用模式下（编辑态），切换预览语言后立即把新语言的译文写入文本框）
        private void DrawLanguageDropdown()
        {
            var source = EditorL10nPreview.AvailableLanguages;
            var languages = new string[source.Count];
            for (var i = 0; i < source.Count; i++) languages[i] = source[i];

            var followsRuntime = EditorL10nPreview.FollowsRuntimeLanguage;
            var current = followsRuntime
                ? I18NManager.Instance.CurrentLanguage
                : EditorL10nPreview.PreviewLanguage;

            int index = Array.IndexOf(languages, current);
            if (index < 0) index = 0;

            EditorGUI.BeginChangeCheck();
            int newIndex = EditorGUILayout.Popup(index, languages, GUILayout.Width(50f));

            if (!EditorGUI.EndChangeCheck() || newIndex < 0) return;

            if (followsRuntime)
            {
                EditorL10nPreview.TrySwitchRuntimeLanguage(languages[newIndex]);
                return;
            }

            EditorL10nPreview.PreviewLanguage = languages[newIndex];
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();

            if (LocalizationData.AutoApplyOnKeySelected)
            {
                // 缺词 / 未选 key 时不写：Get 会返回 null，直接赋给 text 会清空组件已烘焙的文案
                foreach (var item in _targets)
                {
                    var value = item.HasKey ? EditorL10nPreview.Get(item.Key) : null;
                    if (string.IsNullOrEmpty(value)) continue;

                    Undo.RecordObject(item, "Apply Text With Preview");
                    item.text = value;
                    EditorUtility.SetDirty(item);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(item);
                }
            }
        }

        // 绘制只读译文框（无 key 显示占位；无语言表提示导表流程；缺词提示补译）
        private void DrawPreviewValue()
        {
            // 多选且各对象 key 不一致：不给单一预览值，否则显示的只是第一个对象的译文，会误导
            if (_targets.Length > 1 && !AllTargetsShareKey())
            {
                EditorGUI.LabelField(EditorGUILayout.GetControlRect(false, GUILayout.ExpandWidth(true)),
                    "—", EditorStyles.miniLabel);
                return;
            }

            if (!_target.HasKey)
            {
                EditorGUI.LabelField(EditorGUILayout.GetControlRect(false, GUILayout.ExpandWidth(true)),
                    $"({LC.Combine("Empty")})", EditorStyles.miniLabel);
                return;
            }

            // 提示条用自动高度的 HelpBox：单行 rect 装不下两行说明，英文文案更长会被整段裁掉
            if (!EditorL10nPreview.IsDataAvailable)
            {
                EditorGUILayout.HelpBox(
                    LC.Format("Localization.PreviewNoLanguageTable",
                        LC.Combine("Localization.MultilingualConfig"),
                        LC.Combine("Datable.ExcelDataConfig")),
                    MessageType.Warning);
                return;
            }

            var value = EditorL10nPreview.Get(_target.Key);
            if (string.IsNullOrEmpty(value))
            {
                EditorGUILayout.HelpBox(
                    LC.Format("Localization.PreviewKeyMissing",
                        LC.Combine("Missing"), _target.Key, LC.Combine("Localization.MultilingualConfig")),
                    MessageType.Info);
                return;
            }

            value = ApplyPreviewFormat(value, _target);

            var rect = EditorGUILayout.GetControlRect(false, GUILayout.ExpandWidth(true));
            EditorGUI.BeginDisabledGroup(true);
            EditorGUI.TextField(rect, value);
            EditorGUI.EndDisabledGroup();
        }

        // 绘制 key 选择行：当前 key 显示 + 下拉 + 搜索按钮（清单为空时改为提示条，不画选择控件）
        private void DrawKeyRow(List<LocalizationKeyEntry> keys)
        {
            if (keys.Count == 0)
            {
                EditorGUILayout.Space(4f);
                EditorGUILayout.HelpBox(
                    $"{LocalizationData.FileName} {LC.Combine("Localization.FileMissing")}" +
                    $"\n{LC.Combine("Localization.PleaseCreateInPanel")} " +
                    LC.Format("Localization.CreateInPanelMenuPath",
                        LC.Combine("Localization.MultilingualConfig"),
                        LocalizationData.Folder + "/" + LocalizationData.FileName),
                    MessageType.Warning);
                return;
            }

            EditorGUILayout.BeginHorizontal();

            var current = _target.Key;

            // 多选且各对象 key 不一致：key 框与下拉都不给单一值（与预览行的「—」保持一致，避免误导）
            var display = _targets.Length > 1 && !AllTargetsShareKey() ? "—" : current;

            DrawCurrentKey(display);
            DrawKeyDropdown(keys, display);
            DrawSearchButton(keys);

            EditorGUILayout.EndHorizontal();
        }

        // 绘制当前 key 显示区（禁用态文本框：看起来像个输入框，但不可编辑，宽度撑满剩余空间；未选择时显示灰色占位符「-」）
        private static void DrawCurrentKey(string current)
        {
            bool hasKey = !string.IsNullOrEmpty(current);
            var rect = EditorGUILayout.GetControlRect(false, GUILayout.ExpandWidth(true));

            EditorGUI.BeginDisabledGroup(true);
            EditorGUI.TextField(rect, hasKey ? current : "-");
            EditorGUI.EndDisabledGroup();
        }

        // 绘制 key 下拉框（首项固定为空串（表示未选择），其后为清单全部 key）
        private void DrawKeyDropdown(List<LocalizationKeyEntry> keys, string current)
        {
            var options = new List<string> { string.Empty };
            foreach (var entry in keys)
            {
                options.Add(entry.name);
            }

            int index = string.IsNullOrEmpty(current) ? 0 : options.IndexOf(current);
            if (index < 0) index = 0;

            EditorGUI.BeginChangeCheck();
            int newIndex = EditorGUILayout.Popup(index, options.ToArray(), GUILayout.Width(100f));

            if (!EditorGUI.EndChangeCheck() || newIndex < 0) return;
            CommonRecord(options[newIndex]);
        }

        // 绘制搜索按钮：打开搜索窗供快速定位 key（选中结果经回调写回组件，支持 Undo）
        private void DrawSearchButton(List<LocalizationKeyEntry> keys)
        {
            if (!GUILayout.Button(LC.Combine("Search"), GUILayout.Width(50f)))
                return;

            KeySearchWindow.Show(keys, _target.Key, picked =>
            {
                CommonRecord(picked);
                Repaint();
            });
        }

        // 多选时是否所有对象的 key 都相同（相同则预览值对全部对象一致，可以正常显示）
        private bool AllTargetsShareKey()
        {
            for (var i = 1; i < _targets.Length; i++)
            {
                if (!string.Equals(_targets[i].Key, _target.Key, StringComparison.Ordinal)) return false;
            }

            return true;
        }

        // 通用操作记录（自动应用模式下，选择 key 后立即把预览译文写入文本框，等效于点了「应用」按钮；
        // 该词无译文时跳过写入，保持原文本。手动模式下只改 key。
        // Undo 记录在改值之前：key 与 text 的变更落在同一步撤销里）
        private void CommonRecord(string keyName)
        {
            // 多选时逐个写入：只改第一个会让用户误以为批量生效
            foreach (var item in _targets)
            {
                Undo.RecordObject(item, "Set Localization Key");
                item.Key = keyName;
                item.Refresh();

                if (LocalizationData.AutoApplyOnKeySelected)
                {
                    var value = EditorL10nPreview.Get(keyName);
                    if (!string.IsNullOrEmpty(value)) item.text = value;
                }

                EditorUtility.SetDirty(item);
                PrefabUtility.RecordPrefabInstancePropertyModifications(item);
            }
        }

        #endregion
    }
}