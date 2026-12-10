/*
 * ================================================
 * Describe:        This script is used to change the script encoding format. Adapted from, thanks to the original author.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-05-22 14:47:02
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-10 10:26:59
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using System.IO;
using System.Text;

namespace EasyFramework.Edit.MenuToolkit
{
    /// <summary>
    /// 脚本工具
    /// <para>Script utilities: batch-convert selected .cs files to UTF-8, and refresh the modify-info header block.</para>
    /// </summary>
    internal static class ScriptToolkit
    {
        // 编码写回用的静态实例，避免每次文件处理都重复分配。
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Encoding Utf8Bom = new UTF8Encoding(true);
        private static readonly Encoding Utf32Be = new UTF32Encoding(true, true);
        private static readonly Encoding Utf32Le = new UTF32Encoding(false, true);

        // 头部扫描上限与预期字段数，替代原代码中的魔法数。
        private const int HeaderScanLimit = 15;
        private const int ExpectedHeaderFields = 3;

        /// <summary>
        /// Change the script encoding format to UTF-8将选中脚本转换为 UTF-8
        /// </summary>
        [MenuItem("Assets/EF/Script/Format to UTF-8", false, 100)]
        private static void ChangeScriptEncoding()
        {
            string assetPath = EditorUtils.GetSelectFilePath();
            if (!TryResolveScriptPath(assetPath, out string absPath)) return;

            try
            {
                Encoding src = DetectEncoding(absPath, out bool hasBom);

                // 已是 UTF-8（无 BOM）则跳过，避免无谓改写（改动 mtime / 干扰其它逻辑）。
                // Already UTF-8 without BOM: skip to avoid touching mtime for no reason.
                if (src is UTF8Encoding && !hasBom)
                {
                    D.Log(LC.Format("Stw_AlreadyUtf8", assetPath));
                    return;
                }

                // 防御性剔除解码后可能残留的 BOM 字符，确保写回的是纯 UTF-8（无 BOM）内容
                string contents = StripLeadingBom(File.ReadAllText(absPath, src));
                File.WriteAllText(absPath, contents, Utf8NoBom);
                D.Log(LC.Format("Stw_ConvertedUtf8", assetPath));
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Stw_ConvertEncodingFailed", assetPath, e.Message));
            }

            AssetDatabase.Refresh();
        }

        /// <summary>
        /// Update the script modify information.更新选中脚本的修改信息
        /// </summary>
        [MenuItem("Assets/EF/Script/Update Modify", false, 101)]
        private static void UpdateScriptModify()
        {
            // 先只读不写：算出真正会被改写的文件清单，用户确认后再统一备份 + 写盘
            var pending = new List<(string assetPath, string absPath, string[] contents, Encoding writeEnc)>();

            foreach (string assetPath in EditorUtils.GetSelectFilesPath())
            {
                if (!TryResolveScriptPath(assetPath, out string absPath)) continue;

                try
                {
                    Encoding src = DetectEncoding(absPath, out bool hasBom);

                    // 无 BOM 的 GBK/ANSI 文件会被 UTF-8 解码器替换成 U+FFFD，原地覆写后原字节永久丢失。
                    // 解码不可逆时直接跳过，绝不写盘。
                    if (!IsLosslessDecode(absPath, src))
                    {
                        D.Warning(LC.Format("Stw_SkippedLossyDecode", assetPath));
                        continue;
                    }

                    string[] contents = File.ReadAllLines(absPath, src);
                    if (contents.Length > 0) contents[0] = StripLeadingBom(contents[0]);

                    if (contents.Length < 10) continue;

                    // 署名来自逐用户本地文件，不读 ProjectConfig：那是团队资产，写个人名字会互相覆盖
                    string authorName = LocalUserSettings.Author;

                    string modifyTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    string scriptVersion = ConfigManager.Project?.ScriptVersion ?? "0.1";

                    int replaced = 0;
                    for (int i = 0; i < contents.Length; i++)
                    {
                        string line = contents[i];
                        if (line.Contains("* ModifyAuthor:"))
                        {
                            contents[i] = $" * ModifyAuthor:    {authorName}";
                            replaced++;
                        }
                        else if (line.Contains("* ModifyTime:"))
                        {
                            contents[i] = $" * ModifyTime:      {modifyTime}";
                            replaced++;
                        }
                        else if (line.Contains("* ScriptVersion:"))
                        {
                            contents[i] = $" * ScriptVersion:   {scriptVersion}";
                            replaced++;
                        }

                        if (replaced == ExpectedHeaderFields || i >= HeaderScanLimit)
                            break;
                    }

                    if (replaced == 0) continue;

                    Encoding writeEnc = src is UTF8Encoding ? (hasBom ? Utf8Bom : Utf8NoBom) : src;
                    pending.Add((assetPath, absPath, contents, writeEnc));
                }
                catch (Exception e)
                {
                    D.Error(LC.Format("Stw_UpdateModifyFailed", assetPath, e.Message));
                }
            }

            if (pending.Count == 0)
            {
                D.Warning(LC.Combine("Stw_UpdateModifyNone"));
                return;
            }

            // 批量改写源码不可撤销：必须先让用户确认
            if (!EditorUtility.DisplayDialog(
                    LC.Combine("Stw_UpdateModifyTitle"),
                    LC.Format("Stw_UpdateModifyConfirm", pending.Count, BuildPreview(pending)),
                    LC.Combine("Core.Continue"),
                    LC.Combine("Cancel")))
                return;

            string tmpPath = "";
            foreach (var item in pending)
            {
                try
                {
                    tmpPath = FileToolkit.BackupFile(item.absPath);
                    File.WriteAllLines(item.absPath, item.contents, item.writeEnc);
                }
                catch (Exception e)
                {
                    D.Error(LC.Format("Stw_UpdateModifyFailed", item.assetPath, e.Message));
                }
                finally
                {
                    if (!string.IsNullOrEmpty(tmpPath))
                        FileToolkit.DeleteTempIfExists(tmpPath);
                }
            }

            AssetDatabase.Refresh();
        }

        /// <summary>
        /// 解码 → 重编码字节是否完全等价。不可等价说明解码有损（如无 BOM 的 GBK 被按 UTF-8 解码），
        /// 此时任何写盘都会永久丢失原字节。
        /// <para>True when decode→re-encode reproduces the original bytes; false means decoding is lossy
        /// (e.g. a BOM-less GBK file decoded as UTF-8) and writing back would destroy the original bytes.</para>
        /// </summary>
        private static bool IsLosslessDecode(string filePath, Encoding src)
        {
            byte[] bytes = File.ReadAllBytes(filePath);

            string text;
            try
            {
                text = src.GetString(bytes);
            }
            catch (Exception)
            {
                return false;
            }

            byte[] round = src.GetBytes(text);
            if (round.Length != bytes.Length) return false;
            for (int i = 0; i < round.Length; i++)
            {
                if (round[i] != bytes[i]) return false;
            }

            return true;
        }

        /// <summary>
        /// 确认弹窗里的文件清单：最多列 10 条，超出部分只给数量。
        /// </summary>
        private static string BuildPreview(
            List<(string assetPath, string absPath, string[] contents, Encoding writeEnc)> pending)
        {
            const int maxLines = 10;
            var sb = new StringBuilder();
            for (int i = 0; i < pending.Count && i < maxLines; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(pending[i].assetPath);
            }

            if (pending.Count > maxLines) sb.Append("\n...");
            return sb.ToString();
        }

        /// <summary>
        /// 将资源相对路径解析为绝对路径并做合法性校验
        /// <para>Resolve an asset-relative path to an absolute path and validate it</para>
        /// </summary>
        /// <returns>校验通过返回 true，并将绝对路径写入 <paramref name="absPath"/><para>True if valid; <paramref name="absPath"/> receives the resolved path.</para></returns>
        private static bool TryResolveScriptPath(string assetPath, out string absPath)
        {
            absPath = null;
            if (string.IsNullOrEmpty(assetPath)) return false;

            if (!string.Equals(Path.GetExtension(assetPath), ".cs", StringComparison.OrdinalIgnoreCase))
            {
                D.Warning(LC.Combine("Stw_FileEqualsCsharp"));
                return false;
            }

            string root = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            absPath = Path.Combine(root, assetPath);
            if (!File.Exists(absPath))
            {
                D.Warning(LC.Format("Stw_FileNotFound", assetPath));
                return false;
            }

            return true;
        }

        /// <summary>
        /// 检测文件编码（优先 BOM，否则默认 UTF-8），并回传是否存在 BOM。
        /// <para>Detect file encoding — BOM first, fallback to UTF-8 — and report whether a BOM is present.</para>
        /// </summary>
        private static Encoding DetectEncoding(string filePath, out bool hasBom)
        {
            hasBom = false;
            byte[] bom = new byte[4];
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
            int read = fs.Read(bom, 0, 4);
            switch (read)
            {
                case >= 3 when bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF:
                    hasBom = true;
                    // 返回带 BOM 的 UTF-8 编码，与 hasBom 语义一致；避免把 BOM 文件误判为无 BOM 后在写回时叠加 BOM
                    return Utf8Bom; // UTF-8 BOM
                // 4 字节 BOM 必须先于 2 字节判断：UTF-32 LE(FF FE 00 00) 与 UTF-16 LE(FF FE) 前缀相同，
                // 若先匹配 UTF-16 LE 会把 UTF-32 文件按错误编码解码，格式化后损坏源码
                case >= 4 when bom[0] == 0x00 && bom[1] == 0x00 && bom[2] == 0xFE && bom[3] == 0xFF:
                    return Utf32Be; // UTF-32 BE
                case >= 4 when bom[0] == 0xFF && bom[1] == 0xFE && bom[2] == 0x00 && bom[3] == 0x00:
                    return Utf32Le; // UTF-32 LE
                case >= 2 when bom[0] == 0xFF && bom[1] == 0xFE:
                    return Encoding.Unicode; // UTF-16 LE
                case >= 2 when bom[0] == 0xFE && bom[1] == 0xFF:
                    return Encoding.BigEndianUnicode; // UTF-16 BE
            }

            return Utf8NoBom;
        }

        /// <summary>
        /// 剔除解码后仍残留在首字符的 BOM（U+FEFF），避免写回时重复写入 BOM
        /// <para>Remove a leading BOM (U+FEFF) left in decoded text so writing it back cannot duplicate the BOM.</para>
        /// </summary>
        private static string StripLeadingBom(string text)
        {
            return !string.IsNullOrEmpty(text) && text[0] == '\uFEFF' ? text[1..] : text;
        }
    }
}
