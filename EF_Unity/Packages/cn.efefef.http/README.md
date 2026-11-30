# EF.Http

HTTP 请求门面：发送 / 缓存 / 重试 / 设置四类服务可替换，门面只做编排，不持有持久化状态。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.http` / EF.Http |
| 版本 / Unity | 0.1.0 / 2021.3.10f1+ |
| 依赖 | `cn.efefef.core`、`com.unity.nuget.newtonsoft-json` |
| 程序集 | `EF.Http`（Runtime）、`EF.Http.Editor`（Editor） |
| 门面 / 命名空间 | `EasyFramework.Http.HttpManager`（`[Manager]`，`MonoSingleton<HttpManager>`） |

## 核心能力

- REST：`GetStringAsync` / `GetAsync<T>` / `GetTextureAsync` / `GetAssetBundleAsync` / `PostJsonAsync` / `PostMultipartAsync` / `UploadFileAsync` / `PutAsync` / `DeleteAsync` / `DownloadFileAsync`。
- 四类服务：`IHttpSender`、`IHttpCache`、`IHttpRetryPolicy`、`IHttpSettings`，可单独替换或 `Configure(HttpServices)` 整体注入。
- 默认实现：`DefaultHttpSender`、`HttpRetryPolicy`、`DefaultHttpSettings`；缓存**默认直通**，包内提供 `MemoryHttpCache` 供注入。
- 请求上下文：`HttpRequest` / `HttpResponse` / `HttpContext` 承载头、状态与取消。

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.Http;

string text = await HttpManager.Instance.GetStringAsync(url);
MyDto dto = await HttpManager.Instance.GetAsync<MyDto>(url);
Result result = await HttpManager.Instance.PostJsonAsync<Payload, Result>(url, payload);

// 需要缓存时显式注入（默认不缓存）
HttpManager.Instance.SetCache(new MemoryHttpCache { MaxEntries = 256 });
```

## API 速查

| 成员 | 作用 |
|---|---|
| `Configure(HttpServices)` / `ResetConfigureToDefaults()` | 整体注入 / 恢复默认 |
| `SetSender(IHttpSender)` | 替换发送实现（null 回落 `DefaultHttpSender`） |
| `SetCache(IHttpCache)` | 替换缓存（null = 直通，不删除任何外部数据） |
| `SetRetryPolicy(IHttpRetryPolicy)` | 替换重试策略（null 回落 `HttpRetryPolicy`） |
| `SetSettings(IHttpSettings)` | 替换设置（null 回落 `DefaultHttpSettings`） |
| `GetStringAsync(url, headers, ...)` | 文本响应 |
| `GetAsync<T>(url, headers, ...)` | JSON 反序列化为 `T` |
| `GetTextureAsync(url, headers, ...)` / `GetAssetBundleAsync(url, headers, ...)` | 二进制资源 |
| `PostJsonAsync<T1,T2>(url, T1 postData, ...)` / `PostJsonAsync(url, string, ...)` | JSON 请求 |
| `PostMultipartAsync(url, List<IMultipartFormSection>, ...)` / `UploadFileAsync(url, filePath, fieldName, ...)` | 表单 / 文件上传 |
| `PutAsync(url, string, ...)` / `DeleteAsync(url, headers, ...)` | REST 其他方法 |
| `DownloadFileAsync(url, savePath, ...)` | 下载到文件，返回是否成功 |

## 配置与扩展点

- `HttpServices` 一次性打包四类服务；在执行期替换会 `Dispose` 旧实例再 `Initialize` 新实例。
- 初始化前调用 `Set*` 会暂存到 pending 配置，等上下文建立后应用。
- `MemoryHttpCache.MaxEntries` 默认 128，可按需调整；实现 `IHttpCache` 可接入持久化缓存。
- `OpenDebug` 控制警告日志。

## 边界与注意

- 门面不预置缓存：需要缓存语义时必须显式注入，且缓存键由 `IHttpCache` 实现自行决定。
- 上传 / 下载方法涉及文件系统路径，调用方负责路径合法性与写入权限。
- 所有请求均为 `async UniTask`；取消令牌按各重载的可选参数传入。
- `GetAssetBundleAsync` 返回的 AssetBundle 生命周期由调用方管理，与 `AssetsManager` 的句柄体系不同。

## 目录结构

```
cn.efefef.http/
├── Runtime/HttpManager.cs               # 门面
├── Runtime/Core/                        # IHttp* 契约、HttpRequest/Response/Context
├── Runtime/Defaults/                    # DefaultHttpSender / MemoryHttpCache / HttpRetryPolicy / DefaultHttpSettings
└── Editor/HttpManagerInspector.cs
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.http": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.http"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.http": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.http&ref=cn.efefef.http-v0.1.0"
```

## 资料来源

- `package.json`：版本、依赖
- `Runtime/HttpManager.cs:231,255,269,285,301,317,365,392,409,435,466,497,517,548,598,627,658`：公开 API 与签名
- `Runtime/HttpManager.cs:280-285`：`SetCache(null)` 直通语义与 `MemoryHttpCache` 提示
- `Runtime/Defaults/MemoryHttpCache.cs:23,39`：缓存实现与 `MaxEntries`
