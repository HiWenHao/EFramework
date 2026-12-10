/*
 * ================================================
 * Describe:      This script is used to compare two GameObjects or two Components and return the corresponding difference tree.
 * Author:        罐子（Lawliet）
 * CreationTime:  2023-05-16 14:21:29
 * ModifyAuthor:  Xiaohei.Wang(Wenhao)
 * ModifyTime:    2024-05-09 10:28:29
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using EasyFramework.Edit.Windows;

namespace EasyFramework.Edit.Windows.PrefabsCompare
{
    /// <summary>
    /// Compare two GameObjects or two Components.
    /// </summary>
    public class CompareEditorWindow : EditorWindowBase
    {
        int _oldMissIndex;

        GUIStyle _missingLabel;
        GUIStyle _toolButtonStyle;
        StringBuilder _missLeft = new StringBuilder();
        StringBuilder _missRight = new StringBuilder();

        [System.NonSerialized] private bool _initialized;
        private bool _missComponent;

        private CompareView _leftView;
        private CompareView _rightView;

        [MenuItem("Assets/EF/Prefabs Compare", false, 20)]
        static void PrefabsCompares()
        {
            if (Selection.count > 2)
            {
                D.Warning("The prefabs comparison tool can only compare two at a time..");
                return;
            }

            var gameObjects = Selection.gameObjects;
            if (gameObjects.Length < 2)
            {
                if (gameObjects.Length == 0)
                {
                    D.Warning("Need select at least one gameObject.");
                    return;
                }

                // 单选：只填充左视图，右视图留空由用户手动指定，保留原有单选行为
                ComparePrefab(gameObjects[0], null);
                return;
            }

            ComparePrefab(gameObjects[0], gameObjects[1]);
        }

        [MenuItem(MenuItemToolkit.Tools + "⚖️ Prefabs Compare", false, MenuItemToolkit.ToolsPriority + 4)]
        static CompareEditorWindow OpenWindow() => ComparePrefab(null, null);

        static CompareEditorWindow ComparePrefab(GameObject left, GameObject right)
        {
            CompareEditorWindow window = GetWindow<CompareEditorWindow>(false, "Prefabs Compare");
            // 基类的安全 GetWindow 在刷新/编译期间返回 null，需判空避免空引用
            // （不能留给下面的 catch：catch 里还要 window.Close()，那会二次 NRE）
            if (window == null)
                return null;

            try
            {
                window.Focus();
                window.Repaint();
                window.Compare(left, right);
            }
            catch (Exception e)
            {
                // 菜单入口在 OnGUI 的异常兜底之外：失败时不能把半初始化的窗口留在屏幕上
                D.Error(LC.Format("Ppc_CompareFailed", e.Message));
                window.Close();
                return null;
            }

            return window;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            OnDisableView();
        }

        private void OnDestroy()
        {
            OnDisableView();
        }

        private void InitIfNeeded()
        {
            if (!_initialized)
            {
                _leftView ??= new CompareView(true);
                _rightView ??= new CompareView(false);

                InitView(_leftView);
                InitView(_rightView);

                CompareData.CompareCall += Compare;

                _leftView.onClickItem += OnClickItem;
                _rightView.onClickItem += OnClickItem;

                _initialized = true;
            }
        }

        /// <summary>
        /// 创建 GUI 样式：<c>GUIStyle</c> 依赖 <c>GUI.skin</c>，只能在 OnGUI 内创建。
        /// <para>Creates GUI styles; GUIStyle depends on GUI.skin and can only be created inside OnGUI.</para>
        /// </summary>
        private void EnsureStyles()
        {
            if (_missingLabel != null) return;

            _missingLabel = new GUIStyle("label")
            {
                alignment = TextAnchor.MiddleLeft,
                normal =
                {
                    textColor = Color.yellow,
                }
            };

            _toolButtonStyle = new GUIStyle("ToolBarButton");
        }

        private void InitView(CompareView view)
        {
            view.Init();
            view.onGOTreeExpandedStateChanged += OnExpandedStateChanged;
        }

        private void OnDisableView()
        {
            // 视图销毁时同步退订，避免重新启用后 InitIfNeeded 再次订阅导致回调重复
            CompareData.CompareCall -= Compare;

            if (CompareData.LeftPrefabContent != null)
            {
                PrefabUtility.UnloadPrefabContents(CompareData.LeftPrefabContent);
                CompareData.LeftPrefabContent = null;
                CompareData.LeftPrefabPath = "";
            }

            if (CompareData.RightPrefabContent != null)
            {
                PrefabUtility.UnloadPrefabContents(CompareData.RightPrefabContent);
                CompareData.RightPrefabContent = null;
                CompareData.RightPrefabPath = "";
            }

            if (CompareData.RootInfo != null)
            {
                CompareData.RootInfo.Children.Clear();
                CompareData.RootInfo.Components.Clear();
                CompareData.RootInfo.Children = null;
                CompareData.RootInfo.Components = null;
                CompareData.RootInfo = null;
            }

            if (null != _leftView)
            {
                _leftView.onClickItem -= OnClickItem;
                _leftView.onGOTreeExpandedStateChanged -= OnExpandedStateChanged;
                _leftView.Destroy();
                _leftView = null;
            }

            if (null != _rightView)
            {
                _rightView.onClickItem -= OnClickItem;
                _rightView.onGOTreeExpandedStateChanged -= OnExpandedStateChanged;
                _rightView.Destroy();
                _rightView = null;
            }

            // 视图已销毁，重置初始化标记，保证下次启用时 InitIfNeeded 会重建视图
            _initialized = false;
        }

        private void OnClickItem(GameObjectCompareInfo info)
        {
            _missComponent = info.AllEqual();
            if (_missComponent || _oldMissIndex == info.ID)
                return;

            _oldMissIndex = info.ID;

            _missLeft.Clear();
            _missRight.Clear();
            switch (info.MissType)
            {
                case MissType.missLeft:
                    _missRight.AppendLine(LC.Combine("Core.LeftMissingObject") + ", " +
                                          LC.Combine("Core.OrPositionDifferent"));
                    break;
                case MissType.missRight:
                    _missLeft.AppendLine(LC.Combine("Core.RightMissingObject") + ", " +
                                         LC.Combine("Core.OrPositionDifferent"));
                    break;
                default:
                    break;
            }

            foreach (var item in info.Components)
            {
                if (item.MissType == MissType.allExist || _oldMissIndex == item.ID)
                    continue;

                switch (item.MissType)
                {
                    case MissType.missLeft:
                        if (_missLeft.Length == 0)
                        {
                            _missLeft.AppendLine($"{LC.Combine("Lost")}:\n");
                        }

                        _missLeft.AppendLine(item.Name);
                        break;
                    case MissType.missRight:
                        if (_missRight.Length == 0)
                        {
                            _missRight.AppendLine($"{LC.Combine("Lost")}:\n");
                        }

                        _missRight.AppendLine(item.Name);
                        break;
                    default:
                        break;
                }
            }
        }

        private void OnExpandedStateChanged(int id, bool isLeft, bool expanded)
        {
            if (isLeft)
            {
                _rightView.SetExpanded(id, expanded);
            }
            else
            {
                _leftView.SetExpanded(id, expanded);
            }
        }

        protected override void OnSmartGUI()
        {
            InitIfNeeded();
            EnsureStyles();

            OnToolBar();

            EditorGUILayout.Space();

            EditorGUILayout.BeginHorizontal();

            _leftView.OnGUI();

            _rightView.OnGUI();

            EditorGUILayout.EndHorizontal();

            MissComponents();
        }

        private void OnToolBar()
        {
            EditorGUILayout.BeginHorizontal(new GUIStyle("ToolBar"));

            if (GUILayout.Button(LC.Combine("Compare"), _toolButtonStyle, GUILayout.Width(80.0f)))
            {
                Compare();
            }

            GUILayout.FlexibleSpace();

            using (var check = new EditorGUI.ChangeCheckScope())
            {
                CompareData.ShowEqual = GUILayout.Toggle(CompareData.ShowEqual,
                    new GUIContent(PrefabsCompareStyle.successImg, LC.Combine("Core.DisplayConsistency")),
                    _toolButtonStyle, GUILayout.Width(30.0f));

                CompareData.ShowMiss = GUILayout.Toggle(CompareData.ShowMiss,
                    new GUIContent(PrefabsCompareStyle.inconclusiveImg,
                        LC.Combine("Core.DisplaySimplex")), _toolButtonStyle, GUILayout.Width(30.0f));

                if (check.changed)
                {
                    //刷新列表
                    CompareData.onShowStateChange?.Invoke();
                }
            }

            EditorGUILayout.EndHorizontal();
        }

        private void Compare()
        {
            if (_leftView.GameObjects != null && _rightView.GameObjects != null)
            {
                CompareImplement();
            }
            else
            {
                CompareData.RootInfo = null;

                _leftView.Reload();
                _rightView.Reload();
            }
        }

        private void Compare(GameObject left, GameObject right)
        {
            InitIfNeeded();

            _leftView.GameObjects = left;
            _rightView.GameObjects = right;
            if (_leftView.GameObjects && _rightView.GameObjects)
            {
                CompareImplement();
            }
        }

        private void MissComponents()
        {
            if (_missComponent)
            {
                GUILayout.Space(EditorGUIUtility.singleLineHeight);
                return;
            }

            EditorGUILayout.BeginHorizontal("box");
            GUILayout.Label(new GUIContent(_missLeft.ToString(), LC.Combine("Core.LeftLostContent")),
                ChangedLabel(true), GUILayout.ExpandWidth(true));
            GUILayout.Label(
                new GUIContent(_missRight.ToString(), LC.Combine("Core.RightLostContent")),
                ChangedLabel(false), GUILayout.ExpandWidth(true));
            EditorGUILayout.EndHorizontal();
        }

        private void CompareImplement()
        {
            // 重复对比前先卸载旧内容，避免 LoadPrefabContents 累积造成 Prefab 内容泄漏
            if (CompareData.LeftPrefabContent != null)
            {
                PrefabUtility.UnloadPrefabContents(CompareData.LeftPrefabContent);
                CompareData.LeftPrefabContent = null;
            }

            if (CompareData.RightPrefabContent != null)
            {
                PrefabUtility.UnloadPrefabContents(CompareData.RightPrefabContent);
                CompareData.RightPrefabContent = null;
            }

            CompareData.LeftPrefabPath = AssetDatabase.GetAssetPath(_leftView.GameObjects);
            CompareData.RightPrefabPath = AssetDatabase.GetAssetPath(_rightView.GameObjects);

            // 场景对象等非资源对象的 GetAssetPath 返回空串，LoadPrefabContents("") 会直接抛异常
            if (string.IsNullOrEmpty(CompareData.LeftPrefabPath) ||
                string.IsNullOrEmpty(CompareData.RightPrefabPath))
            {
                CompareData.RootInfo = null;
                _leftView.Reload();
                _rightView.Reload();

                EditorUtility.DisplayDialog(LC.Combine("Ppc_NotPrefabAssetTitle"),
                    LC.Combine("Ppc_NotPrefabAssetMessage"), LC.Combine("Ok"));
                return;
            }

            CompareData.LeftPrefabContent = PrefabUtility.LoadPrefabContents(CompareData.LeftPrefabPath);
            CompareData.RightPrefabContent = PrefabUtility.LoadPrefabContents(CompareData.RightPrefabPath);

            CompareData.RootInfo =
                CompareUtility.ComparePrefab(CompareData.LeftPrefabContent, CompareData.RightPrefabContent);


            _leftView.Reload();
            _rightView.Reload();
        }

        GUIStyle ChangedLabel(bool isLeft)
        {
            if (isLeft)
                _missingLabel.alignment = TextAnchor.MiddleLeft;
            else
                _missingLabel.alignment = TextAnchor.MiddleRight;
            return _missingLabel;
        }
    }
}