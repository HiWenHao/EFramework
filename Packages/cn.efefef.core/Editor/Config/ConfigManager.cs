/*
 * ================================================
 * Describe:      Easy framework setting utils.框架设置工具
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2023-04-20 20:41:57
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-21
 * ScriptVersion: 1.0
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using EasyFramework.Edit.TodoList;
using EasyFramework.Edit.Windows.ConfigPanel;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit
{
    /// <summary>
    /// Easy framework setting utils.框架设置工具
    /// <para>统一配置入口：缓存 → AssetDatabase 查找 → 创建。全编辑器共用这一份</para>
    /// </summary>
    public static class ConfigManager
    {
        public const string ConfigEditPath = "Assets/Editor Resources/Configs";
        public const string ConfigRuntimePath = "Assets/Resources/Configs";

        // 按类型缓存实例列表：同类配置可能有多份（如 TodoListConfig），用列表保留全部实例，
        // 避免后创建/后加载的实例把先前的引用覆盖掉
        // <para>Cache instances in a per-type list: a type may have multiple assets (e.g.
        // TodoListConfig); keeping every instance avoids a later create/load overwriting an earlier one.</para>
        private static readonly Dictionary<Type, List<ScriptableObject>> Cache = new();

        // 正在创建的类型集合：防止创建过程里又 Get 同类型导致递归；不同类型允许嵌套，互不覆盖
        // <para>Types currently being created: prevents same-type reentrancy while allowing nested
        // creation of different types without overwriting each other.</para>
        private static readonly HashSet<Type> Creating = new();

        public static PathConfig Path => Get<PathConfig>(ConfigEditPath);
        public static ProjectConfig Project => Get<ProjectConfig>(ConfigRuntimePath);

        /// <summary>
        /// 获取或创建配置：先查缓存，再查 AssetDatabase，最后创建。全局唯一入口。
        /// <para>Get or create a config: cache → AssetDatabase lookup → create. Single global entry point.</para>
        /// </summary>
        /// <typeparam name="T">配置类型<para>Config type</para></typeparam>
        /// <param name="path">创建时所在目录；为空则用 Resources/Configs<para>Create folder; empty means Resources/Configs</para></param>
        /// <param name="onCreated">仅新建时调用的初始化回调（如生成唯一盐）<para>Init callback invoked only when newly created</para></param>
        /// <param name="forceCreate">强制新建：跳过缓存与查找直接创建（用于"重建配置"菜单）<para>Force creation, skipping cache and lookup</para></param>
        /// <param name="focusExisting">资产已存在时选中并 Ping（仅创建菜单传 true；普通 Get 传 true 会抢焦点）<para>Select and ping an existing asset; only creation menus should pass true</para></param>
        public static T Get<T>(string path = null, Action<T> onCreated = null, bool forceCreate = false,
            bool focusExisting = false) where T : ScriptableObject, new()
        {
            // 强制创建时跳过缓存与 AssetDatabase 查找，直接走新建分支
            if (!forceCreate)
            {
                // cached != null 用 Unity 重载的 == 识别 fake-null：资产被重新导入后旧引用
                // 仍在列表里但 Unity 层已销毁，`is T` 会误判有效并返回坏对象；顺手清理失效条目
                // 从后往前找：与旧行为一致，优先返回最近一次缓存的实例
                if (Cache.TryGetValue(typeof(T), out var cachedList))
                {
                    for (int i = cachedList.Count - 1; i >= 0; i--)
                    {
                        ScriptableObject cached = cachedList[i];
                        if (!cached)
                        {
                            cachedList.RemoveAt(i);
                            continue;
                        }

                        if (cached is not T typed) continue;
                        if (focusExisting) Focus(typed);
                        return typed;
                    }

                    if (cachedList.Count == 0)
                        Cache.Remove(typeof(T));
                }

                if (EditorUtils.CheckAssets<T>(out string configPath))
                {
                    T loaded = EditorUtils.LoadSettingAtPath<T>(configPath);
                    if (loaded)
                    {
                        AddToCache(typeof(T), loaded);
                        if (focusExisting) Focus(loaded);
                        return loaded;
                    }
                }
            }

            if (!Creating.Add(typeof(T)))
                return null;

            try
            {
                string createPath = path ?? ConfigRuntimePath;
                var created = CreateAsset<T>(createPath, focusExisting);
                if (created)
                {
                    onCreated?.Invoke(created);
                    EditorUtility.SetDirty(created);
                    AssetDatabase.SaveAssets();
                    AddToCache(typeof(T), created); // 多份同类配置各自入缓存，不覆盖先前实例
                }
                else
                    D.Error($"[ConfigManager] 创建 {typeof(T).Name} 失败：路径 '{createPath}' 无效或目录只读。");

                return created;
            }
            finally
            {
                Creating.Remove(typeof(T));
            }
        }

        /// <summary>
        /// 将实例加入对应类型的缓存列表（去重，保留全部实例）
        /// <para>Add an instance to its type's cache list (deduplicated, preserving all instances).</para>
        /// </summary>
        private static void AddToCache(Type type, ScriptableObject asset)
        {
            if (!Cache.TryGetValue(type, out var list))
            {
                list = new List<ScriptableObject>();
                Cache[type] = list;
            }

            if (!list.Contains(asset))
                list.Add(asset);
        }

        /// <summary>
        /// 直接创建配置资产（不查缓存）。一般由 Get&lt;T&gt;() 内部调用。
        /// <para>Create a config asset without cache lookup.</para>
        /// </summary>
        private static T CreateAsset<T>(string folderPath, bool focus) where T : ScriptableObject
        {
            string baseName = typeof(T).Name;
            string configPath = System.IO.Path.Combine(folderPath, $"{baseName}.asset").Replace('\\', '/');
            string folder = System.IO.Path.GetDirectoryName(configPath);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            // 唯一路径同时检查 AssetDatabase 与磁盘：GenerateUniqueAssetPath 只看资产数据库，
            // 磁盘上已存在但尚未导入的同名文件不会被计入，必须再用 File.Exists 兜底（按平台大小写规则）
            configPath = GetUniqueAssetPath(configPath);

            T asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, configPath);
            AssetDatabase.SaveAssets();

            // CreateInstance 的引用会在该 .asset 随后被重新导入（reimport）时变成 fake-null，
            // 且新资产的 FindAssets 索引在导入完成前不可用——这正是"创建一次后马上创建别的
            // 没反应、切换窗口触发 Refresh 后又正常"的根因。主动同步导入 + 从路径取回稳定引用，
            // 避免把即将失效的引用写进缓存。
            AssetDatabase.ImportAsset(configPath);
            T stable = AssetDatabase.LoadAssetAtPath<T>(configPath);
            // 只读访问（如 ConfigManager.Project）也会走到这里，无条件 Focus 会抢走 Selection
            if (focus) Focus(stable);
            return stable;
        }

        /// <summary>
        /// 同时基于 AssetDatabase 与文件系统生成唯一资产路径：已导入资产或磁盘上未导入的同名文件都会触发自增
        /// <para>Generate a unique asset path considering both the AssetDatabase and files on disk,
        /// including not-yet-imported files and following the platform's case rules.</para>
        /// </summary>
        private static string GetUniqueAssetPath(string assetPath)
        {
            string directory = System.IO.Path.GetDirectoryName(assetPath);
            string prefix = string.IsNullOrEmpty(directory) ? string.Empty : directory.Replace('\\', '/') + "/";
            string fileName = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            string extension = System.IO.Path.GetExtension(assetPath);

            string candidate = assetPath;
            for (int index = 1; AssetExists(candidate) || ExistsOnDisk(candidate); index++)
                candidate = $"{prefix}{fileName} {index}{extension}";

            return candidate;
        }

        // AssetDatabase 视角：已导入/已登记的同名资产
        private static bool AssetExists(string assetPath)
        {
            return !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(assetPath));
        }

        // 文件系统视角：磁盘上已存在但可能尚未导入的文件；File.Exists 遵循当前平台的大小写规则
        private static bool ExistsOnDisk(string assetPath)
        {
            string projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            return File.Exists(System.IO.Path.Combine(projectRoot, assetPath));
        }

        // 选中并在 Project 窗口定位资产（创建菜单、已存在资产聚焦时用）
        private static void Focus(UnityEngine.Object asset)
        {
            if (asset == null) return;
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        #region Assets/Create 菜单

        [MenuItem("Assets/Create/EF/Project Config", priority = 200)]
        private static void CreateProjectConfig() => Get<ProjectConfig>(ConfigRuntimePath, focusExisting: true);

        [MenuItem("Assets/Create/EF/Path Config", priority = 211)]
        private static void CreatePathConfig() => Get<PathConfig>(ConfigEditPath, focusExisting: true);

        [MenuItem("Assets/Create/EF/Todo List Config", priority = 310)]
        // 强制新建：TodoList 允许多份，保留原 Instance(false) 的语义
        private static void CreateTodoListConfig() =>
            Get<TodoListConfig>(Utility.Path.GetCurrentFolderPath(), forceCreate: true);

        #endregion
    }
}