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

/// <summary>重试策略（具体类型，便于旧代码直接访问字段）；设为 null 恢复默认</summary>
HttpRetryPolicy RetryPolicy { get; set; }

/// <summary>开启调试日志</summary>
bool OpenDebug { get; set; }

/// <summary>
/// 参与缓存键的默认请求头名称（大小写不敏感）。默认含 Authorization、Cookie、Accept、Accept-Language、X-Tenant-Id 等会影响响应内容的头；
/// Date、X-Request-Id、traceparent 等易变头不在白名单内。
/// 实际缓存键 = 本白名单 ∪ 所有被判定为鉴权的头，后者无法被移除。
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

/// <summary>异步 Post 上传文件请求</summary>
/// <param name="url">请求地址</param>
/// <param name="filePath">本地文件路径</param>
/// <param name="fieldName">表单字段名，默认 fileName</param>
/// <param name="additionalFields">附加表单字段，可空</param>
/// <param name="headers">附加请求头，可空</param>
/// <param name="timeout">超时覆盖（秒），null 用默认</param>
/// <param name="cancellationToken">取消令牌</param>
/// <returns>响应文本；文件不存在或失败返回空</returns>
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

/// <summary>异步 Get 文件下载请求（返回是否成功，不抛异常）</summary>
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

## 边界与注意

- `SetCache(null)` 只关闭缓存，不删除任何外部持久化数据。
- `MemoryHttpCache` 只缓存成功且 `Result == Text` 的响应；`MaxEntries` 默认 128，≤0 不限，需在 `Initialize` 前设置。
- `HttpRetryPolicy` 默认 `MaxRetries = 0`；指数退避延迟 = `BaseDelayMs * 2^(attempt-1)`，上限 30 秒。
- 非幂等请求默认不重试；确认接口幂等或携带幂等键后再开启 `AllowRetryOnNonIdempotent`。
- `GetAssetBundleAsync` 返回的 AssetBundle 生命周期由调用方管理。
- 上传 / 下载路径的合法性与写入权限由调用方负责。
