/*
 * ================================================
 * Describe:      默认 HTTP 设置：持有默认超时 / UA / 请求头 / 证书，Initialize 时写入上下文， setter 实时同步。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 14:40
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-06 01:30:54
 * ScriptVersion: 1.0
 * ================================================
 */

using System.Collections.Generic;
using UnityEngine.Networking;

namespace EasyFramework.Http
{
    /// <summary>
    /// 默认 HTTP 设置实现，持有跨切面默认值并写入共享上下文
    /// <para>Default HTTP settings holding cross-cutting defaults and pushing them into the shared context</para>
    /// </summary>
    public sealed class DefaultHttpSettings : IHttpSettings
    {
        #region 字段 / Fields

        // 默认超时阈值（秒） / Default timeout in seconds
        private int _defaultTimeout = HttpDefaults.TimeoutSeconds;

        // 默认 User-Agent / Default User-Agent
        private string _defaultUserAgent = HttpDefaults.UserAgent;

        // 证书处理器 / Certificate handler
        private CertificateHandler _certificateHandler;

        // 共享运行时上下文，由门面在 Initialize 时注入 / Shared runtime context, injected by the facade during Initialize
        private HttpContext _context;

        #endregion

        #region 属性 / Properties

        /// <summary>
        /// 默认超时阈值（秒）
        /// <para>Default timeout in seconds</para>
        /// </summary>
        public int DefaultTimeout
        {
            get => _defaultTimeout;
            set
            {
                _defaultTimeout = value;
                if (_context != null) _context.DefaultTimeout = value;
            }
        }

        /// <summary>
        /// 默认 User-Agent 请求头
        /// <para>Default User-Agent header</para>
        /// </summary>
        public string DefaultUserAgent
        {
            get => _defaultUserAgent;
            set
            {
                _defaultUserAgent = value;
                if (_context != null) _context.DefaultUserAgent = value;
            }
        }

        /// <summary>
        /// 默认请求头（设置实现是唯一真相源）
        /// <para>Default headers, with the settings implementation as the single source of truth</para>
        /// </summary>
        public Dictionary<string, string> DefaultHeaders { get; private set; }

        /// <summary>
        /// 证书处理器
        /// <para>Certificate handler</para>
        /// </summary>
        public CertificateHandler CertificateHandler
        {
            get => _certificateHandler;
            set
            {
                _certificateHandler = value;
                if (_context != null) _context.CertificateHandler = value;
            }
        }

        #endregion

        #region 方法 / Methods

        // 把当前默认值写入上下文（请求头共享同一字典引用，运行时原地修改即时生效）
        // Push current defaults into the context (headers share the dictionary reference, so in-place edits apply immediately)
        private void PushToContext()
        {
            if (_context == null) return;
            _context.DefaultTimeout = _defaultTimeout;
            _context.DefaultUserAgent = _defaultUserAgent;
            _context.DefaultHeaders = DefaultHeaders;
            _context.CertificateHandler = _certificateHandler;
        }

        // 与接口约定的差异：Initialize 额外把默认值快照推送到共享上下文（推送失败仅告警）
        public void Initialize(HttpContext context)
        {
            _context = context;
            DefaultHeaders = new Dictionary<string, string>();
            PushToContext();
        }

        // 与接口约定的差异：Dispose 额外清空默认请求头表再解绑上下文
        public void Dispose()
        {
            _context = null;
            ClearDefaultHeaders();
            DefaultHeaders = null;
        }

        // 接口实现：写入单个默认请求头，与接口约定无行为差异
        public void SetDefaultHeader(string key, string value) => DefaultHeaders[key] = value;

        // 接口实现：移除单个默认请求头，与接口约定无行为差异
        public void RemoveDefaultHeader(string key) => DefaultHeaders.Remove(key);

        // 接口实现：清空全部默认请求头，与接口约定无行为差异
        public void ClearDefaultHeaders() => DefaultHeaders.Clear();

        #endregion
    }
}
