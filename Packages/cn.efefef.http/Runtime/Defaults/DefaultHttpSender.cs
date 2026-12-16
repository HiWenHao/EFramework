/*
 * ================================================
 * Describe:        默认 HTTP 发送器：基于 UnityWebRequest 执行请求，按上下文应用默认值并套用重试策略。
 *                  只认识 HttpContext，不认识缓存与设置，替换实现不影响其它服务。
 * Author:          Alvin8412
 * CreationTime:    2026-11-13 14:40
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 11:38:28
 * ScriptVersion:   0.2
 * ================================================
 */

using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.Networking;

namespace EasyFramework.Http
{
    /// <summary>
    /// 默认 HTTP 发送器，使用 <see cref="UnityWebRequest"/> 执行请求
    /// <para>Default HTTP sender using <see cref="UnityWebRequest"/></para>
    /// </summary>
    public sealed class DefaultHttpSender : IHttpSender
    {
        #region 字段 / Fields

        // 共享运行时上下文，仅用于读取默认值与重试策略 / Shared runtime context, used only to read defaults and the retry policy
        private HttpContext _context;

        //  文件下载临时后缀：先写临时文件，成功后改名到目标路径，失败/取消时删除
        //  Temp suffix for file downloads: write to a temp file, rename on success, delete on failure/cancel
        private const string DownloadTempSuffix = ".efdownload";

        #endregion

        #region 方法 / Methods

        // 按重试策略循环发送，达到上限后返回最后一次结果 / Send in a retry loop, returning the last result when the limit is reached
        private async UniTask<HttpResponse> SendWithRetryAsync(HttpRequest request, CancellationToken token)
        {
            var policy = _context?.RetryPolicy;
            int max = policy?.MaxRetries ?? 0;

            //  非幂等方法（POST 等）默认禁止自动重试：重发可能造成重复下单 / 重复支付。
            //  仅幂等方法（GET/HEAD/PUT/DELETE）或显式开启 AllowRetryOnNonIdempotent 的请求参与重试
            if (!IsRetryAllowed(request))
                max = 0;

            int attempt = 0;
            while (true)
            {
                // 取消即退出：不在取消态下发起（或重试）任何请求
                token.ThrowIfCancellationRequested();

                attempt++;
                var response = await SendOnceAsync(request, token);
                if (response.IsSuccess || attempt > max || !IsRetriable(response))
                    return response;

                int delay = policy?.DelayMs(attempt) ?? 0;
                _context?.Warn?.Invoke($"Retrying request (attempt {attempt}/{max}, status {response.StatusCode}, delay {delay}ms).");
                if (delay > 0)
                    await UniTask.Delay(delay, cancellationToken: token);
            }
        }

        // 仅对可恢复失败重试：网络错误（无 HTTP 状态）/5xx 服务端错误/408 超时/429 限流。
        // 4xx 客户端错误（401/403/404 等）重试无意义，只会制造重试风暴
        // Retry only recoverable failures: network errors (no HTTP status) / 5xx / 408 timeout / 429 throttling.
        // 4xx client errors (401/403/404) are pointless to retry and only cause retry storms
        private static bool IsRetriable(HttpResponse response)
        {
            long code = response.StatusCode;

            return code switch
            {
                <= 0 or >= 500 and <= 599 => true,
                _ => code is 408 or 429
            };
        }

        //  判断请求是否允许自动重试：幂等方法（GET/HEAD/PUT/DELETE）默认允许；
        //  POST 等非幂等方法（含 FormSections 表单路径，固定为 POST）必须显式开启
        //  HttpRequest.AllowRetryOnNonIdempotent，避免写请求被执行多次
        //  Whether the request may auto-retry: idempotent methods (GET/HEAD/PUT/DELETE) retry by default;
        //  non-idempotent methods (POST, incl. the FormSections path which is always POST) must explicitly enable
        //  HttpRequest.AllowRetryOnNonIdempotent to avoid executing writes multiple times
        private static bool IsRetryAllowed(HttpRequest request)
        {
            if (request.FormSections != null)
                return request.AllowRetryOnNonIdempotent;

            if (string.Equals(request.Method, UnityWebRequest.kHttpVerbGET, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(request.Method, UnityWebRequest.kHttpVerbHEAD, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(request.Method, UnityWebRequest.kHttpVerbPUT, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(request.Method, UnityWebRequest.kHttpVerbDELETE, StringComparison.OrdinalIgnoreCase))
                return true;

            return request.AllowRetryOnNonIdempotent;
        }

        // 单次发送：构建请求 → 应用默认值 → 发送 → 收敛为 HttpResponse
        // One send pass: build the request → apply defaults → send → reduce to an HttpResponse
        private async UniTask<HttpResponse> SendOnceAsync(HttpRequest request, CancellationToken token)
        {
            using var uwr = BuildRequest(request);
            if (uwr == null)
            {
                //  不带 URL：预签名链接 / ?access_token= 不能进日志（与门面 ThrowIfFailed 的脱敏口径一致）
                //  No URL here: presigned links / ?access_token= must not reach the log (same rule as the facade's ThrowIfFailed)
                _context?.Warn?.Invoke($"Failed to build request (Result: {request.Result}, Method: {request.Method}).");
                return new HttpResponse { IsSuccess = false, Error = "Failed to build request" };
            }

            ApplyDefaults(uwr, request);

            try
            {
                if (request.Progress != null)
                    await uwr.SendWebRequest().ToUniTask(progress: request.Progress, cancellationToken: token);
                else
                    await uwr.SendWebRequest().ToUniTask(cancellationToken: token);

                return BuildResponse(uwr, request);
            }
            catch (UnityWebRequestException e)
            {
                //  保留服务端错误体与状态码：业务层可读取 4xx/5xx 响应中的错误信息并区分处理
                var response = new HttpResponse { IsSuccess = false, Error = e.Message, StatusCode = e.ResponseCode };
                if (!string.IsNullOrEmpty(e.Text))
                    response.Text = e.Text;

                DeleteDownloadTempFile(request);
                return response;
            }
            catch (OperationCanceledException)
            {
                // 取消是调用方主动行为：删除半截临时文件后原样透传
                DeleteDownloadTempFile(request);
                throw;
            }
        }

        // 按 ResultKind 与请求体构建 UnityWebRequest / Build the UnityWebRequest from the ResultKind and request body
        private UnityWebRequest BuildRequest(HttpRequest request)
        {
            //  Texture / AssetBundle / File 三个分支固定 GET 且不带请求体，Method / Body / FormSections 会被忽略。
            //  只告警不改行为：改成失败响应会把当前能跑的自定义请求构造路径打断。
            //  只判这三个枚举值：越界值会落到 default 的 Text 分支，那里反而会用调用方的 Method / Body
            //  The Texture / AssetBundle / File branches are always GET without a body, so Method / Body /
            //  FormSections are ignored. Warn only, never change behavior: failing here would break custom
            //  request-construction paths that work today. Out-of-range values fall through to the Text branch,
            //  which does honour Method / Body, so they must not be warned about
            bool fixedGet = request.Result == HttpRequest.ResultKind.Texture
                            || request.Result == HttpRequest.ResultKind.AssetBundle
                            || request.Result == HttpRequest.ResultKind.File;
            if (fixedGet &&
                (!string.Equals(request.Method, UnityWebRequest.kHttpVerbGET, StringComparison.OrdinalIgnoreCase) ||
                 request.Body != null || request.FormSections != null))
                _context?.Warn?.Invoke($"Result={request.Result} is always GET without a body; Method / Body / FormSections are ignored.");

            switch (request.Result)
            {
                case HttpRequest.ResultKind.File:
                    //  文件下载写入临时文件而非目标路径，成功后再改名，
                    //  保证目标路径上不会残留失败/取消产生的半截文件
                    var fileRequest = new UnityWebRequest(request.Url, UnityWebRequest.kHttpVerbGET)
                    {
                        downloadHandler = new DownloadHandlerFile(request.SavePath + DownloadTempSuffix)
                    };
                    return fileRequest;

                case HttpRequest.ResultKind.Texture:
                    return UnityWebRequestTexture.GetTexture(request.Url);

                case HttpRequest.ResultKind.AssetBundle:
                    return UnityWebRequestAssetBundle.GetAssetBundle(request.Url);

                case HttpRequest.ResultKind.Text:
                default:
                    if (request.FormSections != null)
                        return UnityWebRequest.Post(request.Url, request.FormSections);

                    var uwr = new UnityWebRequest(request.Url, request.Method)
                    {
                        downloadHandler = new DownloadHandlerBuffer()
                    };

                    if (request.Body != null)
                    {
                        uwr.uploadHandler = new UploadHandlerRaw(request.Body);
                        if (!string.IsNullOrEmpty(request.ContentType))
                            uwr.SetRequestHeader("Content-Type", request.ContentType);
                    }

                    return uwr;
            }
        }

        // 应用来自上下文的默认值与单次请求头覆盖 / Apply context defaults and per-request header overrides
        private void ApplyDefaults(UnityWebRequest uwr, HttpRequest request)
        {
            //  上下文缺失（未初始化 / 已退出）也必须保底超时：UnityWebRequest 默认 timeout = 0
            //  表示无限等待。兜底值取包内默认设置，避免请求无限挂起
            uwr.timeout = request.TimeoutOverride ?? _context?.DefaultTimeout ?? HttpDefaults.TimeoutSeconds;

            if (_context == null) return;

            uwr.SetRequestHeader("User-Agent", _context.DefaultUserAgent);

            if (_context.DefaultHeaders != null)
                foreach (var kv in _context.DefaultHeaders)
                    uwr.SetRequestHeader(kv.Key, kv.Value);

            if (request.Headers != null)
                foreach (var kv in request.Headers)
                    uwr.SetRequestHeader(kv.Key, kv.Value);

            if (_context.CertificateHandler == null) return;
            uwr.certificateHandler = _context.CertificateHandler;
            // 共享的 CertificateHandler 不能随单个请求 Dispose 被销毁，
            // 否则第一个请求结束后，所有并发/后续请求都拿到已释放的 handler
            uwr.disposeCertificateHandlerOnDispose = false;
        }

        // 把各类 DownloadHandler 的结果收敛到统一响应 / Reduce download-handler results into the unified response
        private static HttpResponse BuildResponse(UnityWebRequest uwr, HttpRequest request)
        {
            var response = new HttpResponse
            {
                IsSuccess = uwr.result == UnityWebRequest.Result.Success,
                StatusCode = uwr.responseCode
            };

            if (!response.IsSuccess)
                response.Error = uwr.error;

            switch (request.Result)
            {
                case HttpRequest.ResultKind.Texture:
                    response.Texture = response.IsSuccess ? DownloadHandlerTexture.GetContent(uwr) : null;
                    break;

                case HttpRequest.ResultKind.AssetBundle:
                    response.Bundle = response.IsSuccess ? DownloadHandlerAssetBundle.GetContent(uwr) : null;
                    break;

                case HttpRequest.ResultKind.File:
                    if (response.IsSuccess && !FinalizeSuccessFileDownload(request))
                    {
                        response.IsSuccess = false;
                        response.Error = $"Failed to finalize download: {request.SavePath}";
                    }

                    response.SavePath = request.SavePath;
                    break;

                case HttpRequest.ResultKind.Text:
                default:
                    if (uwr.downloadHandler is DownloadHandlerBuffer buffer)
                    {
                        response.Bytes = buffer.data;
                        response.Text = buffer.text;
                    }

                    break;
            }

            return response;
        }

        //  下载成功收尾：临时文件替换到目标路径。收尾失败（磁盘满/目标被占用等 IO 异常）
        //  按下载失败处理：保留临时文件并转成失败响应。目标文件是否完好取决于平台：
        //  支持 File.Replace 时旧目标保持完好；回退到 File.Copy(..., true) 的平台会先截断目标
        //  Finalize a successful download: rename the temp file onto the target path. A finalize failure
        //  (disk full / target locked) is treated as download failure: keep the temp file, return failure.
        //  Whether the target survives depends on the platform: File.Replace leaves it intact, while the
        //  File.Copy(..., true) fallback truncates it first
        private static bool FinalizeSuccessFileDownload(HttpRequest request)
        {
            if (string.IsNullOrEmpty(request.SavePath))
                return true;

            string tempPath = request.SavePath + DownloadTempSuffix;
            if (!File.Exists(tempPath))
                return true;

            try
            {
                FileToolkit.ReplaceTempFile(tempPath, request.SavePath);
                return true;
            }
            catch (Exception e)
            {
                D.Error($"[ Http ] Failed to finalize download; temp file kept, target may be truncated on copy-fallback platforms: {request.SavePath} ({e.Message})");
                return false;
            }
        }

        //  下载失败/取消收尾：删除半截临时文件，防止下次被当成完整文件使用
        //  Failure/cancel cleanup: delete the partial temp file so it is never mistaken for a complete one
        private static void DeleteDownloadTempFile(HttpRequest request)
        {
            if (request.Result != HttpRequest.ResultKind.File || string.IsNullOrEmpty(request.SavePath))
                return;

            string tempPath = request.SavePath + DownloadTempSuffix;
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception e)
            {
                //  删除失败（文件被占用 / 目录只读等）不影响主流程：目标路径始终不会有半截文件。
                //  必须捕 Exception 而非 IOException：UnauthorizedAccessException 会顶替原始下载失败原因，
                //  在取消分支里还会把「取消」变成「权限异常」。
                //  用无条件 D.Warning 而非 _context.Warn：残留 .efdownload 是运维问题，
                //  不该被 OpenDebug 默认关掉（与同文件收尾失败的无条件 D.Error 口径一致）
                //  Cleanup failure (file locked / read-only directory) never affects the main flow: the target path
                //  never holds a partial file. Catch Exception, not IOException: UnauthorizedAccessException would
                //  replace the original download failure, and turn a cancellation into a permission error.
                //  Unconditional D.Warning, not _context.Warn: a leftover .efdownload is an ops issue and must not
                //  be silenced by the default OpenDebug = false
                D.Warning($"[ Http ] Failed to delete download temp file: {tempPath} ({e.Message})");
            }
        }

        // 接口实现：绑定共享上下文，与接口约定无行为差异
        public void Initialize(HttpContext context) => _context = context;

        // 接口实现：解绑上下文引用，与接口约定无行为差异
        public void Dispose() => _context = null;

        // 与接口约定的差异：内部套用重试策略（幂等方法默认参与，POST 需显式开启 AllowRetryOnNonIdempotent）；空 URL 直接返回失败响应不抛异常
        public UniTask<HttpResponse> SendAsync(HttpRequest request, CancellationToken token)
        {
            return string.IsNullOrWhiteSpace(request?.Url)
                ? UniTask.FromResult(new HttpResponse { IsSuccess = false, Error = "Empty URL" })
                : SendWithRetryAsync(request, token);
        }

        #endregion
    }
}