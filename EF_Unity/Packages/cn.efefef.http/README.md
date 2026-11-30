# EF.Http

HTTP 请求门面：发送 / 缓存 / 重试 / 设置四类服务可替换，门面只做编排。

**依赖**：`cn.efefef.core`、`com.unity.nuget.newtonsoft-json` ｜ **程序集**：`EF.Http` / `EF.Http.Editor` ｜ **命名空间**：`EasyFramework.Http`

## 特性

- REST：`GetStringAsync` / `GetAsync<T>` / `GetTextureAsync` / `PostJsonAsync` / `UploadFileAsync` / `DownloadFileAsync` 等。
- 四类服务：`IHttpSender` / `IHttpCache` / `IHttpRetryPolicy` / `IHttpSettings`，可单独替换或整体注入。
- 默认发送器 `DefaultHttpSender`、重试 `HttpRetryPolicy`、设置 `DefaultHttpSettings`；缓存默认直通，包内提供 `MemoryHttpCache`。

## 安装

```json
"cn.efefef.http": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.http"
```

## 使用

```csharp
using EasyFramework.Http;

string text = await HttpManager.Instance.GetStringAsync(url);
MyDto dto = await HttpManager.Instance.GetAsync<MyDto>(url);
Result result = await HttpManager.Instance.PostJsonAsync<Payload, Result>(url, payload);

HttpManager.Instance.SetCache(new MemoryHttpCache { MaxEntries = 256 });
```

## 常用 API

| API | 说明 |
|---|---|
| `Configure(HttpServices)` / `ResetConfigureToDefaults()` | 整体注入 / 恢复默认 |
| `SetSender` / `SetCache` / `SetRetryPolicy` / `SetSettings` | 单项替换（`null` 回落默认 / 直通） |
| `GetStringAsync(url)` / `GetAsync<T>(url)` | 文本 / JSON 响应 |
| `GetTextureAsync(url)` / `GetAssetBundleAsync(url)` | 二进制资源 |
| `PostJsonAsync<T1,T2>(url, data)` / `PostMultipartAsync(...)` / `UploadFileAsync(...)` | 提交 / 上传 |
| `PutAsync(...)` / `DeleteAsync(...)` / `DownloadFileAsync(url, path)` | REST 其余操作 |

## 注意

- 默认不缓存；需要缓存必须显式注入，`SetCache(null)` 为直通且不删除外部数据。
- `GetAssetBundleAsync` 返回的 AssetBundle 生命周期由调用方管理。
- 上传 / 下载路径的合法性与写入权限由调用方负责。
