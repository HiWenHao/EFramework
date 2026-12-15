/*
 * ================================================
 * Describe:      新增编辑器语言配置窗口
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2026-10-29 17:50:00
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-12-15 12:45:00
 * ScriptVersion: 1.1
 * ================================================
 */

using UnityEditor;
using UnityEngine;
using EasyFramework.Edit.Windows;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 新增编辑器语言配置窗口：选择系统语言与显示名，生成 EFTools 扩展语言模板
    /// <para>Window for creating an external editor language: pick a system language and a
    /// display name, then a template is generated under EFTools/EditorLanguage. The system
    /// language doubles as the code, so Auto detection works out of the box.</para>
    /// </summary>
    internal class EFEditorLanguageCreateWindow : EditorWindowBase
    {
        #region Fields

        private SystemLanguage _systemLanguage;     // 语言标识（兼作文件名与 Auto 推导依据）
        private string _displayName = string.Empty; // 下拉框显示名（空缺省用系统语言名）

        #endregion

        #region Methods

        // 校验并生成语言模板，成功后刷新语言列表并定位到新文件
        private void TryCreate()
        {
            if (!LC.CreateLanguageTemplate(_systemLanguage, _displayName, out string error))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"), error, LC.Combine("Confirm"));
                return;
            }

            LC.ReloadLanguages();
            EditorUtility.RevealInFinder(LC.GetExternalLanguagePath(_systemLanguage.ToString()));
            Close();
        }

        /// <summary>
        /// 打开新增语言窗口
        /// <para>Open the create-language window.</para>
        /// </summary>
        public static void OpenWindow()
        {
            var window = GetWindow<EFEditorLanguageCreateWindow>(true, "新增编辑器语言 / New Editor Language", true);
            // 基类的安全 GetWindow 在刷新/编译期间返回 null，需判空避免空引用
            if (window == null)
                return;

            window.minSize = new Vector2(400f, 120f);
        }

        /// <summary>
        /// 绘制语言选择表单与创建按钮，Enter 快捷触发创建
        /// <para>Draws the language selection form and the create button; Enter triggers creation.</para>
        /// </summary>
        protected override void OnSmartGUI()
        {
            // 必须在绘制控件之前判定：TextField 拿到焦点时可能把 Return 的 KeyDown 消耗成 Used，放在后面就等不到事件。
            // 只认 KeyDown：isKey 在 KeyDown 与 KeyUp 都为真，会连续触发两次创建。
            bool enterPressed = Event.current.type == EventType.KeyDown &&
                                Event.current.keyCode == KeyCode.Return;

            // 不再在选中内置语言（中/英）时静默回落到 (SystemLanguage)0：那会让下拉值与实际选择不符，
            // 而 CreateLanguageTemplate 本来就会对内置语言弹窗说明原因
            _systemLanguage =
                (SystemLanguage)EditorGUILayout.EnumPopup(
                    LC.Combine("Core.SelectSystemLanguage"), _systemLanguage);

            _displayName = EditorGUILayout.TextField(LC.Combine("Core.DisplayName"), _displayName);

            EditorGUILayout.Space(6f);
            // 按钮持有键盘焦点时，GUILayout.Button 会在 Return 的 KeyDown 上返回 true 并 Use() 事件；
            // 用 else 保证一次 GUI 里只创建一次（第二次会弹「语言已存在」）。
            if (GUILayout.Button(LC.Combine("Create"), GUILayout.Height(26f)))
                TryCreate();
            else if (enterPressed)
            {
                TryCreate();
                Event.current.Use();
            }
        }

        #endregion
    }
}