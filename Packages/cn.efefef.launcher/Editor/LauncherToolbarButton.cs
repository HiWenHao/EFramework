/*
 * ================================================
 * Describe:      Unity 顶部工具栏扩展：在运行按钮左侧增加 Launcher 场景启动按钮。
 *                点击后打开 Build Settings 索引 0 的场景并进入播放；退出播放后恢复启动前的场景。
 * Author:        Alvin8412
 * CreationTime:  2026-12-03 13:45:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Linq;
using System.Reflection;
using EasyFramework.Edit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace EasyFramework.Launcher.Editor
{
    /// <summary>
    /// 在 Unity 顶部工具栏的运行按钮左侧注入一个 Launcher 启动按钮。
    /// <para>Injects a Launcher play button to the left of Unity's Play button in the top toolbar.</para>
    /// </summary>
    [InitializeOnLoad]
    public static class LauncherToolbarButton
    {
        private const string MenuPath = MenuItemToolkit.Launcher + "Play Launcher Scene";
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // 用 SessionState 跨域保存启动前场景：进入播放的全量域重载会清空静态字段，SessionState 可跨重载保留。
        private const string SceneBeforeLaunchKey = "EfLauncher.SceneBeforeLaunch";
        private const float ButtonMinWidth = 78f;
        private const string SpacerName = "EfLauncherSpacer";
        private static Button _launcherButton;

        static LauncherToolbarButton()
        {
            EditorApplication.delayCall += TryInject;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>
        /// 退出播放时恢复启动 Launcher 前的场景（仅对由本按钮发起的播放生效）。
        /// <para>Restores the pre-launch scene on exiting play mode (only for plays started by this button).</para>
        /// </summary>
        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            // 进入/退出播放后工具栏树被重建，旧按钮已脱离：立即尝试重注入（巡检兜底）
            if (_launcherButton?.panel == null)
                TryInject();
            ApplyButtonStyle();

            if (state != PlayModeStateChange.EnteredEditMode) return;
            string path = SessionState.GetString(SceneBeforeLaunchKey, string.Empty);
            SessionState.EraseString(SceneBeforeLaunchKey);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            catch (Exception e)
            {
                D.Warning(LC.Format("Launcher.RestoreFailed", path, e.Message));
            }
        }

        /// <summary>
        /// 同步 Launcher 按钮外观：运行中高亮，与播放按钮一致。
        /// <para>Syncs Launcher button appearance: highlighted while playing, like the Play button.</para>
        /// </summary>
        private static void ApplyButtonStyle()
        {
            if (_launcherButton == null) return;
            bool playing = EditorApplication.isPlaying;
            // 运行中高亮（Unity 播放按钮的蓝色系），停止时恢复默认外观
            _launcherButton.style.backgroundColor = playing
                ? new Color(0.17f, 0.36f, 0.53f)
                : StyleKeyword.Null;
            _launcherButton.style.color = playing ? Color.white : StyleKeyword.Null;
            _launcherButton.tooltip = LC.Combine(playing ? "Launcher.StopTooltip" : "Launcher.Tooltip");
        }

        /// <summary>
        /// 反射注入工具栏按钮；任何异常都静默降级到菜单项，不影响编辑器启动。
        /// <para>Reflectively injects the toolbar button; any failure silently falls back to the menu item.</para>
        /// </summary>
        private static void TryInject()
        {
            try
            {
                Type toolbarType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.Toolbar");
                if (toolbarType == null) return;

                var toolbarWindow = Resources.FindObjectsOfTypeAll(toolbarType).FirstOrDefault();
                if (toolbarWindow == null) return;

                // Unity 2022.3 的 Toolbar 根容器字段是 m_Root（VisualElement）
                FieldInfo rootField = toolbarType.GetField("m_Root", InstanceFlags);
                if (rootField?.GetValue(toolbarWindow) is not VisualElement root) return;

                if (_launcherButton is { panel: not null })
                {
                    ApplyButtonStyle();
                    return;
                }

                root.Q<Button>("EfLauncherPlayButton")?.RemoveFromHierarchy();
                root.Q(SpacerName)?.RemoveFromHierarchy();

                VisualElement playZone = root.Q("ToolbarZonePlayMode");
                if (playZone == null) return;

                Button button = new Button(OnLauncherButtonClicked)
                {
                    text = "Launcher",
                    tooltip = LC.Combine("Launcher.Tooltip"),
                    name = "EfLauncherPlayButton"
                };
                button.AddToClassList("unity-toolbar-button");
                button.style.minWidth = ButtonMinWidth;
                button.style.marginRight = ButtonMinWidth * 0.3f;
                playZone.Insert(0, button);

                VisualElement spacer = new VisualElement
                {
                    name = SpacerName,
                    pickingMode = PickingMode.Ignore,
                    focusable = false,
                    style =
                    {
                        flexGrow = 0,
                        flexShrink = 0,
                        width = ButtonMinWidth,
                        marginRight = ButtonMinWidth * 0.3f
                    }
                };
                playZone.Add(spacer);

                // UI 缩放/主题 padding 生效后，用按钮实测宽度校准占位，保证两侧严格等宽
                button.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    if (spacer.parent == null) return;
                    spacer.style.width = button.layout.width;
                    spacer.style.marginRight = button.resolvedStyle.marginRight;
                });

                _launcherButton = button;
                ApplyButtonStyle();
            }
            catch (Exception)
            {
                // 反射失败不阻断编辑器：菜单项仍可用
            }
        }

        /// <summary>
        /// 工具栏按钮点击：运行中等同播放按钮（停止），否则启动 Launcher 场景。
        /// <para>Toolbar click: stops play mode while running (like the Play button), otherwise starts Launcher.</para>
        /// </summary>
        private static void OnLauncherButtonClicked()
        {
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false; // 运行中再点 = 播放按钮的停止效果
                return;
            }

            PlayLauncherScene();
        }

        [MenuItem(MenuPath)]
        private static void PlayLauncherScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return; // 播放中/切换中不响应，避免播放态 OpenScene

            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            if (scenes == null || scenes.Length == 0 || !scenes[0].enabled)
            {
                EditorUtility.DisplayDialog(
                    LC.Combine("Launcher.CannotStart"),
                    LC.Combine("Launcher.NoEnabledScene"),
                    LC.Combine("Launcher.Confirm"));
                return;
            }

            // 场景有改动时先弹系统默认保存提示；用户在系统框里取消则中止启动
            Scene currentScene = SceneManager.GetActiveScene();
            if (currentScene.IsValid() && currentScene.isDirty &&
                !EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[] { currentScene }))
                return;

            // 决策：当前场景是否在 BuildSettings 中，决定是否需要询问加入
            currentScene = SceneManager.GetActiveScene(); // 保存后重新取（untitled 场景此时已有路径）
            string currentPath = currentScene.IsValid() ? currentScene.path : string.Empty;
            bool inBuildSettings = !string.IsNullOrEmpty(currentPath) &&
                                   scenes.Any(s =>
                                       string.Equals(s.path, currentPath, StringComparison.OrdinalIgnoreCase));
            bool shouldReturn = inBuildSettings;

            if (!inBuildSettings)
            {
                int choice = EditorUtility.DisplayDialogComplex(
                    LC.Combine("Launcher.UnsavedTitle"),
                    LC.Combine("Launcher.UnsavedMessage"),
                    LC.Combine("Launcher.SaveAndContinue"),
                    LC.Combine("Launcher.Cancel"),
                    LC.Combine("Launcher.DontSaveAndContinue"));
                switch (choice)
                {
                    case 1:
                        return; // 取消 / X 关闭：不启动
                    case 0:
                    {
                        // 加入 BuildSettings（场景已由上面的系统提示处理）
                        if (!string.IsNullOrEmpty(currentPath) &&
                            !scenes.Any(s => string.Equals(s.path, currentPath, StringComparison.OrdinalIgnoreCase)))
                        {
                            var list = scenes.ToList();
                            list.Add(new EditorBuildSettingsScene(currentPath, true));
                            EditorBuildSettings.scenes = list.ToArray();
                        }

                        shouldReturn = true; // 保存并加入 → 停止后跳回
                        break;
                    }
                }
                // choice==2 不保存 → shouldReturn 保持 false → 停止后留在索引0场景
            }

            // 记录启动前场景路径（仅 shouldReturn 时），供退出播放后跳回
            SessionState.SetString(SceneBeforeLaunchKey, shouldReturn ? currentPath : string.Empty);

            string scenePath = scenes[0].path;
            try
            {
                if (!EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single).IsValid())
                    throw new InvalidOperationException($"Scene at '{scenePath}' is invalid.");
            }
            catch (Exception e)
            {
                SessionState.EraseString(SceneBeforeLaunchKey);
                EditorUtility.DisplayDialog(
                    LC.Combine("Launcher.CannotStart"),
                    LC.Format("Launcher.OpenSceneFailed", scenePath, e.Message),
                    LC.Combine("Launcher.Confirm"));
                return;
            }

            EditorApplication.isPlaying = true;
        }
    }
}