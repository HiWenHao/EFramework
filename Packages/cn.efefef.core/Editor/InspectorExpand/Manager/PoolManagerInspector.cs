/*
 * ================================================
 * Describe:      用来显示池系统的当前使用情况
 * Author:        Alvin5100
 * CreationTime:  2026-05-11 10:40:50
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 17:10:00
 * ScriptVersion: 0.1
 * ===============================================
 */

#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Pool.Editor
{
    [CustomEditor(typeof(PoolManager))]
    public class PoolManagerInspector : EFInspectorBase<PoolManager>
    {
        // 对象池信息
        private class ObjectPoolInfo
        {
            public string TypeName; // 类型名
            public int Count; // 数量
            public int MaxSize; // 最大数量
        }

        // 游戏对象池信息
        private class GameObjectPoolInfo
        {
            public string PrefabName; // 预制件名

            public int Count; // 数量
            public int MaxSize; // 最大数量
            public int TotalCount; // 当前总数
            public int ActiveCount; // 激活数量
            public float IdleTimeout; // 空闲时间

            public bool IsAlive; // 活跃中
            public bool OpenDebug; // 开启日志
        }

        private Vector2 _goScrollPos; // GameObject 池区域滚动位置
        private Vector2 _objScrollPos; // 通用对象池区域滚动位置

        private FieldInfo _objectPoolsField;
        private FieldInfo _gameObjectPoolsField;

        private List<ObjectPoolInfo> _objectPoolInfos;
        private List<GameObjectPoolInfo> _gameObjectPoolInfos;

        private bool _openDebug;
        private bool _lastOpenDebug;
        private bool _openDebugInitialized;
        private bool _showObjectPools = true;
        private bool _showGameObjectPools = true;

        private GUIStyle _cardStyle;
        private GUIStyle _sectionHeaderStyle;
        private GUIStyle _progressLabelStyle;

        private bool _refreshErrorLogged; // 刷新异常只在首次失败时提示，避免每 0.3s 刷屏

        // 反射字段缓存：原先每池每次刷新都调 Type.GetField / GetProperty，改为只解析一次
        // <para>Reflection cache: previously Type.GetField got called per pool per refresh; resolve once instead.</para>
        private static readonly FieldInfo GameObjectPoolMaxSizeField =
            typeof(GameObjectPool).GetField("_maxSize", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo GameObjectPoolIdleTimeoutField =
            typeof(GameObjectPool).GetField("_idleTimeout", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly Dictionary<(Type, string), FieldInfo> ReflectedFieldCache =
            new Dictionary<(Type, string), FieldInfo>();

        private static FieldInfo GetReflectedField(Type type, string name)
        {
            var key = (type, name);
            if (!ReflectedFieldCache.TryGetValue(key, out var field))
            {
                field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
                ReflectedFieldCache[key] = field;
            }
            return field;
        }

        // 静态缓存纹理：MakeTex 每次 new Texture2D 却不释放，反复开关面板会泄漏 GPU 资源
        // <para>Static cached texture: MakeTex allocated a new Texture2D on every call without releasing it.</para>
        private static Texture2D _cardBackgroundTexture;
        // 静态纹理被多个 Inspector 实例共享，须等最后一个实例销毁才释放，
        // 否则关闭其中一个窗口会让另一个窗口的背景变成坏引用。
        private static int _cardBackgroundTextureUsers;
        // 同一实例重复 OnEnable 时不能再计数，否则只增不减，纹理永远等不到释放
        private bool _holdsCardTexture;

        protected override string Title => LC.Combine("Core.PoolDataMonitor");

        protected override void OnEditorEnable()
        {
            if (!_holdsCardTexture)
            {
                _holdsCardTexture = true;
                _cardBackgroundTextureUsers++; // 本实例持有共享纹理，参与生命周期计数
            }

            _objectPoolsField =
                typeof(PoolManager).GetField("_objectPools", BindingFlags.NonPublic | BindingFlags.Instance);
            _gameObjectPoolsField =
                typeof(PoolManager).GetField("_gameObjectPools", BindingFlags.NonPublic | BindingFlags.Instance);

            _sectionHeaderStyle ??= new GUIStyle(EditorStyles.foldout)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                fixedHeight = 20,
                padding = new RectOffset(16, 0, 2, 2)
            };
            _cardStyle ??= new GUIStyle("box")
            {
                padding = new RectOffset(8, 8, 6, 6),
                margin = new RectOffset(5, 5, 3, 3),
                normal = { background = GetCardBackgroundTexture() }
            };
            // 每张卡片每帧都会画进度条：样式建一次复用，不在 DrawProgressBar 里逐帧 new
            _progressLabelStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };

            _objectPoolInfos = new List<ObjectPoolInfo>();
            _gameObjectPoolInfos = new List<GameObjectPoolInfo>();
            _openDebugInitialized = false;
            _refreshErrorLogged = false;
        }

        protected override void OnEditorUpdate()
        {
            if (Target == null || target == null || !EditorApplication.isPlaying)
            {
                _gameObjectPoolInfos.Clear();
                _objectPoolInfos.Clear();
                _refreshErrorLogged = false;
                return;
            }

            // 先收集到临时列表、全部成功才整体替换：反射读取中途抛异常时保留上一轮数据，
            // 否则面板会显示成「0 个池」，与真实运行状态不符
            var goInfos = new List<GameObjectPoolInfo>();
            var objInfos = new List<ObjectPoolInfo>();
            try
            {
                if (_gameObjectPoolsField?.GetValue(Target) is IDictionary goDict)
                {
                    foreach (DictionaryEntry entry in goDict)
                    {
                        var prefab = entry.Key as GameObject;
                        var pool = entry.Value as GameObjectPool;
                        if (prefab == null || pool == null) continue;

                        goInfos.Add(new GameObjectPoolInfo
                        {
                            PrefabName = prefab.name,
                            Count = pool.Count,
                            ActiveCount = pool.ActiveCount,
                            TotalCount = pool.TotalCount,
                            MaxSize = GetGameObjectPoolMaxSize(pool),
                            IdleTimeout = GetGameObjectPoolIdleTimeout(pool),
                            OpenDebug = pool.OpenDebug,
                            IsAlive = pool.IsAlive
                        });
                    }
                }

                if (_objectPoolsField?.GetValue(Target) is IDictionary objDict)
                {
                    foreach (DictionaryEntry entry in objDict)
                    {
                        var type = entry.Key as Type;
                        var poolObj = entry.Value;
                        if (type == null || poolObj == null) continue;

                        objInfos.Add(new ObjectPoolInfo
                        {
                            TypeName = GetCleanTypeName(type),
                            Count = GetObjectPoolCount(poolObj),
                            MaxSize = GetObjectPoolMaxSize(poolObj)
                        });
                    }
                }
            }
            catch (Exception e)
            {
                // 每 0.3s 一次的刷新不能每次都刷日志：只在首次失败时提示，恢复后重新允许提示
                if (!_refreshErrorLogged)
                {
                    _refreshErrorLogged = true;
                    D.Warning(LC.Format("Core.PoolInspectorRefreshFailed", e.Message));
                }

                return;
            }

            _refreshErrorLogged = false;
            _gameObjectPoolInfos.Clear();
            _gameObjectPoolInfos.AddRange(goInfos);
            _objectPoolInfos.Clear();
            _objectPoolInfos.AddRange(objInfos);
        }

        protected override void OnEditorDisable()
        {
            // OnDisable 可能在 OnEnable 未初始化时被调用，判空避免空引用
            _objectPoolInfos?.Clear();
            _gameObjectPoolInfos?.Clear();

            _objectPoolInfos = null;
            _gameObjectPoolInfos = null;

            _objectPoolsField = null;
            _gameObjectPoolsField = null;
        }

        protected override void OnEditorGUI()
        {
            if (_gameObjectPoolsField == null || _objectPoolsField == null)
            {
                EditorGUILayout.HelpBox(LC.Combine("Core.ReflectErrorCheckCode"),
                    MessageType.Error);
                return;
            }

            // 运行时状态是唯一真源：首次进入用运行时值初始化开关，之后只在用户改动时回写，
            // 避免每帧无条件 SetOpenDebug 对运行时产生高频副作用
            if (!_openDebugInitialized)
            {
                _openDebug = Target.OpenDebug;
                _lastOpenDebug = _openDebug;
                _openDebugInitialized = true;
            }

            _openDebug = EditorGUILayout.ToggleLeft(LC.Combine("Core.OpenDebug"), _openDebug);
            if (_openDebug != _lastOpenDebug)
            {
                _lastOpenDebug = _openDebug;
                Target.SetOpenDebug(_openDebug);
            }

            if (_openDebug && GUILayout.Button("Dump Leaks"))
            {
                Target.DumpAllLeaks();
            }

            // GameObject 对象池折叠区域（独立滚动条 + 高度限制）
            _showGameObjectPools = EditorGUILayout.Foldout(_showGameObjectPools,
                GUIUtils.IconText($"GameObjectPool - ({_gameObjectPoolInfos.Count})", "d_GameObject Icon"), true,
                _sectionHeaderStyle);
            if (_showGameObjectPools && _gameObjectPoolInfos.Count > 0)
            {
                EditorGUILayout.Space();
                float goContentHeight = _gameObjectPoolInfos.Count * 85f; // 每个卡片85px，无需额外加间距（卡片自带5px底部）
                float goRegionHeight = Mathf.Clamp(goContentHeight, 150f, 850f);
                _goScrollPos = EditorGUILayout.BeginScrollView(_goScrollPos, GUILayout.Height(goRegionHeight));
                foreach (var info in _gameObjectPoolInfos)
                    DrawGameObjectPoolCard(info);
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.Space(12);

            // 通用对象池折叠区域（独立滚动条 + 高度限制）
            _showObjectPools = EditorGUILayout.Foldout(_showObjectPools,
                GUIUtils.IconText($"ObjectPool - ({_objectPoolInfos.Count})", "cs Script Icon"), true,
                _sectionHeaderStyle);
            if (_showObjectPools && _objectPoolInfos.Count > 0)
            {
                EditorGUILayout.Space();
                float objContentHeight = _objectPoolInfos.Count * 70f;
                float objRegionHeight = Mathf.Clamp(objContentHeight, 150f, 680f);
                _objScrollPos = EditorGUILayout.BeginScrollView(_objScrollPos, GUILayout.Height(objRegionHeight));
                foreach (var info in _objectPoolInfos)
                    DrawObjectPoolCard(info);
                EditorGUILayout.EndScrollView();
            }
        }

        private int GetGameObjectPoolMaxSize(GameObjectPool pool)
        {
            int v = GameObjectPoolMaxSizeField != null ? (int)GameObjectPoolMaxSizeField.GetValue(pool) : int.MaxValue;
            return v == int.MaxValue ? -1 : v;
        }

        private float GetGameObjectPoolIdleTimeout(GameObjectPool pool)
        {
            return GameObjectPoolIdleTimeoutField != null ? (float)GameObjectPoolIdleTimeoutField.GetValue(pool) : -1f;
        }

        private int GetObjectPoolCount(object pool)
        {
            var stackField = GetReflectedField(pool.GetType(), "_stack");
            if (stackField == null) return 0;
            var stack = stackField.GetValue(pool);
            // ConcurrentStack<T> 实现 ICollection.Count，无需再反射取 Count 属性
            return stack is ICollection collection ? collection.Count : 0;
        }

        private int GetObjectPoolMaxSize(object pool)
        {
            var f = GetReflectedField(pool.GetType(), "_maxSize");
            int v = f != null ? (int)f.GetValue(pool) : int.MaxValue;
            return v == int.MaxValue ? -1 : v;
        }

        private string GetCleanTypeName(Type type)
        {
            if (!type.IsGenericType) return type.Name;
            string typeName = type.Name[..type.Name.IndexOf('`')];
            var args = type.GetGenericArguments();
            return $"{typeName}&lt;{string.Join(",", (object[])args)}&gt;";
        }

        private void DrawGameObjectPoolCard(GameObjectPoolInfo info)
        {
            EditorGUILayout.BeginVertical(_cardStyle);

            // 标题行：预制体名称 + 状态点
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(info.PrefabName, GUIUtils.Text(13, FontStyle.Bold));
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // 核心数据行
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(15);
            EditorGUILayout.LabelField($"{LC.Combine("Idle")}: {info.Count}", GUILayout.Width(80));
            EditorGUILayout.LabelField($"{LC.Combine("Active")}: {info.ActiveCount}", GUILayout.Width(80));
            EditorGUILayout.LabelField($"{LC.Combine("Total")}: {info.TotalCount}", GUILayout.Width(80));
            EditorGUILayout.EndHorizontal();

            float activePercent = info.TotalCount > 0 ? (float)info.ActiveCount / info.TotalCount : 0f;
            DrawProgressBar(activePercent, new Color(0.4f, 0.7f, 1f), LC.Combine("Core.ActivityRate"));

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(15);
            EditorGUILayout.LabelField(
                LC.Combine("Core.MaxIdleCount") + $": {(info.MaxSize == -1 ? "∞" : info.MaxSize.ToString())}",
                GUILayout.Width(120));
            EditorGUILayout.LabelField(
                LC.Combine("Core.IdleTimeout") +
                $": {(info.IdleTimeout > 0 ? info.IdleTimeout + "s" : LC.Combine("Disable"))}", GUILayout.Width(120));
            EditorGUILayout.LabelField(LC.Combine("Debug") + $": {(info.OpenDebug ? "√" : "X")}", GUILayout.Width(80));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(5);
        }

        private void DrawObjectPoolCard(ObjectPoolInfo info)
        {
            EditorGUILayout.BeginVertical(_cardStyle);

            EditorGUILayout.LabelField(info.TypeName, GUIUtils.Text(13, FontStyle.Bold));

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(15);
            EditorGUILayout.LabelField(LC.Combine("Idle") + $": {info.Count}", GUILayout.Width(100));
            EditorGUILayout.LabelField(LC.Combine("Core.MaxCapacity") + (info.MaxSize == -1 ? "∞" : $"{info.MaxSize}"),
                GUILayout.Width(120));
            EditorGUILayout.EndHorizontal();

            float idlePercent = info.MaxSize > 0 ? (float)info.Count / info.MaxSize : 0f;
            DrawProgressBar(idlePercent, new Color(0.6f, 0.9f, 0.4f), LC.Combine("Core.IdleOccupancyRate"));

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(5);
        }

        private void DrawProgressBar(float percent, Color barColor, string label)
        {
            Rect rect = GUILayoutUtility.GetRect(18, 18, GUILayout.ExpandWidth(true));
            rect.height = 16;

            EditorGUI.DrawRect(rect, new Color(0.2f, 0.2f, 0.2f));
            Rect fillRect = new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(percent), rect.height);
            EditorGUI.DrawRect(fillRect, barColor);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1), Color.gray);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + rect.height - 1, rect.width, 1), Color.gray);
            GUI.Label(rect, $"{label}: {percent * 100:F1}%", _progressLabelStyle);
        }

        // 复用静态纹理，避免每个面板实例重复创建、又无释放路径
        private static Texture2D GetCardBackgroundTexture()
        {
            if (_cardBackgroundTexture == null)
                _cardBackgroundTexture = MakeTex(1, 1, new Color(0.25f, 0.25f, 0.25f, 0.4f));
            return _cardBackgroundTexture;
        }

        // 面板销毁时释放静态纹理（域重载 / 关闭窗口不残留 GPU 资源）
        // <para>Release the cached texture on destroy to avoid GPU resource leaks.</para>
        private void OnDestroy()
        {
            if (_holdsCardTexture)
            {
                _holdsCardTexture = false;
                _cardBackgroundTextureUsers--;
            }

            // 还有其它 Inspector 实例在使用，不能销毁共享纹理
            if (_cardBackgroundTextureUsers > 0 || _cardBackgroundTexture == null)
                return;
            DestroyImmediate(_cardBackgroundTexture);
            _cardBackgroundTexture = null;
            _cardBackgroundTextureUsers = 0;
        }

        private static Texture2D MakeTex(int width, int height, Color col)
        {
            var pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = col;
            }

            var tex = new Texture2D(width, height);
            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }
    }
}
#endif