---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Http 网络请求时使用，覆盖 HttpManager 门面、GET/POST/PUT/DELETE、上传下载、缓存与鉴权、重试与超时、四类可替换服务。输入是 Packages/cn.efefef.http 下的 C# 代码或接口需求，输出符合框架约定的请求代码与修复方案。不用于非 EF 的 UnityWebRequest 直连或第三方网络库任务。"
applyTo: "Packages/cn.efefef.http/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-http/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Http 使用技能

面向任何 AI 编码工具的可执行指南。目标：在本仓库中用 EF.Http 正确发起、修改、排查网络请求，不绕过门面编排，不踩缓存 / 鉴权 / 重试的坑。

所有路径均为仓库根目录相对路径。权威文档：`Packages/cn.efefef.http/README.md`（含完整 API 签名）。本技能给出心智模型、硬性规则和落地流程；API 细节以 README 和源码为准，拿不准时先读源码再写代码。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.http`（纯 Runtime，无 Editor 目录）
- 命名空间：`EasyFramework.Http`
- 异步模型：`Cysharp.Threading.Tasks.UniTask`，所有请求 API 都要 `await`
- 依赖程序集：业务 asmdef 需引用 `EF.Http`
- 包依赖：`cn.efefef.core`、`com.unity.nuget.newtonsoft-json`
- 入口类：`HttpManager.Instance`（`[Manager(Order = 89100)]`，`MonoSingleton`）

## 2. 心智模型

1. `HttpManager.Instance` 是唯一对外入口，只做编排：`缓存 → 发送`；网络细节在发送器里。
2. 四类服务各自实现接口，可单项 `Set*` 替换或 `Configure(HttpServices)` 一次性注入：

| 服务 | 接口 | 默认实现 | 默认行为 |
| --- | --- | --- | --- |
| 发送 | `IHttpSender` | `DefaultHttpSender` | 基于 `UnityWebRequest` |
| 缓存 | `IHttpCache` | 无（`null`） | 直通不缓存；包内可选 `MemoryHttpCache` |
| 重试 | `IHttpRetryPolicy` | `HttpRetryPolicy` | `MaxRetries = 0`（不重试） |
| 设置 | `IHttpSettings` | `DefaultHttpSettings` | 超时 30 秒、UA `EasyFramework/1.0 (Unity)` |

3. `HttpRequest` 是门面与发送器之间的统一契约；`HttpResponse` 是发送结果；失败统一抛 `HttpResponseException`。
4. 所有公开请求方法（`GetStringAsync` / `GetAsync<T>` / `GetTextureAsync` / `GetAssetBundleAsync` / `PostJsonAsync` / `PostJsonAsync<T1,T2>` / `PostMultipartAsync` / `UploadFileAsync` / `PutAsync` / `DeleteAsync` / `DownloadFileAsync`）最终都构建 `HttpRequest` 走同一条编排路径。
5. 服务注入在 `Init` 之前到达会被暂存，`Init` 完成后补应用；`Init` 之前调用 `Configure` 会覆盖先前的 `Set*` 注入并告警。

## 3. 硬性规则（不可违反）

- 请求失败统一抛 `HttpResponseException`：`StatusCode` 为 HTTP 状态码，**网络层错误为 0**；`ResponseText` 为服务端错误体。不要按 `UnityWebRequest.result` / `WebException` 写分支。
- 两个例外不抛异常：`UploadFileAsync` 失败返回 `string.Empty`（状态码与错误体**都不返回**，只进日志）；`DownloadFileAsync` 失败返回 `false`。
- 需要按状态码分支或读错误体时，用 `HttpManager.Instance.CurrentSender.SendAsync(new HttpRequest { ... }, token)` 自行读 `HttpResponse` —— 它**绕过门面的缓存与鉴权编排**，不要用它替代常规请求。
- 取消（`OperationCanceledException`）原样抛出；**缓存命中路径不检查令牌**，已取消的令牌命中缓存仍会返回数据。
- 方法名**大小写敏感**：`HttpRequest.Method` 必须传大写 `"GET"` / `"POST"` / `"PUT"` / `"DELETE"`。小写 `"get"` 会被重试当作幂等（大小写不敏感），却**不会**进缓存（大小写敏感），服务端也可能直接拒绝。
- 只有 **GET/HEAD 且 `Result == Text`** 的请求可缓存；POST/PUT/DELETE 与纹理、资源包、文件下载一律直发。
- 带鉴权头（含 `token` / `auth` / `session` / `credential` / `secret` / `key` / `bearer` / `jwt` 片段的自定义头）的请求**默认绕过缓存**；要缓存必须显式 `AllowAuthenticatedCache = true` 或 `AddAuthenticatedCacheUrlPrefix(urlPrefix)`。
- 非幂等请求（POST 等）默认**不重试**；确认接口幂等或携带幂等键后才设 `AllowRetryOnNonIdempotent = true`。
- `GetAsync<T>` / `PostJsonAsync<T1,T2>` 的**反序列化**失败收敛为 `HttpResponseException`（保留原 HTTP 状态码，`ResponseText` 为原始响应体）；`PostJsonAsync` 的**序列化**失败仍抛 `JsonException`。
- 空响应体（`""`，如 204）只有引用类型返回 `default(T)`；值类型会抛 `HttpResponseException`。
- `Configure(HttpServices)` 是**整体替换**不是逐字段合并：未赋值的字段回落默认实现（`Cache` 回落为不缓存）。
- `Result` 为 `Texture` / `AssetBundle` / `File` 时固定 GET 且不带请求体，`Method` 与 `Body` 会被忽略（只告警）。
- `SetCache(null)` 只关闭缓存，不删除任何外部持久化数据。
- 异常 `Message` 里的 URL 在可解析为绝对 URI 时已剥掉 query / fragment / `user:pass@`；但 **`HttpResponseException.ResponseText` 未脱敏**，可能含完整预签名 URL，直接打日志前先脱敏。
- 不要给 `HttpManager` 新增序列化字段/属性锚点（源码注释明确「勿新增序列化锚点」）；扩展能力走四类服务的接口替换。

## 4. 标准流程：发起一个请求

### 4.1 业务侧

1. 直接调 `HttpManager.Instance` 的公开方法，**不要自己 new `UnityWebRequest`**。
2. 用 `try/catch (HttpResponseException ex)` 处理失败；按 `ex.StatusCode` 分支（401/403/500；网络错误为 0）。
3. 传参约定：`headers`（附加请求头，可空）、`timeout`（超时覆盖，秒，null 用默认）、`cancellationToken`（取消令牌）。
4. 需要缓存 / 重试 / 自定义发送时，在启动阶段配置服务（见 4.2）。

### 4.2 配置四类服务

- 单项替换：`SetSender` / `SetCache` / `SetRetryPolicy` / `SetSettings`。
- 一次性替换：`Configure(new HttpServices { Sender = ..., Cache = ..., RetryPolicy = ..., Settings = ... })`。
- 恢复默认：`ResetConfigureToDefaults()`。
- 读取当前生效实现：`CurrentSender` / `CurrentCache` / `CurrentRetryPolicy` / `CurrentSettings`；注意 `RetryPolicy`（具体类型属性）在注入自定义 `IHttpRetryPolicy` 后返回 `null`，那不是「未配置」，读生效策略用 `CurrentRetryPolicy`。

### 4.3 新增能力

- 新发送协议 / 模拟：实现 `IHttpSender`，`SetSender` 注入。
- 新缓存（磁盘 / 持久化）：实现 `IHttpCache`，`SetCache` 注入。
- 新退避算法：实现 `IHttpRetryPolicy`，`SetRetryPolicy` 注入。
- 新默认值来源：实现 `IHttpSettings`，`SetSettings` 注入。
- 新增门面方法：构建 `HttpRequest` 后走现有编排路径，不要绕过缓存 / 鉴权 / 重试。

## 5. 运行时用法模板

```csharp
using EasyFramework.Http;
using Cysharp.Threading.Tasks;
using UnityEngine;

// GET 文本 / 泛型
string text = await HttpManager.Instance.GetStringAsync("https://api.example.com/data");
MyDto dto = await HttpManager.Instance.GetAsync<MyDto>("https://api.example.com/data");

// POST JSON：字符串 / 泛型序列化 + 反序列化
string raw = await HttpManager.Instance.PostJsonAsync(url, jsonBody);
MyResp resp = await HttpManager.Instance.PostJsonAsync<MyReq, MyResp>(url, req);

// PUT / DELETE
string put = await HttpManager.Instance.PutAsync(url, jsonBody);
string del = await HttpManager.Instance.DeleteAsync(url);

// 纹理 / 资源包（bundle 生命周期由调用方管理）
Texture2D tex = await HttpManager.Instance.GetTextureAsync(url);
AssetBundle bundle = await HttpManager.Instance.GetAssetBundleAsync(url);

// 表单 / 上传 / 下载
string mp = await HttpManager.Instance.PostMultipartAsync(url, formSections);
string uploaded = await HttpManager.Instance.UploadFileAsync(url, filePath, "fileName");
bool ok = await HttpManager.Instance.DownloadFileAsync(url, savePath, progress);

// 失败分支
try
{
    var data = await HttpManager.Instance.GetAsync<MyDto>(url);
}
catch (HttpResponseException ex)
{
    // ex.StatusCode: 401 / 403 / 500；网络错误为 0
    // ex.ResponseText: 服务端错误体（未脱敏，打日志前先处理）
}
```

缓存 / 重试 / 鉴权配置：

```csharp
// 启用内存缓存（默认直通不缓存）
HttpManager.Instance.SetCache(new MemoryHttpCache { MaxEntries = 256, Ttl = TimeSpan.FromMinutes(5) });

// 带鉴权接口按前缀放行缓存
HttpManager.Instance.AddAuthenticatedCacheUrlPrefix("https://api.example.com/profile");

// 自定义默认头参与缓存键（否则不同版本 / 平台会互相命中）
HttpManager.Instance.AddCacheKeyHeader("X-App-Version");

// 开启重试
HttpManager.Instance.RetryPolicy = new HttpRetryPolicy { MaxRetries = 3, BaseDelayMs = 200 };

// 需要按状态码分支、绕过门面编排
HttpResponse r = await HttpManager.Instance.CurrentSender.SendAsync(
    new HttpRequest { Url = url, Method = "GET" }, cancellationToken);
```

## 6. 缓存与鉴权要点

- 缓存键 = 方法 + URL + ContentType + 有序请求头（值哈希） + 请求体哈希；token 等敏感值不以明文入键。
- 默认参与缓存键的默认头：`Authorization`、`Cookie`、`Accept`、`Accept-Language`、`X-Tenant-Id` 等；`Date`、`X-Request-Id`、`traceparent` 等易变头不参与。
- 单次请求的 `HttpRequest.Headers` 全部参与缓存键；**默认头**里的自定义头（如 `X-App-Version` / `X-Platform`）默认不参与，需 `AddCacheKeyHeader` 显式登记。
- 鉴权头判定：默认集合 ∪ 头名含 `token` / `auth` / `session` / `credential` / `secret` / `key` / `bearer` / `jwt` 的自定义头；完全不含这些片段的（如 `X-Login`）需 `SetAuthenticationHeaders` 显式登记。
- `AllowAuthenticatedCache = true` 或 `AddAuthenticatedCacheUrlPrefix` 后，鉴权头值以 64 位 FNV 哈希强制入键（残余风险为哈希碰撞）。
- `MemoryHttpCache`：只缓存成功且 `Result == Text` 的响应；`MaxEntries` 默认 128（≤0 不限，需在 `Initialize` 前设置）；`Ttl` 默认 `TimeSpan.Zero` = **永不过期**；命中与写入都返回**浅拷贝**（`Bytes` 数组仍共享引用，原地改元素会污染缓存）；`Clear(key)` 只在具体类上。

## 7. 重试与设置要点

- `HttpRetryPolicy`：`MaxRetries` 默认 0；`BaseDelayMs` 默认 200；`ExponentialBackoff` 默认 true，延迟 = `BaseDelayMs * 2^(attempt-1)`，单次上限 30 秒。
- 只重试可恢复失败：网络错误（无 HTTP 状态）、5xx、408、429；4xx 客户端错误不重试。
- 非幂等请求默认不重试；确认幂等或带幂等键后设 `AllowRetryOnNonIdempotent = true`。
- 默认设置：超时 30 秒、UA `EasyFramework/1.0 (Unity)`；可用 `DefaultTimeout` / `DefaultUserAgent` / `DefaultHeaders`（原地修改即时生效）/ `CertificateHandler` 调整。
- `OpenDebug` 默认 `false`：发送器侧诊断告警（重试、被忽略的 Method/Body、请求构造失败）默认静默，排查时先 `HttpManager.Instance.OpenDebug = true`。临时文件删除失败、收尾改名失败不走该开关，受 EF 全局日志开关控制。
- 文件下载先写 `.efdownload` 临时文件，成功后改名到目标路径；失败 / 取消删除临时文件，目标路径不残留半截文件。

## 8. 常见错误对照

| 错误写法 | 正确做法 |
| --- | --- |
| 自己 `new UnityWebRequest` 直发 | 用 `HttpManager.Instance.GetStringAsync` / `GetAsync<T>` 等门面方法 |
| `Method = "get"` / `"post"` | 必须大写 `"GET"` / `"POST"`（方法名大小写敏感） |
| 期望 POST 自动重试 | 默认不重试；确认幂等后 `AllowRetryOnNonIdempotent = true` |
| 用 `JsonException` 判断请求失败 | 业务失败捕 `HttpResponseException`；只有序列化失败才是 `JsonException` |
| 把 `ex.ResponseText` 直接打日志 | 可能含预签名 URL / token，先脱敏 |
| `UploadFileAsync` 返回 `""` 当作成功 | 失败也是 `""`；需要状态码用 `CurrentSender.SendAsync` |
| 带 token 的 GET 期待被缓存 | 默认绕过；用 `AddAuthenticatedCacheUrlPrefix` 或 `AllowAuthenticatedCache` |
| `Configure` 只传一个服务，期待其余保留 | `Configure` 整体替换，未赋值回落默认 |
| 缓存命中时期待 `CancellationToken` 生效 | 命中路径不检查令牌 |
| 把 `GetAssetBundleAsync` 的 bundle 交给框架卸载 | 生命周期由调用方管理，自行 `Unload` |
| 把自定义默认头当缓存键一部分 | 默认头不在白名单，需 `AddCacheKeyHeader` 登记 |

## 9. 自检清单

完成一次 EF.Http 改动前逐项确认：

- [ ] 走 `HttpManager.Instance` 公开方法，未自己 new `UnityWebRequest`
- [ ] `HttpRequest.Method` 为大写
- [ ] 失败按 `HttpResponseException` 捕获，未漏掉 `UploadFileAsync` / `DownloadFileAsync` 的「不抛异常」约定
- [ ] 涉及缓存时确认 GET/HEAD + 文本结果，鉴权头已按需放行，自定义默认头已登记缓存键
- [ ] 非幂等请求没有误开重试
- [ ] `Result` 为 Texture / AssetBundle / File 时未依赖 `Method` / `Body`
- [ ] 所有 `UniTask` API 已 `await`，取消令牌正确传递
- [ ] 新增服务实现只替换接口，未给 `HttpManager` 加序列化锚点

## 10. 参考

- 完整 API 与边界：`Packages/cn.efefef.http/README.md`、`Packages/cn.efefef.http/README.en.md`
- 门面：`Runtime/HttpManager.cs`
- 请求 / 响应 / 异常 / 上下文：`Runtime/Core/HttpRequest.cs`、`HttpResponse.cs`、`HttpResponseException.cs`、`HttpContext.cs`
- 服务接口：`Runtime/Core/IHttpSender.cs`、`IHttpCache.cs`、`IHttpRetryPolicy.cs`、`IHttpSettings.cs`、`HttpServices.cs`
- 默认实现：`Runtime/Defaults/DefaultHttpSender.cs`、`DefaultHttpSettings.cs`、`MemoryHttpCache.cs`、`Runtime/HttpRetryPolicy.cs`
