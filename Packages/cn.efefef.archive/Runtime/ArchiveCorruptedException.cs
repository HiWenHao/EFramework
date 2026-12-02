/*
 * ================================================
 * Describe:      存档损坏异常。当 HMAC-SHA256 校验不匹配或文件格式错误时抛出。
 *                若启用了自动备份，可尝试从 .bak 回退恢复。
 * Author:        Alvin5100
 * CreationTime:  2026-06-24 22:25:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-06-25 01:00:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;

namespace EasyFramework.Archive
{
    /// <summary>
    /// 存档损坏异常，当 HMAC-SHA256 校验失败或文件格式错误时抛出；启用备份时可从 .bak 回退
    /// <para>Thrown on HMAC-SHA256 or format failure; .bak recovery is available when backups are enabled.</para>
    /// </summary>
    public class ArchiveCorruptedException : Exception
    {
        /// <summary>损坏文件的路径<para>Path of the corrupted file</para></summary>
        public string FilePath { get; }

        /// <summary>
        /// 创建存档损坏异常<para>Create an archive corruption exception</para>
        /// </summary>
        /// <param name="filePath">损坏文件路径<para>Corrupted file path</para></param>
        /// <param name="message">错误描述<para>Error description</para></param>
        public ArchiveCorruptedException(string filePath, string message)
            : base($"[ArchiveCorrupted] {filePath}: {message}")
        {
            FilePath = filePath;
        }

        /// <summary>
        /// 创建存档损坏异常（带内部异常）<para>Create an archive corruption exception (with inner exception)</para>
        /// </summary>
        /// <param name="filePath">损坏文件路径<para>Corrupted file path</para></param>
        /// <param name="message">错误描述<para>Error description</para></param>
        /// <param name="inner">内部异常<para>Inner exception</para></param>
        public ArchiveCorruptedException(string filePath, string message, Exception inner)
            : base($"[ArchiveCorrupted] {filePath}: {message}", inner)
        {
            FilePath = filePath;
        }
    }
}
