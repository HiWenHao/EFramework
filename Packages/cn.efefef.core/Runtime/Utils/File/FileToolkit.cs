/*
 * ================================================
 * Describe:      统一文件原子写入工具：临时文件 + 替换，避免写盘中断/断电截断目标文件；
 *                并提供统一的文件/目录备份入口，避免各处各写一份 .bak 逻辑。
 *                合并此前分散在 localization / preference / archive / core.Editor 的 5 份重复实现。
 * Author:        Alvin5100
 * CreationTime:  2026-12-02 10:42:28
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 10:45:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.IO;
using System.Text;

namespace EasyFramework
{
    /// <summary>
    /// 文件工具箱
    /// <para>File toolkit</para>
    /// </summary>
    public static class FileToolkit
    {
        #region Public Methods

        /// <summary>
        /// 原子写入文本：序列化到唯一临时文件后替换目标（UTF-8 无 BOM 默认落盘）。
        /// <para>Writes text atomically via a uniquely-named temp file followed by a replace.</para>
        /// </summary>
        /// <param name="path">目标绝对路径<para>Target absolute path</para></param>
        /// <param name="content">文本内容<para>Text content</para></param>
        /// <param name="encoding">文本编码；null 时使用 UTF-8 无 BOM<para>Text encoding; null means UTF-8 without BOM</para></param>
        /// <param name="keepTempOnFailure">失败时是否保留临时文件供恢复；编辑器应传 false，存档应传 true
        /// <para>Whether to keep the temp file on failure for recovery</para></param>
        public static void WriteAllTextAtomic(string path, string content, Encoding encoding = null,
            bool keepTempOnFailure = true)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Path cannot be empty.", nameof(path));

            string tempPath = BuildTempPath(path);
            try
            {
                WriteTempFile(tempPath, stream =>
                {
                    // leaveOpen:true：让 StreamWriter 不关闭底层 stream，Flush(true) 仍由外层执行
                    using var writer = new StreamWriter(stream, encoding ?? new UTF8Encoding(false), 1024, true);
                    writer.Write(content);
                    writer.Flush();
                });
                ReplaceTempFile(tempPath, path);
            }
            catch
            {
                CleanupTemp(tempPath, keepTempOnFailure);
                throw;
            }
        }

        /// <summary>
        /// 原子写入字节：序列化到唯一临时文件后替换目标（二进制/加密存档用）。
        /// <para>Writes bytes atomically via a uniquely-named temp file followed by a replace.</para>
        /// </summary>
        /// <param name="path">目标绝对路径<para>Target absolute path</para></param>
        /// <param name="data">字节内容<para>Byte content</para></param>
        /// <param name="keepTempOnFailure">失败时是否保留临时文件供恢复<para>Keep temp file on failure</para></param>
        public static void WriteAllBytesAtomic(string path, byte[] data, bool keepTempOnFailure = true)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Path cannot be empty.", nameof(path));
            // C01-031：data 为 null 时 stream.Write(data, 0, 0) 不抛，但会产出 0 字节空文件并原子替换目标 —— 静默损坏
            if (data == null) throw new ArgumentNullException(nameof(data), "Data cannot be null.");

            string tempPath = BuildTempPath(path);
            try
            {
                WriteTempFile(tempPath, stream => stream.Write(data, 0, data.Length));
                ReplaceTempFile(tempPath, path);
            }
            catch
            {
                CleanupTemp(tempPath, keepTempOnFailure);
                throw;
            }
        }

        /// <summary>
        /// 原子替换：把已写好的临时文件替换到目标。目标不存在时直接落位；存在时用 File.Replace，
        /// 不支持的平台回退覆盖式 Copy（任一时刻目标都存在），绝不先删后移。
        /// <para>Atomically replaces the target with a prepared temp file, with a safe Copy fallback.</para>
        /// </summary>
        /// <param name="tempPath">已写好的临时文件路径<para>Prepared temp file path</para></param>
        /// <param name="destPath">目标绝对路径<para>Target absolute path</para></param>
        public static void ReplaceTempFile(string tempPath, string destPath)
        {
            if (!File.Exists(destPath))
            {
                File.Move(tempPath, destPath);
                return;
            }

            try
            {
                // File.Replace 保留文件身份（NTFS 级原子），失败且不抛 PlatformNotSupported 时让异常上抛
                File.Replace(tempPath, destPath, null);
            }
            catch (PlatformNotSupportedException)
            {
                // 部分平台不支持 File.Replace：覆盖式 Copy 保证任一时刻目标文件都存在。
                // 不能用「先 Delete 再 Move」——Move 失败（磁盘满/占用）时原文件已永久丢失。
                File.Copy(tempPath, destPath, true);
                File.Delete(tempPath);
            }
            // 不吞 IOException：写失败时由调用方的 catch 按策略处理临时文件，绝不删除可能完好的原文件
        }

        #endregion

        #region Backup

        /// <summary>
        /// 备份已存在的文件：默认写到 <c>path + ".bak"</c>（覆盖旧备份）。
        /// 源文件不存在时返回 null（视为无需备份）；备份失败抛异常，由调用方决定中止还是继续。
        /// <para>Backs up an existing file, defaulting to <c>path + ".bak"</c> (overwriting the old backup).
        /// Returns null when the source does not exist; throws on failure so the caller decides whether to abort.</para>
        /// </summary>
        /// <param name="path">源文件绝对路径<para>Source file absolute path</para></param>
        /// <param name="backupPath">备份路径；null 时用 <c>path + ".bak"</c><para>Backup path; null means <c>path + ".bak"</c></para></param>
        /// <returns>备份文件路径；源文件不存在时为 null<para>The backup path, or null when the source does not exist.</para></returns>
        public static string BackupFile(string path, string backupPath = null)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Path cannot be empty.", nameof(path));
            if (!File.Exists(path)) return null;

            string target = string.IsNullOrEmpty(backupPath) ? path + ".bak" : backupPath;
            string dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            File.Copy(path, target, true);
            return target;
        }

        /// <summary>
        /// 备份整个目录：把 <paramref name="dir"/> 整体移动到 <paramref name="destDir"/>，
        /// 并在原路径重建同名空目录。源目录不存在时返回 null；备份失败抛异常。
        /// <para>Backs up a whole directory by moving it to <paramref name="destDir"/> and recreating an empty
        /// directory at the original path. Returns null when the source does not exist; throws on failure.</para>
        /// </summary>
        /// <param name="dir">源目录绝对路径<para>Source directory absolute path</para></param>
        /// <param name="destDir">备份目录绝对路径（必须尚不存在）<para>Backup directory absolute path (must not exist yet)</para></param>
        /// <returns>备份目录路径；源目录不存在时为 null<para>The backup directory path, or null when the source does not exist.</para></returns>
        public static string BackupDirectory(string dir, string destDir)
        {
            if (string.IsNullOrEmpty(dir)) throw new ArgumentException("Directory cannot be empty.", nameof(dir));
            if (string.IsNullOrEmpty(destDir))
                throw new ArgumentException("Backup directory cannot be empty.", nameof(destDir));
            if (!Directory.Exists(dir)) return null;

            string parent = Path.GetDirectoryName(destDir);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);

            Directory.Move(dir, destDir);
            // 原路径重建空目录：调用方（生成/写入流程）仍会把产物写回同一位置
            Directory.CreateDirectory(dir);
            return destDir;
        }

        #endregion

        #region Internal Helpers

        /// <summary>
        /// 生成唯一临时文件路径（供"异步写临时文件 + 事后 ReplaceTempFile"分离流程使用）。
        /// <para>Creates a unique temp file path for async-write-then-replace flows.</para>
        /// </summary>
        /// <param name="path">目标绝对路径<para>Target absolute path</para></param>
        /// <returns>唯一临时文件路径<para>Unique temp file path</para></returns>
        public static string CreateTempPath(string path) =>
            path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        // 唯一临时名：GUID 后缀避免并发写同一目标时争用固定 .tmp 名
        // Unique temp name: a GUID suffix avoids contention on a fixed .tmp name when writing the same target concurrently
        private static string BuildTempPath(string path) => CreateTempPath(path);

        // 用 WriteThrough + Flush(true) 落盘：绕过系统缓存，确保断电/强退时数据已写入物理介质。
        // write 委托在 stream 仍打开时执行，写完立即 Flush(true) 强制刷到磁盘。
        // The write delegate runs while the stream is still open, followed by Flush(true) to force data to disk
        private static void WriteTempFile(string tempPath, Action<FileStream> write)
        {
            using var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 4096, options: FileOptions.WriteThrough);
            write(stream);
            stream.Flush(true);
        }

        // 失败清理：编辑器场景删除临时文件避免污染目录；存档场景保留供人工恢复
        // Failure cleanup: editor scenarios delete the temp file to avoid clutter; save scenarios keep it for manual recovery
        private static void CleanupTemp(string tempPath, bool keepTempOnFailure)
        {
            if (keepTempOnFailure) return;
            DeleteTempIfExists(tempPath);
        }

        /// <summary>
        /// 删除残留临时文件（供"异步写临时文件 + 事后 ReplaceTempFile"分离流程在失败时清理）。
        /// 唯一临时名在失败后会残留且不会被下次写覆盖，调用方应在 catch 中显式清理。
        /// <para>Deletes a leftover temp file (for async-write-then-replace flows on failure).</para>
        /// </summary>
        /// <param name="tempPath">临时文件路径<para>Temp file path</para></param>
        public static void DeleteTempIfExists(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // 清理失败不影响原始异常的上抛
            }
        }

        #endregion
    }
}