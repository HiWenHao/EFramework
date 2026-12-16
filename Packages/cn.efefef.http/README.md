# EF.Http

HTTP 请求门面：发送 / 缓存 / 重试 / 设置四类服务可替换，门面只做编排。

---

## 核心概念

`HttpManager` 是唯一对外入口。它把调用转成 `HttpRequest`，按「缓存 → 发送」顺序编排；四类服务各自实现接口，可单独替换或一次注入。

- **发送** `IHttpSender`：默认 `DefaultHttpSender`，基于 `UnityWebRequest`。
- **缓存** `IHttpCache`：默认 `null`（直通不缓存）；包内可选 `MemoryHttpCache`。
- **重试** `IHttpRetryPolicy`：默认 `HttpRetryPolicy`，`MaxRetries = 0`（不重试）。
- **设置** `IHttpSettings`：默认 `DefaultHttpSettings`，超时 30 秒、UA `EasyFramework/1.0 (Unity)`。

> 请求失败统一抛 `HttpResponseException`：`StatusCode` 为 HTTP 状态码（网络层错误为 0），`ResponseText` 为服务端错误体。
> `GetAsync<T>` / `PostJsonAsync<TReq,TResp>` 的 JSON **反序列化**失败也收敛为同一异常（保留原 HTTP 状态码，`ResponseText` 为原始响应体），不再逃逸 `JsonException`。
>
> **两个例外**：`UploadFileAsync` 失败返回 `string.Empty`——状态码**与错误体都进日志**（错误体经 `UnityWebRequestException.Message = error + 换行 + body` 拼进异常 Message），但**都不返回给调用方**；`DownloadFileAsync` 失败返回 `false`，门面侧**不记日志**（发送器侧仍有例外：删除临时文件失败会无条件告警，重试告警在 `MaxRetries > 0` 且 `OpenDebug = true` 时输出）。
> 需要按状态码分支或读错误体时，用 `HttpManager.Instance.CurrentSender.SendAsync(new HttpRequest { ... }, token)` 自行读 `HttpResponse`——注意它**绕过门面的缓存与鉴权编排**。
> 取消（`OperationCanceledException`）原样抛出，**但缓存命中路径不检查令牌**：已取消的令牌若命中缓存仍会正常返回数据。

## 特性

- **REST**：GET / POST / PUT / DELETE、JSON、多部份表单、文件上传与下载。
- **服务可替换**：`Configure(HttpServices)` 一次注入四类服务，或 `SetSender` / `SetCache` / `SetRetryPolicy` / `SetSettings` 单项替换。
- **缓存与鉴权**：仅 GET/HEAD 的文本响应可缓存；带鉴权头默认绕过缓存，避免跨账号读串数据。
- **重试**：指数退避可配；非幂等请求（POST 等）默认不重试，避免重复下单。

## 安装

在 `Packages/manifest.json` 中加入：

```json
"cn.efefef.http": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.http"
```

依赖 `cn.efefef.core` 与 `com.unity.nuget.newtonsoft-json` 会由包管理器自动解析。

## 快速开始

```csharp
using EasyFramework.Http;

// 按需启用缓存（默认直通，不缓存）
HttpManager.Instance.SetCache(new MemoryHttpCache { MaxEntries = 256 });

// 按需放行带鉴权接口的缓存
HttpManager.Instance.AddAuthenticatedCacheUrlPrefix("https://api.example.com/profile");

try
{
    string text = await HttpManager.Instance.GetStringAsync(url);
    MyDto dto = await HttpManager.Instance.GetAsync<MyDto>(url);
}
catch (HttpResponseException ex)
{
    // ex.StatusCode: 401 / 403 / 500；网络错误为 0
    // ex.ResponseText: 服务端错误体
}
```

---

## API 参考

以下为 `HttpManager` 的公开成员，签名与注释取自源码。异步方法均需 `await`；共有参数 `headers`（附加请求头，可空）、`timeout`（超时覆盖，秒，null 用默认）、`cancellationToken`（取消令牌）。

### 属性

```csharp
/// <summary>默认超时阈值（秒），路由到设置服务</summary>
int DefaultTimeout { get; set; }

/// <summary>默认 User-Agent 请求头，路由到设置服务</summary>
string DefaultUserAgent { get; set; }

/// <summary>默认请求头（运行时原地修改即时生效），路由到设置服务</summary>
Dictionary<string, string> DefaultHeaders { get; }

/// <summary>证书处理器，路由到设置服务</summary>
CertificateHandler CertificateHandler { get; set; }

/// <summary>
/// 重试策略（具体类型，便于旧代码直接访问字段）；设为 null 恢复默认。
/// 注入自定义 IHttpRetryPolicy 后本属性返回 null——那不是「未配置」，只是类型不匹配；读当前生效策略请用 CurrentRetryPolicy。
/// </summary>
HttpRetryPolicy RetryPolicy { get; set; }

/// <summary>开启调试日志</summary>
bool OpenDebug { get; set; }

/// <summary>
/// 参与缓存键的默认请求头名称（大小写不敏感）。默认含 Authorization、Cookie、Accept、Accept-Language、X-Tenant-Id 等会影响响应内容的头；
/// Date、X-Request-Id、traceparent 等易变头不在白名单内。
/// 实际缓存键 = 本白名单 ∪ 所有被判定为鉴权的头，后者无法被移除。
/// 不含鉴权片段、但会改变响应内容的自定义默认头（如 X-App-Version、X-Platform、X-Channel、X-Region）默认不在白名单内，
/// 启用缓存时须用 AddCacheKeyHeader 显式登记，否则不同版本/平台会互相命中。单次请求的 HttpRequest.Headers 全部参与缓存键，不受此限。
/// </summary>
IReadOnlyCollection<string> CacheKeyHeaderNames { get; }

/// <summary>
/// 被视为「携带鉴权」的请求头名称（大小写不敏感）。除本集合外，头名含 token/auth/session/credential/secret/key/bearer/jwt 的自定义头也默认视为鉴权头；
/// 自定义鉴权头名完全不含上述片段（如 X-Login）时须用 SetAuthenticationHeaders 显式登记。
/// </summary>
IReadOnlyCollection<string> AuthenticationHeaderNames { get; }

/// <summary>
/// 是否允许所有带鉴权请求参与缓存。默认 false：有效请求头中任意一个被判定为鉴权头即绕过缓存，不会跨账号命中。
/// 置 true 或经 AddAuthenticatedCacheUrlPrefix 放行后，所有鉴权头值以哈希强制参与缓存键，残余条件为 64 位哈希碰撞。
/// </summary>
bool AllowAuthenticatedCache { get; set; }

/// <summary>当前生效的发送实现</summary>
IHttpSender CurrentSender { get; }

/// <summary>当前生效的缓存实现（null = 不缓存）</summary>
IHttpCache CurrentCache { get; }

/// <summary>当前生效的重试策略</summary>
IHttpRetryPolicy CurrentRetryPolicy { get; }

/// <summary>当前生效的设置实现</summary>
IHttpSettings CurrentSettings { get; }
```

### GET

```csharp
/// <summary>异步 Get 请求，返回文本</summary>
/// <param name="url">请求地址</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本</returns>
UniTask<string> GetStringAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Get 泛型请求</summary>
/// <param name="url">请求地址</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="serializerSettings">JSON 序列化设置，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>反序列化后的 T 对象</returns>
UniTask<T> GetAsync<T>(string url, Dictionary<string, string> headers = null, JsonSerializerSettings serializerSettings = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Get 纹理请求</summary>
/// <param name="url">请求地址</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>下载的纹理</returns>
UniTask<Texture2D> GetTextureAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Get 资源包请求；生命周期由调用方管理</summary>
/// <param name="url">请求地址</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>下载的资源包</returns>
UniTask<AssetBundle> GetAssetBundleAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);
```

### POST

```csharp
/// <summary>异步 Post 请求（JSON 字符串）</summary>
/// <param name="url">请求地址</param>
/// <param name="postData">JSON 请求体</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本</returns>
UniTask<string> PostJsonAsync(string url, string postData, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Post 泛型请求：序列化请求体、反序列化响应</summary>
/// <param name="url">请求地址</param>
/// <param name="postData">请求体对象</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="serializerSettings">JSON 序列化设置，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>反序列化后的 T2 对象</returns>
UniTask<T2> PostJsonAsync<T1, T2>(string url, T1 postData, Dictionary<string, string> headers = null, JsonSerializerSettings serializerSettings = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Post 多部份请求</summary>
/// <param name="url">请求地址</param>
/// <param name="formData">多部份表单内容</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本</returns>
UniTask<string> PostMultipartAsync(string url, List<IMultipartFormSection> formData, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>
/// 异步 Post 上传文件请求。整个文件读进托管堆，峰值内存约为文件大小的 2 倍；
/// 大文件请自行分片上传（MultipartFormFileSection 不支持流式）。
/// </summary>
/// <param name="url">请求地址</param>
/// <param name="filePath">本地文件路径</param>
/// <param name="fieldName">表单字段名，默认 fileName</param>
/// <param name="additionalFields">附加表单字段，可空</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本；文件不存在或失败返回空（状态码与错误体都进日志，都不返回给调用方）</returns>
UniTask<string> UploadFileAsync(string url, string filePath, string fieldName = "fileName", Dictionary<string, string> additionalFields = null, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);
```

### PUT / DELETE / 下载

```csharp
/// <summary>异步 Put 请求</summary>
/// <param name="url">请求地址</param>
/// <param name="postData">请求体</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本</returns>
UniTask<string> PutAsync(string url, string postData, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Delete 请求</summary>
/// <param name="url">请求地址</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本</returns>
UniTask<string> DeleteAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>异步 Get 文件下载请求（HTTP 层失败返回 false 不抛异常；非法保存路径等请求构造期错误不在此保证内）</summary>
/// <param name="url">请求地址</param>
/// <param name="savePath">本地保存路径</param>
/// <param name="progress">下载进度回调，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>是否成功</returns>
UniTask<bool> DownloadFileAsync(string url, string savePath, IProgress<float> progress = null, int? timeout = null, CancellationToken cancellationToken = default);
```

### 服务注入

```csharp
/// <summary>一次性配置四类服务；services 为空则回归默认实现</summary>
/// <param name="services">四类服务配置包</param>
void Configure(HttpServices services);

/// <summary>恢复全部默认实现</summary>
void ResetConfigureToDefaults();

/// <summary>替换发送实现</summary>
/// <param name="sender">下游发送器，null = 默认 DefaultHttpSender</param>
void SetSender(IHttpSender sender);

/// <summary>替换缓存实现</summary>
/// <param name="cache">缓存实现，null = 不缓存 / 直通且不删除任何外部持久化数据，可用 MemoryHttpCache</param>
void SetCache(IHttpCache cache);

/// <summary>替换重试策略</summary>
/// <param name="retry">重试策略，null = 默认 HttpRetryPolicy</param>
void SetRetryPolicy(IHttpRetryPolicy retry);

/// <summary>替换设置实现</summary>
/// <param name="settings">设置实现，null = 默认 DefaultHttpSettings</param>
void SetSettings(IHttpSettings settings);
```

### 缓存与鉴权配置

```csharp
/// <summary>替换参与缓存键的默认请求头白名单；null 或空集合表示不把任何默认头纳入缓存键</summary>
/// <param name="headerNames">请求头名称集合</param>
void SetCacheKeyHeaders(IEnumerable<string> headerNames);

/// <summary>追加一个参与缓存键的默认请求头</summary>
/// <param name="headerName">请求头名称</param>
void AddCacheKeyHeader(string headerName);

/// <summary>从缓存键白名单移除一个默认请求头</summary>
/// <param name="headerName">请求头名称；若该头同时被判定为鉴权头，仍强制参与缓存键，无法通过本方法移除</param>
void RemoveCacheKeyHeader(string headerName);

/// <summary>
/// 替换被视为鉴权的请求头集合；null 或空集合表示不再额外登记。
/// 头名含 token/auth/session/credential/secret/key/bearer/jwt 的仍按保守规则视为鉴权头。
/// </summary>
/// <param name="headerNames">请求头名称集合</param>
void SetAuthenticationHeaders(IEnumerable<string> headerNames);

/// <summary>显式允许某个接口（按 URL 前缀匹配）携带鉴权头时参与缓存</summary>
/// <param name="urlPrefix">URL 前缀，如 https://api.example.com/profile</param>
void AddAuthenticatedCacheUrlPrefix(string urlPrefix);

/// <summary>清空带鉴权缓存接口白名单</summary>
void ClearAuthenticatedCacheUrlPrefixes();
```

---

## 缓存与鉴权

- 只有 **GET/HEAD 且结果为文本** 的请求可进缓存；POST/PUT/DELETE 与纹理、资源包、文件下载一律直发。
- 缓存键 = 方法 + URL + ContentType + 有序请求头（值做哈希） + 请求体哈希；token 等敏感值不以明文入键。
- 默认参与缓存键的头：`Authorization`、`Cookie`、`Accept`、`Accept-Language`、`X-Tenant-Id` 等；`Date`、`X-Request-Id` 等易变头不参与。
- 鉴权头（含 `token` / `auth` / `session` / `credential` / `secret` / `key` / `bearer` / `jwt` 形态的自定义头）默认让请求**绕过缓存**。
- 需要缓存带鉴权接口时：`AllowAuthenticatedCache = true`（所有鉴权头值哈希入键），或 `AddAuthenticatedCacheUrlPrefix(urlPrefix)` 按前缀放行；残余风险为 64 位哈希碰撞。
- 调整缓存键头：`SetCacheKeyHeaders` / `AddCacheKeyHeader` / `RemoveCacheKeyHeader`；登记鉴权头：`SetAuthenticationHeaders`。
- 不含鉴权片段但会改变响应内容的自定义默认头（`X-App-Version`、`X-Platform`、`X-Channel`、`X-Region` 等）**默认不参与缓存键**，启用缓存时须 `AddCacheKeyHeader` 显式登记。

## 边界与注意

- `SetCache(null)` 只关闭缓存，不删除任何外部持久化数据。
- `MemoryHttpCache` 只缓存成功且 `Result == Text` 的响应；`MaxEntries` 默认 128，≤0 不限，需在 `Initialize` 前设置。
- `MemoryHttpCache.Ttl` 默认 `TimeSpan.Zero` = **永不过期**；设为正值后超期条目在下次命中时移除并重新请求。计时用 `DateTime.UtcNow`，系统时钟回拨会让条目提前或延后过期，需要单调时钟请自行实现 `IHttpCache`。
- `MemoryHttpCache` 命中与写入都返回**浅拷贝**：改返回值的字段不会污染缓存，但 `Bytes` 数组仍共享引用，**原地改写数组元素仍会污染缓存**。彻底隔离需克隆数组，代价是每次命中多付一份完整响应体内存，本包不做此取舍。门面没有返回 `HttpResponse` 的公开 API，此保护针对直接持有 `IHttpCache` 的调用方。
- `MemoryHttpCache.Clear(key)` 按键失效单条；该方法**只在具体类上**，`CurrentCache` 返回 `IHttpCache` 需先强转。键由门面生成，业务通常用无参 `Clear()` 全清。
- `Configure(HttpServices)` 是**整体替换**而非逐字段合并：未赋值的字段回落到默认实现（`Cache` 回落为不缓存）。`Init` 之前调用会覆盖先前的 `Set*` 注入并给出告警。
- `Result` 为 `Texture` / `AssetBundle` / `File` 时**固定 GET 且不带请求体**，`Method` 与 `Body` 会被忽略（只告警，不改行为）。
- `Method` 字符串原样发送，而 HTTP 方法名**大小写敏感**：请传 `"GET"` / `"POST"` 等大写形式。重试的幂等判定大小写**不**敏感、缓存的幂等判定大小写敏感，所以 `"get"` 会被当作幂等方法参与重试，却**不会**进缓存，服务端也可能直接拒绝。
- `HttpRetryPolicy` 默认 `MaxRetries = 0`；指数退避延迟 = `BaseDelayMs * 2^(attempt-1)`，上限 30 秒。
- 重试只针对可恢复失败：网络错误（无 HTTP 状态）、5xx、408、429；4xx 客户端错误不重试。
- 非幂等请求默认不重试；确认接口幂等或携带幂等键后再开启 `AllowRetryOnNonIdempotent`。
- `GetAsync<T>` / `PostJsonAsync<TReq,TResp>` 的**反序列化**失败抛 `HttpResponseException`；收敛 `JsonException` 与 `ArgumentNullException`（后者来自 `Text` 为 null），自定义 `JsonConverter` 抛出的其它异常仍会逃逸。**空响应体（`""`，如 204）只有引用类型返回 `default(T)`；值类型会抛 `HttpResponseException`**（Newtonsoft 无法把空串转成值类型）。`PostJsonAsync` 的**序列化**失败仍抛 `JsonException`（请求尚未发出，无 HTTP 状态码可附）。
- `UploadFileAsync` 把整个文件读进托管堆，峰值内存约文件大小 2 倍；大文件自行分片。
- `GetAssetBundleAsync` 返回的 AssetBundle 生命周期由调用方管理。
- 文件下载先写 `.efdownload` 临时文件，成功后改名到目标路径；失败 / 取消删除临时文件，目标路径不会残留半截文件。收尾改名失败按下载失败处理。**支持 `File.Replace` 的平台上旧目标文件保持完好；回退到覆盖式复制的平台（`PlatformNotSupportedException`）不保证**——那条回退路径会先截断目标。
- 上传 / 下载路径的合法性与写入权限由调用方负责。
- 异常 **Message** 里的请求 URL 在**可解析为绝对 URI 时**已剥掉 query、fragment 与 `user:pass@`，预签名链接 / `?access_token=` 不会进日志；`Uri.TryCreate` 失败的手工兜底**只截到 `?`/`#`，不剥 userinfo**。**`HttpResponseException.ResponseText` 未脱敏**——服务端错误体里可能含完整预签名 URL，打印它仍会泄漏。
- 发送器侧的诊断告警（重试、被忽略的 Method/Body、请求构造失败）经 `OpenDebug` 门控，**默认 `false` 即静默**；需要排查时先 `HttpManager.Instance.OpenDebug = true`。临时文件删除失败与收尾改名失败**不走该开关**，但仍受 EF 全局日志开关（`D` 的初始化参数）控制——与 `HttpManager.OpenDebug` 是两套开关。
