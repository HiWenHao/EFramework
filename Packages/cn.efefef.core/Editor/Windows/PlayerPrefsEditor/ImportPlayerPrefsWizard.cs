using EasyFramework.Edit;
using UnityEditor;
using UnityEngine;

namespace Sabresaurus.PlayerPrefsEditor
{
    public class ImportPlayerPrefsWizard : ScriptableWizard
    {
        // Company and product name for importing PlayerPrefs from other projects
        [SerializeField] string importCompanyName = "";
        [SerializeField] string importProductName = "";

        private void OnEnable()
        {
            // C04-213：原每次都无条件用当前工程名覆盖用户已输入的值；只在字段为空时初始化默认值
            if (string.IsNullOrEmpty(importCompanyName))
                importCompanyName = PlayerSettings.companyName;
            if (string.IsNullOrEmpty(importProductName))
                importProductName = PlayerSettings.productName;
        }

        // C04-214：FindObjectsOfTypeAll 会遍历整个已加载对象表，原先每次 OnInspectorUpdate（10Hz）都调；
        // 降到 1Hz 仍然能在主窗口关闭后 1 秒内自动关闭向导
        private int _updateCount;

        private void OnInspectorUpdate()
        {
            if (++_updateCount % 10 != 0)
                return;

            if (Resources.FindObjectsOfTypeAll(typeof(PlayerPrefsEditor)).Length == 0)
            {
                Close();
            }
        }

        protected override bool DrawWizardGUI()
        {
            GUILayout.Label(LC.Combine("Ppe_ImportHint"), EditorStyles.wordWrappedLabel);
            EditorGUILayout.Separator();
            return base.DrawWizardGUI();
        }

        private void OnWizardCreate()
        {
            if (Resources.FindObjectsOfTypeAll(typeof(PlayerPrefsEditor)).Length >= 1)
            {
                ((PlayerPrefsEditor)Resources.FindObjectsOfTypeAll(typeof(PlayerPrefsEditor))[0]).Import(importCompanyName, importProductName);
            }
        }
    }
}
