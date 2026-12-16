# EF.RedDot

Tree-structured red dot system: dirty-flag refresh, batching, data-driven bulk registration, explicit vs aggregated values and replaceable renderers.

---

## Core Concepts

`RedDotSystem` is the data facade, `RedDotView` the Unity component facade. Nodes form a tree via explicitly registered `parentKey` relations (no dotted-key auto-parsing); child changes propagate upward as the parent's aggregated value.

- **Dirty system** `RedDotDirtySystem`: collects dirty nodes and flushes them in `LateUpdate`; `Flush()` forces an immediate flush ignoring batch state.
- **Batch system** `RedDotBatchSystem`: `BeginBatch` / `EndBatch` come in pairs, flush only when depth returns to zero.
- **Event system** `RedDotEventSystem`: publish / subscribe for node changes; `IRedDotContext` makes all three subsystems injectable for Unity-free singleton tests.
- **Renderer** `RedDotRendererBase`: four display types — `DotRenderer` / `NumberRenderer` / `TMPNumberRenderer` / `ImageRenderer`.

> `SetNumber` is an explicit value that participates in aggregation (applies on this frame's `LateUpdate` or manual `Flush`); `SetOverride` is a forced state not overwritten by children, `ClearOverride` restores aggregation.

## Features

- **Tree aggregation**: parent-child relations are expressed by an explicit `parentKey` at registration time (not dotted key paths), child changes propagate upward; `RegisterTree` registers in topological order, parents need not precede children.
- **Missing-parent placeholders**: a parent key referenced but not registered gets an auto-created `Dot` placeholder; cycles skip remaining nodes with a warning.
- **Batching**: `SetNumbers` auto wraps `Begin/End` for a single flush; nested `BeginBatch` uses a depth counter.
- **Four display types**: `RedDotDisplayType` with `Dot` / `Number` / `Image` / `ImageNumber`.
- **Replaceable loading**: `SetResourceProvider(Func<string, UniTask<Sprite>>)` injects Addressables / AssetBundle loaders.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core` and `com.unity.textmeshpro`):

```json
"cn.efefef.reddot": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.reddot"
```

## Quick Start

```csharp
using System.Collections.Generic;
using EasyFramework.RedDot;

RedDotSystem.Instance.InitSubsystem();
RedDotSystem.Instance.RegisterTree(new[]
{
    new RedDotTreeNodeDef("task"),
    new RedDotTreeNodeDef("task.reward", "task"),
});

RedDotNode node = RedDotSystem.Instance.RegisterNode("task.reward");
node.SetNumber(1);

RedDotSystem.Instance.BeginBatch();
RedDotSystem.Instance.SetNumbers(new[]
{
    new KeyValuePair<string, int>("task.mail", 1),
});
RedDotSystem.Instance.EndBatch();
```

---

## API Reference

### System Facade `RedDotSystem`

```csharp
/// <summary>Whether the system is paused</summary>
bool IsPaused { get; set; }

/// <summary>Dirty system, responsible for collecting and flushing red dot nodes marked as dirty.</summary>
RedDotDirtySystem DirtySystem { get; }

/// <summary>Batch system, used to control whether to delay flushing while in batching mode.</summary>
RedDotBatchSystem BatchSystem { get; }

/// <summary>Event system, responsible for publishing and subscribing to red dot change events.</summary>
RedDotEventSystem EventSystem { get; }

/// <summary>Delegate for asynchronous sprite loading. User can replace with custom logic (e.g. Addressables, AssetBundle).</summary>
Func<string, UniTask<Sprite>> LoadSpriteAsync { get; }

/// <summary>Gets all registered red dot nodes (read-only). Returns null before initialization.</summary>
IReadOnlyCollection<RedDotNode> Nodes { get; }

/// <summary>Initialize the subsystems (dirty, batch, event). If a parameter is null, a default instance will be created automatically.</summary>
/// <param name="dirtySystem">New dirty system (creates default if null)</param>
/// <param name="batchSystem">New batch system (creates default if null)</param>
/// <param name="eventSystem">New event system (creates default if null)</param>
void InitSubsystem(RedDotDirtySystem dirtySystem = null, RedDotBatchSystem batchSystem = null, RedDotEventSystem eventSystem = null);

/// <summary>Set up resource loading proxy</summary>
/// <param name="spriteLoader">Resource proxy</param>
void SetResourceProvider(Func<string, UniTask<Sprite>> spriteLoader);

/// <summary>Clear all the cached images that are loaded by default. Images loaded through SetResourceProvider are not cleaned up by this function.</summary>
void ClearSpriteCache();

/// <summary>Registers a red dot node.</summary>
/// <param name="key">Unique key of the node</param>
/// <param name="parentKey">Key of the parent node (optional)</param>
/// <param name="displayType">Red dot display type</param>
/// <param name="imagePath">Resource path of the red dot icon (optional)</param>
/// <returns>Returns the node instance on success, null on failure</returns>
RedDotNode RegisterNode(string key, string parentKey = null, RedDotDisplayType displayType = RedDotDisplayType.Dot, string imagePath = null);

/// <summary>Register a red dot tree in topological order; a parent key referenced but neither defined nor registered gets an auto-created Dot placeholder.</summary>
/// <param name="defs">Node definition list</param>
/// <returns>Number registered; cyclic nodes are skipped with warnings</returns>
int RegisterTree(IReadOnlyList<RedDotTreeNodeDef> defs);

/// <summary>Gets the red dot node by key.</summary>
/// <param name="key">Unique key of the node</param>
/// <returns>Node instance, or null if not found</returns>
RedDotNode GetNode(string key);

/// <summary>Tries to get the red dot node by key.</summary>
/// <param name="key">Unique key of the node</param>
/// <param name="node">Output node instance</param>
/// <returns>Whether the node was successfully obtained</returns>
bool TryGetNode(string key, out RedDotNode node);

/// <summary>Unregisters the red dot node and all its children.</summary>
/// <param name="key">Unique key of the node</param>
void UnregisterNode(string key);

/// <summary>Set numbers for multiple nodes in one batch (auto Begin/End, single flush).</summary>
/// <param name="values">Key-value pairs of node keys and numbers</param>
/// <returns>Number of nodes successfully set</returns>
int SetNumbers(IReadOnlyList<KeyValuePair<string, int>> values);

/// <summary>Begin batch processing</summary>
void BeginBatch();

/// <summary>End batch processing, trigger flush when depth reaches zero</summary>
void EndBatch();

/// <summary>Manually flushes all dirty nodes (ignores batch status).</summary>
void Flush();
```

### Node `RedDotNode`

```csharp
/// <summary>Unique key of the node</summary>
string Key { get; }

/// <summary>Current number (already applied)</summary>
int Number { get; }

/// <summary>Image path (used only for Image/ImageNumber display type)</summary>
string ImagePath { get; }

/// <summary>Display type</summary>
RedDotDisplayType DisplayType { get; }

/// <summary>Parent node</summary>
RedDotNode Parent { get; }

/// <summary>Read-only list of child nodes</summary>
IReadOnlyList<RedDotNode> Children { get; }

/// <summary>Node depth (root depth = 0)</summary>
int Depth { get; }

/// <summary>Async sprite loader forwarded from context, for renderers.</summary>
Func<string, UniTask<Sprite>> LoadSpriteAsync { get; }

/// <summary>Set node number (applies in LateUpdate or manual Flush); reading Number immediately may return the old value.</summary>
/// <param name="number">Number to set</param>
void SetNumber(int number);

/// <summary>Force a number and suppress child aggregation until ClearOverride.</summary>
/// <param name="number">Number to force</param>
void SetOverride(int number);

/// <summary>Clear the explicit-value override so the node resumes aggregating its children.</summary>
void ClearOverride();

/// <summary>Set parent node</summary>
/// <param name="parent">New parent node</param>
void SetParent(RedDotNode parent);

/// <summary>Remove itself from parent</summary>
void RemoveFromParent();

/// <summary>Dispose node resources</summary>
void Dispose();
```

### Unity Component `RedDotView`

```csharp
/// <summary>Inject the subsystem context (for tests/custom facade; null restores the default singleton).</summary>
/// <param name="context">Context instance</param>
void SetContext(IRedDotContext context);

/// <summary>Set the key of the red dot node; if already initialized, automatically unbinds the old node and binds the new one.</summary>
/// <param name="newKey">New node key</param>
void SetKey(string newKey);

/// <summary>Manually add a renderer</summary>
/// <param name="render">Renderer to add</param>
void AddRenderer(RedDotRendererBase render);

/// <summary>Manually remove a renderer</summary>
/// <param name="render">Renderer to remove</param>
void RemoveRenderer(RedDotRendererBase render);
```

### Subsystems and Definition

```csharp
/// <summary>Whether in batch mode</summary>
bool RedDotBatchSystem.IsBatching { get; }

/// <summary>Begin batch processing</summary>
void RedDotBatchSystem.Begin();

/// <summary>End batch processing, trigger flush when depth reaches zero</summary>
void RedDotBatchSystem.End();

/// <summary>Mark node as dirty (needs refresh)</summary>
void RedDotDirtySystem.MarkDirty(RedDotNode node);

/// <summary>Unmark a node (called when the node is unregistered/disposed, so Flush never touches a disposed node).</summary>
void RedDotDirtySystem.UnmarkDirty(RedDotNode node);

/// <summary>Clear all dirty nodes (called on teardown to avoid retaining disposed nodes).</summary>
void RedDotDirtySystem.Clear();

/// <summary>Flush all dirty nodes</summary>
void RedDotDirtySystem.Flush();

/// <summary>Red dot tree node definition (for data-driven registration).</summary>
/// <param name="key">Node key</param>
/// <param name="parentKey">Parent node key (may be null)</param>
/// <param name="displayType">Display type</param>
/// <param name="imagePath">Image path (optional)</param>
RedDotTreeNodeDef(string key, string parentKey = null, RedDotDisplayType displayType = RedDotDisplayType.Dot, string imagePath = null);
```

---

## Number Semantics

- `RedDotDisplayType`: `Dot` / `Number` / `Image` / `ImageNumber`.
- `SetNumber` participates in parent-child aggregation; `SetOverride` forces a state that suppresses child changes, `ClearOverride` restores aggregation.
- Number changes apply in `LateUpdate`; reading `Number` immediately after writing may return the old value — call `Flush()` for instant consistency.
- `RegisterTree` does not overwrite the display type of existing nodes; call `ClearSpriteCache()` after asset hot updates.

## Boundaries and Notes

> `BeginBatch` / `EndBatch` must be paired; nesting is counted by depth, flush occurs only when depth reaches zero.

- `UnregisterNode` removes all children as well; `ClearSpriteCache` only clears images loaded by the default loader.
- `IRedDotContext` enables injection for tests without Unity singletons; see `Samples~/RedDotExample`.
