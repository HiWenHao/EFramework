/*
 * ================================================
 * Describe:        UI 视窗运行时绑定数据持有者。编辑器期由 UiBindingEditor 收集组件引用并序列化到 BindDatas；
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-02-13 16:32:16
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.6
 * ===============================================
 */

using System;
using System.Collections.Generic;
using UnityEngine;

namespace EasyFramework.Ui
{
    /// <summary>
    /// UI 视窗运行时绑定数据持有者（存在于运行时，非 editor-only）。
    /// <para>运行时仅暴露 BindDatas + Resolve 解析能力；代码生成配置用 #if UNITY_EDITOR 包裹，不进运行时包。</para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("UI/UiBinding", 100)]
    public sealed class UiBinding : MonoBehaviour
    {
        /// <summary>
        /// 绑定数据（运行时）
        /// <para>Binding data (runtime)</para>
        /// </summary>
        [Serializable]
        public class BindData
        {
            /// <summary>
            /// 是否禁用该绑定（运行时同样生效：被禁用的条目 Resolve 返回 null）
            /// <para>Whether this binding is disabled (honored at runtime as well: Resolve returns null for disabled entries)</para>
            /// </summary>
            [HeaderPro("禁用", "Disabled")] [SerializeField]
            public bool Disabled;

            /// <summary>
            /// 组件全称
            /// <para>Full component name</para>
            /// </summary>
            [HeaderPro("组件全称", "Real Name")] [SerializeField]
            public string RealName;

            /// <summary>
            /// 脚本名 - Resolve 的查找 key
            /// <para>Script name - the lookup key used by Resolve</para>
            /// </summary>
            [HeaderPro("脚本名", "Script Name")] [SerializeField]
            public string ScriptName;

            /// <summary>
            /// 组件
            /// <para>The component</para>
            /// </summary>
            [HeaderPro("组件", "Component")] [SerializeField]
            public Component BindCom;
        }

        /// <summary>
        /// 待绑定列表
        /// <para>The list of bindings</para>
        /// </summary>
        [HeaderPro("绑定", "Binding", HeaderProType.Title)]
        [HeaderPro("待绑定列表", "Bind Data List")]
        [SerializeField]
        public List<BindData> BindDatas = new List<BindData>();

        /// <summary>
        /// 是否为子面板（只能由 UiManager.AddChild 创建，禁止 OpenView 独立打开）
        /// <para>Whether this is a child view (created only via UiManager.AddChild; independent OpenView is forbidden).</para>
        /// </summary>
        [HeaderPro("子面板", "Child View", HeaderProType.Title)]
        [HeaderPro("作为子面板", "Is Child")]
        [SerializeField]
        public bool IsChild;

        /// <summary>
        /// 关闭后是否进缓存倒计时：勾选 = 关闭后回缓存，倒计时结束再销毁；未勾选 = 关闭后立即销毁。
        /// <para>Whether the view is cached with a destroy countdown after closing. Enabled: the view goes
        /// back to the cache and is destroyed when the countdown ends. Disabled: destroyed immediately.</para>
        /// </summary>
        [HeaderPro("生命周期", "Lifecycle", HeaderProType.Title)]
        [HeaderPro("缓存倒计时销毁", "Cache With Destroy Countdown")]
        [SerializeField]
        public bool AutoDestroy = true;

        /// <summary>
        /// 缓存销毁倒计时（秒）：仅在 AutoDestroy 勾选时生效
        /// <para>Cache destroy countdown in seconds; effective only when AutoDestroy is enabled.</para>
        /// </summary>
        [HeaderPro("缓存销毁倒计时（秒）", "Cache Destroy Countdown (s)")] [SerializeField] [Min(0f)]
        public float AutoDestroyCountdown = 10.0f;

        /// <summary>
        /// 页面类型
        /// <para>View type</para>
        /// </summary>
        [HeaderPro("视图", "View", HeaderProType.Title)]
        [HeaderPro("页面类型", "View Type")]
        [SerializeField]
        public UIViewType ViewType = UIViewType.Page;

        /// <summary>
        /// 页面关闭时反播打开动画
        /// <para>Whether to play the open animation in reverse on close</para>
        /// </summary>
        [HeaderPro("关闭反播动画", "Close Reverse Animation")] [SerializeField]
        public bool CloseViewReverseAnimation;

        /// <summary>
        /// 页面打开时的动画类型
        /// <para>Animation type when the view opens</para>
        /// </summary>
        [HeaderPro("打开动画类型", "Open Animation Type")] [SerializeField]
        public UiViewAnimationType ViewAnimationType = UiViewAnimationType.Scale;

#if UNITY_EDITOR
        /// <summary>
        /// 命名空间
        /// <para>Namespace</para>
        /// </summary>
        [HeaderPro("代码生成", "Code Generation", HeaderProType.Title)]
        [HeaderPro("命名空间", "Namespace")]
        [SerializeField]
        public string Namespace;

        /// <summary>
        /// 脚本说明
        /// <para>Script description</para>
        /// </summary>
        [HeaderPro("脚本说明", "Description")] [SerializeField]
        public string Describe = "Please modify the description.";

        /// <summary>
        /// 预制件路径
        /// <para>Prefab path</para>
        /// </summary>
        [HeaderPro("预制件路径", "Prefab Path")] [SerializeField]
        public string PrefabPath;

        /// <summary>
        /// 脚本路径
        /// <para>Script path</para>
        /// </summary>
        [HeaderPro("脚本路径", "Script Path")] [SerializeField]
        public string ScriptPath;

        /// <summary>
        /// 是否创建预制件
        /// <para>Whether to create a prefab</para>
        /// </summary>
        [HeaderPro("创建预制件", "Create Prefab")] [SerializeField]
        public bool CreatePrefab;

        /// <summary>
        /// 绑定列表是否收起（编辑器 UI 状态，不序列化）
        /// <para>Whether the binding list is collapsed (editor UI state, not serialized)</para>
        /// </summary>
        [NonSerialized] public bool PackUpBindList = true;

        /// <summary>
        /// 通过类型排序（编辑器 UI 状态，不序列化）
        /// <para>Whether to sort by type (editor UI state, not serialized)</para>
        /// </summary>
        [NonSerialized] public bool SortByType = true;

        /// <summary>
        /// 通过名字长度排序（编辑器 UI 状态，不序列化）
        /// <para>Whether to sort by name length (editor UI state, not serialized)</para>
        /// </summary>
        [NonSerialized] public bool SortByNameLength = true;
#endif

        #region Resolve - 运行时按 ScriptName 取已绑定组件

        /// <summary>
        /// 按 ScriptName 从 BindDatas 取出已序列化的精确组件引用；失败时记录错误并返回 null。
        /// <para>· key 用 ScriptName，不用 RealName → 运行时改名 GameObject 不影响绑定。</para>
        /// </summary>
        /// <param name="scriptName">绑定的脚本字段名（如 "Img_Head"）<para>The bound script field name (e.g. "Img_Head")</para></param>
        public T Resolve<T>(string scriptName) where T : Component
        {
            TryResolve<T>(scriptName, out T component);
            return component;
        }

        /// <summary>
        /// 按 ScriptName 解析绑定组件；失败时返回 false 并记录错误，不抛异常。
        /// <para>Resolves the bound component by ScriptName; returns false and logs an error on failure, never throws.</para>
        /// </summary>
        /// <param name="scriptName">绑定的脚本字段名 <para>The bound script field name</para></param>
        /// <param name="component">解析到的组件，失败为 null <para>The resolved component, null on failure</para></param>
        public bool TryResolve<T>(string scriptName, out T component) where T : Component
        {
            component = null;

            if (string.IsNullOrEmpty(scriptName))
            {
                D.Error(
                    $"[ UiManager ] [ UiBinding ] On UI panel [{gameObject.name}] Resolve was called with an empty ScriptName " +
                    $"(expected component type [{typeof(T).Name}]).");
                return false;
            }

            var bindData = FindBindData(scriptName);
            if (bindData == null)
            {
                D.Error(
                    $"[ UiManager ] [ UiBinding ] On UI panel [{gameObject.name}] no binding entry was found with ScriptName " +
                    $"[{scriptName}] (expected component type [{typeof(T).Name}]). " +
                    "Check that the binding was collected/saved in the editor and the name is spelled correctly.");
                return false;
            }

            if (bindData.Disabled)
            {
                D.Error(
                    $"[ UiManager ] [ UiBinding ] On UI panel [{gameObject.name}] the binding entry for ScriptName [{scriptName}] " +
                    "is disabled in the editor. Re-enable it or remove the caller.");
                return false;
            }

            if (bindData.BindCom == null)
            {
                D.Error(
                    $"[ UiManager ] [ UiBinding ] On UI panel [{gameObject.name}] the binding entry for ScriptName [{scriptName}] " +
                    "has a null component reference. The serialized component was lost; please re-collect and save " +
                    "the binding in the editor.");
                return false;
            }

            var typed = bindData.BindCom as T;
            if (typed == null)
            {
                D.Error(
                    $"[ UiManager ] [ UiBinding ] On UI panel [{gameObject.name}] the binding for ScriptName [{scriptName}] is of " +
                    $"type [{bindData.BindCom.GetType().Name}], which cannot be cast to the expected type " +
                    $"[{typeof(T).Name}].");
                return false;
            }

            component = typed;
            return true;
        }

        //  线性查找，避免 List.Find 的闭包 + 委托分配；ScriptName 重复时报错（Resolve 只会取第一条）
        private BindData FindBindData(string scriptName)
        {
            BindData found = null;
            int matchCount = 0;
            int count = BindDatas != null ? BindDatas.Count : 0;
            for (int i = 0; i < count; i++)
            {
                BindData data = BindDatas[i];
                if (data == null || !string.Equals(data.ScriptName, scriptName, StringComparison.Ordinal))
                    continue;

                matchCount++;
                if (found == null)
                    found = data;
            }

            if (matchCount > 1)
                D.Error(
                    $"[ UiManager ] [ UiBinding ] On UI panel [{gameObject.name}] ScriptName [{scriptName}] appears {matchCount} times; " +
                    "only the first entry is used. Please re-collect and save the binding in the editor.");

            return found;
        }

        #endregion
    }
}