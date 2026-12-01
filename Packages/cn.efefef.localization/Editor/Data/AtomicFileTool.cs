/*
 * ================================================
 * Describe:      编辑器数据文件的原子写入工具：避免写盘中断/强制退出截断文件。
 * Author:        Alvin5100
 * CreationTime:  2026-12-01
 * ScriptVersion: 1.0
 * ===============================================
 */

using System;
using System.IO;
using System.Text;

namespace EasyFramework.Localization.Edit
{
    /// <summary>
    /// 编辑器数据文件的原子写入工具。
    /// <para>Atomic file write helper for editor data files (prevents truncation on interrupted writes).</para>
    /// </summary>
    internal static class AtomicFileTool
    {
        /// <summary>
        /// 原子写入文本：先写临时文件再替换目标文件。
        /// <para>Writes text atomically via a temp file followed by a replace.</para>
        /// </summary>
        /// <param name="path">目标绝对路径<para>Target absolute path</para></param>
        /// <param name="content">文本内容<para>Text content</para></param>
        /// <param name="encoding">编码<para>Text encoding</para></param>
        internal static void WriteAllText(string path, string content, Encoding encoding)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, encoding);

            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }

            try
            {
                File.Replace(tmp, path, null);
            }
            catch (PlatformNotSupportedException)
            {
                // 部分平台不支持 File.Replace：用覆盖式 Copy 回退。
                // 不能用「先 Delete 再 Move」——若 Move 失败（磁盘满/占用），原文件已丢失。
                // File.Copy(overwrite:true) 保证任一时刻目标文件都存在。
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            // 不 catch IOException：磁盘满/权限不足时保留 tmp 供人工恢复，
            // 并让异常上抛由调用方记录，绝不删除可能仍完好的原文件。
        }
    }
}