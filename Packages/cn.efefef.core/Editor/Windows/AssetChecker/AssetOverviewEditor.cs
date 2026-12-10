/*
 * ================================================
 * Describe:        This script is used to show the resource detection overview. Let's thank LiangZG!!!!!
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-06-06 15:29:03
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-06-01 18:07:04
 * ScriptVersion:   0.1
 * ===============================================
*/

using UnityEditor;
using UnityEngine;
using EasyFramework.Edit.Windows;

namespace EasyFramework.Edit.Windows.AssetChecker
{
    /// <summary>
    /// 资源总览编辑器
    /// </summary>
    internal class AssetOverviewEditor : EditorWindowBase
    {
        // 序列化后域重载不会丢当前页签；面板实例不可序列化，由 LoadWindowData 重建
        [SerializeField] private int _tabIndex = 0;

        private OverviewPanelBase _currentPanel;
        private ConfigSettingPanel _configSettingPanel;
        private ModelOverviewPanel _modelOverviewPanel;
        private TextureOverviewPanel _textureOverviewPanel;
        private ParticleEffectOverviewPanel _particleEffectOverviewPanel;

        [MenuItem(MenuItemToolkit.Tools + "📝 Asset Checker", false, MenuItemToolkit.ToolsPriority + 1)]
        public static void ShowEditor()
        {
            AssetOverviewEditor assetOverview = GetWindow<AssetOverviewEditor>("AssetChecker");
            // 基类的安全 GetWindow 在刷新/编译期间返回 null，需判空避免空引用
            if (assetOverview == null)
                return;
            assetOverview.minSize = new Vector2(800f, 130f);
            assetOverview.Initialize();
            assetOverview.Show();
        }

        private void Initialize()
        {
            AssetsCheckerConfig.Initialize();
            _currentPanel = CreatePanel(_tabIndex);
        }

        /// <inheritdoc/>
        protected override void LoadWindowData()
        {
            // 域重载后菜单入口不会再跑、面板字段（非序列化）已丢：这里重建，
            // 否则 _currentPanel 为 null、OnSmartGUI 的 `_currentPanel?.OnGUI()` 静默跳过 → 窗口空白
            if (_currentPanel == null)
                Initialize();
        }

        void OnDestroy()
        {
            if (_modelOverviewPanel != null)
            {
                _modelOverviewPanel.OnDestroy();
                _modelOverviewPanel = null;
            }
            if (_textureOverviewPanel != null)
            {
                _textureOverviewPanel.OnDestroy();
                _textureOverviewPanel = null;
            }
            if (_particleEffectOverviewPanel != null)
            {
                _particleEffectOverviewPanel.OnDestroy();
                _particleEffectOverviewPanel = null;
            }
            if (_configSettingPanel != null)
            {
                _configSettingPanel.OnDestroy();
                _configSettingPanel = null;
            }
        }

        protected override void OnSmartGUI()
        {
            int newTab = _tabIndex;
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(newTab == 0, LC.Combine("Texture"), "ButtonLeft")) newTab = 0;
            if (GUILayout.Toggle(newTab == 1, LC.Combine("Model"), "ButtonMid")) newTab = 1;
            if (GUILayout.Toggle(newTab == 2, LC.Combine("Effects"), "ButtonMid")) newTab = 2;
            if (GUILayout.Toggle(newTab == 3, LC.Combine("Settings"), "ButtonRight")) newTab = 3;
            GUILayout.EndHorizontal();
            GUILayout.Space(10);

            if (_tabIndex != newTab)
            {
                _tabIndex = newTab;
                _currentPanel = CreatePanel(newTab);
            }

            _currentPanel?.OnGUI();
            GUILayout.Space(10);
        }

        private OverviewPanelBase CreatePanel(int index)
        {
            switch (index)
            {
                case 0:
                    if (null == _textureOverviewPanel)
                    {
                        _textureOverviewPanel = new TextureOverviewPanel();
                        _textureOverviewPanel.Initialize();
                    }
                    return _textureOverviewPanel;
                case 1:
                    if (null == _modelOverviewPanel)
                    {
                        _modelOverviewPanel = new ModelOverviewPanel();
                        _modelOverviewPanel.Initialize();
                    }
                    return _modelOverviewPanel;
                case 2:
                    if (null == _particleEffectOverviewPanel)
                    {
                        _particleEffectOverviewPanel = new ParticleEffectOverviewPanel();
                        _particleEffectOverviewPanel.Initialize();
                    }
                    return _particleEffectOverviewPanel;
                case 3:
                    if (null == _configSettingPanel)
                    {
                        _configSettingPanel = new ConfigSettingPanel();
                        _configSettingPanel.Initialize();
                    }
                    return _configSettingPanel;
            }
            return null;
        }
    }
}
