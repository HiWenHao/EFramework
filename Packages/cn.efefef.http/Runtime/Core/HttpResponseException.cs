/*
 * ================================================
 * Describe:      HTTP 请求失败异常。携带 HTTP 状态码与服务端错误响应体，
 *                业务层可据此区分 401 / 403 / 500 等错误并读取错误详情。
 * Author:        Alvin8412
 * CreationTime:  2026-12-04 04:30
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-12-04 04:30
 * ScriptVersion: 1.0
 * ================================================
 */

namespace EasyFramework.Http
{
    /// <summary>
    /// HTTP 请求失败异常，携带状态码与服务端错误响应体，业务层可按 <see cref="StatusCode"/> 区分 401/500 等错误
    /// <para>HTTP failure exception carrying the status code and the server error body, so business code can
    /// distinguish 401 / 403 / 500 etc. via <see cref="StatusCode"/></para>
    /// </summary>
    public sealed class HttpResponseException : System.Exception
    {
        /// <summary>
        /// HTTP 状态码；网络层错误（请求未到达服务端）时为 0
        /// <para>HTTP status code; 0 when the failure happened at the transport level (request never reached the server)</para>
        /// </summary>
        public long StatusCode { get; }

        /// <summary>
        /// 服务端错误响应体（可能为空）
        /// <para>Server error response body (may be empty)</para>
        /// </summary>
        public string ResponseText { get; }

        /// <summary>
        /// 构造 HTTP 请求失败异常
        /// <para>Create an HTTP failure exception</para>
        /// </summary>
        /// <param name="statusCode">HTTP 状态码（网络错误为 0） <para>HTTP status code (0 for transport errors)</para></param>
        /// <param name="message">异常描述 <para>Exception message</para></param>
        /// <param name="responseText">服务端错误响应体 <para>Server error response body</para></param>
        public HttpResponseException(long statusCode, string message, string responseText) : base(message)
        {
            StatusCode = statusCode;
            ResponseText = responseText;
        }
    }
}