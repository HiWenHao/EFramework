/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-05-29 15:01:50
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-05-29 15:01:50
 * ScriptVersion:   0.1
 * ================================================
 */

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 资源子包运行时信息
    /// <para>Runtime information for a sub-package</para>
    /// </summary>
    public class SubPackageInfo
    {
        /// <summary>
        /// 子包配置
        /// <para>Sub-package configuration</para>
        /// </summary>
        public SubPackageConfig Config;

        /// <summary>
        /// YooAsset 资源包实例
        /// <para>YooAsset resource package instance</para>
        /// </summary>
        public YooAsset.ResourcePackage Package;

        /// <summary>
        /// 是否已完成更新检查
        /// <para>Whether the update check has been completed</para>
        /// </summary>
        public bool Checked;

        /// <summary>
        /// 是否需要更新
        /// <para>Whether an update is needed</para>
        /// </summary>
        public bool NeedUpdate;

        /// <summary>
        /// 远端最新版本号
        /// <para>The latest remote version string</para>
        /// </summary>
        public string RemoteVersion;

        /// <summary>
        /// 本地已缓存版本号
        /// <para>The locally cached version string</para>
        /// </summary>
        public string LocalVersion;

        /// <summary>
        /// 按 tag 部分下载已完成的 tag 组合键集合（键 = 排序后 join 的 tags）。
        /// 部分下载成功不能提交整个包版本，否则其它 tag 会被误判为无需更新；
        /// 用此集合记录每个 tag 组合的完成状态，版本变化时清空。
        /// <para>Completed tag-combination keys for partial downloads. A partial download must not
        /// commit the whole package version, otherwise other tags would be treated as up-to-date.</para>
        /// </summary>
        public System.Collections.Generic.HashSet<string> CompletedTagSets =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>
        /// CompletedTagSets 当前对应的远端版本号。只有该版本真正变化时才清空 tag 记录，
        /// 避免纯分区下载（不提交整包版本）的包在每次检查时反复清空。
        /// <para>The remote version that CompletedTagSets belongs to. Tag records are cleared only
        /// when this version actually changes.</para>
        /// </summary>
        public string CompletedTagVersion;
    }
}