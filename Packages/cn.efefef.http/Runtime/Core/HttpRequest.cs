/*
 * ================================================
 * Describe:      HTTP 请求描述模型。门面所有公开方法都先构建本对象再交给编排器，保持单一入口。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 14:40
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-06 01:30:54
 * ScriptVersion: 1.0
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.Networking;

namespace EasyFramework.Http
{
    /// <summary>
    /// HTTP 请求描述，作为门面与发送器之间的统一契约
    /// <para>HTTP request description, the unified contract between facade and sender</para>
    /// </summary>
    public sealed class HttpRequest
    {
        // 允许缓存的幂等 HTTP 方法：只有 GET / HEAD 的响应可被安全复用
        // Idempotent methods eligible for caching: only GET / HEAD responses are safe to reuse
        private const string MethodGet = "GET";
        private const string MethodHead = "HEAD";

        #region 枚举 / Enums

        /// <summary>
        /// 响应解析类型，决定发送器使用哪种 <see cref="DownloadHandler"/>
        /// <para>Response kind, decides which <see cref="DownloadHandler"/> the sender uses</para>
        /// </summary>
        public enum ResultKind
        {
            /// <summary>
            /// 文本 / 字节（缓冲下载，可参与缓存）
            /// <para>Text / bytes (buffered, cacheable)</para>
            /// </summary>
            Text = 0,

            /// <summary>
            /// 纹理（<see cref="DownloadHandlerTexture"/>）
            /// <para>Texture (<see cref="DownloadHandlerTexture"/>)</para>
            /// </summary>
            Texture = 1,

            /// <summary>
            /// 资源包（<see cref="DownloadHandlerAssetBundle"/>）
            /// <para>AssetBundle (<see cref="DownloadHandlerAssetBundle"/>)</para>
            /// </summary>
            AssetBundle = 2,

            /// <summary>
            /// 下载到本地文件（<see cref="DownloadHandlerFile"/>）
            /// <para>Download to a local file (<see cref="DownloadHandlerFile"/>)</para>
            /// </summary>
            File = 3
        }

        #endregion

        #region 字段 / Fields

        /// <summary>
        /// 链接地址
        /// <para>Request URL</para>
        /// </summary>
        public string Url;

        /// <summary>
        /// 请求方法（GET / POST / PUT / DELETE）
        /// <para>HTTP method</para>
        /// </summary>
        public string Method = MethodGet;

        /// <summary>
        /// 请求体（POST / PUT 的字节内容）
        /// <para>Request body (raw bytes for POST / PUT)</para>
        /// </summary>
        public byte[] Body;

        /// <summary>
        /// 请求体内容类型（如 application/json）
        /// <para>Body content type (e.g. application/json)</para>
        /// </summary>
        public string ContentType;

        /// <summary>
        /// 单次请求头，覆盖默认请求头
        /// <para>Per-request headers, overriding defaults</para>
        /// </summary>
        public Dictionary<string, string> Headers;

        /// <summary>
        /// 多部份表单分段；若设置，发送器走 <see cref="UnityWebRequest"/>.Post 路径
        /// <para>Multipart form sections; when set the sender uses <see cref="UnityWebRequest"/>.Post</para>
        /// </summary>
        public List<IMultipartFormSection> FormSections;

        /// <summary>
        /// 超时阈值覆盖（秒）；null 使用默认
        /// <para>Timeout override in seconds; null uses the default</para>
        /// </summary>
        public int? TimeoutOverride;

        /// <summary>
        /// 响应解析类型
        /// <para>Response kind</para>
        /// </summary>
        public ResultKind Result = ResultKind.Text;

        /// <summary>
        /// 下载到本地文件的保存路径（Result == File 时生效）
        /// <para>Save path for file download (used when Result == File)</para>
        /// </summary>
        public string SavePath;

        /// <summary>
        /// 下载进度回调
        /// <para>Download progress callback</para>
        /// </summary>
        public IProgress<float> Progress;

        /// <summary>
        /// 是否可被缓存（仅 Result == Text 且本标志为 true 时门面才走缓存）
        /// <para>Whether the request may be cached (facade routes to cache only when Result == Text and this is true)</para>
        /// </summary>
        public bool Cacheable = true;

        /// <summary>
        /// 是否允许本请求参与缓存：文本结果 + 显式允许 + 幂等方法（GET/HEAD）三者同时满足。
        /// POST/PUT/DELETE 等写请求即使 Cacheable 为 true 也不得缓存，否则写操作会被缓存命中而从未发送到服务端。
        /// <para>Whether this request may be cached: text result + explicitly allowed + idempotent method (GET/HEAD).
        /// Write requests (POST/PUT/DELETE) must never be cached even if Cacheable is true, otherwise the write would be
        /// served from cache and never reach the server.</para>
        /// </summary>
        public bool CanCache => Cacheable && Result == ResultKind.Text &&
                                (string.Equals(Method, MethodGet, StringComparison.Ordinal) ||
                                 string.Equals(Method, MethodHead, StringComparison.Ordinal));

        /// <summary>
        /// 非幂等请求（POST 等）是否允许自动重试。默认 false：POST 遇 5xx / 网络错误不重发，
        /// 避免下单、支付类接口被执行多次；确认接口幂等或携带幂等键后，业务方再显式开启。
        /// <para>Whether non-idempotent requests (POST etc.) may be auto-retried. Default false: a POST
        /// will NOT be resent on 5xx / network errors to avoid double-charging; enable explicitly only
        /// when the endpoint is idempotent (or carries an idempotency key).</para>
        /// </summary>
        public bool AllowRetryOnNonIdempotent;

        /// <summary>
        /// 缓存键：方法 + 地址 + 有序请求头（值已哈希） + 请求体哈希，稳定且唯一。
        /// 请求头值统一做哈希，避免 token / Authorization 等敏感值以明文进入缓存键。
        /// <para>Cache key: method + url + sorted headers (values hashed) + body hash, stable and unique.</para>
        /// </summary>
        public string CacheKey
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(Method).Append(' ').Append(Url);
                // ContentType 参与键：同 URL/Headers/Body 但不同内容类型应视为不同请求
                if (!string.IsNullOrEmpty(ContentType))
                    sb.Append('@').Append(ContentType);

                if (Headers is { Count: > 0 })
                {
                    // 同一头名以不同大小写重复出现时逐条计入，宁可缓存 miss 也不让不同值共用键
                    var keys = new List<string>(Headers.Keys);
                    keys.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (var key in keys)
                        sb.Append('&').Append(key.ToLowerInvariant()).Append('=').Append(HashHeaderValue(Headers[key]));
                }

                if (Body == null) return sb.ToString();

                // 64 位 FNV-1a：降低 32 位哈希的碰撞概率（手写实现，不引入额外依赖）
                ulong hash = Fnv1a64.CombinedHash(Body);

                sb.Append('#').Append(hash.ToString("X16"));

                return sb.ToString();
            }
        }

        // 缓存键中的头值哈希（64 位 FNV-1a，固定 16 位十六进制）。
        // 非加密哈希：正常账号/租户隔离足够；残余风险仅为 64 位碰撞，极高安全要求可替换为加密哈希。
        // Header-value hash for cache keys (64-bit FNV-1a, fixed 16 hex digits).
        // Not cryptographic: sufficient for account/tenant isolation; residual risk is only a 64-bit collision.
        internal static string HashHeaderValue(string value)
        {
            ulong hash = Fnv1a64.OffsetBasis;
            if (value != null)
            {
                foreach (char c in value)
                {
                    hash ^= c;
                    hash *= Fnv1a64.Prime;
                }
            }

            return hash.ToString("X16");
        }

        // 64 位 FNV-1a 哈希参数：Body 哈希与头值哈希共用，避免两处魔法数重复
        // 64-bit FNV-1a parameters shared by body and header-value hashing
        private static class Fnv1a64
        {
            // FNV-1a 偏移基数 / FNV-1a offset basis
            public const ulong OffsetBasis = 14695981039346656037ul;

            // FNV-1a 质数 / FNV-1a prime
            public const ulong Prime = 1099511628211ul;

            // 对字节数组计算 FNV-1a 哈希 / Compute the FNV-1a hash of a byte array
            public static ulong CombinedHash(byte[] bytes)
            {
                ulong hash = OffsetBasis;
                foreach (byte b in bytes)
                {
                    hash ^= b;
                    hash *= Prime;
                }

                return hash;
            }
        }

        #endregion
    }
}