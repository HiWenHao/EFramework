/*
 * ================================================
 * Describe:        语言表统一解析层：按内容分发到注册的格式解析器（json / Luban bytes / 自定义格式）
 * Author:          Alvin5100
 * CreationTime:    2026-10-30 14:30:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 12:35:00
 * ScriptVersion:   0.1
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace EasyFramework.Localization
{
    /// <summary>
    /// 语言表解析器接口：一种实现对应一种导表数据格式
    /// <para>Contract for one table-data format (json / Luban bytes / custom).</para>
    /// </summary>
    public interface IL10nTableParser
    {
        #region Methods

        /// <summary>
        /// 尝试解析；数据不属于本格式（或布局损坏）时返回 false 交给下一个解析器，由门面统一兜底报错
        /// <para>Attempts to parse; returns false when the data does not match this format.</para>
        /// </summary>
        /// <param name="data">表文件原始字节<para>Raw bytes of the table file.</para></param>
        /// <param name="sourceName">来源名（用于错误定位）<para>Source name for error reports.</para></param>
        /// <param name="table">解析结果：key → 译文<para>Parsed table: key → translation.</para></param>
        /// <returns>是否由本解析器成功解析<para>Whether this parser accepted the data.</para></returns>
        bool TryParse(byte[] data, string sourceName, out Dictionary<string, string> table);

        #endregion
    }

    /// <summary>
    /// 语言表解析门面：按注册顺序逐个尝试，首个成功者生效；外部可注册自定义格式
    /// <para>Parser facade trying registered parsers in order; register custom formats via <see cref="Register"/>.</para>
    /// </summary>
    public static class L10nTableParser
    {
        #region Fields

        // 解析器链（顺序即优先级）：json 在前（文本嗅探成本低），Luban bytes 在后
        // Parser chain (order = priority): json first (cheap text sniffing), Luban bytes second
        private static readonly List<IL10nTableParser> Parsers = new()
        {
            new L10nJsonTableParser(),
            new LubanBytesL10nTableParser(),
        };

        #endregion

        #region Methods

        /// <summary>
        /// 注册自定义格式解析器（插到队首，优先于内置格式尝试）
        /// <para>Registers a custom parser at the head of the chain.</para>
        /// </summary>
        /// <param name="parser">自定义解析器<para>The custom parser.</para></param>
        public static void Register(IL10nTableParser parser)
        {
            if (parser == null) return;
            Parsers.Insert(0, parser);
        }

        /// <summary>
        /// 解析入口：传入表文件原始字节（TextAsset.bytes / File.ReadAllBytes 均可），自动分发到匹配的解析器
        /// <para>Parses raw table bytes and dispatches to the matching parser.</para>
        /// </summary>
        /// <param name="data">表文件原始字节<para>Raw bytes of the table file.</para></param>
        /// <param name="sourceName">来源名（用于错误定位）<para>Source name for error reports.</para></param>
        /// <returns>key → 译文表；数据为空或格式不可识别时返回空表（调用方按空表语义处理）<para>The parsed table, or an empty one on failure.</para></returns>
        public static Dictionary<string, string> Parse(byte[] data, string sourceName)
        {
            var empty = new Dictionary<string, string>(StringComparer.Ordinal);
            if (data == null || data.Length == 0) return empty;

            foreach (var parser in Parsers)
            {
                Dictionary<string, string> table = null;
                bool accepted;
                try
                {
                    accepted = parser.TryParse(data, sourceName, out table);
                }
                catch (Exception e)
                {
                    // U12-06：自定义解析器不受「内部吞异常」约束，异常不能让整条装载管线冒泡到调用方；
                    // 与内置解析器语义一致，记日志后交给下一个解析器
                    D.Error($"[ Localization ] 解析器 {parser.GetType().Name} 处理 {sourceName} 时抛异常：{e.Message}");
                    continue;
                }

                if (!accepted) continue;
                return table ?? empty;
            }

            // 所有解析器都不认：真故障，明确报错（此前 bytes 走 JSON 通道静默失败，这里补上可见性）
            D.Error($"[ Localization ] 无法识别的语言表格式：{sourceName}");
            return empty;
        }

        #endregion
    }

    /// <summary>
    /// JSON 解析器：对象数组 [{key,value},...]，兼容 UTF-8 BOM
    /// <para>Parser for the JSON object-array export.</para>
    /// </summary>
    public sealed class L10nJsonTableParser : IL10nTableParser
    {
        #region Methods

        bool IL10nTableParser.TryParse(byte[] data, string sourceName, out Dictionary<string, string> table)
        {
            table = null;

            string text;
            try
            {
                text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
            }
            catch
            {
                return false;
            }

            // 嗅探：JSON 必须以 { 或 [ 开头，二进制乱码直接交给下一个解析器
            var trimmed = text.TrimStart();
            if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '[')) return false;

            try
            {
                var rows = JsonConvert.DeserializeObject<List<L10nJsonRow>>(trimmed);
                if (rows == null) return false;

                var result = new Dictionary<string, string>(StringComparer.Ordinal);
                int duplicateCount = 0;
                foreach (var row in rows)
                {
                    if (string.IsNullOrEmpty(row?.key)) continue;
                    // U12-11：重复 key 原本静默「后写胜」，配置里写错两次不会被发现。
                    // 行为保持不变（仍后写胜），但汇总告警一次，避免逐条刷屏
                    if (result.ContainsKey(row.key)) duplicateCount++;
                    result[row.key] = row.value ?? string.Empty;
                }
                if (duplicateCount > 0)
                    Debug.LogWarning($"[L10n] {sourceName} 存在 {duplicateCount} 个重复 key（后写覆盖先写），请检查配置表。");

                table = result;
                return true;
            }
            catch
            {
                // JSON 损坏或非本结构：交下一个解析器，全部失败时门面报错
                return false;
            }
        }

        #endregion

        // JSON 单行结构（与导出产物字段名一一对应，不可改）
        // JSON row structure (field names match the export output one-to-one, must not change)
        // U12-12：只经泛型实参 + 反射被访问。EF.Localization 当前是 HybridCLR 热更程序集
        // （HybridCLRSettings.asset 的 hotUpdateAssemblyDefinitions）；按现有产物证据（HotUpdateDlls 里有该 DLL 且含本类型符号、
        // AssembliesPostIl2CppStrip 里没有），热更 DLL 不经 UnityLinker 裁剪，这两个 [Preserve] 目前是 no-op。
        // 保留是为将来该包改回 AOT 程序集时兜底，避免真机出现「装载成功但全部缺词」
        [Serializable]
        [UnityEngine.Scripting.Preserve]
        private sealed class L10nJsonRow
        {
            // 本地化 key / Localization key
            [UnityEngine.Scripting.Preserve]
            public string key = string.Empty;

            // 译文 / Translation text
            [UnityEngine.Scripting.Preserve]
            public string value = string.Empty;
        }
    }

    /// <summary>
    /// Luban bytes 解析器：整型/长度用 Luban 前缀编码；map 表 = 记录数 + N×(key:string, value:string)
    /// <para>Parser for Luban binary export (Luban prefix-coded integers), with full-consumption validation.
    /// 布局以项目内 Luban 运行时 ByteBuf.WriteUint/ReadUint 为准（见 ByteBuf.cs 注释）。</para>
    /// </summary>
    public sealed class LubanBytesL10nTableParser : IL10nTableParser
    {
        #region Fields

        // 记录数健全性上限：超过视为非本格式（语言表不可能有百万行）
        // Sanity cap on record count: beyond this the data is not this format (tables never have a million rows)
        private const int MaxRecords = 1_000_000;

        #endregion

        #region Methods

        bool IL10nTableParser.TryParse(byte[] data, string sourceName, out Dictionary<string, string> table)
        {
            table = null;

            try
            {
                var buf = new ByteBuf(data);
                int size = buf.ReadInt();
                if (size < 0 || size > MaxRecords) return false;

                // U12-01：每条记录至少占 2 字节（key / value 各一个长度前缀），记录数不可能超过剩余字节的一半。
                // 不交叉校验就把 size 直接当容量预分配，被截断的表能用几字节的文件申请几十 MB
                if (size > buf.Remaining / 2) return false;

                var result = new Dictionary<string, string>(size, StringComparer.Ordinal);
                int duplicateCount = 0;
                for (int i = 0; i < size; i++)
                {
                    var key = buf.ReadString();
                    var value = buf.ReadString();
                    // 空 value 合法（未翻译项），保留为空串，不中断整表解析
                    if (string.IsNullOrEmpty(key)) continue;
                    // U12-11：与 JSON 分支同口径——行为不变（后写胜），仅汇总告警
                    if (result.ContainsKey(key)) duplicateCount++;
                    result[key] = value ?? string.Empty;
                }
                if (duplicateCount > 0)
                    Debug.LogWarning($"[L10n] {sourceName} 存在 {duplicateCount} 个重复 key（后写覆盖先写），请检查配置表。");

                // 强校验：标准布局应恰好耗尽全部字节；有剩余说明布局与预期不符（如 Luban 版本差异），安全拒绝
                if (buf.Remaining != 0) return false;

                table = result;
                return true;
            }
            catch (Exception e)
            {
                // 非本格式或布局不符：交下一个解析器，全部失败时门面报错；这里补上具体原因，避免只有"无法识别"这种黑盒信息
                D.Error($"[ Localization ] 解析 {sourceName} 失败：{e.Message}");
                return false;
            }
        }

        #endregion
    }
}
