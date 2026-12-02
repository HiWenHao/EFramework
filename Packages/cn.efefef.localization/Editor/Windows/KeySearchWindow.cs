/*
 * ================================================
 * Describe:        Key 搜索弹窗：输入过滤 + 列表选择
 * Author:          Alvin5100
 * CreationTime:    2026-10-14 13:45:42
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-10-21 16:45:00
 * ScriptVersion:   0.5
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows;
using UnityEditor;

namespace EasyFramework.Localization.Edit
{
    // Key 搜索弹窗：输入过滤 + 列表选择（key 数量较多时比下拉更高效；支持 key / 说明双字段过滤。
    // 行内以「加粗 key + 灰色说明」呈现，悬停高亮，当前已选 key 行带 ✓ 标记）
    internal class KeySearchWindow : EditorWindow
    {
        #region Fields

        // 窗口默认宽
        private const float WINDOW_WIDTH = 420f;

        // 窗口默认高
        private const float WINDOW_HEIGHT = 320f;

        // 行高（单行文本 + RowStyle 上下内边距 5+5 的余量；GetControlRect 不传高度时只保留单行高，会被内边距挤到裁掉下半截文字）
        private const float ROW_HEIGHT = 22f;

        // 当前筛选文本
        private string _filter = string.Empty;

        // 过滤后的条目
        private readonly List<LocalizationKeyEntry> _visible = new List<LocalizationKeyEntry>();

        // 滚动位置
        private Vector2 _scroll;

        // 选中后的回调（参数为 key 名，空串表示清空）
        private Action<string> _onPicked;

        // 打开时的当前 key（列表中给该行打标记，便于重选时定位）
        private string _currentKey = string.Empty;

        // 过滤前总数（Filter 时记录，供头部计数显示）
        private int _filterTotal;

        // 窗体内容边距
        private static GUIStyle _bodyStyle;

        // 搜索框（原生 ToolbarSearchTextField，缺失时回落普通输入框）
        private static GUIStyle _searchFieldStyle;

        // 搜索清除按钮（与搜索框样式配套；缺失时回落空白按钮）
        private static GUIStyle _searchCancelStyle;

        // 头部计数（右对齐灰字）
        private static GUIStyle _countStyle;

        // 行样式：富文本 + 内边距 + 悬停 / 按下高亮（按主题取色）
        private static GUIStyle _rowStyle;

        #endregion

        #region Properties

        // 是否深色主题（样式取色用）
        private static bool ProSkin => EditorGUIUtility.isProSkin;

        private static GUIStyle BodyStyle
        {
            get
            {
                _bodyStyle ??= new GUIStyle { padding = new RectOffset(10, 10, 8, 8) };

                return _bodyStyle;
            }
        }

        private static GUIStyle SearchFieldStyle
        {
            get
            {
                if (_searchFieldStyle == null)
                {
                    try
                    {
                        _searchFieldStyle = new GUIStyle("ToolbarSearchTextField");
                    }
                    catch (ArgumentException)
                    {
                        _searchFieldStyle = new GUIStyle(EditorStyles.textField);
                    }
                }

                return _searchFieldStyle;
            }
        }

        private static GUIStyle SearchCancelStyle
        {
            get
            {
                if (_searchCancelStyle == null)
                {
                    try
                    {
                        _searchCancelStyle = new GUIStyle("ToolbarSearchCancelButton");
                    }
                    catch (ArgumentException)
                    {
                        _searchCancelStyle = new GUIStyle();
                    }
                }

                return _searchCancelStyle;
            }
        }

        private static GUIStyle CountStyle
        {
            get
            {
                _countStyle ??= new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.UpperRight,
                    padding = new RectOffset(0, 4, 4, 0),
                };

                return _countStyle;
            }
        }

        private static GUIStyle RowStyle
        {
            get
            {
                _rowStyle ??= new GUIStyle(EditorStyles.label)
                {
                    richText = true,
                    padding = new RectOffset(10, 10, 2, 2),
                };
                return _rowStyle;
            }
        }

        #endregion

        #region Methods

        // 按当前筛选文本过滤 key（同时匹配 name 与 des，大小写不敏感；筛选为空时返回全部）
        private void Filter(List<LocalizationKeyEntry> keys)
        {
            _visible.Clear();
            _filterTotal = keys?.Count ?? 0;

            foreach (var entry in keys)
            {
                if (string.IsNullOrEmpty(_filter))
                {
                    _visible.Add(entry);
                    continue;
                }

                bool hitName = entry.name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0;
                bool hitDes = !string.IsNullOrEmpty(entry.des) &&
                              entry.des.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0;

                if (hitName || hitDes) _visible.Add(entry);
            }
        }

        private void OnGUI()
        {
            // 每帧重新读盘并过滤，保证面板改动后无需重开即可看到最新 key。
            // 结构约束：选中处理统一放在所有 Begin/End 作用域闭合之后——OnGUI 内任何提前 return 都会跳过
            // 配对的 End 调用使 GUI 布局组失衡，报「pushing more GUIClips than you are popping」。
            // 因此本方法用局部变量收集本帧命中的选中项，布局树完整走完后再统一触发回调与关窗
            EditorGUILayout.BeginVertical(BodyStyle);

            EditorGUILayout.BeginHorizontal();
            _filter = EditorGUILayout.TextField(_filter, SearchFieldStyle);
            if (GUILayout.Button(GUIContent.none, SearchCancelStyle, GUILayout.Width(18f)))
            {
                _filter = string.Empty;
            }

            EditorGUILayout.EndHorizontal();

            var keys = LocalizedTextEditor.LoadKeys();
            Filter(keys);

            EditorGUILayout.LabelField($"{_visible.Count} / {_filterTotal}", CountStyle);
            EditorGUILayout.Space(2f);

            // 本帧命中的选中项；null 表示本帧无点击（string.Empty 语义为「清空选择」，不可用 null 判断）
            string picked = null;

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            // 首项固定为「清空选择」：显示 NONE_LABEL，实际写入空串
            if (GUI.Button(EditorGUILayout.GetControlRect(false, ROW_HEIGHT), ClearRowContent(), RowStyle))
                picked = string.Empty;

            if (_visible.Count == 0)
            {
                EditorGUILayout.HelpBox(LC.Combine("Localization.NoMatch"), MessageType.Info);

                // 新建入口：把当前过滤词登记为新 key 并立即选中——挂组件时发现 key 缺失，无需跳转多语言配置面板
                var canCreate = !string.IsNullOrWhiteSpace(_filter) && IsLegalNewKey(_filter);
                using (new EditorGUI.DisabledScope(!canCreate))
                {
                    var prevColor = GUI.contentColor;
                    GUI.contentColor = GUIUtils.LightGreen;
                    if (GUILayout.Button($"+ {LC.Combine("Localization.NewKey")}: {EscapeRich(_filter)}"))
                    {
                        var created = CreateAndPick(_filter);
                        if (created != null) picked = created;
                    }
                    GUI.contentColor = prevColor;
                }
            }

            foreach (var entry in _visible)
            {
                if (GUI.Button(EditorGUILayout.GetControlRect(false, ROW_HEIGHT), RowContent(entry), RowStyle))
                {
                    picked = entry.name;
                }
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.EndVertical();

            if (picked != null)
            {
                Pick(picked);
            }
        }

        // 把过滤词登记为新 key 并写入 Key 清单；成功返回 key 名（供选中），失败 LogError 返回 null。
        // 写盘后置 ExternalManifestChanged，多语言配置面板未保存修改时会在下次刷新自动重载，防止面板保存时覆盖新 key。
        private static string CreateAndPick(string name)
        {
            var path = LocalizationData.JsonPath;
            LocalizationKeyFile file = null;
            if (File.Exists(path))
            {
                file = LocalizationKeyFile.Load(path);

                // 清单 JSON 损坏/读取失败时 Load 返回 null（具体异常已由 Load 写入 Console）。
                // 这里必须中止创建并给出可读提示：继续 EnsureDefaults 会 NRE，静默失败还会误导用户以为已创建。
                if (file == null)
                {
                    EditorUtility.DisplayDialog(LC.Combine("Error"),
                        LC.Tr("无法创建 key：Key 清单文件损坏或无法读取，请先修复后重试。\n{0}",
                            "Unable to create the key: the Key manifest is corrupted or unreadable. Fix it and retry.\n{0}",
                            path),
                        LC.Combine("Confirm"));
                    return null;
                }
            }
            else
            {
                file = new LocalizationKeyFile();
            }

            file.EnsureDefaults();

            if (file.keys.Any(k => k.name == name))
            {
                D.Error(LC.Tr("[ Localization ] key 已存在：{0}",
                    "[ Localization ] key already exists: {0}",
                    name));
                return null;
            }

            file.keys.Add(new LocalizationKeyEntry
            {
                name = name,
                group = "Default",
                kind = LocalizationKeyKind.Static,
            });

            if (!file.Save(path))
            {
                D.Error(LC.Tr("[ Localization ] Key 清单保存失败：{0}",
                    "[ Localization ] Failed to save the Key manifest: {0}",
                    path));
                return null;
            }

            LocalizationKeyPanel.ExternalManifestChanged = true;
            D.Log(LC.Tr(
                "[ Localization ] key 已创建：{0}（记得导出 value 表并填写译文后重新导表）",
                "[ Localization ] Key created: {0} (remember to export value tables, fill translations and regenerate)",
                name));
            return name;
        }

        // 新 key 名合法性：非空 + 命名规范（首字符字母/下划线，其余字母数字下划线点）
        private static bool IsLegalNewKey(string name)
            => !string.IsNullOrEmpty(name) && new LocalizationKeyEntry { name = name }.IsValidName();

        // 行内容：加粗 key + 灰色说明；当前已选 key 行加 ✓ 标记
        private GUIContent RowContent(LocalizationKeyEntry entry)
        {
            var gray = ProSkin ? "#9A9A9A" : "#6E6E6E";
            var text = $"<b>{EscapeRich(entry.name)}</b>";

            if (!string.IsNullOrEmpty(entry.des))
            {
                text += $"    <color={gray}>{EscapeRich(entry.des)}</color>";
            }

            if (string.Equals(entry.name, _currentKey, StringComparison.Ordinal))
            {
                var accent = ProSkin ? "#5AA2E8" : "#1D6FBF";
                text = $"<color={accent}>✓ </color>" + text;
            }

            return new GUIContent(text);
        }

        // 「清空选择」行内容（灰色斜体，弱于普通条目）
        private static GUIContent ClearRowContent()
        {
            var gray = ProSkin ? "#9A9A9A" : "#6E6E6E";
            return new GUIContent($"<color={gray}><i>{LC.Combine("Clear")}</i></color>");
        }

        // 富文本转义（key 虽有命名规范，des 是自由文本，防 &lt; &gt; &amp; 破坏解析）
        private static string EscapeRich(string text)
            => text?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") ?? string.Empty;

        private void OnDestroy()
        {
            // 关闭即清空回调，避免窗口被 GC 后仍持有外部引用
            _onPicked = null;
        }

        // 触发选中回调并关闭窗口（回调只允许触发一次，故调用后立刻置空）
        private void Pick(string keyName)
        {
            var cb = _onPicked;
            _onPicked = null;
            cb?.Invoke(keyName);
            Close();
        }

        // 打开弹窗
        public static void Show(List<LocalizationKeyEntry> keys, string currentKey, Action<string> onPicked)
        {
            var window = CreateInstance<KeySearchWindow>();
            window.titleContent = new GUIContent(LC.Combine("Localization.KeySelectPanel"));
            window.minSize = new Vector2(WINDOW_WIDTH, WINDOW_HEIGHT);
            window._onPicked = onPicked;
            window._currentKey = currentKey ?? string.Empty;
            window.Filter(keys);
            window.ShowUtility();
            window.Focus();
        }

        #endregion
    }
}
