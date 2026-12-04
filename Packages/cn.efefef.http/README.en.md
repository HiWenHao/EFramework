# EF.Http

HTTP facade: send / cache / retry / settings services are all replaceable; the facade only orchestrates.

---

## Core Concepts

`HttpManager` is the single entry point. It turns calls into `HttpRequest`s and orchestrates them in the order "cache → send"; each of the four services implements its own interface and can be replaced individually or injected together.

- **Sender** `IHttpSender`: defaults to `DefaultHttpSender`, based on `UnityWebRequest`.
- **Cache** `IHttpCache`: defaults to `null` (passthrough, no caching); `MemoryHttpCache` is available in the package.
- **Retry** `IHttpRetryPolicy`: defaults to `HttpRetryPolicy` with `MaxRetries = 0` (no retry).
- **Settings** `IHttpSettings`: defaults to `DefaultHttpSettings`, 30-second timeout and UA `EasyFramework/1.0 (Unity)`.

> Failed requests throw `HttpResponseException`: `StatusCode` is the HTTP status code (0 for network-layer errors), and `ResponseText` is the server error body.

## Features

- **REST**: GET / POST / PUT / DELETE, JSON, multipart forms, file upload and download.
- **Replaceable services**: inject all four at once via `Configure(HttpServices)`, or replace them individually with `SetSender` / `SetCache` / `SetRetryPolicy` / `SetSettings`.
- **Cache & authentication**: only GET/HEAD requests with text results are cacheable; requests carrying authentication headers bypass the cache by default to avoid cross-account data leaks.
- **Retry**: configurable exponential backoff; non-idempotent requests (e.g. POST) are not retried by default to avoid duplicate orders.

## Installation

Add to `Packages/manifest.json`:

```json
"cn.efefef.http": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.http"
```

Dependencies `cn.efefef.core` and `com.unity.nuget.newtonsoft-json` are resolved automatically by the package manager.

## Quick Start

```csharp
using EasyFramework.Http;

// Enable caching on demand (passthrough by default, no caching)
HttpManager.Instance.SetCache(new MemoryHttpCache { MaxEntries = 256 });

// Allow caching for authenticated endpoints on demand
HttpManager.Instance.AddAuthenticatedCacheUrlPrefix("https://api.example.com/profile");

try
{
    string text = await HttpManager.Instance.GetStringAsync(url);
    MyDto dto = await HttpManager.Instance.GetAsync<MyDto>(url);
}
catch (HttpResponseException ex)
{
    // ex.StatusCode: 401 / 403 / 500; 0 for network errors
    // ex.ResponseText: server error body
}
```

---

## API Reference

Public members of `HttpManager`; signatures and comments are taken from the source. Async methods require `await`. Common parameters: `headers` (extra request headers, nullable), `timeout` (timeout override in seconds, null = default), `cancellationToken` (cancellation token).

### Properties

```csharp
/// <summary>Default timeout in seconds, routed to the settings service</summary>
int DefaultTimeout { get; set; }

/// <summary>Default User-Agent header, routed to the settings service</summary>
string DefaultUserAgent { get; set; }

/// <summary>Default headers (in-place edits apply immediately), routed to the settings service</summary>
Dictionary<string, string> DefaultHeaders { get; }

/// <summary>Certificate handler, routed to the settings service</summary>
CertificateHandler CertificateHandler { get; set; }

/// <summary>Retry policy (concrete type for legacy access); null restores the default</summary>
HttpRetryPolicy RetryPolicy { get; set; }

/// <summary>Enable debug log</summary>
bool OpenDebug { get; set; }

/// <summary>
/// Default header names that participate in the cache key (case-insensitive). By default Authorization, Cookie, Accept, Accept-Language, X-Tenant-Id and other headers that affect the response are included;
/// volatile headers such as Date, X-Request-Id and traceparent are excluded.
/// Effective cache key = this whitelist union all headers classified as authentication; the latter cannot be removed.
/// </summary>
IReadOnlyCollection<string> CacheKeyHeaderNames { get; }

/// <summary>
/// Header names treated as authentication (case-insensitive). In addition to this set, custom headers whose names contain token/auth/session/credential/secret/key/bearer/jwt are treated as authentication headers by default;
/// a custom authentication header with none of those fragments (e.g. X-Login) must be registered explicitly with SetAuthenticationHeaders.
/// </summary>
IReadOnlyCollection<string> AuthenticationHeaderNames { get; }

/// <summary>
/// Whether authenticated requests may use the cache. Default false: if any effective request header is classified as authentication, the request bypasses the cache, so no cross-account hits occur.
/// Setting true (or allowing an endpoint via AddAuthenticatedCacheUrlPrefix) forces all authentication header values into the cache key as hashes; the residual risk is a 64-bit hash collision.
/// </summary>
bool AllowAuthenticatedCache { get; set; }

/// <summary>Active sender</summary>
IHttpSender CurrentSender { get; }

/// <summary>Active cache (null = no cache)</summary>
IHttpCache CurrentCache { get; }

/// <summary>Active retry policy</summary>
IHttpRetryPolicy CurrentRetryPolicy { get; }

/// <summary>Active settings</summary>
IHttpSettings CurrentSettings { get; }
```

### GET

```csharp
/// <summary>Async GET request returning text</summary>
/// <param name="url">Request URL</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Response text</returns>
UniTask<string> GetStringAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async GET generic request</summary>
/// <param name="url">Request URL</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="serializerSettings">JSON serializer settings, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Deserialized object of type T</returns>
UniTask<T> GetAsync<T>(string url, Dictionary<string, string> headers = null, JsonSerializerSettings serializerSettings = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async GET texture request</summary>
/// <param name="url">Request URL</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Downloaded texture</returns>
UniTask<Texture2D> GetTextureAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async GET asset bundle request; the caller manages its lifetime</summary>
/// <param name="url">Request URL</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Downloaded asset bundle</returns>
UniTask<AssetBundle> GetAssetBundleAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);
```

### POST

```csharp
/// <summary>Async POST request (raw JSON string)</summary>
/// <param name="url">Request URL</param>
/// <param name="postData">JSON request body</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Response text</returns>
UniTask<string> PostJsonAsync(string url, string postData, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async POST generic request: serializes the body and deserializes the response</summary>
/// <param name="url">Request URL</param>
/// <param name="postData">Request body object</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="serializerSettings">JSON serializer settings, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Deserialized response of type T2</returns>
UniTask<T2> PostJsonAsync<T1, T2>(string url, T1 postData, Dictionary<string, string> headers = null, JsonSerializerSettings serializerSettings = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async POST multipart request</summary>
/// <param name="url">Request URL</param>
/// <param name="formData">Multipart form sections</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Response text</returns>
UniTask<string> PostMultipartAsync(string url, List<IMultipartFormSection> formData, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async POST file upload request</summary>
/// <param name="url">Request URL</param>
/// <param name="filePath">Local file path</param>
/// <param name="fieldName">Form field name, defaults to fileName</param>
/// <param name="additionalFields">Extra form fields, nullable</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Response text; empty on missing file or failure</returns>
UniTask<string> UploadFileAsync(string url, string filePath, string fieldName = "fileName", Dictionary<string, string> additionalFields = null, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);
```

### PUT / DELETE / Download

```csharp
/// <summary>Async PUT request</summary>
/// <param name="url">Request URL</param>
/// <param name="postData">Request body</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Response text</returns>
UniTask<string> PutAsync(string url, string postData, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async DELETE request</summary>
/// <param name="url">Request URL</param>
/// <param name="headers">Extra headers, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Response text</returns>
UniTask<string> DeleteAsync(string url, Dictionary<string, string> headers = null, int? timeout = null, CancellationToken cancellationToken = default);

/// <summary>Async GET file download (returns success, no exception)</summary>
/// <param name="url">Request URL</param>
/// <param name="savePath">Local save path</param>
/// <param name="progress">Download progress callback, nullable</param>
/// <param name="timeout">Timeout override in seconds, null = default</param>
/// <param name="cancellationToken">Cancellation token</param>
/// <returns>Success flag</returns>
UniTask<bool> DownloadFileAsync(string url, string savePath, IProgress<float> progress = null, int? timeout = null, CancellationToken cancellationToken = default);
```

### Service Injection

```csharp
/// <summary>Configure all four HTTP services at once; null falls back to the default implementations</summary>
/// <param name="services">Services bundle</param>
void Configure(HttpServices services);

/// <summary>Restore all package defaults</summary>
void ResetConfigureToDefaults();

/// <summary>Replace the sender</summary>
/// <param name="sender">Downstream sender, null = default DefaultHttpSender</param>
void SetSender(IHttpSender sender);

/// <summary>Replace the cache</summary>
/// <param name="cache">Cache implementation, null = no cache / passthrough (never deletes external persisted data); MemoryHttpCache is available</param>
void SetCache(IHttpCache cache);

/// <summary>Replace the retry policy</summary>
/// <param name="retry">Retry policy, null = default HttpRetryPolicy</param>
void SetRetryPolicy(IHttpRetryPolicy retry);

/// <summary>Replace the settings</summary>
/// <param name="settings">Settings implementation, null = default DefaultHttpSettings</param>
void SetSettings(IHttpSettings settings);
```

### Cache & Authentication Configuration

```csharp
/// <summary>Replace the default header whitelist used by the cache key; null or empty excludes all default headers</summary>
/// <param name="headerNames">Header names</param>
void SetCacheKeyHeaders(IEnumerable<string> headerNames);

/// <summary>Add one default header to the cache key whitelist</summary>
/// <param name="headerName">Header name</param>
void AddCacheKeyHeader(string headerName);

/// <summary>Remove one default header from the cache key whitelist</summary>
/// <param name="headerName">Header name; if the header is also classified as authentication, it still forces its way into the cache key and cannot be removed here</param>
void RemoveCacheKeyHeader(string headerName);

/// <summary>
/// Replace the header set treated as authentication; null or empty disables extra registrations.
/// Headers containing token/auth/session/credential/secret/key/bearer/jwt are still classified conservatively as authentication headers.
/// </summary>
/// <param name="headerNames">Header names</param>
void SetAuthenticationHeaders(IEnumerable<string> headerNames);

/// <summary>Explicitly allow requests to a URL prefix (prefix match) to use the cache while carrying authentication headers</summary>
/// <param name="urlPrefix">URL prefix, e.g. https://api.example.com/profile</param>
void AddAuthenticatedCacheUrlPrefix(string urlPrefix);

/// <summary>Clear the authenticated-cache URL prefix whitelist</summary>
void ClearAuthenticatedCacheUrlPrefixes();
```

---

## Cache & Authentication

- Only **GET/HEAD requests with text results** are cacheable; POST/PUT/DELETE and textures, asset bundles and file downloads always go straight through.
- Cache key = method + URL + ContentType + ordered headers (values hashed) + body hash; tokens never enter the key in plaintext.
- Default cache-key headers: `Authorization`, `Cookie`, `Accept`, `Accept-Language`, `X-Tenant-Id`, etc.; volatile headers such as `Date` and `X-Request-Id` do not participate.
- Authentication headers (including custom headers whose names look like `token` / `auth` / `session` / `credential` / `secret` / `key` / `bearer` / `jwt`) make requests **bypass the cache** by default.
- To cache authenticated endpoints: set `AllowAuthenticatedCache = true` (all authentication header values are hashed into the key), or call `AddAuthenticatedCacheUrlPrefix(urlPrefix)` to allow a prefix; the residual risk is a 64-bit hash collision.
- Adjust cache-key headers with `SetCacheKeyHeaders` / `AddCacheKeyHeader` / `RemoveCacheKeyHeader`; register authentication headers with `SetAuthenticationHeaders`.

## Caveats

- `SetCache(null)` only disables caching; it never deletes any external persisted data.
- `MemoryHttpCache` caches only successful responses with `Result == Text`; `MaxEntries` defaults to 128, values ≤ 0 mean unlimited, and it must be set before `Initialize`.
- `HttpRetryPolicy` defaults to `MaxRetries = 0`; exponential backoff delay = `BaseDelayMs * 2^(attempt-1)`, capped at 30 seconds.
- Non-idempotent requests are not retried by default; enable `AllowRetryOnNonIdempotent` only after confirming the endpoint is idempotent or carries an idempotency key.
- The caller owns the lifetime of the AssetBundle returned by `GetAssetBundleAsync`.
- The caller is responsible for the validity of upload / download paths and write permissions.
