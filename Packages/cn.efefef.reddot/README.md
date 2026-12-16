# EF.RedDot

树形红点系统：脏标记刷新、批处理、数据驱动批量注册、显式值 / 聚合值分离与可替换渲染器。

---

## 核心概念

`RedDotSystem` 是数据门面，`RedDotView` 是 Unity 组件门面。节点按 key 组成树，子节点变化向上传播为父节点聚合值。

- **脏系统** `RedDotDirtySystem`：收集脏节点，`LateUpdate` 统一刷新；`Flush()` 可手动忽略批处理状态立即刷新。
- **批处理** `RedDotBatchSystem`：`BeginBatch` / `EndBatch` 成对，深度归零才触发刷新。
- **事件系统** `RedDotEventSystem`：节点变更的发布 / 订阅；`IRedDotContext` 让三个子系统可注入，便于无 Unity 单例测试。
- **渲染器** `RedDotRendererBase`：`DotRenderer` / `NumberRenderer` / `TMPNumberRenderer` / `ImageRenderer` 四种展示。

> `SetNumber` 是参与聚合的显式值（本帧 `LateUpdate` 或手动 `Flush` 才生效）；`SetOverride` 是强制态，不被子节点覆盖，`ClearOverride` 恢复聚合。

## 特性

- **树形聚合**：父子关系由注册时的 `parentKey` 显式表达（非 key 点分路径自动解析），子节点变化向上传播；`RegisterTree` 按拓扑序注册，不要求父先于子。
- **缺失父键补位**：定义中引用但未注册的父键自动创建 `Dot` 类型占位节点；存在环时剩余节点跳过并告警。
- **批处理**：`SetNumbers` 内部自动 `Begin/End`，一次刷新；嵌套 `BeginBatch` 用深度计数。
- **四种显示类型**：`RedDotDisplayType` 的 `Dot` / `Number` / `Image` / `ImageNumber`。
- **可替换资源加载**：`SetResourceProvider(Func<string, UniTask<Sprite>>)` 注入 Addressables / AssetBundle 等加载逻辑。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core` 与 `com.unity.textmeshpro`）：

```json
"cn.efefef.reddot": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.reddot"
```

## 快速开始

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

## API 参考

### 系统门面 `RedDotSystem`

```csharp
/// <summary>是否暂停</summary>
bool IsPaused { get; set; }

/// <summary>脏系统，负责收集和刷新被标记为脏的红点节点</summary>
RedDotDirtySystem DirtySystem { get; }

/// <summary>批处理系统，用于控制是否在批处理模式下延迟刷新</summary>
RedDotBatchSystem BatchSystem { get; }

/// <summary>事件系统，负责红点变更事件的发布和订阅</summary>
RedDotEventSystem EventSystem { get; }

/// <summary>异步加载精灵图片的委托，可替换为自定义加载逻辑（如 Addressables、AssetBundle）</summary>
Func<string, UniTask<Sprite>> LoadSpriteAsync { get; }

/// <summary>所有已注册的红点节点（只读），未初始化时返回 null</summary>
IReadOnlyCollection<RedDotNode> Nodes { get; }

/// <summary>初始化子系统（脏系统、批处理系统、事件系统），参数为 null 时自动创建默认实例</summary>
/// <param name="dirtySystem">新的脏系统（为 null 则创建默认）</param>
/// <param name="batchSystem">新的批处理系统（为 null 则创建默认）</param>
/// <param name="eventSystem">新的事件系统（为 null 则创建默认）</param>
void InitSubsystem(RedDotDirtySystem dirtySystem = null, RedDotBatchSystem batchSystem = null, RedDotEventSystem eventSystem = null);

/// <summary>设置资源加载代理器</summary>
/// <param name="spriteLoader">资源加载代理器</param>
void SetResourceProvider(Func<string, UniTask<Sprite>> spriteLoader);

/// <summary>清理默认加载的全部图片缓存；通过 SetResourceProvider 重设加载器后此函数不清理这些图片</summary>
void ClearSpriteCache();

/// <summary>注册红点节点</summary>
/// <param name="key">节点的唯一标识键</param>
/// <param name="parentKey">父节点的键（可选）</param>
/// <param name="displayType">红点显示类型</param>
/// <param name="imagePath">红点图标资源路径（可选）</param>
/// <returns>注册成功返回节点实例，失败返回 null</returns>
RedDotNode RegisterNode(string key, string parentKey = null, RedDotDisplayType displayType = RedDotDisplayType.Dot, string imagePath = null);

/// <summary>按拓扑序批量注册红点树；定义中引用但未注册也未定义的父键自动创建 Dot 占位节点</summary>
/// <param name="defs">节点定义列表</param>
/// <returns>成功注册的节点数；存在环时剩余节点跳过并告警</returns>
int RegisterTree(IReadOnlyList<RedDotTreeNodeDef> defs);

/// <summary>根据键获取红点节点</summary>
/// <param name="key">节点的唯一标识键</param>
/// <returns>节点实例，不存在返回 null</returns>
RedDotNode GetNode(string key);

/// <summary>尝试根据键获取红点节点</summary>
/// <param name="key">节点的唯一标识键</param>
/// <param name="node">输出节点实例</param>
/// <returns>是否成功获取节点</returns>
bool TryGetNode(string key, out RedDotNode node);

/// <summary>注销红点节点及其所有子节点</summary>
/// <param name="key">节点的唯一标识键</param>
void UnregisterNode(string key);

/// <summary>批量设置多个节点的数值（内部自动 Begin/End，一次刷新）</summary>
/// <param name="values">键与数值的键值对列表</param>
/// <returns>成功设置的节点数</returns>
int SetNumbers(IReadOnlyList<KeyValuePair<string, int>> values);

/// <summary>开始批处理</summary>
void BeginBatch();

/// <summary>结束批处理，深度归零时触发刷新</summary>
void EndBatch();

/// <summary>手动刷新所有脏节点（忽略批处理状态）</summary>
void Flush();
```

### 节点 `RedDotNode`

```csharp
/// <summary>节点唯一标识</summary>
string Key { get; }

/// <summary>当前数值（已应用）</summary>
int Number { get; }

/// <summary>图片路径（仅 Image / ImageNumber 使用）</summary>
string ImagePath { get; }

/// <summary>显示类型</summary>
RedDotDisplayType DisplayType { get; }

/// <summary>父节点</summary>
RedDotNode Parent { get; }

/// <summary>子节点只读列表</summary>
IReadOnlyList<RedDotNode> Children { get; }

/// <summary>节点深度（根节点深度为 0）</summary>
int Depth { get; }

/// <summary>精灵异步加载委托（透传自上下文，供渲染器使用）</summary>
Func<string, UniTask<Sprite>> LoadSpriteAsync { get; }

/// <summary>设置节点数值，实际生效在 LateUpdate 或手动 Flush；立即读 Number 可能拿到旧值</summary>
/// <param name="number">要设置的数值</param>
void SetNumber(int number);

/// <summary>强制设置数值并压制子节点聚合，直到 ClearOverride</summary>
/// <param name="number">要强制设置的数值</param>
void SetOverride(int number);

/// <summary>清除显式设值覆盖，恢复为聚合子节点数值</summary>
void ClearOverride();

/// <summary>设置父节点</summary>
/// <param name="parent">新的父节点</param>
void SetParent(RedDotNode parent);

/// <summary>从父节点移除自身</summary>
void RemoveFromParent();

/// <summary>释放节点资源</summary>
void Dispose();
```

### Unity 组件 `RedDotView`

```csharp
/// <summary>注入子系统上下文（用于测试或自定义门面；null 恢复默认单例）</summary>
/// <param name="context">上下文实例</param>
void SetContext(IRedDotContext context);

/// <summary>设置红点节点的键；已初始化时自动解绑旧节点并绑定新节点</summary>
/// <param name="newKey">新的节点键</param>
void SetKey(string newKey);

/// <summary>手动添加渲染器</summary>
/// <param name="render">要添加的渲染器</param>
void AddRenderer(RedDotRendererBase render);

/// <summary>手动移除渲染器</summary>
/// <param name="render">要移除的渲染器</param>
void RemoveRenderer(RedDotRendererBase render);
```

### 子系统与定义

```csharp
/// <summary>是否处于批处理模式</summary>
bool RedDotBatchSystem.IsBatching { get; }

/// <summary>开始批处理</summary>
void RedDotBatchSystem.Begin();

/// <summary>结束批处理，深度归零时触发刷新</summary>
void RedDotBatchSystem.End();

/// <summary>将节点标记为脏（需要刷新）</summary>
void RedDotDirtySystem.MarkDirty(RedDotNode node);

/// <summary>从脏集合移除节点（注销 / 释放时调用，避免 Flush 访问已释放节点）</summary>
void RedDotDirtySystem.UnmarkDirty(RedDotNode node);

/// <summary>清空所有脏节点（生命周期退出时调用）</summary>
void RedDotDirtySystem.Clear();

/// <summary>刷新所有脏节点</summary>
void RedDotDirtySystem.Flush();

/// <summary>红点树节点定义（数据驱动注册用）</summary>
/// <param name="key">节点键</param>
/// <param name="parentKey">父节点键（可为空）</param>
/// <param name="displayType">显示类型</param>
/// <param name="imagePath">图片路径（可选）</param>
RedDotTreeNodeDef(string key, string parentKey = null, RedDotDisplayType displayType = RedDotDisplayType.Dot, string imagePath = null);
```

---

## 数值语义

- `RedDotDisplayType`：`Dot`（仅红点）/ `Number`（数字）/ `Image`（自定义图片）/ `ImageNumber`（图片 + 数字）。
- `SetNumber` 参与父子聚合；`SetOverride` 强制态压制子节点变化，`ClearOverride` 后恢复聚合。
- 数值变更在 `LateUpdate` 统一生效，写入后立即读 `Number` 可能拿到旧值——需要即时一致性用 `Flush()`。
- `RegisterTree` 不覆盖已存在节点的显示类型；资源热更后调用 `ClearSpriteCache()`。

## 边界与注意

> `BeginBatch` / `EndBatch` 必须成对，嵌套按深度计数，深度归零时才 Flush。

- `UnregisterNode` 会连带移除所有子节点；`ClearSpriteCache` 只清理默认加载器加载的图片。
- `IRedDotContext` 可注入无 Unity 单例的测试环境；示例见 `Samples~/RedDotExample`。
