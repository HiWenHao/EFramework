# EF.Core

Core library of the EF framework: singleton base, event bus, object pools, procedure stack, asset facade and editor toolset. Every other EF package depends on it.

---

## Core Concepts

`EFC` is the framework base and singleton registry; Managers marked `[Manager]` instantiate only on first `Instance` access. Under HybridCLR, `EF.Core` stays in AOT and is not in the hot-update list.

- **Singleton base** `EFC`: atomic `GetOrCreate<T>` / `Register` / `Unregister`, full rollback on Init failure; `LifetimeToken` cancels on `QuitGames()`.
- **Event bus** `EventManager`: accepts only `struct` events, sync / async publish, unsubscribe by type or group, delayed queue.
- **Object pools** `PoolManager` / `ObjectPool<T>` / `GameObjectPool`: mountable pools, retain counts, frame-sliced warmup, leak dump.
- **Procedure stack** `ProcedureManager`: register procedure types (parameterless ctor or factory), `Switch<T>` clears the stack then starts a root procedure.
- **Asset facade** `AssetsManager`: handle-based loading, switchable between `Default` (Resources) / `YooAsset` / `Other`.
- **Bindable property** `BindableProperty<T>`: value-change notification, `T` is unconstrained (compared via `EqualityComparer<T>.Default`).
- **Project config** `ProjectConfig`: `ResourcesArea` is the single source of truth for the project's CDN address.

> `[Manager]` singletons run `Init` only on first `Instance` access; do not access hot-update singletons before hot-update DLLs load.

## Features

- **Lifecycle**: `EFC.Initialize()` renews the lifetime token, `QuitGames()` notifies quit subscribers, unregisters and destroys all singletons in order; reuse requires explicit re-initialization.
- **Events**: `Publish` sync does not wait for async handlers, `PublishAsync` waits for all handlers with cancellation; `Enqueue` / `Flush` for delayed dispatch.
- **Object pools**: one global pool per prefab, repeated creation is idempotent; `WarmupGameObjectPoolAsync` creates objects across frames to avoid stutter.
- **Procedures**: `Switch<T>` clears the current stack synchronously, then waits for the root procedure to fully finish; `Pause` / `Resume` affect polling only.
- **Assets**: `Load` / `LoadAsync` from the default package, `LoadFromPackage` / `LoadAsyncFromPackage` for a named package; returned `AssetHandle<T>` must be `Dispose()`d.

## Installation

Add the dependency in `Packages/manifest.json` (depends on HybridCLR 8.11.0, Luban 1.0.0, UniTask 2.5.10, Newtonsoft.Json 3.2.1):

```json
"cn.efefef.core": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.core"
```

## Quick Start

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

## API Reference

### Framework Base `EFC`

```csharp
/// <summary>Parent transform of framework managers.</summary>
Transform Manager { get; }

/// <summary>Parent transform of ordinary singletons.</summary>
Transform Singleton { get; }

/// <summary>Project configuration asset.</summary>
ProjectConfig Projects { get; }

/// <summary>Framework lifetime token: renewed on Initialize, cancelled on QuitGames; pass to UniTask waits so pending tasks abort after teardown.</summary>
CancellationToken LifetimeToken { get; }

/// <summary>Initialize the framework</summary>
void Initialize();

/// <summary>Atomic get-or-create: return registered instance, or create + register</summary>
/// <returns>The registered or newly created singleton</returns>
T GetOrCreate<T>();

/// <summary>Registers a singleton: dependencies and thread check first, registry write under lock, then Init outside the lock with full rollback on failure.</summary>
/// <param name="item">The singleton instance to register</param>
void Register(ISingleton item);

/// <summary>Unregisters a singleton: removes it from the registry first for idempotency, then calls Quit outside the lock and destroys the GameObject.</summary>
/// <param name="item">The singleton instance to unregister</param>
/// <param name="destroyGameObject">Whether to destroy its GameObject as well</param>
void Unregister(ISingleton item, bool destroyGameObject = true);

/// <summary>Tries to get a registered singleton; supports exact and assignable type lookup, filtering destroyed Unity objects.</summary>
/// <param name="singleton">The retrieved singleton instance</param>
/// <returns>Whether a live singleton was found</returns>
bool TryGetSingleton<T>(out T singleton);

/// <summary>Snapshot of every registered singleton, for editor tooling and debug panels.</summary>
/// <returns>Singleton snapshot; empty when the framework is not initialized.</returns>
IReadOnlyList<ISingleton> GetAllSingletons();

/// <summary>Fully unloads the framework: notifies quit subscribers, unregisters and destroys every singleton, clears containers, then destroys the EFC host and both root objects.</summary>
void QuitGames();

/// <summary>Posts an action to the main thread, executed in FIFO order on the next Update.</summary>
/// <param name="action">The action to execute</param>
void RunOnMainThread(Action action);
```

### Event Bus `EventManager`

```csharp
/// <summary>Whether to output handler exception logs</summary>
bool OpenDebug { get; }

/// <summary>Set whether to output handler exception logs</summary>
/// <param name="openDebug">Whether to enable</param>
void SetOpenDebug(bool openDebug);

/// <summary>Subscribe to a synchronous event</summary>
/// <param name="handler">Event handler</param>
/// <param name="group">Group name (optional)</param>
/// <returns>Token for unsubscription</returns>
IDisposable Subscribe<T>(Action<T> handler, string group = null);

/// <summary>Subscribe to an asynchronous event</summary>
/// <param name="asyncHandler">Async event handler</param>
/// <param name="group">Group name (optional)</param>
/// <returns>Token for unsubscription</returns>
IDisposable Subscribe<T>(Func<T, UniTask> asyncHandler, string group = null);

/// <summary>Publish event synchronously (does not wait for async handlers)</summary>
/// <param name="eventData">Event data</param>
void Publish<T>(T eventData);

/// <summary>Publish event asynchronously (awaits all handlers, supports cancellation)</summary>
/// <param name="eventData">Event data</param>
/// <param name="token">Cancellation token</param>
UniTask PublishAsync<T>(T eventData, CancellationToken token = default);

/// <summary>Enqueue event for delayed dispatch</summary>
/// <param name="eventData">Event data</param>
void Enqueue<T>(T eventData);

/// <summary>Flush all enqueued delayed events immediately</summary>
void Flush();

/// <summary>Unsubscribe all handlers of a given event type</summary>
void UnsubscribeAll<T>();

/// <summary>Unsubscribe all handlers belonging to a specific group (across all event types)</summary>
/// <param name="group">Group name</param>
void UnsubscribeGroup(string group);

/// <summary>Unsubscribe handlers of a specific group under a specific event type (both sync and async)</summary>
/// <param name="group">Group name</param>
/// <returns>Total number of handlers actually removed</returns>
int UnsubscribeGroup<T>(string group);

/// <summary>Clear the delayed event queue without publishing</summary>
void ClearDelayedEvents();
```

### Object Pools `PoolManager`

```csharp
/// <summary>Enable output logging</summary>
bool OpenDebug { get; }

/// <summary>Cleanup tick, default 5 seconds</summary>
float CleanupTick { get; set; }

/// <summary>Force-dispose all pools regardless of retain count and active objects; after this call every consumer's pool reference is invalid.</summary>
void ClearAll();

/// <summary>Create a mountable object pool (unique per prefab globally, idempotent; reuse only fills the initial gap).</summary>
/// <param name="prefab">Prefab</param>
/// <param name="parent">Parent transform (hierarchy only for a single consumer)</param>
/// <param name="initial">Initial count</param>
/// <param name="max">Maximum count</param>
/// <param name="idleTimeout">Idle timeout in seconds, less than or equal to 0 disables</param>
void CreateGameObjectPool(GameObject prefab, Transform parent, int initial, int max, float idleTimeout = -1f);

/// <summary>Release the hold on the pool: disposed when no other consumer retains it and no active object remains.</summary>
/// <param name="prefab">The GameObject Pool Prefab</param>
/// <returns>Whether the pool was found and released</returns>
bool DestroyGameObjectPool(GameObject prefab);

/// <summary>Obtain an instance of GameObject from the corresponding pool</summary>
/// <param name="prefab">The GameObject Pool Prefab</param>
/// <returns>Activated game object</returns>
GameObject Spawn(GameObject prefab);

/// <summary>Obtain an instance of GameObject from the corresponding pool (with world position and rotation)</summary>
/// <param name="prefab">The GameObject Pool Prefab</param>
/// <param name="pos">World position</param>
/// <param name="rot">Rotation</param>
/// <returns>Activated game object</returns>
GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot);

/// <summary>Whether a usable pool already exists.</summary>
/// <param name="prefab">The GameObject Pool Prefab</param>
/// <returns>True when the pool exists and is still alive</returns>
bool HasGameObjectPool(GameObject prefab);

/// <summary>Despawn a pooled object (recommended; destroys directly if not owned by a GameObjectPool)</summary>
/// <param name="item">PooledObject component</param>
void Despawn(PooledObject item);

/// <summary>Despawn a game object (not recommended; destroys directly when no PooledObject is found)</summary>
/// <param name="go">Game object</param>
void Despawn(GameObject go);

/// <summary>Output all the active objects that have leaked in the GameObjectPool (requires OpenDebug).</summary>
void DumpAllLeaks();

/// <summary>Asynchronously preheat GameObject pool (create objects across frames, supports progress reporting and cancellation).</summary>
/// <param name="prefab">The GameObject Pool Prefab</param>
/// <param name="totalCount">Total objects to create</param>
/// <param name="perFrame">Objects per frame (suggest 1~10)</param>
/// <param name="progress">Progress callback (created, total)</param>
/// <param name="cancellationToken">Cancellation token</param>
UniTask WarmupGameObjectPoolAsync(GameObject prefab, int totalCount, int perFrame = 5, IProgress<(int current, int total)> progress = null, CancellationToken cancellationToken = default);
```

### Procedure Stack `ProcedureManager`

```csharp
/// <summary>Whether to enable debug logs (procedure error notices)</summary>
bool OpenDebug { get; set; }

/// <summary>Whether a procedure is running</summary>
bool HasRunningProcedure { get; }

/// <summary>Register procedure type (using parameterless constructor)</summary>
void Register<T>();

/// <summary>Register procedure type (using custom factory delegate)</summary>
/// <param name="factory">Factory method creating the procedure instance</param>
void Register<T>(Func<T> factory);

/// <summary>Start a new root procedure (clear current stack synchronously first)</summary>
/// <param name="parameters">Startup parameters, read by the procedure via GetParams</param>
/// <returns>Async operation, completes when the root procedure fully finishes</returns>
UniTask Switch<T>(object parameters = null);

/// <summary>Pause procedure polling without affecting direct lifecycle calls</summary>
void Pause();

/// <summary>Resume procedure polling</summary>
void Resume();
```

### Asset Facade `AssetsManager`

```csharp
/// <summary>Type of the currently active asset system</summary>
AssetsSystemType CurrentSystemType { get; }

/// <summary>Whether to output debug logs</summary>
bool OpenDebug { get; }

/// <summary>Set whether to output debug logs and sync to the active implementation</summary>
/// <param name="openDebug">Whether to enable</param>
void SetOpenDebug(bool openDebug);

/// <summary>Register an IAssetsSystem implementation</summary>
/// <param name="switchTo">Switch to it right after registering; false only registers</param>
/// <returns>True on success or when already active</returns>
UniTask<bool> Register<T>(bool switchTo = true);

/// <summary>Confirm or switch the asset manager type</summary>
/// <param name="systemType">Target asset system type</param>
/// <returns>True - Success, False - Failure</returns>
UniTask<bool> ConfirmAssetsManagerType(AssetsSystemType systemType);

/// <summary>Synchronously load an asset from the default package</summary>
/// <param name="path">Asset path</param>
/// <returns>Load handle, or null on failure</returns>
AssetHandle<T> Load<T>(string path);

/// <summary>Asynchronously load an asset from the default package</summary>
/// <param name="path">Asset path</param>
/// <param name="token">Cancellation token</param>
/// <returns>Load handle, or null on failure</returns>
UniTask<AssetHandle<T>> LoadAsync<T>(string path, CancellationToken token = default);

/// <summary>Synchronously load an asset from a named package</summary>
/// <param name="packageName">Package name</param>
/// <param name="path">Asset path</param>
/// <returns>Load handle, or null on failure</returns>
AssetHandle<T> LoadFromPackage<T>(string packageName, string path);

/// <summary>Asynchronously load an asset from a named package</summary>
/// <param name="packageName">Package name</param>
/// <param name="path">Asset path</param>
/// <param name="token">Cancellation token</param>
/// <returns>Load handle, or null on failure</returns>
UniTask<AssetHandle<T>> LoadAsyncFromPackage<T>(string packageName, string path, CancellationToken token = default);

/// <summary>Release all loaded assets and clear ref-counts (fallback for scene switch / exit)</summary>
UniTask ReleaseAll();

/// <summary>Proactively unload unused assets</summary>
UniTask CleanupUnusedAssets();
```

### Asset Handle `AssetHandle<T>`

```csharp
/// <summary>The held asset; null if disposed</summary>
T Asset { get; }

/// <summary>Whether the handle is valid (not disposed and asset present)</summary>
bool IsValid { get; }

/// <summary>Release the reference held by this handle; idempotent, invokes Unity unload on the calling thread — call on the main thread</summary>
void Dispose();
```

### Generic Pool `ObjectPool<T>`

```csharp
/// <summary>Generic pool backed by ConcurrentStack, safe for multithreading; T must be a reference type</summary>
/// <param name="maxSize">Maximum idle objects, less than or equal to 0 means no limit</param>
/// <param name="factory">Delegate creating a new instance</param>
/// <param name="reset">Reset logic invoked on return (e.g. clearing data)</param>
ObjectPool(int maxSize, Func<T> factory, Action<T> reset = null);

/// <summary>Obtain an object: pop an idle one, otherwise call the factory</summary>
T Get();

/// <summary>Return an object: push onto the stack below the limit, otherwise discard</summary>
/// <param name="item">Object to return</param>
void Recycle(T item);

/// <summary>Clear the pool: remove all idle objects</summary>
void Clear();
```

### Basic Types

```csharp
/// <summary>The event trigger on value changed; T must implement IEquatable</summary>
T BindableProperty<T>.Value { get; set; }

/// <summary>Raised when the value changes</summary>
event Action<T> BindableProperty<T>.OnValueChanged;

/// <summary>Asset system type: Default (Resources) / YooAsset / Other</summary>
enum AssetsSystemType { Default, YooAsset, Other }

/// <summary>Procedure exit reason type: Completed / Timeout / Exception, etc.</summary>
enum ProcedureExitType { Completed, Timeout, Exception }

/// <summary>Automatically detect the display language; when true, DisplayLanguage is ignored and the system language is followed.</summary>
bool ProjectConfig.AutoLanguage { get; }

/// <summary>The display language; effective when AutoLanguage is false.</summary>
SystemLanguage ProjectConfig.DisplayLanguage { get; }

/// <summary>Whether to skip the splash screen at startup. Configure per license terms in builds.</summary>
bool ProjectConfig.SkipSplashScreen { get; }

/// <summary>The single source of truth for the CDN address: both the launcher and the hot-update layer read it.</summary>
ResourcesArea ProjectConfig.ResourcesArea { get; }

/// <summary>Internal resource address</summary>
string ResourcesArea.InnerUrl { get; }

/// <summary>Standby resource address</summary>
string ResourcesArea.StandbyUrl { get; }
```

---

## Lifecycle and Thread Semantics

- `EFC.Initialize()` renews the lifetime token; `QuitGames()` notifies `IOnAppQuit` subscribers, unregisters and destroys all singletons, clears containers, then destroys the EFC host and both root objects. Reuse requires explicit re-initialization.
- `Register` writes the registry under lock and calls `Init` outside the lock, with full rollback on failure; `Unregister` removes from the registry first for idempotency.
- `RunOnMainThread` posts actions to the next Update in FIFO order; passing `LifetimeToken` to UniTask waits makes pending waits abort on teardown.
- `AssetHandle<T>.Dispose()` is idempotent, invokes Unity unload on the calling thread — call on the main thread; `Asset` returns null after disposal.

## Boundaries and Notes

> Event types must be `struct`; `BindableProperty<T>`'s `T` is unconstrained, and comparison avoids boxing when `T` implements `IEquatable<T>`.

- `[Manager]` singletons run `Init` only on first `Instance` access; do not access hot-update singletons before hot-update DLLs load.
- `AssetHandle<T>` must be `Dispose()`d; `Asset` returns null afterwards.
- Under HybridCLR, `EF.Core` stays in AOT and is not in the hot-update list.
- `ResourcesArea` is the CDN address's single source of truth — with or without `EF.Launcher`, there are no two drifting configs.
