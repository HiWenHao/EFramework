/*
 * ================================================
 * Describe:      存档系统运行时日志出口：统一受 ArchiveConfig.enableLog 开关控制。
 * Author:        Alvin8412
 * CreationTime:  2026-11-21
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:13:58
 * ScriptVersion: 1.0
 * ===============================================
 */

using UnityEngine;

namespace EasyFramework.Archive
{
    /// <summary>
    /// 存档系统运行时日志出口。受 ArchiveConfig.enableLog 控制（错误始终输出）。
    /// <para>Runtime archive logging, controlled by ArchiveConfig.enableLog (errors always output).</para>
    /// </summary>
    internal static class ArchiveLog
    {
        // config 为 null（管理器尚未初始化）时兜底：允许输出
        // Fallback when config is null (manager not initialized): allow output
        private static bool Enabled(ArchiveConfig config) => config == null || config.enableLog;

        /// <summary>
        /// 信息日志（受 enableLog 控制）
        /// <para>Information log (controlled by enableLog)</para>
        /// </summary>
        /// <param name="msg">日志内容<para>Log message</para></param>
        /// <param name="config">存档配置，null 时允许输出<para>Archive config; null allows output</para></param>
        internal static void Log(string msg, ArchiveConfig config = null)
        {
            if (!Enabled(config)) return;
            try { D.Log(msg); } catch { Debug.Log(msg); }
        }

        /// <summary>
        /// 警告日志（受 enableLog 控制）
        /// <para>Warning log (controlled by enableLog)</para>
        /// </summary>
        /// <param name="msg">日志内容<para>Log message</para></param>
        /// <param name="config">存档配置，null 时允许输出<para>Archive config; null allows output</para></param>
        internal static void Warning(string msg, ArchiveConfig config = null)
        {
            if (!Enabled(config)) return;
            try { D.Warning(msg); } catch { Debug.LogWarning(msg); }
        }

        /// <summary>
        /// 错误日志（始终输出）
        /// <para>Error log (always emitted)</para>
        /// </summary>
        /// <param name="msg">日志内容<para>Log message</para></param>
        /// <param name="config">存档配置（本方法忽略此参数，错误始终输出）<para>Archive config (ignored; errors always output)</para></param>
        internal static void Error(string msg, ArchiveConfig config = null)
        {
            try { D.Error(msg); } catch { Debug.LogError(msg); }
        }
    }
}