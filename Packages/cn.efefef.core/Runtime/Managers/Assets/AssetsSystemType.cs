/*
 * ================================================
 * Describe:      资源管理器类型
 * Author:        Alvin8412
 * CreationTime:  2026-05-01 21:11:34
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:48:21
 * ScriptVersion: 0.1
 * ===============================================
 */

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 资源管理器类型
    /// <para>Asset system type</para>
    /// </summary>
    public enum AssetsSystemType
    {
        /// <summary>
        /// 默认资源管理器 - Resources
        /// <para>Default Explorer - Resources</para>
        /// </summary>
        Default,

        /// <summary>
        /// Yoo资源管理器
        /// <para>Plugin: YooAsset </para>
        /// </summary>
        YooAsset,

        /// <summary>
        /// 自定义加载管理器
        /// <para>Custom loading manager</para>
        /// </summary>
        Other,
    }
}