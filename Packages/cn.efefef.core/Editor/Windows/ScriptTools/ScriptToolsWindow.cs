/*
 * ================================================
 * Describe:        This script is used to help user handle scripts .   Possible reference: --> plyoung and other author <-- Thanks in advance. ^_^
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-05-12 14:41:18
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-10-31 22:55:00
 * ScriptVersion:   0.2
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Windows.ScriptTools
{
    /// <summary>
    /// The script tools panel
    /// </summary>
    internal class ScriptToolsWindow : EditorWindowBase
    {
        private struct Info
        {
            public Object Target;
            public int LayersCount;
            public string ParentName;
            public string DetailsPath;
        }

        private int _typeIndex;
        private int _missingOpt;
        private int _missingTempOpt;
        private int _missingMaxCount;
        private int _dependenciesMaxCount;

        private bool _shouldRecurse;

        private Vector2 _missingScroll;
        private Vector2 _dependenciesScroll;

        private MonoScript _targetComponent;

        private readonly List<Info> _entries = new List<Info>();
        private readonly List<string> _results = new List<string>();

        /// <summary>
        /// 待执行的数据刷新类型
        /// <para>Pending data refresh kind.</para>
        /// </summary>
        private enum PendingWork
        {
            /// <summary>无<para>None.</para></summary>
            None = 0,

            /// <summary>重扫丢失脚本<para>Rescan missing scripts.</para></summary>
            MissingScan = 1,

            /// <summary>重扫依赖预制体<para>Rescan prefab dependencies.</para></summary>
            DependencyScan = 2,
        }

        // 待执行的数据刷新（点击只登记意图，真正刷新延后到下一次 Layout 事件）
        private PendingWork _pendingWork = PendingWork.None;

        /// <summary>
        /// 失效条目触发的自动重扫是否已执行；每次用户主动扫描后重置。
        /// <para>Whether the auto rescan triggered by invalid entries has been used; reset on every user-initiated scan.</para>
        /// </summary>
        private bool _invalidEntryRescanDone;

        [MenuItem(MenuItemToolkit.Tools + "🔍 Script Tools", false, MenuItemToolkit.ToolsPriority + 2)]
        private static void OpenWindow()
        {
            ScriptToolsWindow window = GetWindow<ScriptToolsWindow>(false, "Script Tools");
            // 基类的安全 GetWindow 在刷新/编译期间返回 null，需判空避免空引用
            if (window == null)
                return;

            window.minSize = new Vector2(360.0f, 200.0f);
            window.Show();
        }

        protected override void OnSmartGUI()
        {
            // 必须先于任何控件绘制执行：本次刷新会让列表行数变化，延后到 Layout 事件可保证
            // Layout 与随后的 Repaint 看到同一份数据（详见 ApplyPendingWork 注释）
            ApplyPendingWork();

            EditorGUILayout.LabelField(LC.Combine("Core.ScriptTool"), GUIUtils.BoldCenterTitle());
            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
            _typeIndex = EditorGUILayout.Popup(LC.Combine("Core.SelectFindType"),
                _typeIndex,
                new[]
                {
                    LC.Combine("Core.PrefabsDependingOnScript"),
                    LC.Combine("Core.ObjectsWithMissingScripts"),
                });
            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);

            //Dependencies
            if (_typeIndex == 0)
            {
                _targetComponent = (MonoScript)EditorGUILayout.ObjectField(
                    LC.Combine("Core.SelectTargetScript"), _targetComponent, typeof(MonoScript),
                    false);

                EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
                _shouldRecurse = EditorGUILayout.ToggleLeft(LC.Combine("Stw_RecurseDependencies"), _shouldRecurse);
                if (GUILayout.Button(LC.Combine("Core.FindScriptDependencies")))
                {
                    _pendingWork = PendingWork.DependencyScan;
                }

                if (_dependenciesMaxCount != 0)
                    EditorGUILayout.LabelField(
                        $"{LC.Combine("Core.RelyCount")}:  [ {_dependenciesMaxCount} ] ");

                DependenciesListInfoShow();
            }
            //Missing
            else
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(LC.Combine("Find")))
                {
                    _invalidEntryRescanDone = false;
                    _pendingWork = PendingWork.MissingScan;
                }

                _missingOpt = EditorGUILayout.Popup(_missingOpt, new[]
                {
                    LC.Combine("Core.InAllActiveScenes"),
                    LC.Combine("Core.InAllPrefabs")
                });
                if (_missingOpt != _missingTempOpt)
                {
                    _missingTempOpt = _missingOpt;
                    _invalidEntryRescanDone = false;
                    _pendingWork = PendingWork.MissingScan;
                }

                EditorGUILayout.EndHorizontal();
                if (_missingMaxCount != 0)
                    EditorGUILayout.LabelField(
                        $"{LC.Combine("Core.LostCount")}:  [ {_missingMaxCount} ] ");
                EditorGUILayout.Space();

                MissingListInfoShow();
            }
        }

        /// <summary>
        /// 执行被延后的数据刷新。
        /// <para>Executes the deferred data refresh.</para>
        /// <para>
        /// IMGUI 中 Layout 事件负责计算并缓存控件矩形，Repaint / MouseUp 复用同一份布局结果；
        /// 若在同一次 GUI pass 内改变控件数量（例如点击按钮后立刻把列表从 0 行刷成 N 行），
        /// Unity 会判定 GUILayout 不匹配并抛 <c>ExitGUIException</c> 中止本次绘制（表现为控制台报错、界面不刷新）。
        /// 因此点击只登记意图，真正刷新等到下一次 Layout 事件执行，保证 Layout 与随后的 Repaint 数据一致。
        /// </para>
        /// </summary>
        private void ApplyPendingWork()
        {
            if (_pendingWork == PendingWork.None) return;
            if (Event.current.type != EventType.Layout)
            {
                // 主动请求一次重绘，保证后续一定会来 Layout 事件，刷新不会一直挂起
                Repaint();
                return;
            }

            PendingWork work = _pendingWork;
            _pendingWork = PendingWork.None;

            switch (work)
            {
                case PendingWork.MissingScan:
                    MissingFind();
                    break;

                case PendingWork.DependencyScan:
                    ActionSearchForComponent();
                    break;
            }
        }

        #region Dependencies

        void DependenciesListInfoShow()
        {
            if (_results == null)
                return;

            if (_dependenciesMaxCount == 0)
            {
                EditorGUILayout.LabelField(LC.Combine("Core.NoMatchesFound"));
            }
            else
            {
                _dependenciesScroll = EditorGUILayout.BeginScrollView(_dependenciesScroll);

                // 计数与实际结果数不一致时（异常中断后的残留状态）按较小值绘制，避免越界
                int resultCount = Math.Min(_dependenciesMaxCount, _results.Count);
                for (int i = 0; i < resultCount; i++)
                {
                    string res = _results[i];
                    EditorGUILayout.BeginHorizontal(EditorStyles.boldLabel);
                    if (GUILayout.Button(res, GUIUtils.LeftButtonStyle(), GUILayout.Height(25f)))
                    {
                        Selection.activeObject = AssetDatabase.LoadMainAssetAtPath(res);
                        EditorGUIUtility.PingObject(Selection.activeObject);
                    }

                    EditorGUILayout.EndHorizontal();
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField($"----- {LC.Combine("End")} -----", GUIUtils.CenteredEndLabel());
                EditorGUILayout.Space(18f);

                EditorGUILayout.EndScrollView();
            }
        }

        private void ActionSearchForComponent()
        {
            string targetPath = AssetDatabase.GetAssetPath(_targetComponent);
            string[] allPrefabs = GetAllPrefabs();

            _results.Clear();
            // 先归零再扫描：循环中途抛异常时不能让 _dependenciesMaxCount 大于 _results.Count，
            // 否则 DependenciesListInfoShow 的 _results[i] 必然越界，重试也会复现同一个异常
            _dependenciesMaxCount = 0;
            try
            {
                for (int i = 0; i < allPrefabs.Length; i++)
                {
                    string prefab = allPrefabs[i];
                    if (EditorUtility.DisplayCancelableProgressBar(
                            LC.Format("Stw_ScanDependenciesProgress", i + 1, allPrefabs.Length),
                            prefab, (float)i / allPrefabs.Length))
                    {
                        D.Warning(LC.Format("Stw_ScanDependenciesCancelled", i + 1, allPrefabs.Length));
                        return;
                    }

                    string[] single = { prefab };
                    string[] dependencies = AssetDatabase.GetDependencies(single, _shouldRecurse);
                    foreach (string dependentAsset in dependencies)
                    {
                        if (dependentAsset == targetPath)
                        {
                            _results.Add(prefab);
                        }
                    }
                }
            }
            finally
            {
                _dependenciesMaxCount = _results.Count;
                EditorUtility.ClearProgressBar();
            }
        }

        protected override void ResetWindowState()
        {
            _results.Clear();
            _dependenciesMaxCount = 0;
        }

        public static string[] GetAllPrefabs()
        {
            string[] temp = AssetDatabase.GetAllAssetPaths();
            List<string> result = new List<string>();
            foreach (string s in temp)
            {
                if (Path.GetExtension(s).Equals(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(s);
                }
            }

            return result.ToArray();
        }

        #endregion

        #region Missing

        void MissingListInfoShow()
        {
            if (_entries == null || _entries.Count != _missingMaxCount)
                return;

            _missingScroll = EditorGUILayout.BeginScrollView(_missingScroll);
            int invalidCount = 0;
            for (int i = 0; i < _missingMaxCount; i++)
            {
                Info info = _entries[i];
                if (!info.Target)
                {
                    invalidCount++;
                    continue;
                }

                bool isRoot = info.LayersCount == 0;
                string prefix = isRoot
                    ? $" [ {LC.Combine("Root")} ]  >>> "
                    : $" {LC.Combine("Core.RootTarget")} [ {info.ParentName} ]   {info.LayersCount} {LC.Combine("Layer")}  >>> ";

                EditorGUILayout.BeginHorizontal(EditorStyles.boldLabel);
                if (GUILayout.Button(prefix + info.DetailsPath,
                        ChangedColor(isRoot), GUILayout.Height(25f)))
                {
                    EditorGUIUtility.PingObject(info.Target);
                    Selection.activeObject = info.Target;
                }

                EditorGUILayout.EndHorizontal();
            }

            // 目标对象已被销毁（场景/预制体被改动）：登记一次重扫。
            // 注意不能在这里直接重扫——绘制过程中改变数据会让本次 GUI pass 的控件数量与 Layout 缓存不一致，触发 ExitGUIException
            // 一次性标记：自动重扫每轮只登记一次，目标持续失效时不会因每次 Repaint 重复登记而无限刷新
            if (invalidCount > 0 && !_invalidEntryRescanDone)
            {
                _invalidEntryRescanDone = true;
                _pendingWork = PendingWork.MissingScan;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"----- {LC.Combine("End")} -----", GUIUtils.CenteredEndLabel());
            EditorGUILayout.Space(18f);
            EditorGUILayout.EndScrollView();
        }

        void MissingFind()
        {
            _missingMaxCount = 0;
            _entries.Clear();
            GameObject[] gos = Resources.FindObjectsOfTypeAll<GameObject>();
            _missingMaxCount = gos.Length;

            for (int i = 0; i < _missingMaxCount; i++)
            {
                GameObject go = gos[i];

                if ((_missingOpt == 0 && !go.scene.IsValid()) ||
                    (_missingOpt == 1 && go.scene.IsValid())) continue;

                bool hasLost = false;
                Component[] cos = go.GetComponents<Component>();
                foreach (var co in cos)
                {
                    if (co == null)
                    {
                        hasLost = true;
                        break;
                    }
                }

                if (!hasLost) continue;

                Transform tr = go.transform.parent;
                Info nfo = new Info
                {
                    DetailsPath = go.name,
                    Target = go
                };
                int layoutCount = 0;
                while (tr != null)
                {
                    layoutCount++;
                    nfo.DetailsPath = $"{tr.name} / {nfo.DetailsPath}";
                    nfo.ParentName = tr.name;
                    tr = tr.parent;
                }

                nfo.LayersCount = layoutCount;
                _entries.Add(nfo);
            }

            _entries.Sort((a, b) => a.DetailsPath.CompareTo(b.DetailsPath));
            _missingMaxCount = _entries.Count;
        }

        #endregion

        /// <summary>
        /// 根据是否变化返回不同颜色的按钮样式（每次创建新实例，不污染共享状态）
        /// </summary>
        private GUIStyle ChangedColor(bool isRoot)
        {
            var style = GUIUtils.LeftButtonStyle();
            style.normal.textColor = isRoot
                ? Color.green
                : new Color(0.898f, 0.898f, 0.898f);
            return style;
        }
    }
}
