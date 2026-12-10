# EF.Core

EF 框架核心库：单例底座、事件总线、对象池、流程栈、资源门面与编辑器工具集。其他 EF 包都依赖它。

---

## 核心概念

`EFC` 是框架底座与单例注册中心，各 Manager 通过 `[Manager]` 标注并首次访问 `Instance` 时才实例化。HybridCLR 形态下 `EF.Core` 常驻 AOT，不进热更列表。

- **单例底座** `EFC`：原子化 `GetOrCreate<T>` / `Register` / `Unregister`，Init 失败完整回滚；`LifetimeToken` 在 `QuitGames()` 时取消。
- **事件总线** `EventManager`：只接受 `struct` 事件，同步 / 异步发布、按类型或分组退订、延迟队列。
- **对象池** `PoolManager` / `ObjectPool<T>` / `GameObjectPool`：可挂载池、占用计数、分帧预热、泄漏转储。
- **流程栈** `ProcedureManager`：注册流程类型（无参构造或工厂），`Switch<T>` 同步清栈后启动根流程。
- **资源门面** `AssetsManager`：句柄化加载，可切 `Default`（Resources）/ `YooAsset` / `Other`。
- **绑定属性** `BindableProperty<T>`：值变更通知，`T` 无约束（内部用 `EqualityComparer<T>.Default` 比较）。
- **项目配置** `ProjectConfig`：`ResourcesArea` 是全工程 CDN 地址唯一真源。

> `[Manager]` 单例首次访问 `Instance` 才走 `Init`，热更 DLL 加载前不要访问热更层单例。

## 特性

- **生命周期**：`EFC.Initialize()` 重建生命周期令牌，`QuitGames()` 按序通知退出、注销并销毁全部单例，再次使用需显式重新初始化。
- **事件**：`Publish` 同步不等待异步处理器，`PublishAsync` 等待全部处理器并支持取消；`Enqueue` / `Flush` 延迟发布。
- **对象池**：同一 prefab 全局唯一池，重复建池幂等复用；`WarmupGameObjectPoolAsync` 分帧创建避免卡顿。
- **流程**：`Switch<T>` 先同步清空当前栈，等待根流程完全结束；`Pause` / `Resume` 只影响轮询。
- **资源**：`Load` / `LoadAsync` 从默认包加载，`LoadFromPackage` / `LoadAsyncFromPackage` 指定包；返回 `AssetHandle<T>` 须 `Dispose()`。

## 安装

在 `Packages/manifest.json` 添加依赖（依赖 HybridCLR 8.11.0、Luban 1.0.0、UniTask 2.5.10、Newtonsoft.Json 3.2.1）：

```json
"cn.efefef.core": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.core"
```

## 快速开始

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

---

## API 参考

### 框架底座 `EFC`

```csharp
/// <summary>框架管理器父节点</summary>
Transform Manager { get; }

/// <summary>单例父节点</summary>
Transform Singleton { get; }

/// <summary>项目配置资源</summary>
ProjectConfig Projects { get; }

/// <summary>框架生命周期令牌：Initialize 时重建、QuitGames 时取消；传给 UniTask 等待避免退出后恢复执行</summary>
CancellationToken LifetimeToken { get; }

/// <summary>初始化框架</summary>
void Initialize();

/// <summary>获取或创建单例的原子入口：已注册直接返回，否则创建并注册</summary>
/// <returns>已注册或新建的单例实例</returns>
T GetOrCreate<T>();

/// <summary>注册单例：先做依赖解析与线程校验，锁内写表，锁外调用 Init；Init 失败完整回滚</summary>
/// <param name="item">待注册的单例实例</param>
void Register(ISingleton item);

/// <summary>注销单例：先从注册表移除保证幂等，锁外调用 Quit，最后销毁 GameObject</summary>
/// <param name="item">待注销的单例实例</param>
/// <param name="destroyGameObject">是否同时销毁其 GameObject</param>
void Unregister(ISingleton item, bool destroyGameObject = true);

/// <summary>尝试获取已注册的单例；支持精确类型与接口/基类兼容查询，自动过滤已销毁的 Unity 对象</summary>
/// <param name="singleton">获取到的单例实例</param>
/// <returns>是否已注册且可用</returns>
bool TryGetSingleton<T>(out T singleton);

/// <summary>取当前已注册的全部单例快照（供编辑器调试工具使用）</summary>
/// <returns>单例快照；框架未初始化时返回空集合</returns>
IReadOnlyList<ISingleton> GetAllSingletons();

/// <summary>完整卸载框架：通知退出订阅者、注销并销毁全部单例、清空容器，最后销毁 EFC 宿主与两个根节点</summary>
void QuitGames();

/// <summary>将动作投递到主线程，在下一帧 Update 中按入队顺序执行</summary>
/// <param name="action">待执行的动作</param>
void RunOnMainThread(Action action);
```

### 事件总线 `EventManager`

```csharp
/// <summary>是否输出处理器异常日志</summary>
bool OpenDebug { get; }

/// <summary>设置是否输出处理器异常日志</summary>
/// <param name="openDebug">是否开启</param>
void SetOpenDebug(bool openDebug);

/// <summary>订阅同步事件</summary>
/// <param name="handler">事件处理器</param>
/// <param name="group">分组名（可选）</param>
/// <returns>用于取消订阅的令牌</returns>
IDisposable Subscribe<T>(Action<T> handler, string group = null);

/// <summary>订阅异步事件</summary>
/// <param name="asyncHandler">异步事件处理器</param>
/// <param name="group">分组名（可选）</param>
/// <returns>用于取消订阅的令牌</returns>
IDisposable Subscribe<T>(Func<T, UniTask> asyncHandler, string group = null);

/// <summary>同步发布事件（不等待异步处理器）</summary>
/// <param name="eventData">事件数据</param>
void Publish<T>(T eventData);

/// <summary>异步发布事件（等待所有处理器完成，支持取消）</summary>
/// <param name="eventData">事件数据</param>
/// <param name="token">取消令牌</param>
UniTask PublishAsync<T>(T eventData, CancellationToken token = default);

/// <summary>将事件加入延迟队列</summary>
/// <param name="eventData">事件数据</param>
void Enqueue<T>(T eventData);

/// <summary>立即发布所有已入队的延迟事件</summary>
void Flush();

/// <summary>取消指定事件类型的所有订阅</summary>
void UnsubscribeAll<T>();

/// <summary>取消指定分组的所有订阅（不论事件类型）</summary>
/// <param name="group">分组名称</param>
void UnsubscribeGroup(string group);

/// <summary>取消指定事件类型下、指定分组的订阅（同步与异步处理器都会移除）</summary>
/// <param name="group">分组名称</param>
/// <returns>实际移除的处理器总数</returns>
int UnsubscribeGroup<T>(string group);

/// <summary>清空延迟事件队列（不发布）</summary>
void ClearDelayedEvents();
```

### 对象池 `PoolManager`

```csharp
/// <summary>开启输出日志</summary>
bool OpenDebug { get; }

/// <summary>清理计时器，默认 5 秒</summary>
float CleanupTick { get; set; }

/// <summary>强制销毁所有池（无视占用计数与活跃对象），用于退出或硬重置；销毁后消费者持有的池引用全部失效</summary>
void ClearAll();

/// <summary>创建一个可挂载对象池（同一 prefab 全局唯一，重复调用幂等复用；复用时只补足 initial 差额）</summary>
/// <param name="prefab">预制件</param>
/// <param name="parent">父节点（仅单消费者时用于层级归属）</param>
/// <param name="initial">初始数量</param>
/// <param name="max">最大数量</param>
/// <param name="idleTimeout">空闲超时销毁时间（秒），小于等于 0 不启用</param>
void CreateGameObjectPool(GameObject prefab, Transform parent, int initial, int max, float idleTimeout = -1f);

/// <summary>释放对该池的占用：无其他占用者且无活跃对象时销毁，否则等最后一个对象归还</summary>
/// <param name="prefab">对象池预制件</param>
/// <returns>是否找到并释放了池</returns>
bool DestroyGameObjectPool(GameObject prefab);

/// <summary>从对应池中获取一个 GameObject 实例</summary>
/// <param name="prefab">对象池预制件</param>
/// <returns>激活的游戏对象</returns>
GameObject Spawn(GameObject prefab);

/// <summary>从对应池中获取一个 GameObject 实例（带世界位置与旋转）</summary>
/// <param name="prefab">对象池预制件</param>
/// <param name="pos">世界位置</param>
/// <param name="rot">旋转角度</param>
/// <returns>激活的游戏对象</returns>
GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot);

/// <summary>是否已存在可用的对象池</summary>
/// <param name="prefab">对象池预制件</param>
/// <returns>存在且未销毁返回 true</returns>
bool HasGameObjectPool(GameObject prefab);

/// <summary>回收一个池化对象（推荐；判断归属者是否为 GameObjectPool，不是则直接销毁）</summary>
/// <param name="item">PooledObject 组件</param>
void Despawn(PooledObject item);

/// <summary>回收一个游戏对象（不推荐；从自身查找 PooledObject 组件，没有则直接销毁）</summary>
/// <param name="go">游戏对象</param>
void Despawn(GameObject go);

/// <summary>输出所有 GameObjectPool 中泄漏的活动对象（需打开 OpenDebug）</summary>
void DumpAllLeaks();

/// <summary>异步预热 GameObject 池（分帧创建避免卡顿，支持进度报告与取消）</summary>
/// <param name="prefab">对象池预制件</param>
/// <param name="totalCount">要创建的总数量</param>
/// <param name="perFrame">每帧创建的数量（建议 1~10）</param>
/// <param name="progress">进度回调（已创建数量，总数量）</param>
/// <param name="cancellationToken">取消令牌</param>
UniTask WarmupGameObjectPoolAsync(GameObject prefab, int totalCount, int perFrame = 5, IProgress<(int current, int total)> progress = null, CancellationToken cancellationToken = default);
```

### 流程栈 `ProcedureManager`

```csharp
/// <summary>是否开启调试日志（流程异常提示）</summary>
bool OpenDebug { get; set; }

/// <summary>是否有正在运行的流程</summary>
bool HasRunningProcedure { get; }

/// <summary>注册流程类型（使用无参构造函数）</summary>
void Register<T>();

/// <summary>注册流程类型（使用自定义工厂委托）</summary>
/// <param name="factory">创建流程实例的工厂方法</param>
void Register<T>(Func<T> factory);

/// <summary>启动一个新的根流程（先同步清空当前流程栈）</summary>
/// <param name="parameters">启动参数对象，流程内部用 GetParams 读取</param>
/// <returns>异步操作，等待根流程完全结束后返回</returns>
UniTask Switch<T>(object parameters = null);

/// <summary>暂停流程轮询（不影响直接调用流程生命周期方法）</summary>
void Pause();

/// <summary>恢复流程轮询</summary>
void Resume();
```

### 资源门面 `AssetsManager`

```csharp
/// <summary>当前使用的资源管理器类型</summary>
AssetsSystemType CurrentSystemType { get; }

/// <summary>是否输出调试日志</summary>
bool OpenDebug { get; }

/// <summary>设置是否输出调试日志，并同步到当前实现</summary>
/// <param name="openDebug">是否开启</param>
void SetOpenDebug(bool openDebug);

/// <summary>注册 IAssetsSystem 实现</summary>
/// <param name="switchTo">true 时注册后立即切换到该实现；false 时仅注册</param>
/// <returns>切换成功返回 true；已是目标实现也视为成功</returns>
UniTask<bool> Register<T>(bool switchTo = true);

/// <summary>确认 / 切换资源管理器类型</summary>
/// <param name="systemType">目标管理器类型</param>
/// <returns>True - 成功，False - 失败</returns>
UniTask<bool> ConfirmAssetsManagerType(AssetsSystemType systemType);

/// <summary>从默认包同步加载资源</summary>
/// <param name="path">资源路径</param>
/// <returns>加载句柄，失败返回 null</returns>
AssetHandle<T> Load<T>(string path);

/// <summary>从默认包异步加载资源</summary>
/// <param name="path">资源路径</param>
/// <param name="token">取消令牌</param>
/// <returns>加载句柄，失败返回 null</returns>
UniTask<AssetHandle<T>> LoadAsync<T>(string path, CancellationToken token = default);

/// <summary>从指定资源包同步加载资源</summary>
/// <param name="packageName">包名</param>
/// <param name="path">资源路径</param>
/// <returns>加载句柄，失败返回 null</returns>
AssetHandle<T> LoadFromPackage<T>(string packageName, string path);

/// <summary>从指定资源包异步加载资源</summary>
/// <param name="packageName">包名</param>
/// <param name="path">资源路径</param>
/// <param name="token">取消令牌</param>
/// <returns>加载句柄，失败返回 null</returns>
UniTask<AssetHandle<T>> LoadAsyncFromPackage<T>(string packageName, string path, CancellationToken token = default);

/// <summary>释放所有已加载资源，清空引用计数（兜底用，场景切换 / 退出时调用）</summary>
UniTask ReleaseAll();

/// <summary>主动清理未使用的资源</summary>
UniTask CleanupUnusedAssets();
```

### 资源句柄 `AssetHandle<T>`

```csharp
/// <summary>持有的资源；已释放返回 null</summary>
T Asset { get; }

/// <summary>句柄是否有效（未释放且资源非空）</summary>
bool IsValid { get; }

/// <summary>释放该句柄持有的引用；幂等，释放动作在调用线程触发 Unity 卸载接口，须在主线程调用</summary>
void Dispose();
```

### 通用对象池 `ObjectPool<T>`

```csharp
/// <summary>通用对象池，内部用 ConcurrentStack，可用于多线程；T 必须是引用类型</summary>
/// <param name="maxSize">最大空闲对象数量，小于等于 0 表示无上限</param>
/// <param name="factory">创建新实例的委托</param>
/// <param name="reset">归还时调用的重置逻辑（例如清空数据）</param>
ObjectPool(int maxSize, Func<T> factory, Action<T> reset = null);

/// <summary>从池中获取一个对象；有空闲则弹出，否则调用 factory 新建</summary>
T Get();

/// <summary>将对象归还池中；未达上限则推入栈，否则直接丢弃</summary>
/// <param name="item">要归还的对象</param>
void Recycle(T item);

/// <summary>清空池：移除所有空闲对象</summary>
void Clear();
```

### 基础类型

```csharp
/// <summary>值改变触发器；T 须实现 IEquatable</summary>
T BindableProperty<T>.Value { get; set; }

/// <summary>当值发生变化时</summary>
event Action<T> BindableProperty<T>.OnValueChanged;

/// <summary>资源管理器类型：Default（Resources）/ YooAsset / Other</summary>
enum AssetsSystemType { Default, YooAsset, Other }

/// <summary>流程退出原因类型：Completed / Timeout / Exception 等</summary>
enum ProcedureExitType { Completed, Timeout, Exception }

/// <summary>自动判断显示语言（true 时忽略 DisplayLanguage，跟随系统语言）</summary>
bool ProjectConfig.AutoLanguage { get; }

/// <summary>显示语言（AutoLanguage 为 false 时生效）</summary>
SystemLanguage ProjectConfig.DisplayLanguage { get; }

/// <summary>启动时是否跳过 Splash（构建版需按授权协议决定）</summary>
bool ProjectConfig.SkipSplashScreen { get; }

/// <summary>资源地址的唯一真源：启动器与热更层都读这里</summary>
ResourcesArea ProjectConfig.ResourcesArea { get; }

/// <summary>内网资源地址</summary>
string ResourcesArea.InnerUrl { get; }

/// <summary>备用资源地址</summary>
string ResourcesArea.StandbyUrl { get; }
```

---

## 生命周期与线程语义

- `EFC.Initialize()` 重建生命周期令牌；`QuitGames()` 通知 `IOnAppQuit` 订阅者、注销并销毁全部单例，清空容器后销毁 EFC 宿主与两个根节点，再次使用必须显式重新初始化。
- `Register` 在锁内写注册表、锁外调用 `Init`，失败完整回滚；`Unregister` 先从注册表移除保证幂等。
- `RunOnMainThread` 把动作投递到下一帧 Update 按 FIFO 执行；`LifetimeToken` 传给 UniTask 等待，退出后等待立刻终止。
- `AssetHandle<T>.Dispose()` 幂等，触发 Unity 卸载接口，须在主线程调用；释放后 `Asset` 返回 null。

## 边界与注意

> 事件类型必须是 `struct`；`BindableProperty<T>` 的 `T` 无约束，实现 `IEquatable<T>` 时比较不装箱。

- `[Manager]` 单例首次访问 `Instance` 才走 `Init`，热更 DLL 加载前不要访问热更层单例。
- `AssetHandle<T>` 必须 `Dispose()`，之后 `Asset` 返回 null。
- HybridCLR 形态下 `EF.Core` 常驻 AOT，不进热更列表。
- `ResourcesArea` 是 CDN 地址唯一真源，装不装 `EF.Launcher` 都不存在两份配置漂移。
