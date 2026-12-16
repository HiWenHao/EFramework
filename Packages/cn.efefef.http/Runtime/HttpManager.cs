/*
 * ================================================
 * Describe:        HTTP 请求门面：唯一对外入口，编排「缓存 → 发送」并转发框架生命周期。
 *                  发送 / 缓存 / 重试 / 设置由可替换接口提供默认实现；门面只编排不实现细节。
 * Author:          Alvin8412
 * CreationTime:    2026-04-02 21:36:59
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 11:38:28
 * ScriptVersion:   0.2
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace EasyFramework.Http
{
    /// <summary>
    /// HTTP 管理器门面，编排缓存与发送并对外提供统一入口
    /// <para>HTTP facade orchestrating cache and send behind one entry point</para>
    /// </summary>
    [Manager(Order = 89100)]
    public sealed class HttpManager : MonoSingleton<HttpManager>, ISingleton
    {
        #region 向后兼容便捷属性（路由内部服务，勿新增序列化锚点） / Backward-Compatible Properties

        /// <summary>
        /// 默认超时阈值（秒），路由到设置服务
        /// <para>Default timeout in seconds, routed to the settings service</para>
        /// </summary>
        public int DefaultTimeout
        {
            get => _settings?.DefaultTimeout ?? HttpDefaults.TimeoutSeconds;
            set
            {
                if (_settings != null) _settings.DefaultTimeout = value;
            }
        }

        /// <summary>
        /// 默认 User-Agent 请求头，路由到设置服务
        /// <para>Default User-Agent header, routed to the settings service</para>
        /// </summary>
        public string DefaultUserAgent
        {
            get => _settings?.DefaultUserAgent ?? HttpDefaults.UserAgent;
            set
            {
                if (_settings != null) _settings.DefaultUserAgent = value;
            }
        }

        /// <summary>
        /// 默认请求头（运行时原地修改即时生效），路由到设置服务
        /// <para>Default headers (in-place edits apply immediately), routed to the settings service</para>
        /// </summary>
        public Dictionary<string, string> DefaultHeaders => _settings?.DefaultHeaders;

        /// <summary>
        /// 证书处理器，路由到设置服务
        /// <para>Certificate handler, routed to the settings service</para>
        /// </summary>
        public CertificateHandler CertificateHandler
        {
            get => _settings?.CertificateHandler;
            set
            {
                if (_settings != null) _settings.CertificateHandler = value;
            }
        }

        /// <summary>
        /// 重试策略（具体类型，便于旧代码直接访问字段）；设为 null 恢复默认。
        /// <para>注入自定义 <see cref="IHttpRetryPolicy"/> 时本属性返回 null（类型不匹配），
        /// 这不代表「未配置」；要读取当前生效的策略请改用 <see cref="CurrentRetryPolicy"/>。</para>
        /// <para>Retry policy (concrete type for legacy access); null restores the default.
        /// Returns null when a custom <see cref="IHttpRetryPolicy"/> is injected — that does not mean "unconfigured";
        /// use <see cref="CurrentRetryPolicy"/> to read the active policy.</para>
        /// </summary>
        public HttpRetryPolicy RetryPolicy
        {
            get => _retry as HttpRetryPolicy;
            set => SetRetryPolicy(value);
        }

        /// <summary>
        /// 开启调试日志
        /// <para>Enable debug log</para>
        /// </summary>
        public bool OpenDebug { get; set; }

        #endregion

        #region 四类服务实例 / Service Instances

        // 共享运行时上下文，由 Init 创建、Quit 置空 / Shared runtime context, created in Init, nulled in Quit
        private HttpContext _context;

        // 当前发送实现，默认 DefaultHttpSender / Active sender, defaults to DefaultHttpSender
        private IHttpSender _sender;

        // 当前缓存实现，null 表示不缓存（包内无默认实现）/ Active cache, null means no caching (no in-package default)
        private IHttpCache _cache;

        // 当前重试策略，默认 HttpRetryPolicy / Active retry policy, defaults to HttpRetryPolicy
        private IHttpRetryPolicy _retry;

        // 当前设置实现，默认 DefaultHttpSettings / Active settings, defaults to DefaultHttpSettings
        private IHttpSettings _settings;

        // Init 之前到达的注入请求，Init 完成后补应用 / Injection requests arriving before Init, applied once Init completes
        private HttpServices _pending;

        #endregion

        #region 缓存键与鉴权策略 / Cache Key & Auth Policy

        // 默认参与缓存键的请求头：会改变响应内容的鉴权 / 语言 / 租户头。
        // Date、X-Request-Id、traceparent 等每次请求都可能变化的头不在白名单内，避免缓存穿透。
        // Default headers participating in the cache key: auth / language / tenant headers that alter responses.
        // Volatile headers (Date, X-Request-Id, traceparent) are excluded to avoid cache misses.
        private static HashSet<string> CreateDefaultCacheKeyHeaders()
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Authorization",
                "Cookie",
                "Accept",
                "Accept-Language",
                "X-Tenant-Id",
                "X-Tenant",
                "Tenant-Id"
            };
        }

        // 默认被视为「携带鉴权」的请求头；命中后默认绕过缓存。
        // Default headers treated as carrying authentication; hits bypass the cache by default.
        private static HashSet<string> CreateDefaultAuthenticationHeaders()
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Authorization",
                "Cookie",
                "X-Auth-Token",
                "X-Access-Token",
                "X-Token"
            };
        }

        // 未显式登记、但头名形态明显是鉴权的保守识别片段（大小写不敏感）。
        // 采用「宁可少缓存」策略：命中的头默认让请求绕过缓存；显式允许鉴权缓存时强制纳入缓存键。
        // Conservative fragments identifying auth-like header names not explicitly registered (case-insensitive).
        // Prefer under-caching: matched headers bypass the cache by default and are forced into the key when auth caching is allowed.
        private static readonly string[] AuthenticationHeaderFragments =
        {
            "token", "auth", "session", "credential", "secret", "key", "bearer", "jwt"
        };

        // 判断头名是否按命名形态像鉴权头；只要包含任一鉴权片段即视为鉴权（保守策略）
        // Whether the header name looks like an auth header; containing any fragment counts (conservative)
        private static bool LooksLikeAuthenticationHeader(string headerName)
        {
            if (string.IsNullOrEmpty(headerName)) return false;
            foreach (var fragment in AuthenticationHeaderFragments)
            {
                if (headerName.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        // 当前参与缓存键的默认请求头白名单（大小写不敏感）/ Active cache-key header whitelist (case-insensitive)
        private readonly HashSet<string> _cacheKeyHeaderNames = CreateDefaultCacheKeyHeaders();

        // 当前被视为鉴权的请求头（大小写不敏感）/ Active headers treated as authentication (case-insensitive)
        private readonly HashSet<string> _authenticationHeaderNames = CreateDefaultAuthenticationHeaders();

        // 是否允许所有带鉴权请求参与缓存；默认 false = 带鉴权请求默认绕过缓存
        // Whether authenticated requests may be cached; default false = authenticated requests bypass the cache
        private bool _allowAuthenticatedCache;

        // 显式允许带鉴权缓存的接口前缀白名单 / URL-prefix whitelist allowing authenticated caching
        private readonly List<string> _authenticatedCacheUrlPrefixes = new List<string>();

        /// <summary>
        /// 参与缓存键的默认请求头名称（大小写不敏感）。默认包含 Authorization、Cookie、
        /// Accept、Accept-Language、X-Tenant-Id 等会影响响应内容的头；
        /// Date、X-Request-Id、traceparent 等易变头不在白名单内，因此不会影响缓存键。
        /// <para>实际缓存键 = 本白名单 ∪ 所有被判定为鉴权的头（显式登记或头名命中
        /// token/auth/session/credential/secret/key/bearer/jwt 的保守规则），后者无法被移除。</para>
        /// <para>注意：会改变响应内容、但头名不含鉴权片段的自定义默认头（如 X-App-Version、X-Platform、
        /// X-Channel、X-Region）默认不参与缓存键。注入缓存后必须用 <see cref="AddCacheKeyHeader"/> 显式登记，
        /// 否则不同版本 / 渠道会命中同一份响应。单次请求头（<see cref="HttpRequest.Headers"/>）不受此限制，全部入键。</para>
        /// <para>Default header names that participate in the cache key (case-insensitive).
        /// Custom default headers that alter responses but carry no auth fragment (X-App-Version, X-Channel, ...)
        /// are excluded by default and must be registered via <see cref="AddCacheKeyHeader"/> when caching is enabled.</para>
        /// </summary>
        public IReadOnlyCollection<string> CacheKeyHeaderNames => _cacheKeyHeaderNames;

        /// <summary>
        /// 被视为「携带鉴权」的请求头名称（大小写不敏感）。除本集合外，
        /// 头名包含 token/auth/session/credential/secret/key/bearer/jwt 的自定义头也会被默认视为鉴权头。
        /// 若自定义鉴权头名完全不含上述片段（如 X-Login），必须用 <see cref="SetAuthenticationHeaders"/>
        /// 显式登记，否则无法保证默认绕过缓存。
        /// <para>Header names treated as authentication (case-insensitive).</para>
        /// </summary>
        public IReadOnlyCollection<string> AuthenticationHeaderNames => _authenticationHeaderNames;

        /// <summary>
        /// 是否允许所有带鉴权请求参与缓存。
        /// 默认 false：只要有效请求头（单次请求头覆盖默认头）中任意一个头被判定为鉴权头，
        /// 请求就绕过缓存，因此不会跨账号命中。
        /// 显式置 true（或用 <see cref="AddAuthenticatedCacheUrlPrefix"/> 放行接口）后允许缓存；
        /// 此时所有鉴权头——包括未显式登记、仅由命名规则识别的自定义头（如 token、X-Session-Token）
        /// ——的值都会以哈希形式强制参与缓存键，不同账号/token 不会共用同一个键。
        /// 残余条件：64 位哈希碰撞（概率可忽略，极高安全要求可替换为加密哈希）。
        /// <para>Whether authenticated requests may be cached. Default false: bypass cache.</para>
        /// </summary>
        public bool AllowAuthenticatedCache
        {
            get => _allowAuthenticatedCache;
            set => _allowAuthenticatedCache = value;
        }

        /// <summary>
        /// 替换参与缓存键的默认请求头白名单；传 null 或空集合表示不把任何默认头纳入缓存键。
        /// <para>Replace the header whitelist used by the cache key.</para>
        /// </summary>
        /// <param name="headerNames">请求头名称集合 <para>Header names</para></param>
        public void SetCacheKeyHeaders(IEnumerable<string> headerNames)
        {
            _cacheKeyHeaderNames.Clear();
            if (headerNames == null) return;
            foreach (var name in headerNames)
                if (!string.IsNullOrWhiteSpace(name))
                    _cacheKeyHeaderNames.Add(name.Trim());
        }

        /// <summary>
        /// 追加一个参与缓存键的默认请求头。
        /// <para>Add one default header to the cache key whitelist.</para>
        /// </summary>
        /// <param name="headerName">请求头名称 <para>Header name</para></param>
        public void AddCacheKeyHeader(string headerName)
        {
            if (!string.IsNullOrWhiteSpace(headerName))
                _cacheKeyHeaderNames.Add(headerName.Trim());
        }

        /// <summary>
        /// 从缓存键白名单移除一个默认请求头。
        /// 若该头同时被判定为鉴权头（显式登记或头名命中鉴权命名规则），仍会强制参与缓存键，无法通过本方法移除。
        /// <para>Remove one default header from the cache key whitelist.</para>
        /// </summary>
        /// <param name="headerName">请求头名称 <para>Header name</para></param>
        public void RemoveCacheKeyHeader(string headerName)
        {
            if (!string.IsNullOrWhiteSpace(headerName))
                _cacheKeyHeaderNames.Remove(headerName.Trim());
        }

        /// <summary>
        /// 替换会被视为鉴权的请求头集合；传 null 或空集合表示不再额外登记鉴权头。
        /// 注意：即使不在集合中，头名包含 token/auth/session/credential/secret/key/bearer/jwt 的头
        /// 仍会按保守规则被视为鉴权头；显式允许鉴权缓存时，所有这些头都会强制参与缓存键。
        /// <para>Replace the header set treated as authentication.</para>
        /// </summary>
        /// <param name="headerNames">请求头名称集合 <para>Header names</para></param>
        public void SetAuthenticationHeaders(IEnumerable<string> headerNames)
        {
            _authenticationHeaderNames.Clear();
            if (headerNames == null) return;
            foreach (var name in headerNames)
                if (!string.IsNullOrWhiteSpace(name))
                    _authenticationHeaderNames.Add(name.Trim());
        }

        /// <summary>
        /// 显式允许某个接口（按 URL 前缀匹配）在携带鉴权头时参与缓存。
        /// 带鉴权请求默认绕过缓存，只有在此登记过的接口或 <see cref="AllowAuthenticatedCache"/> 为 true 时才缓存；
        /// 放行后所有鉴权头（显式登记或命名形态识别）的值哈希都会强制参与缓存键。
        /// <para>Allow authenticated caching for URLs with the given prefix.</para>
        /// </summary>
        /// <param name="urlPrefix">URL 前缀，如 https://api.example.com/profile <para>URL prefix</para></param>
        public void AddAuthenticatedCacheUrlPrefix(string urlPrefix)
        {
            if (string.IsNullOrWhiteSpace(urlPrefix)) return;
            var prefix = urlPrefix.Trim();
            if (!_authenticatedCacheUrlPrefixes.Contains(prefix))
                _authenticatedCacheUrlPrefixes.Add(prefix);
        }

        /// <summary>
        /// 清空带鉴权缓存接口白名单。
        /// <para>Clear authenticated cache URL prefixes.</para>
        /// </summary>
        public void ClearAuthenticatedCacheUrlPrefixes() => _authenticatedCacheUrlPrefixes.Clear();

        // 头名是否被判定为鉴权头：显式登记 ∪ 命名形态保守识别
        // Whether the header counts as auth: explicitly registered ∪ conservative name-shape detection
        private bool IsAuthenticationHeader(string headerName)
            => _authenticationHeaderNames.Contains(headerName) || LooksLikeAuthenticationHeader(headerName);

        // 头名是否需要进入缓存键：缓存键白名单 ∪ 鉴权头（鉴权头不可被白名单移除）
        // Whether the header must join the cache key: whitelist ∪ auth headers (auth headers cannot be removed via the whitelist)
        private bool IsCacheKeyHeader(string headerName)
            => _cacheKeyHeaderNames.Contains(headerName) || IsAuthenticationHeader(headerName);

        // 判断有效请求头（单次请求头覆盖默认头）中是否包含任一鉴权头。
        // 逐条检查实际头名，确保未显式登记但形态像鉴权的自定义头（token、X-Session-Token 等）也被识别。
        // Whether the effective headers (per-request overriding defaults) include any auth header.
        // Checks every actual name so unregistered auth-like headers (token, X-Session-Token) are still detected.
        private bool HasAuthenticationHeader(HttpRequest request)
        {
            var requestHeaders = request.Headers;
            var defaultHeaders = _context?.DefaultHeaders;
            var overriddenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (requestHeaders != null)
            {
                foreach (var kv in requestHeaders)
                {
                    overriddenNames.Add(kv.Key);
                    if (!string.IsNullOrEmpty(kv.Value) && IsAuthenticationHeader(kv.Key))
                        return true;
                }
            }

            if (defaultHeaders != null)
            {
                foreach (var kv in defaultHeaders)
                {
                    // 单次请求头可显式覆盖同名默认头
                    if (overriddenNames.Contains(kv.Key)) continue;
                    if (!string.IsNullOrEmpty(kv.Value) && IsAuthenticationHeader(kv.Key))
                        return true;
                }
            }

            return false;
        }

        // 含鉴权头的请求默认绕过缓存；只有全局开关或接口白名单显式允许时才缓存
        // Authenticated requests bypass the cache by default; cached only when the global switch or the URL whitelist allows
        private bool CanUseCache(HttpRequest request)
        {
            if (!HasAuthenticationHeader(request)) return true;

            if (_allowAuthenticatedCache) return true;
            if (string.IsNullOrEmpty(request.Url)) return false;

            foreach (var prefix in _authenticatedCacheUrlPrefixes)
            {
                if (!string.IsNullOrEmpty(prefix) &&
                    request.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        // 在请求自身缓存键（请求级头值已哈希）基础上，补充所有需要参与键的默认头值哈希。
        // 关键不变量：被判定为鉴权头的默认头一定进入键，即使它不在 _cacheKeyHeaderNames 中。
        // Extends the request's own cache key with the hashed default header values that must participate.
        // Key invariant: headers detected as auth always enter the key, even when absent from _cacheKeyHeaderNames.
        private string BuildCacheKey(HttpRequest request)
        {
            string key = request.CacheKey;
            var defaultHeaders = _context?.DefaultHeaders;
            if (defaultHeaders == null || defaultHeaders.Count == 0)
                return key;

            // 单次请求头已包含在 request.CacheKey 中，且大小写不敏感地覆盖默认头
            var requestHeaderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (request.Headers != null)
            {
                foreach (var kv in request.Headers)
                    requestHeaderNames.Add(kv.Key);
            }

            var entries = new List<KeyValuePair<string, string>>();
            foreach (var kv in defaultHeaders)
            {
                if (requestHeaderNames.Contains(kv.Key)) continue;
                if (string.IsNullOrEmpty(kv.Value)) continue;
                // 同一头名不同大小写重复出现时逐条计入；宁可缓存 miss，也不让不同值共用键
                if (!IsCacheKeyHeader(kv.Key)) continue;
                entries.Add(kv);
            }

            if (entries.Count == 0) return key;
            entries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Key, b.Key));

            var sb = new StringBuilder(key);
            foreach (var entry in entries)
            {
                // 只拼接头值哈希，避免 token 等敏感内容以明文进入缓存键
                sb.Append("|h:").Append(entry.Key.ToLowerInvariant()).Append('=')
                    .Append(HttpRequest.HashHeaderValue(entry.Value));
            }

            return sb.ToString();
        }

        #endregion

        #region 当前服务引用 / Active Services

        /// <summary>
        /// 当前生效的发送实现
        /// <para>Active sender</para>
        /// </summary>
        public IHttpSender CurrentSender => _sender;

        /// <summary>
        /// 当前生效的缓存实现（null = 不缓存）
        /// <para>Active cache (null = no cache)</para>
        /// </summary>
        public IHttpCache CurrentCache => _cache;

        /// <summary>
        /// 当前生效的重试策略
        /// <para>Active retry policy</para>
        /// </summary>
        public IHttpRetryPolicy CurrentRetryPolicy => _retry;

        /// <summary>
        /// 当前生效的设置实现
        /// <para>Active settings</para>
        /// </summary>
        public IHttpSettings CurrentSettings => _settings;

        #endregion

        #region 框架生命周期 / Framework Lifecycle

        // 框架初始化：构建共享上下文并装配四类服务 / Framework init: build the shared context and wire the four services
        void ISingleton.Init()
        {
            _context = new HttpContext { Warn = Warning };

            if (_pending != null)
            {
                var pending = _pending;
                _pending = null;
                Configure(pending);
            }
            else
                ResetConfigureToDefaults();
        }

        // 框架退出：逆序释放服务并清空引用，避免 HybridCLR 域重载残留热更侧实例
        // Framework quit: dispose services in reverse order and clear references to avoid stale instances after HybridCLR domain reload
        void ISingleton.Quit()
        {
            _settings?.Dispose();
            _cache?.Dispose();
            _sender?.Dispose();
            _retry = null;
            _context = null;
            _pending = null;
            _sender = null;
            _cache = null;
            _settings = null;
        }

        // 统一警告入口，按 OpenDebug 过滤 / Shared warning sink, filtered by OpenDebug
        private void Warning(string message)
        {
            if (OpenDebug)
                D.Warning($"[ HttpManager ] {message}");
        }

        #endregion

        #region 服务注入（四类接口均可单独或整体替换） / Service Injection

        // Init 之前到达的单次替换请求合并进配置包，Init 完成时统一应用
        // Replacement requests arriving before Init merge into the pending bundle, applied once Init completes
        private HttpServices EnsurePending() => _pending ??= new HttpServices();

        // 局部替换发送器 / Swap the sender
        private void SwapSender(IHttpSender next)
        {
            IHttpSender resolved = next ?? new DefaultHttpSender();
            if (ReferenceEquals(resolved, _sender) && _sender != null) return;
            _sender?.Dispose();
            _sender = resolved;
            _sender.Initialize(_context);
        }

        // 局部替换缓存实现；null 表示关闭缓存（直通发送器）/ Swap the cache; null disables caching (passthrough to the sender)
        private void SwapCache(IHttpCache next)
        {
            if (ReferenceEquals(next, _cache)) return;
            _cache?.Dispose();
            _cache = next; // null = 不缓存
            _cache?.Initialize(_context);
        }

        // 局部替换重试策略并写入上下文 / Swap the retry policy and push it into the context
        private void SwapRetry(IHttpRetryPolicy next)
        {
            _retry = next ?? new HttpRetryPolicy();
            if (_context != null) _context.RetryPolicy = _retry;
        }

        // 局部替换设置实现 / Swap the settings implementation
        private void SwapSettings(IHttpSettings next)
        {
            IHttpSettings resolved = next ?? new DefaultHttpSettings();
            if (ReferenceEquals(resolved, _settings) && _settings != null) return;
            _settings?.Dispose();
            _settings = resolved;
            _settings.Initialize(_context);
        }

        /// <summary>
        /// 一次性配置四类服务（整体替换，不是逐字段合并）
        /// <para>Configure all four HTTP services at once (full replace, not a field-by-field merge)</para>
        /// </summary>
        /// <remarks>
        /// 包内未填的字段一律回落到默认实现，因此本方法会覆盖此前用 SetSender / SetCache /
        /// SetRetryPolicy / SetSettings 单独注入的实现。Init 前后语义一致；Init 前被替换掉的暂存注入
        /// 会留一条 D.Warning。只想改其中一类服务请用对应的 Set* 方法。
        /// <para>Unset fields fall back to the package defaults, so this replaces anything previously injected via
        /// SetSender / SetCache / SetRetryPolicy / SetSettings. Semantics are identical before and after Init;
        /// before Init, a discarded pending bundle is logged with D.Warning. Use the Set* methods to swap one service.</para>
        /// </remarks>
        /// <param name="services">四类服务配置包，如果为空则会回归到默认实现 <para>Services bundle, If it is empty, it will fall back to the default implementation.</para></param>
        public void Configure(HttpServices services)
        {
            if (_context == null)
            {
                //  整体替换与 Init 后一致（Init 后 Configure 同样把未填字段回落默认）。
                //  改成逐字段合并会让 Init 前后语义分叉，因此只补留痕，不改语义
                //  Full replace matches the post-Init path (which also resets unset fields to defaults).
                //  A field-by-field merge would fork pre/post-Init semantics, so only log the discard
                if (_pending != null)
                    D.Warning("[ HttpManager ] Configure before Init replaces the pending Set* injections (full-replace semantics, same as after Init).");
                _pending = services;
                return;
            }

            if (services == null)
            {
                ResetConfigureToDefaults();
                return;
            }

            SwapSender(services.Sender);
            SwapCache(services.Cache);
            SwapRetry(services.RetryPolicy);
            SwapSettings(services.Settings);
        }

        /// <summary>
        /// 恢复全部默认实现
        /// <para>Restore all package defaults</para>
        /// </summary>
        public void ResetConfigureToDefaults()
        {
            if (_context == null) return;
            SwapSender(null);
            SwapCache(null);
            SwapRetry(null);
            SwapSettings(null);
        }

        /// <summary>
        /// 替换发送实现（null = 默认 <see cref="DefaultHttpSender"/>）
        /// <para>Replace the sender (null = default <see cref="DefaultHttpSender"/>)</para>
        /// </summary>
        /// <param name="sender">下游发送器 <para>Downstream sender</para></param>
        public void SetSender(IHttpSender sender)
        {
            if (_context == null)
            {
                EnsurePending().Sender = sender;
                return;
            }

            SwapSender(sender);
        }

        /// <summary>
        /// 替换缓存实现（null = 不缓存 / 直通，不会删除任何外部持久化数据），当然你也可以使用<see cref="MemoryHttpCache"/>
        /// <para>Replace the cache (null = no cache / passthrough, never deletes external data). Of course, you can also use <see cref="MemoryHttpCache"/></para>
        /// </summary>
        /// <param name="cache">缓存实现 <para>Cache implementation</para></param>
        public void SetCache(IHttpCache cache)
        {
            if (_context == null)
            {
                EnsurePending().Cache = cache;
                return;
            }

            SwapCache(cache);
        }

        /// <summary>
        /// 替换重试策略（null = 默认 <see cref="HttpRetryPolicy"/>）
        /// <para>Replace the retry policy (null = default <see cref="HttpRetryPolicy"/>)</para>
        /// </summary>
        /// <param name="retry">重试策略 <para>Retry policy</para></param>
        public void SetRetryPolicy(IHttpRetryPolicy retry)
        {
            if (_context == null)
            {
                EnsurePending().RetryPolicy = retry;
                return;
            }

            SwapRetry(retry);
        }

        /// <summary>
        /// 替换设置实现（null = 默认 <see cref="DefaultHttpSettings"/>）
        /// <para>Replace the settings (null = default <see cref="DefaultHttpSettings"/>)</para>
        /// </summary>
        /// <param name="settings">设置实现 <para>Settings implementation</para></param>
        public void SetSettings(IHttpSettings settings)
        {
            if (_context == null)
            {
                EnsurePending().Settings = settings;
                return;
            }

            SwapSettings(settings);
        }

        #endregion

        #region 编排（门面独有职责） / Orchestration

        // 门面唯一知道「缓存 + 发送」组合顺序的地方
        // The only place in the facade that knows the cache-then-send composition order
        private UniTask<HttpResponse> ResolveAsync(HttpRequest request, CancellationToken token)
        {
            if (_sender == null)
                return UniTask.FromResult(new HttpResponse { IsSuccess = false, Error = "HttpManager 尚未初始化" });

            // 仅幂等（GET/HEAD）的文本请求参与缓存；写请求与非文本结果一律直发。
            // 鉴权头（显式登记或头名形态识别）默认绕过缓存；显式允许时其值哈希强制进入缓存键，
            // 避免切换账号/语言后读到上一账号的缓存。
            if (_cache != null && request.CanCache && CanUseCache(request))
                return _cache.GetOrLoadAsync(BuildCacheKey(request), _sender, request, token);

            return _sender.SendAsync(request, token);
        }

        // 失败时抛出携带状态码与错误体的异常：业务层可按 StatusCode 区分 401/403/500 等错误，
        // 并通过 ResponseText 读取服务端错误详情（原先的 HttpRequestException 不携带状态码）
        // Throws an exception carrying the status code and error body on failure: business code can
        // distinguish 401/403/500 via StatusCode and read the server error details via ResponseText.
        private static void ThrowIfFailed(HttpResponse response, string url)
        {
            if (response.IsSuccess) return;
            throw new HttpResponseException(
                response.StatusCode,
                $"HTTP Error: {response.Error} (Status: {response.StatusCode}, URL: {SanitizeUrl(url)})",
                response.Text);
        }

        #endregion

        #region GET 请求 / GET Requests

        // GET 文本请求的公共编排：构建请求 → 缓存/发送 → 失败抛异常 → 返回完整响应。
        // 泛型重载需要真实 StatusCode 与原始响应体，故与 GetStringAsync 共用这一份请求构造
        // Shared GET-text orchestration. The generic overload needs the real StatusCode and raw body,
        // so it shares this single request construction with GetStringAsync
        private async UniTask<HttpResponse> GetTextResponseAsync(string url, Dictionary<string, string> headers,
            int? timeout, CancellationToken token)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbGET,
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.Text
            };

            var response = await ResolveAsync(request, token);
            ThrowIfFailed(response, url);
            return response;
        }

        /// <summary>
        /// 异步 Get 请求，返回文本
        /// <para>Async GET request returning text</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>响应文本<para>Response text</para></returns>
        public async UniTask<string> GetStringAsync(string url, Dictionary<string, string> headers = null,
            int? timeout = null, CancellationToken cancellationToken = default)
        {
            var response = await GetTextResponseAsync(url, headers, timeout, cancellationToken);
            return response.Text;
        }

        /// <summary>
        /// 异步 Get 泛型请求
        /// <para>Async GET generic request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="serializerSettings">JSON 序列化设置，可空<para>JSON serializer settings, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>反序列化后的对象<para>Deserialized object of type T</para></returns>
        /// <exception cref="HttpResponseException">请求失败，或响应体不是合法 JSON / 与 T 不匹配
        /// <para>Request failed, or the body is not valid JSON / does not match T</para></exception>
        public async UniTask<T> GetAsync<T>(string url, Dictionary<string, string> headers = null,
            JsonSerializerSettings serializerSettings = null, int? timeout = null,
            CancellationToken cancellationToken = default)
        {
            var response = await GetTextResponseAsync(url, headers, timeout, cancellationToken);
            return DeserializeBody<T>(response, url, serializerSettings);
        }

        /// <summary>
        /// 异步 Get 纹理请求
        /// <para>Async GET texture request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>下载的纹理<para>Downloaded texture</para></returns>
        public async UniTask<Texture2D> GetTextureAsync(string url, Dictionary<string, string> headers = null,
            int? timeout = null, CancellationToken cancellationToken = default)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbGET,
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.Texture
            };

            var response = await ResolveAsync(request, cancellationToken);
            ThrowIfFailed(response, url);
            return response.Texture;
        }

        /// <summary>
        /// 异步 Get 资源包请求
        /// <para>Async GET asset bundle request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>下载的资源包<para>Downloaded asset bundle</para></returns>
        public async UniTask<AssetBundle> GetAssetBundleAsync(string url, Dictionary<string, string> headers = null,
            int? timeout = null, CancellationToken cancellationToken = default)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbGET,
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.AssetBundle
            };

            var response = await ResolveAsync(request, cancellationToken);
            ThrowIfFailed(response, url);
            return response.Bundle;
        }

        #endregion

        #region POST 请求 / POST Requests

        // POST JSON 请求的公共编排，与 GetTextResponseAsync 同理：让泛型重载拿到真实 StatusCode 与原始响应体
        // Shared POST-JSON orchestration, same rationale as GetTextResponseAsync
        private async UniTask<HttpResponse> PostJsonResponseAsync(string url, string postData,
            Dictionary<string, string> headers, int? timeout, CancellationToken token)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbPOST,
                Body = Encoding.UTF8.GetBytes(postData ?? string.Empty),
                ContentType = "application/json",
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.Text
            };

            var response = await ResolveAsync(request, token);
            ThrowIfFailed(response, url);
            return response;
        }

        /// <summary>
        /// 异步 Post 请求（JSON 字符串）
        /// <para>Async POST request (raw JSON string)</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="postData">JSON 请求体<para>JSON request body</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>响应文本<para>Response text</para></returns>
        public async UniTask<string> PostJsonAsync(string url, string postData,
            Dictionary<string, string> headers = null, int? timeout = null,
            CancellationToken cancellationToken = default)
        {
            var response = await PostJsonResponseAsync(url, postData, headers, timeout, cancellationToken);
            return response.Text;
        }

        /// <summary>
        /// 异步 Post 泛型请求
        /// <para>Async POST generic request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="postData">请求体对象<para>Request body object</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="serializerSettings">JSON 序列化设置，可空<para>JSON serializer settings, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>反序列化后的响应对象<para>Deserialized response of type T2</para></returns>
        /// <exception cref="HttpResponseException">请求失败，或响应体不是合法 JSON / 与 T2 不匹配
        /// <para>Request failed, or the body is not valid JSON / does not match T2</para></exception>
        public async UniTask<T2> PostJsonAsync<T1, T2>(string url, T1 postData,
            Dictionary<string, string> headers = null, JsonSerializerSettings serializerSettings = null,
            int? timeout = null,
            CancellationToken cancellationToken = default)
        {
            string jsonData = JsonConvert.SerializeObject(postData, serializerSettings);
            var response = await PostJsonResponseAsync(url, jsonData, headers, timeout, cancellationToken);
            return DeserializeBody<T2>(response, url, serializerSettings);
        }

        /// <summary>
        /// 异步 Post 多部份请求
        /// <para>Async POST multipart request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="formData">多部份表单内容<para>Multipart form sections</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>响应文本<para>Response text</para></returns>
        public async UniTask<string> PostMultipartAsync(string url, List<IMultipartFormSection> formData,
            Dictionary<string, string> headers = null, int? timeout = null,
            CancellationToken cancellationToken = default)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbPOST,
                FormSections = formData,
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.Text
            };

            var response = await ResolveAsync(request, cancellationToken);
            ThrowIfFailed(response, url);
            return response.Text;
        }

        /// <summary>
        /// 异步 Post 上传文件请求。
        /// <para>内存注意：整个文件会被读入托管堆，表单与上传缓冲各持一份，峰值约 2× 文件大小。
        /// 超大文件请自行分片上传（MultipartFormFileSection 不支持流）。</para>
        /// <para>Async POST file upload request.
        /// Memory note: the whole file is read into the managed heap and held by both the form section and the
        /// upload buffer, peaking at roughly 2x the file size. Chunk large uploads yourself
        /// (MultipartFormFileSection does not support streams).</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="filePath">本地文件路径<para>Local file path</para></param>
        /// <param name="fieldName">表单字段名<para>Form field name</para></param>
        /// <param name="additionalFields">附加表单字段，可空<para>Extra form fields, nullable</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>响应文本；文件不存在或失败返回空。失败时状态码与错误体只进日志，不返回给调用方
        /// <para>Response text; empty on missing file or failure. On failure the status code and error body go to the log only</para></returns>
        public async UniTask<string> UploadFileAsync(string url, string filePath, string fieldName = "fileName",
            Dictionary<string, string> additionalFields = null, Dictionary<string, string> headers = null,
            int? timeout = null, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(filePath))
            {
                D.Error($"[ HttpManager ] The file not exist in the path: {filePath}");
                return string.Empty;
            }

            try
            {
                var formData = new List<IMultipartFormSection>();
                byte[] fileData = await File.ReadAllBytesAsync(filePath, cancellationToken);
                string fileName = Path.GetFileName(filePath);
                formData.Add(new MultipartFormFileSection(fieldName, fileData, fileName, GetMimeType(fileName)));

                if (additionalFields != null)
                {
                    foreach (var kv in additionalFields)
                        formData.Add(new MultipartFormDataSection(kv.Key, kv.Value));
                }

                return await PostMultipartAsync(url, formData, headers, timeout, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw; // 取消是调用方主动行为，必须透传，不能被当成失败吞成空字符串
            }
            catch (Exception ex)
            {
                //  必须用 D.Error 而非 D.Exception：后者在 SetThrowOnException(true) 下会抛，
                //  会破坏本方法「失败返回空」的既定契约。堆栈与状态码一并留痕，便于区分 401/500
                //  D.Error, never D.Exception: the latter throws under SetThrowOnException(true) and would break
                //  this method's documented "empty on failure" contract. Keep the stack and status code for triage
                var httpEx = ex as HttpResponseException;
                D.Error($"[ HttpManager ] Upload file failed: {ex} (Path: {filePath}, Status: {httpEx?.StatusCode ?? 0})");
                return string.Empty;
            }
        }

        #endregion

        #region PUT | DELETE 请求 / PUT & DELETE Requests

        /// <summary>
        /// 异步 Put 请求
        /// <para>Async PUT request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="postData">请求体<para>Request body</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>响应文本<para>Response text</para></returns>
        public async UniTask<string> PutAsync(string url, string postData,
            Dictionary<string, string> headers = null, int? timeout = null,
            CancellationToken cancellationToken = default)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbPUT,
                Body = Encoding.UTF8.GetBytes(postData ?? string.Empty),
                ContentType = "application/json",
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.Text
            };

            var response = await ResolveAsync(request, cancellationToken);
            ThrowIfFailed(response, url);
            return response.Text;
        }

        /// <summary>
        /// 异步 Delete 请求
        /// <para>Async DELETE request</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="headers">附加请求头，可空<para>Extra headers, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>响应文本<para>Response text</para></returns>
        public async UniTask<string> DeleteAsync(string url, Dictionary<string, string> headers = null,
            int? timeout = null, CancellationToken cancellationToken = default)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbDELETE,
                Headers = headers,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.Text
            };

            var response = await ResolveAsync(request, cancellationToken);
            ThrowIfFailed(response, url);
            return response.Text;
        }

        #endregion

        #region DOWNLOAD 请求 / Download Requests

        /// <summary>
        /// 异步 Get 文件下载请求（HTTP 层失败返回 false 不抛异常；非法保存路径等请求构造期错误不在此保证内）
        /// <para>Async GET file download (HTTP-layer failures return false without throwing; request-construction
        /// errors such as an invalid save path are not covered by that guarantee)</para>
        /// </summary>
        /// <param name="url">请求地址<para>Request URL</para></param>
        /// <param name="savePath">本地保存路径<para>Local save path</para></param>
        /// <param name="progress">下载进度回调，可空<para>Download progress callback, nullable</para></param>
        /// <param name="timeout">超时覆盖（秒），null 用默认<para>Timeout override in seconds, null = default</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>是否成功<para>Success flag</para></returns>
        public async UniTask<bool> DownloadFileAsync(string url, string savePath,
            IProgress<float> progress = null, int? timeout = null,
            CancellationToken cancellationToken = default)
        {
            var request = new HttpRequest
            {
                Url = url,
                Method = UnityWebRequest.kHttpVerbGET,
                TimeoutOverride = timeout,
                Result = HttpRequest.ResultKind.File,
                SavePath = savePath,
                Progress = progress
            };

            var response = await ResolveAsync(request, cancellationToken);
            return response.IsSuccess;
        }

        #endregion

        #region 工具 / Utilities

        //  异常消息里只保留 scheme://host/path，剥掉 query、fragment 与 userinfo：OSS 预签名链接、
        //  ?access_token=、https://user:pass@host 这类凭证不能随未捕获异常进日志。
        //  不用 GetLeftPart(UriPartial.Path)——它含整个 authority，会把 user:pass@ 一起留下。
        //  取舍：query 里的非敏感排错信息（如 ?id=）也一并丢失。
        //  相对 / 畸形 URL 走手工截断兜底，绝不抛异常（本方法在异常构造路径上调用）
        //  Keep only scheme://host/path in exception messages so presigned links, ?access_token= and
        //  https://user:pass@host never reach the log. GetLeftPart(UriPartial.Path) keeps the whole
        //  authority including userinfo, so request the components explicitly instead.
        //  Trade-off: non-sensitive query info (?id=) is lost too. Relative / malformed URLs fall back to a
        //  manual cut; this must never throw because it runs while an exception is being constructed
        private static string SanitizeUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return string.Empty;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return uri.GetComponents(
                    UriComponents.Scheme | UriComponents.Host | UriComponents.Port | UriComponents.Path,
                    UriFormat.UriEscaped);

            int cut = url.IndexOfAny(new[] { '?', '#' });
            return cut >= 0 ? url.Substring(0, cut) : url;
        }

        //  反序列化失败收敛为 HttpResponseException：服务端返回 200 + HTML（网关错误页 / 强制门户）
        //  或字段类型不匹配时，业务的 catch (HttpResponseException) 才能命中。
        //  StatusCode 填真实 HTTP 码（0 在本框架里保留给传输层错误，填 0 会误导）；
        //  serializerSettings 原样透传，不覆盖调用方意图
        //  Reduce deserialization failures to HttpResponseException so business catch blocks work on 200 + HTML
        //  (gateway error page / captive portal) or type mismatches. StatusCode carries the real HTTP code
        //  (0 is reserved for transport errors). serializerSettings is passed through untouched
        private static T DeserializeBody<T>(HttpResponse response, string url, JsonSerializerSettings settings)
        {
            try
            {
                return JsonConvert.DeserializeObject<T>(response.Text, settings);
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentNullException)
            {
                //  ArgumentNullException 来自 response.Text 为 null（自定义 IHttpSender 可以返回 null），
                //  它不是 JsonException，漏掉会让这个可替换边界上的坏响应逃逸成未收敛异常
                //  ArgumentNullException comes from a null response.Text (a custom IHttpSender may return null);
                //  it is not a JsonException, so omitting it lets a bad response escape unconverted
                throw new HttpResponseException(
                    response.StatusCode,
                    $"HTTP JSON deserialize failed (Status: {response.StatusCode}, URL: {SanitizeUrl(url)}): {ex.Message}",
                    response.Text);
            }
        }

        // 按文件扩展名解析 MIME 类型，未知扩展名返回 application/octet-stream
        // Resolve the MIME type by file extension; unknown extensions map to application/octet-stream
        private static string GetMimeType(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLower();
            return ext switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                ".mp3" => "audio/mpeg",
                ".wav" => "audio/wav",
                ".ogg" => "audio/ogg",
                ".mp4" => "video/mp4",
                ".avi" => "video/x-msvideo",
                ".mov" => "video/quicktime",
                ".json" => "application/json",
                ".xml" => "application/xml",
                ".pdf" => "application/pdf",
                ".zip" => "application/zip",
                ".txt" => "text/plain",
                ".html" or ".htm" => "text/html",
                ".css" => "text/css",
                ".js" => "application/javascript",
                _ => "application/octet-stream"
            };
        }

        #endregion
    }
}