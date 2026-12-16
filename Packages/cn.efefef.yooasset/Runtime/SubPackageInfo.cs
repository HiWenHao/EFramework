/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-05-29 15:01:50
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 11:50:00
 * ScriptVersion:   0.2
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
        /// 仅存内存、重启即丢：重启后首次按需下载会重跑校验，已下载文件由 YooAsset 缓存命中，无额外资源文件下载；
        /// 但版本请求仍会发一次（appendTimeTicks: true 绕过 CDN 缓存），版本未变时清单走本地装载。
        /// <para>Completed tag-combination keys for partial downloads. A partial download must not
        /// commit the whole package version, otherwise other tags would be treated as up-to-date.
        /// Memory-only, lost on restart: the first on-demand download after a restart re-runs the check and
        /// already-downloaded files hit the YooAsset cache, so no extra asset files are downloaded; the version
        /// request is still sent (appendTimeTicks: true bypasses the CDN cache), and the manifest loads locally
        /// when the version is unchanged.</para>
        /// </summary>
        public System.Collections.Generic.HashSet<string> CompletedTagSets =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>
        /// CompletedTagSets 当前对应的远端版本号。只有该版本真正变化时才清空 tag 记录，
        /// 避免纯分区下载（不提交整包版本）的包在每次检查时反复清空。
        /// 同 CompletedTagSets：仅存内存，不做持久化。
        /// <para>The remote version that CompletedTagSets belongs to. Tag records are cleared only
        /// when this version actually changes. Like CompletedTagSets, memory-only and not persisted.</para>
        /// </summary>
        public string CompletedTagVersion;
    }
}