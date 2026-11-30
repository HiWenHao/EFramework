# EF.Core

EF 框架核心库：单例注册底座、事件总线、对象池、流程栈、资源门面、生命周期通知与编辑器工具集。其他 EF 包都依赖本包提供的 `[Manager]` / `MonoSingleton<T>` 骨架。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.core` / EF.Core |
| 版本 / Unity | 0.1.0 / 2021.3.10f1+ |
| 依赖 | HybridCLR 8.11.0、Luban 1.0.0、UniTask 2.5.10、Newtonsoft.Json 3.2.1 |
| 程序集 | `EF.Core`（Runtime）、`EF.Editor`（Editor） |
| 主要命名空间 | `EasyFramework`、`EasyFramework.Events`、`EasyFramework.Pool`、`EasyFramework.Procedure`、`EasyFramework.Managers.Assets` |

## 核心能力

- `EFC`：框架根。按 `[Manager]` / `ISingleton` 注册并编排 `Init` / `Quit` / `Update` 等生命周期；支持 `EFC.GetOrCreate<T>()`、`EFC.TryGetSingleton<T>()`。
- `EventManager`：泛型事件总线，只接受 `struct` 事件；同步 / 异步发布、分组退订、返回 `IDisposable` 订阅令牌。
- `PoolManager` / `ObjectPool<T>` / `GameObjectPool` / `PooledObject`：对象池与可池化约定（`IPoolable`）。
- `ProcedureManager` / `ProcedureBase` / `IProcedure`：流程栈，支持切换、挂起、恢复、超时事件。
- `AssetsManager` / `IAssetsSystem`：资源门面。默认 `Default`（Resources），可注册 `YooAsset` 实现；句柄化引用计数。
- `BindableProperty<T>`：值变更通知（`T : IEquatable<T>`）。
- `ProjectConfig`：全局项目配置，包含 `ResourcesArea`（CDN 地址唯一真源）与 `AppConstConfig`（本地化前缀、UI / 音频路径）。
- Editor：`EFConfigsPanel` 配置中心、Singleton Inspector、Prefabs Compare、PlayerPrefs Editor、语言配置 `LC`、脚本头部工具；`DotNet~` 内含 `EFGetAnalyzer` / `EFDependencyAnalyzer` 静态分析器。

## 快速开始

```csharp
using System;
using Cysharp.Threading.Tasks;
using EasyFramework;
using EasyFramework.Managers.Assets;

// 1) 按需创建并注册单例（访问 Instance 才触发注册→Init）
var cache = EFC.GetOrCreate<MyCache>();

// 2) struct 事件：订阅 / 发布 / 退订
IDisposable token = EventManager.Instance.Subscribe<ScoreChanged>(e =>
    UnityEngine.Debug.Log($"score = {e.Value}"));
EventManager.Instance.Publish(new ScoreChanged { Value = 10 });
token.Dispose();

// 3) 资源句柄：Dispose 才释放引用
AssetHandle<UnityEngine.Texture2D> handle =
    await AssetsManager.Instance.LoadAsync<UnityEngine.Texture2D>("ui/icon");
var tex = handle.Asset;
handle.Dispose();

// 4) 可绑定属性
var hp = new BindableProperty<int>();
hp.OnValueChanged += v => UnityEngine.Debug.Log(v);
hp.Value = 100;

public struct ScoreChanged { public int Value; }
public sealed class MyCache : ISingleton
{
    public void Init() { }
    public void Quit() { }
}
```

## API 速查

| 成员 | 作用 |
|---|---|
| `EFC.GetOrCreate<T>()` / `Register(ISingleton)` / `Unregister(ISingleton)` | 单例创建与注册表维护（`T : class, ISingleton, new()`） |
| `EFC.TryGetSingleton<T>(out T)` / `GetAllSingletons()` | 查询注册表；返回快照，避免遍历时修改 |
| `EFC.RunOnMainThread(Action)` / `QuitGames()` | 主线程派发 / 统一退出 |
| `EventManager.Subscribe<T>(Action<T>, string group = null)` | `T : struct`；返回 `IDisposable` |
| `EventManager.Publish<T>(T)` / `PublishAsync<T>(T, CancellationToken)` | 同步 / 异步发布 |
| `EventManager.Enqueue<T>(T)` / `Flush()` / `ClearDelayedEvents()` | 延迟事件队列 |
| `EventManager.UnsubscribeAll<T>()` / `UnsubscribeGroup(...)` | 批量退订 |
| `AssetsManager.RegisterAssetSystem(AssetsSystemType, Func<IAssetsSystem>)` | 注册资源系统工厂 |
| `AssetsManager.ConfirmAssetsManagerType(AssetsSystemType)` | 切换资源系统 |
| `AssetsManager.Load<T>(path)` / `LoadAsync<T>(path, token)` | 默认包加载，返回 `AssetHandle<T>` |
| `AssetsManager.LoadFromPackage<T>(pkg, path)` / `LoadAsyncFromPackage<T>(...)` | 指定包加载 |
| `AssetHandle<T>.Asset` / `IsValid` / `Dispose()` | 资源访问与幂等释放 |
| `ProcedureManager.Register<T>()` / `Switch<T>(object parameters = null)` | 流程注册与切换 |
| `PoolManager` / `ObjectPool<T>` | 对象池入口 |

## 配置与扩展点

- 资源系统：`AssetsSystemType.Default`（Resources）与 `AssetsSystemType.YooAsset`；后者由 `cn.efefef.yooasset` 提供实现并向门面注册。
- `ProjectConfig`：`AutoLanguage` 为 true 时忽略 `DisplayLanguage`；`ResourcesArea.InnerUrl` / `StandbyUrl` 是启动器与热更分包共用的 CDN 地址。
- 生命周期接口：`IUpdate` / `ILateUpdate` / `IFixedUpdate` / `IOnAppQuit` / `IOnAppPause` / `IOnAppFocus` / `IOnLowMemory`；实现后由 `EFC` 分发。
- 日志门面：`D.Log` / `D.Warning` / `D.Error` / `D.Exception`（来自 `EasyFrameworkTools.dll`）。

## 边界与注意

- `T : struct` 是 `EventManager` 的硬约束；引用类型事件无法订阅。
- `[Manager]` 单例不会在启动时自动实例化：首次访问 `Instance` 才走注册与 `Init`。启动阶段早于热更程序集加载时，不要提前访问热更层单例。
- `AssetHandle<T>` 必须 `Dispose()`；`Dispose` 后 `Asset` 返回 null，句柄幂等且并发安全。
- HybridCLR 热更形态下 `EF.Core` 常驻 AOT，不进热更列表；详见 `cn.efefef.launcher/README.md`。

## 目录结构

```
cn.efefef.core/
├── Runtime/Framework/     # 单例底座、生命周期接口、特性、BindableProperty
├── Runtime/Managers/      # EFC / Event / Pool / Procedure / Assets / Tool
├── Runtime/Config/        # ProjectConfig、HeaderProAttribute
├── Runtime/Utils/         # FpsCounter、枚举工具
├── Editor/                # 配置面板、窗口工具、语言配置 LC
├── DotNet~                # Roslyn 分析器源码
└── Plugins/               # EasyFrameworkTools.dll、内嵌 UniTask
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像（跟随最新）：

```json
"cn.efefef.core": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.core"
```

锁定版本时改用 GitHub 源库 + CD tag（Gitee 镜像无 tag）：

```json
"cn.efefef.core": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.core&ref=cn.efefef.core-v0.1.0"
```

## 资料来源

- `package.json`：版本、Unity 版本、依赖列表
- `Runtime/Managers/EFC/EFC.Public.cs:77,135,151,161,168,280`：`EFC` 公开 API
- `Runtime/Managers/Event/EventManager.cs:304,358,390,435,449`：`Subscribe` / `Publish` / 队列
- `Runtime/Managers/Assets/AssetsManager.cs:199,227,294,310,327,344`：`AssetsManager` API
- `Runtime/Managers/Assets/AssetHandle.cs:53,59,65`：`Asset` / `IsValid` / `Dispose`
- `Runtime/Framework/Base/BindableProperty.cs:21,28,44`：泛型约束与变更事件
- `Runtime/Config/ProjectConfig.cs:20,82,101`：项目配置与 CDN 真源
