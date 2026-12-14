/*
 * ================================================
 * Describe:      偏好系统共用的 JSON 设置：关闭日期字符串的自动解析。
 * Author:        Alvin5100
 * CreationTime:  2026-12-12 10:00:00
 * ScriptVersion: 1.0
 * ===============================================
 */

using Newtonsoft.Json;

namespace EasyFramework.Preference
{
    /// <summary>
    /// 偏好系统共用的 JSON 设置
    /// <para>Shared JSON settings for the preference system.</para>
    /// </summary>
    internal static class PreferenceJson
    {
        /// <summary>
        /// 偏好值本身常常就是字符串：Json.NET 默认会把形如 ISO 8601 的串解析成 DateTime，读回的类型被换掉，
        /// 带时区偏移的写法还会在下次写盘时按本地时区重写，文本被静默改写。关闭后强类型
        /// DateTime / DateTimeOffset 字段不受影响（已实测）。类型探测 `PreferenceManager.ProbeType` 故意不使用本设置。
        /// <para>Preference values are often plain strings; Json.NET parses ISO-8601-looking strings into DateTime by
        /// default, which changes the read-back type and rewrites offset forms to local time on the next flush.
        /// Typed date members are unaffected. `PreferenceManager.ProbeType` deliberately does not use these settings.</para>
        /// </summary>
        internal static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None
        };
    }
}
