/*
 * ================================================
 * Describe:        多语言 value 表：按语言拆分的 CSV，供翻译填写、再由 Luban 导表进包
 * Author:          Alvin5100
 * CreationTime:    2026-10-14 15:12:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-10-19 19:10:00
 * ScriptVersion:   0.2
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EasyFramework.Edit;

namespace EasyFramework.Localization.Edit
{
    // value 表 CSV 的单行（key/des/group/kind/note 五列由清单同步而来，只有 value 供人手填）
    internal sealed class LocalizationValueRow
    {
        #region Fields

        // Key 名（与清单一致，导出后不可改；改名会让运行时引用失效）
        internal string key = string.Empty;

        // 用途说明（给人看，方便翻译判断语境）
        internal string des = string.Empty;

        // 分组（便于翻译按模块批量处理）
        internal string group = string.Empty;

        // Key 类型：Static / Dynamic（Dynamic 表示需复数规则，翻译必须确认）
        internal string kind = string.Empty;

        // 备注（语气要求、术语约定等）
        internal string note = string.Empty;

        // 译文（唯一需要人工填写的列）
        internal string value = string.Empty;

        #endregion

        #region Properties

        // 是否已翻译（空串视为未翻译，导出报告据此统计进度）
        internal bool IsTranslated => !string.IsNullOrEmpty(value);

        #endregion
    }

    // 单语言的 value 表（对应一个 L10n_{lang}.csv；由 Key 清单单向导出：清单是唯一真相，
    // value 表只是它的翻译投影。重复导出不会丢译文——已存在的 value 会被原样带回）
    internal sealed class LocalizationValueTable
    {
        #region Fields

        // 行尾统一 CRLF，兼容 Excel 另存为与 Luban 读取
        private const string NEWLINE = "\r\n";

        // 旧目录回退提示去重（按语言，每个编译域只提示一次，避免每次导出刷屏）
        private static readonly HashSet<string> LegacyWarned = new HashSet<string>(StringComparer.Ordinal);

        // key 列名
        internal const string ColKey = "key";

        // 说明列名
        internal const string ColDes = "des";

        // 分组列名
        internal const string ColGroup = "group";

        // 种类列名
        internal const string ColKind = "kind";

        // 备注列名
        internal const string ColNote = "note";

        // 译文列名（唯一人工填写列）
        internal const string ColValue = "value";

        // 表头列顺序。改这里等于改表结构，需同步告知翻译与 Luban 侧
        internal static readonly string[] Header =
        {
            ColKey, ColDes, ColGroup, ColKind, ColNote, ColValue,
        };

        // Luban 单元薄标记：CSV 首行 A 列必须是它，否则报「不包含有效的单元薄」
        internal const string SheetMarker = "##";

        // Luban 列类型标记行首格
        internal const string TypeMarker = "##type";

        // 数据行首列的占位值。Luban 把首列当标记列忽略，若数据行从 A 列直接写起，
        // 整行会静默左移一列（key 会拿到 des 的内容）且不报任何错——实测确认
        internal const string DataRowPlaceholder = "";

        // 所有列的 Luban 类型，当前均为 string
        internal static readonly string[] ColumnTypes =
        {
            "string", "string", "string", "string", "string", "string",
        };

        // 是否写 UTF-8 BOM（true：Excel / WPS 双击打开不乱码；已实测 Luban 内置 csv 加载器能正确识别 BOM，故保持开启）
        internal const bool UseUtf8Bom = true;

        // 语言代码（如 zh）
        internal string language = string.Empty;

        // 表内所有行（顺序与清单一致）
        internal List<LocalizationValueRow> rows = new List<LocalizationValueRow>();

        // 本表绝对路径
        internal string path = string.Empty;

        // Load 时实际读到译文的文件（旧目录兼容时可能不是 path；两个位置都没有表时为 null）
        internal string sourcePath;

        #endregion

        #region Properties

        // 完整的表头行：##,key,des,group,kind,note,value
        internal static string MarkerHeaderLine
            => SheetMarker + "," + string.Join(",", Header);

        // 完整的类型行：##type,string,string,...
        internal static string TypeLine
            => TypeMarker + "," + string.Join(",", ColumnTypes);

        // 已翻译行数
        internal int TranslatedCount
        {
            get
            {
                int n = 0;
                foreach (var row in rows)
                {
                    if (row.IsTranslated) n++;
                }

                return n;
            }
        }

        #endregion

        #region Methods

        // 解析 CSV 文本为行 → 单元格（按 RFC 4180：双引号包裹、引号内逗号与换行、连续两个引号表示一个引号。
        // 必须逐字符扫描而非按行拆分——des/note 里出现换行是常态，Excel 粘贴多行单元格常见）
        private static List<List<string>> ParseCsv(string text)
        {
            var result = new List<List<string>>();
            if (string.IsNullOrEmpty(text)) return result;

            var cells = new List<string>();
            var sb = new StringBuilder();
            bool inQuote = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (inQuote)
                {
                    if (c != '"')
                    {
                        sb.Append(c);
                    }
                    else if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        // 转义的双引号
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuote = false;
                    }

                    continue;
                }

                switch (c)
                {
                    case '"':
                        inQuote = true;
                        break;

                    case ',':
                        cells.Add(sb.ToString());
                        sb.Length = 0;
                        break;

                    case '\r':
                        // 交给 \n 统一处理，避免 CRLF 被拆成两行
                        break;

                    case '\n':
                        cells.Add(sb.ToString());
                        sb.Length = 0;
                        PushRow(result, cells);
                        break;

                    default:
                        sb.Append(c);
                        break;
                }
            }

            // 收尾：文件末尾无换行时补出最后一行
            if (sb.Length > 0 || cells.Count > 0)
            {
                cells.Add(sb.ToString());
                PushRow(result, cells);
            }

            return result;
        }

        // 收下一行；整行为空则丢弃（Excel 保存后常留尾部空行，若不丢弃会产出一条空 key 污染表。
        // 必须先拷贝再清空入参：直接把 cells 塞进 result 会让所有行引用同一个 List，导致读回来每行都是全表内容）
        private static void PushRow(List<List<string>> result, List<string> cells)
        {
            foreach (var cell in cells)
            {
                if (string.IsNullOrEmpty(cell))
                    continue;

                // 拷贝一份，避免与复用的 cells 产生别名
                result.Add(new List<string>(cells));
                cells.Clear();
                return;
            }

            cells.Clear();
        }

        // 取指定下标的单元格，越界返回空串
        private static string Cell(List<string> cells, int index)
            => index >= 0 && index < cells.Count ? cells[index] ?? string.Empty : string.Empty;

        // 在表头中查找列名
        private static int IndexOf(List<string> header, string name)
        {
            for (int i = 0; i < header.Count; i++)
            {
                if (string.Equals(header[i]?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }

        // 单个字段转义（含逗号 / 引号 / 换行时用双引号包裹，内部引号翻倍）
        private static string Escape(string field)
        {
            if (string.IsNullOrEmpty(field)) return string.Empty;

            bool needQuote = field.IndexOf(',') >= 0
                             || field.IndexOf('"') >= 0
                             || field.IndexOf('\n') >= 0
                             || field.IndexOf('\r') >= 0;

            if (!needQuote) return field;

            return "\"" + field.Replace("\"", "\"\"") + "\"";
        }

        // 判断一行是否为 Luban 单元薄标记行（首格为 ##；该行同时兼作表头行：第 0 格是标记，第 1 格起才是列名）
        internal static bool IsMarkerRow(List<string> cells)
        {
            if (cells == null || cells.Count == 0) return false;
            var first = cells[0]?.Trim();
            return !string.IsNullOrEmpty(first)
                   && first.StartsWith(SheetMarker, StringComparison.Ordinal);
        }

        // 判断一行是否为 Luban 列类型标记行（首格为 ##type）
        internal static bool IsTypeMarkerRow(List<string> cells)
        {
            if (cells == null || cells.Count == 0) return false;
            return string.Equals(cells[0]?.Trim(), TypeMarker, StringComparison.OrdinalIgnoreCase);
        }

        // 从磁盘读取 value 表（文件不存在时返回空表而不是 null，便于直接进入导出流程）
        // ok=false 表示表存在但读不出来（标记行缺失 / 缺列 / 解码失败 / IO 异常）：此时表内容不可信，
        // 调用方必须放弃写盘，否则会用空表把已填译文整体覆盖掉
        internal static LocalizationValueTable Load(string language, out bool ok)
        {
            ok = true;
            var table = new LocalizationValueTable
            {
                language = language,
                path = LocalizationData.GetValuesPath(language),
            };

            // 外壳迁移兼容：新目录还没有该语言表、旧目录（平铺在 Datas 根下）有时，从旧位置读回译文。
            // 只读不搬动旧文件；随后导出会把译文写进新目录，避免改目录后把已填译文当成空表重建
            var legacyPath = LocalizationData.GetLegacyValuesPath(language);
            var readPath = File.Exists(table.path) ? table.path
                : File.Exists(legacyPath) ? legacyPath : null;

            // 记下译文来源：导出计划要靠它判断「确认期间文件是否被外部改过」
            table.sourcePath = readPath;

            // 文件不存在属正常的首次导出，不是失败
            if (readPath == null) return table;

            if (readPath != table.path && LegacyWarned.Add(language))
            {
                D.Warning(LC.Format("Localization.ValueTableLegacyFolderFound", readPath));
            }

            try
            {
                // 编码自愈：严格 UTF-8 优先，非法序列回退 GBK（Excel 在中文系统另存 CSV 的默认编码）；
                // 检测到非 UTF-8 时重写为 UTF-8 BOM，让 Excel / 本面板 / Luban 三方后续读取保持一致
                var raw = File.ReadAllBytes(readPath);
                var (text, healed) = DecodeWithHealing(raw, readPath);
                if (text == null)
                {
                    ok = false;
                    return table;
                }

                if (healed)
                {
                    // 回写始终落到新目录，不改动旧文件；目录可能尚未创建，先补齐
                    var dir = Path.GetDirectoryName(table.path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    // 原地覆写自身（读的就是新目录里的表）前先留一份 .bak：自愈是整份重写，
                    // 编码判断万一有误，原文还能从备份找回。从旧目录读来的表本来就不动原文件，无需备份。
                    // 备份不成就不碰文件：ok=false 只会让该语言的导出中止（其它语言照常规划），译文与原始字节都保持原样
                    if (readPath == table.path)
                    {
                        try
                        {
                            FileToolkit.BackupFile(table.path);
                        }
                        catch (Exception e)
                        {
                            D.Error(LC.Format("Localization.ValueTableBackupFailed", table.path, e.Message));
                            ok = false;
                            return table;
                        }
                    }

                    FileToolkit.WriteAllTextAtomic(table.path, text, new UTF8Encoding(UseUtf8Bom), keepTempOnFailure: false);
                    D.Warning(LC.Format("Localization.ValueTableEncodingRepaired", table.path));
                }

                var rows = ParseCsv(text);

                // 本表格式固定为 Luban 兼容格式：
                // 第 1 行 = `##,key,des,...`（标记行本身兼作表头），第 2 行 = `##type,string,...`，第 3 行起是数据。
                // 少任何一行都说明文件被手工改坏或不是本工具产物。
                if (rows.Count < 2
                    || !IsMarkerRow(rows[0])
                    || !IsTypeMarkerRow(rows[1]))
                {
                    D.Error(LC.Format("Localization.ValueTableMalformed", readPath));
                    ok = false;
                    return table;
                }

                // 表头行与数据行都在第 0 格带了标记/占位（## 与占位值），下标天然对齐，无需额外偏移
                var header = rows[0];

                int iKey = IndexOf(header, ColKey);
                int iValue = IndexOf(header, ColValue);

                if (iKey < 0 || iValue < 0)
                {
                    D.Error(LC.Format("Localization.ValueTableMissingColumn", ColKey, ColValue, readPath));
                    ok = false;
                    return table;
                }

                int iDes = IndexOf(header, ColDes);
                int iGroup = IndexOf(header, ColGroup);
                int iKind = IndexOf(header, ColKind);
                int iNote = IndexOf(header, ColNote);

                for (int r = 2; r < rows.Count; r++)
                {
                    var cells = rows[r];
                    var key = Cell(cells, iKey);

                    // 整行为空视为空行（Excel 末尾常见），跳过而不是产出一条空 key
                    if (string.IsNullOrEmpty(key)) continue;

                    table.rows.Add(new LocalizationValueRow
                    {
                        key = key,
                        des = Cell(cells, iDes),
                        group = Cell(cells, iGroup),
                        kind = Cell(cells, iKind),
                        note = Cell(cells, iNote),
                        value = Cell(cells, iValue),
                    });
                }
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Localization.ValueTableReadFailed", readPath, e.Message));
                ok = false;
            }

            return table;
        }

        // 磁盘指纹（长度 + 最后写入时间）：文件不存在时返回 null
        // 导出计划用它判断「确认期间文件是否被外部改过」——计划是快照，盲目覆写会静默丢掉这期间填的译文
        internal static string ReadDiskStamp(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

            try
            {
                var info = new FileInfo(path);
                return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
            }
            catch (Exception)
            {
                return null;
            }
        }

        // 编码自愈解码：BOM 嗅探 → 严格 UTF-8 → GBK 回退。
        // <para>Excel 在中文系统「另存 CSV」会降级为 ANSI/GBK 且不带 BOM，程序按 UTF-8 读它
        // 会静默产出 U+FFFD 乱码并固化到导出产物——因此解码必须用严格模式
        // （非法序列抛异常而非静默替换），回退 GBK 成功时由调用方就地重写为 UTF-8 BOM。</para>
        // <returns>解码文本；两种编码都失败时返回 null（已输出错误日志）。healed = 文件非 UTF-8、已被修复</returns>
        private static (string text, bool healed) DecodeWithHealing(byte[] raw, string path)
        {
            // BOM 嗅探：UTF-8 BOM
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            {
                var utf8Text = new UTF8Encoding(false, true).GetString(raw, 3, raw.Length - 3);
                WarnIfPolluted(utf8Text, path);
                return (utf8Text, false);
            }

            // BOM 嗅探：UTF-16 LE（Excel「Unicode 文本」格式，罕见但可识别）
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
            {
                var utf16 = Encoding.Unicode;
                var body = new byte[raw.Length - 2];
                Array.Copy(raw, 2, body, 0, body.Length);

                var utf16Text = utf16.GetString(body);

                // BOM 只是线索：字节必须能被原样编码回去，才算真的是 UTF-16 LE
                if (!IsByteIdentical(utf16.GetBytes(utf16Text), body))
                {
                    D.Error(LC.Format("Localization.ValueTableEncodingUnknown", path));
                    return (null, false);
                }

                WarnIfPolluted(utf16Text, path);
                return (utf16Text, true);
            }

            // 无 BOM：严格 UTF-8 优先（throwOnInvalidBytes=true，非法序列抛异常而非静默替换）
            try
            {
                var utf8Text = new UTF8Encoding(false, true).GetString(raw);
                WarnIfPolluted(utf8Text, path);
                return (utf8Text, false);
            }
            catch (DecoderFallbackException)
            {
                // 不是合法 UTF-8：回退 GBK
            }

            try
            {
                // 936 = GBK（GB2312 超集）；仅编辑器运行，Unity 编辑器的 Mono 自带 I18N.CJK 可解析
                var gbk = Encoding.GetEncoding(936);
                var gbkText = gbk.GetString(raw);

                // 往返校验：GBK 几乎不拒绝任何字节序列，乱码文件也会「解码成功」并被整份重写成 UTF-8。
                // 重新编码后必须与原始字节完全一致，否则它根本不是 GBK（别的 ANSI 代码页 / 已损坏），
                // 此时只报错不改文件——自愈只允许在能证明原编码的前提下发生
                if (!IsByteIdentical(gbk.GetBytes(gbkText), raw))
                {
                    D.Error(LC.Format("Localization.ValueTableEncodingUnknown", path));
                    return (null, false);
                }

                WarnIfPolluted(gbkText, path);
                return (gbkText, true);
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Localization.ValueTableGbkUnavailable", path, e.Message));
                return (null, false);
            }
        }

        // 逐字节比较（不用 Span / 序列相等，兼容旧版 Mono）
        private static bool IsByteIdentical(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }

            return true;
        }

        // 污染检测：合法 UTF-8 但含 U+FFFD = 曾被错误解码后固化，中文内容已不可恢复
        private static void WarnIfPolluted(string text, string path)
        {
            if (text.Contains('\uFFFD'))
                D.Error(LC.Format("Localization.ValueTableCorrupted", path));
        }

        // 覆写磁盘 CSV（自动创建目录，UTF-8 + 可选 BOM；直接产出 Luban 可吃的格式：
        // 标记行 + 类型行 + 数据行首列占位。使用者填完 value 后可直接交给面板导表，不需要任何手工预处理）
        internal bool Save()
        {
            if (string.IsNullOrEmpty(path)) return false;

            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var sb = new StringBuilder();

                // 第1 行：## + 表头     第 2 行：##type + 列类型
                sb.Append(MarkerHeaderLine).Append(NEWLINE);
                sb.Append(TypeLine).Append(NEWLINE);

                // 数据行：首列写占位值，其余按表头顺序
                foreach (var row in rows)
                {
                    sb
                        .Append(DataRowPlaceholder).Append(',')
                        .Append(Escape(row.key)).Append(',')
                        .Append(Escape(row.des)).Append(',')
                        .Append(Escape(row.group)).Append(',')
                        .Append(Escape(row.kind)).Append(',')
                        .Append(Escape(row.note)).Append(',')
                        .Append(Escape(row.value))
                        .Append(NEWLINE);
                }

                FileToolkit.WriteAllTextAtomic(path, sb.ToString(), new UTF8Encoding(UseUtf8Bom), keepTempOnFailure: false);
                return true;
            }
            catch (Exception e)
            {
                D.Error(LC.Format("Localization.ValueTableWriteFailed", path, e.Message));
                return false;
            }
        }

        // 建立 key → value 索引，用于导出时把旧译文带回新表（重复 key 取首次出现：Luban 遇重复主键会报错，故导出时会去重）
        internal Dictionary<string, string> BuildValueMap()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.key)) continue;
                if (map.ContainsKey(row.key)) continue;
                map[row.key] = row.value ?? string.Empty;
            }

            return map;
        }

        #endregion
    }

    // 一次导出的结果报告（给面板与 CI 用：新增 / 保留 / 剔除各多少条，以及被剔除的孤儿 key）
    internal sealed class LocalizationExportReport
    {
        #region Fields

        // 语言代码
        internal string language = string.Empty;

        // 目标文件绝对路径
        internal string path = string.Empty;

        // 写入是否成功
        internal bool success;

        // 清单新增到表里的行数（此前没有译文）
        internal int addedCount;

        // 沿用已有译文的行数
        internal int keptCount;

        // 因清单中已删除而被剔除的孤儿 key
        internal List<string> removedKeys = new List<string>();

        // 清单内名字为空或重名而跳过的 key（附原因）
        internal List<string> skippedKeys = new List<string>();

        // 本表总行数
        internal int totalCount;

        // 本表已翻译行数
        internal int translatedCount;

        // Plan 阶段算好、尚未写盘的表（Commit 时原样写入，保证「确认时看到的」与「实际写入的」一致）
        internal LocalizationValueTable pending;

        // Plan 时读到译文的那个文件（旧目录兼容时可能不是 path）
        internal string sourcePath;

        // Plan 时的磁盘指纹：译文来源与目标文件各一份，Commit 前比对，确认期间被外部改过就不写盘
        internal string sourceStamp;
        internal string targetStamp;

        // Commit 因磁盘被外部改动而中止（一个字节都没写）
        internal bool diskChanged;

        #endregion

        #region Methods

        // 写盘：把 Plan 阶段算好的表原样落盘；pending 为 null 表示计划阶段就失败（清单为空 / 旧表读不出来），不写盘
        internal bool Commit()
        {
            if (pending == null)
            {
                success = false;
                return false;
            }

            // 计划是快照：确认期间翻译可能在 Excel 里又存了一次，直接覆写会静默丢掉这些改动
            if (!string.Equals(sourceStamp, LocalizationValueTable.ReadDiskStamp(sourcePath), StringComparison.Ordinal)
                || !string.Equals(targetStamp, LocalizationValueTable.ReadDiskStamp(path), StringComparison.Ordinal))
            {
                diskChanged = true;
                success = false;
                D.Error(LC.Format("Localization.ExportBlockedDiskChanged", language, path));
                return false;
            }

            totalCount = pending.rows.Count;
            translatedCount = pending.TranslatedCount;
            success = pending.Save();

            if (removedKeys.Count > 0)
                D.Warning(LC.Format("Localization.ValueTableRemovedKeys", language, removedKeys.Count, string.Join(", ", removedKeys)));

            foreach (var skip in skippedKeys)
                D.Warning(LC.Format("Localization.ValueTableSkipped", language, skip));

            return success;
        }

        #endregion

        #region Properties

        // 一行摘要，供弹窗与 Console 输出
        // 双语：跟随 LC 当前显示语言（属性每次求值 → 语言切换后立即生效）
        internal string Summary =>
            $"[{language}] {(success ? "OK" : "FAIL")}  " +
            LC.Format("Localization.ExportSummaryCounts", addedCount, keptCount, removedKeys.Count, skippedKeys.Count) +
            LC.Format("Localization.ExportSummaryTotal", totalCount, translatedCount) +
            (translatedCount < totalCount
                ? LC.Format("Localization.ExportSummaryUntranslated", totalCount - translatedCount)
                : string.Empty);

        #endregion
    }

    // value 表导出器：以 Key 清单为唯一真相，单向投影出各语言 value 表
    // 三条硬规则：① 已填译文绝不覆盖——重复导出只是补新 key、改 meta 列；
    // ② 清单里没有的 key 从表中剔除（清单是唯一真相），但会在报告里点名，不静默吞掉；
    // ③ 清单内重名 / 空名 key 直接跳过并报告，避免把脏数据写进 Luban 表
    internal static class LocalizationValueExporter
    {
        #region Methods

        // kind 列只写合法枚举名：越界枚举值（手改 JSON 写入的数字）按 Static 落表并点名，
        // 不让 ToString() 的脏值写进 CSV 再随 Luban 导进包。
        // 正常路径下不可达——清单入口都会先 EnsureDefaults() 归一化，这里是纵深防御
        private static string KindToCsv(LocalizationKeyKind kind, string key)
        {
            if (Enum.IsDefined(typeof(LocalizationKeyKind), kind)) return kind.ToString();

            D.Warning(LC.Format("Localization.KeyKindInvalid", key, (int)kind));
            return LocalizationKeyKind.Static.ToString();
        }

        // 规划一个语言的 value 表：读旧表取已有译文、按清单重建，**不写盘**
        // 调用方先看 removedKeys（清单里已删除的 key 会被剔除 = 破坏性写盘），确认后再 Commit
        internal static LocalizationExportReport Plan(LocalizationKeyFile keys, string language)
        {
            var report = new LocalizationExportReport
            {
                language = language,
                path = LocalizationData.GetValuesPath(language),
            };

            if (keys?.keys == null)
            {
                D.Error(LC.Combine("Localization.KeyManifestEmptyCannotExport"));
                return report;
            }

            // 先读旧表拿到已有译文，再按清单顺序重建
            var old = LocalizationValueTable.Load(language, out bool oldLoaded);
            if (!oldLoaded)
            {
                // 旧表读不出来时绝不能写盘：空表 + 全量重建 = 把已填译文整体清空
                D.Error(LC.Format("Localization.ExportBlockedLoadFailed", language, report.path));
                report.success = false;
                return report;
            }

            var oldValues = old.BuildValueMap();

            // 记下计划所依据的磁盘状态：Commit 前要确认这段时间没人动过表
            report.sourcePath = old.sourcePath;
            report.sourceStamp = LocalizationValueTable.ReadDiskStamp(old.sourcePath);
            report.targetStamp = LocalizationValueTable.ReadDiskStamp(report.path);

            var fresh = new List<LocalizationValueRow>();
            var written = new HashSet<string>(StringComparer.Ordinal);

            foreach (var entry in keys.keys)
            {
                var name = entry.name ?? string.Empty;

                if (string.IsNullOrEmpty(name))
                {
                    report.skippedKeys.Add($"(空名) {entry.des}");
                    continue;
                }

                if (!entry.IsValidName())
                {
                    report.skippedKeys.Add($"{name} → {LC.Combine("NameIllegalChars")}");
                    continue;
                }

                // 重名会让 Luban 主键冲突，保留首条并报告
                if (!written.Add(name))
                {
                    report.skippedKeys.Add($"{name} → {LC.Combine("Localization.RowRepetition")}");
                    continue;
                }

                bool existed = oldValues.TryGetValue(name, out var value);
                if (!existed)
                {
                    value = string.Empty;
                    report.addedCount++;
                }
                else
                {
                    report.keptCount++;
                }

                fresh.Add(new LocalizationValueRow
                {
                    key = name,
                    des = entry.des ?? string.Empty,
                    group = entry.group ?? string.Empty,
                    kind = KindToCsv(entry.kind, name),
                    note = entry.note ?? string.Empty,
                    value = value ?? string.Empty,
                });
            }

            // 清单已删除的 key：点名剔除
            foreach (var key in oldValues.Keys)
            {
                if (!written.Contains(key)) report.removedKeys.Add(key);
            }

            fresh.Sort((a, b) => string.Compare(a.key, b.key, StringComparison.Ordinal));

            var output = new LocalizationValueTable
            {
                language = language,
                path = report.path,
                rows = fresh,
            };

            // 只把表挂到计划上，写盘留给 Commit（剔除已删除 key 属破坏性写盘，调用方必须先让人确认）
            report.pending = output;

            return report;
        }

        // 批量规划所有语言（不写盘）
        internal static List<LocalizationExportReport> PlanAll(LocalizationKeyFile keys,
            List<string> languages)
        {
            var reports = new List<LocalizationExportReport>();
            if (languages == null || languages.Count == 0) return reports;

            foreach (var language in languages)
            {
                if (string.IsNullOrEmpty(language)) continue;
                reports.Add(Plan(keys, language));
            }

            return reports;
        }

        #endregion
    }
}