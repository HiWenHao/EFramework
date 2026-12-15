/*
 * ================================================
 * Describe:      序列化配置面板基类：封装 SerializedObject 生命周期、滚动位置与统一的改动应用。
 * Author:        Alvin8412
 * CreationTime:  2026-11-16 16:10:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:11:00
 * ScriptVersion: 1.0
 * ===============================================
 */

using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// 序列化配置面板基类：由 SerializedObject 持有 ScriptableObject 配置资产的面板共用。
    /// <para>Base class for config panels backed by a SerializedObject over a ScriptableObject asset;
    /// centralizes the serialized object lifecycle, scroll position and unified change application.</para>
    /// </summary>
    /// <typeparam name="T">配置资产类型（ScriptableObject）<para>The config asset type (ScriptableObject).</para></typeparam>
    public abstract class EFSerializedConfigPanelBase<T> : EFConfigPanelBase where T : ScriptableObject
    {
        #region Fields

        /// <summary>配置资产的序列化对象（LoadWindowData 中创建）<para>The serialized config asset, created in LoadWindowData.</para></summary>
        protected SerializedObject SerializedConfig;

        /// <summary>面板滚动位置<para>The panel scroll position.</para></summary>
        protected Vector2 ScrollPosition;

        #endregion

        #region Methods

        /// <summary>
        /// 用指定配置资产初始化序列化对象（子类 LoadWindowData 中调用）
        /// <para>Initialize the serialized object with the given config asset (call from LoadWindowData).</para>
        /// </summary>
        /// <param name="target">配置资产<para>The config asset.</para></param>
        protected void BindConfig(T target)
        {
            // 先建新实例再释放旧的：target 为 null 时 new SerializedObject 会抛异常，
            // 若先 Dispose，字段会留下已释放的对象，后续 FlushConfig / OnDestroy 再访问即报错
            var next = new SerializedObject(target);
            next.Update();
            // 面板每次切换都会重建 SerializedObject，旧实例不释放会泄漏原生内存
            SerializedConfig?.Dispose();
            SerializedConfig = next;
        }

        /// <summary>
        /// 解绑当前配置资产：配置缺失时调用，避免面板继续编辑上一份资产
        /// <para>Unbind the current config asset; call when the asset is missing so the panel stops editing the previous one.</para>
        /// </summary>
        protected void UnbindConfig()
        {
            SerializedConfig?.Dispose();
            SerializedConfig = null;
        }

        /// <summary>
        /// 查找配置字段（SerializedConfig 未绑定时返回 null）
        /// <para>Find a config property; returns null when SerializedConfig is not bound.</para>
        /// </summary>
        /// <param name="propertyPath">字段路径<para>Property path.</para></param>
        /// <returns>序列化字段或 null<para>The property or null.</para></returns>
        protected SerializedProperty FindConfigProperty(string propertyPath)
        {
            return SerializedConfig?.FindProperty(propertyPath);
        }

        /// <summary>
        /// 若本帧有改动则应用 SerializedConfig 并把资产标记为脏（不落盘、不触发资产刷新）
        /// <para>Apply SerializedConfig and mark the asset dirty when changed this frame (no save, no asset refresh).</para>
        /// </summary>
        /// <param name="changed">ChangeCheckScope.changed<para>The ChangeCheckScope.changed flag.</para></param>
        /// <param name="withoutUndo">是否无撤销记录<para>Whether to apply without an undo entry.</para></param>
        protected void ApplyConfigIfChanged(bool changed, bool withoutUndo = false)
        {
            if (!changed)
                return;
            // 二选一：WithoutUndo 版本已经清空待应用队列，再跟一次普通版本必然空转
            if (withoutUndo)
                SerializedConfig?.ApplyModifiedPropertiesWithoutUndo();
            else
                SerializedConfig?.ApplyModifiedProperties();
            MarkConfigDirty();
        }

        /// <summary>
        /// 应用挂起的序列化改动并标记资产为脏（供 GUI 回调里直接改属性时使用，避免在 OnGUI 内触发全工程刷新）
        /// <para>Apply pending serialized changes and mark the asset dirty (for code that sets properties inside a GUI callback).</para>
        /// </summary>
        protected void ApplyAndMarkDirty()
        {
            SerializedConfig?.ApplyModifiedProperties();
            MarkConfigDirty();
        }

        /// <summary>
        /// 保存配置（OnDestroy 中调用，避免未落盘的改动丢失）
        /// <para>Save the config; call from OnDestroy to flush pending changes.</para>
        /// </summary>
        protected void FlushConfig()
        {
            SerializedConfig?.ApplyModifiedProperties();
            MarkConfigDirty();
            // 只落盘：关闭/切换面板时不需要（也不应该）再触发一次全工程资产扫描
            AssetDatabase.SaveAssets();
        }

        private void MarkConfigDirty()
        {
            if (SerializedConfig != null && SerializedConfig.targetObject != null)
                EditorUtility.SetDirty(SerializedConfig.targetObject);
        }

        #endregion
    }
}
