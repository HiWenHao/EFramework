# EF.RedDot

树形红点系统：脏标记刷新、批处理、数据驱动批量注册、显式值 / 聚合值分离与可替换渲染器。

**依赖**：`cn.efefef.core`、`com.unity.textmeshpro` ｜ **程序集**：`EF.RedDot` / `EF.RedDot.Editor` ｜ **命名空间**：`EasyFramework.RedDot`

## 特性

- 树形节点：父子聚合，子节点变化向上传播。
- 脏标记：`DirtySystem` 收集脏节点，`LateUpdate` 统一刷新；`BeginBatch` / `EndBatch` 合并多次修改。
- 数据驱动：`RegisterTree` 按拓扑序注册，不要求父先于子；缺失父键自动建 Dot 占位节点。
- `SetNumber(n)` 参与聚合；`SetOverride(n)` 强制态不被子节点覆盖，`ClearOverride()` 恢复聚合。
- 渲染器：`DotRenderer` / `NumberRenderer` / `TMPNumberRenderer` / `ImageRenderer`；`IRedDotContext` 支持无 Unity 单例测试。

## 安装

```json
"cn.efefef.reddot": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.reddot"
```

## 使用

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

## 常用 API

| API | 说明 |
|---|---|
| `InitSubsystem(dirtySystem, batchSystem, eventSystem)` | 初始化 / 注入子系统 |
| `RegisterNode(key, parentKey = null, ...)` / `RegisterTree(defs)` / `UnregisterNode(key)` | 节点注册与移除 |
| `GetNode(key)` / `TryGetNode(key, out node)` | 节点查询 |
| `SetNumbers(IReadOnlyList<KeyValuePair<string,int>>)` | 批量设值 |
| `BeginBatch()` / `EndBatch()` / `Flush()` | 批处理与立即刷新 |
| `RedDotNode.SetNumber(int)` / `SetOverride(int)` / `ClearOverride()` | 设值 / 强制态 / 恢复聚合 |
| `SetResourceProvider(Func<string, UniTask<Sprite>>)` / `ClearSpriteCache()` | 贴图加载注入与缓存清理 |

## 注意

- `BeginBatch` / `EndBatch` 必须成对，深度归零时才 Flush。
- `RegisterTree` 不会覆盖已存在节点的显示类型；资源热更后调用 `ClearSpriteCache()`。
- 示例见 `Samples~/RedDotExample`。
