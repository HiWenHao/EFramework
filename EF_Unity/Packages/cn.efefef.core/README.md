# EF.Core

EF 框架核心库：单例底座、事件总线、对象池、流程栈、资源门面与编辑器工具集。其他 EF 包都依赖它。

**依赖**：HybridCLR 8.11.0、Luban 1.0.0、UniTask 2.5.10、Newtonsoft.Json 3.2.1 ｜ **程序集**：`EF.Core` / `EF.Editor` ｜ **命名空间**：`EasyFramework`

## 特性

- `EFC`：`[Manager]` 单例注册与生命周期分发；访问 `Instance` 时才实例化。
- `EventManager`：只接受 `struct` 事件，支持同步 / 异步发布、分组退订。
- `PoolManager` / `ObjectPool<T>` / `GameObjectPool`：对象池。
- `ProcedureManager`：流程注册与 `Switch<T>` 切换。
- `AssetsManager`：句柄化资源门面，可切 `Default`（Resources）与 `YooAsset`。
- `BindableProperty<T>`：值变更通知，约束 `T : IEquatable<T>`。
- `ProjectConfig`：`ResourcesArea` 是全工程 CDN 地址唯一真源。

## 安装

```json
"cn.efefef.core": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.core"
```

## 使用

```csharp
using System;
using Cysharp.Threading.Tasks;
using EasyFramework;
using EasyFramework.Managers.Assets;

IDisposable sub = EventManager.Instance.Subscribe<ScoreChanged>(e => { });
EventManager.Instance.Publish(new ScoreChanged { Value = 1 });
sub.Dispose();

var hp = new BindableProperty<int>();
hp.OnValueChanged += v => { };
hp.Value = 100;

AssetHandle<Texture2D> handle = await AssetsManager.Instance.LoadAsync<Texture2D>("ui/icon");
Texture2D tex = handle.Asset;
handle.Dispose();

public struct ScoreChanged { public int Value; }
```

## 常用 API

| API | 说明 |
|---|---|
| `EFC.GetOrCreate<T>()` / `TryGetSingleton<T>(out T)` | 创建 / 查询单例 |
| `EventManager.Subscribe<T>(Action<T>, string group = null)` | 订阅，返回 `IDisposable` |
| `EventManager.Publish<T>(T)` / `PublishAsync<T>(...)` | 发布事件 |
| `EventManager.Enqueue<T>(T)` / `Flush()` | 延迟事件队列 |
| `AssetsManager.LoadAsync<T>(path)` / `LoadAsyncFromPackage<T>(pkg, path)` | 资源加载，返回 `AssetHandle<T>` |
| `AssetHandle<T>.Asset` / `Dispose()` | 资源访问 / 幂等释放 |
| `ProcedureManager.Register<T>()` / `Switch<T>(object)` | 流程注册与切换 |
| `EFC.RunOnMainThread(Action)` / `QuitGames()` | 主线程派发 / 统一退出 |

## 注意

- 事件类型必须是 `struct`；`BindableProperty<T>` 的 `T` 必须实现 `IEquatable<T>`。
- `[Manager]` 单例首次访问 `Instance` 才走 `Init`，热更 DLL 加载前不要访问热更层单例。
- `AssetHandle<T>` 必须 `Dispose()`，之后 `Asset` 返回 null。
- HybridCLR 形态下 `EF.Core` 常驻 AOT，不进热更列表。
