/*
 * ================================================
 * Describe:      代码生成用的 C# 标识符 / 命名空间校验与合法化，各生成器共用同一份规则。
 * Author:        Alvin5100
 * CreationTime:  2026-12-10 10:00:00
 * ScriptVersion: 1.0
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.Text;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 代码生成守卫：标识符 / 命名空间的校验与合法化
    /// <para>Code generation guard: identifier and namespace validation and sanitization.</para>
    /// </summary>
    public static class CodeGenGuard
    {
        /// <summary> C# 关键字集合（命中则生成代码无法编译） </summary>
        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
            "continue", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false",
            "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
            "internal",
            "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
            "private",
            "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
            "static",
            "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
            "unsafe",
            "ushort", "using", "virtual", "void", "volatile", "while", "var", "nameof"
        };

        /// <summary>
        /// 是否为 C# 关键字
        /// <para>Whether the value is a C# keyword.</para>
        /// </summary>
        public static bool IsKeyword(string value) => !string.IsNullOrEmpty(value) && Keywords.Contains(value);

        /// <summary>
        /// 仅按字符集与首字符判定（不含关键字），用于"字符非法"与"命中关键字"需要分开提示的场景
        /// <para>Syntax-only check (no keyword test), for callers that report illegal chars and keywords separately.</para>
        /// </summary>
        public static bool IsIdentifierSyntax(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;

            char first = value[0];
            if (!(first == '_' || (first >= 'a' && first <= 'z') || (first >= 'A' && first <= 'Z'))) return false;

            for (int k = 1; k < value.Length; k++)
            {
                char c = value[k];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 是否为合法 C# 标识符（字符集 + 首字符 + 非关键字）
        /// <para>Whether the value is a valid C# identifier (syntax and not a keyword).</para>
        /// </summary>
        public static bool IsValidIdentifier(string value) => IsIdentifierSyntax(value) && !IsKeyword(value);

        /// <summary>
        /// 是否为合法 C# 命名空间（按 '.' 分段，每段都必须是合法标识符）
        /// <para>Whether the value is a valid C# namespace (every dot-separated segment must be a valid identifier).</para>
        /// </summary>
        public static bool IsValidNamespace(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;

            string[] segments = value.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                if (!IsValidIdentifier(segments[i]))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 过滤非法字符：只保留字母/数字/下划线，原串首个字符为数字时丢弃
        /// <para>Keeps only letters, digits and underscores; a leading digit in the raw input is dropped.</para>
        /// </summary>
        public static string SanitizeIdentifier(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            var sb = new StringBuilder(raw.Length);
            for (int k = 0; k < raw.Length; k++)
            {
                char c = raw[k];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' ||
                          (k > 0 && c >= '0' && c <= '9');
                if (ok) sb.Append(c);
            }

            return sb.ToString();
        }

        /// <summary>
        /// 命名空间合法化：按 '.' 分段逐段过滤，丢弃空段与前导数字，命中关键字的段补 '_'；全空时回退 fallback
        /// <para>Sanitizes a namespace segment by segment, dropping empty and leading-digit segments, suffixing
        /// keyword segments with '_', and falling back when nothing valid remains.</para>
        /// </summary>
        public static string SanitizeNamespace(string raw, string fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;

            var result = new StringBuilder(raw.Length);
            string[] segments = raw.Split('.');
            foreach (string str in segments)
            {
                string segment = SanitizeIdentifier(str);
                int start = 0;
                while (start < segment.Length && segment[start] >= '0' && segment[start] <= '9')
                    start++;
                if (start > 0)
                    segment = segment.Substring(start);
                if (segment.Length == 0) continue;
                if (IsKeyword(segment))
                    segment += "_";

                if (result.Length > 0) result.Append('.');
                result.Append(segment);
            }

            return result.Length > 0 ? result.ToString() : fallback;
        }
    }
}
