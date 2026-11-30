# EF.RedDot

树形红点系统：脏标记刷新、批处理、数据驱动批量注册、显式值 / 聚合值分离与可替换渲染器。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.reddot` / EF.RedDot |
| 版本 / Unity | 0.2.0 / 2021.3.10f1+ |
| 依赖 | `cn.efefef.core`、`com.unity.textmeshpro` |
| 程序集 | `EF.RedDot`（Runtime）、`EF.RedDot.Editor`（Editor） |
| 门面 / 命名空间 | `EasyFramework.RedDot.RedDotSystem`（`MonoSingleton`） |

## 核心能力

- 树形节点：父子聚合，子节点变化向上传播；`RegisterNode` / `RegisterTree` / `UnregisterNode` / `GetNode`。
- 脏标记：`DirtySystem` 收集脏节点，`LateUpdate` 统一刷新；`BeginBatch` / `EndBatch` 把多次修改合并为一次 Flush。
- 数据驱动：`RegisterTree(IReadOnlyList<RedDotTreeNodeDef>)` 按拓扑序注册，不要求父先于子；缺失父键自动建 Dot 占位节点。
- 显式值 vs 聚合：`SetNumber(n)` 参与子节点聚合；`SetOverride(n)` 强制态不会被子节点覆盖，`ClearOverride()` 恢复聚合。
- 可替换子系统：`InitSubsystem(dirty, batch, event)` 注入自定义实现；`IRedDotContext` 支持 fake 测试。
- 渲染：`DotRenderer` / `NumberRenderer` / `TMPNumberRenderer` / `ImageRenderer`，均继承 `RedDotRendererBase`；`RedDotView` 组合多个渲染器。

## 快速开始

```csharp
using EasyFramework.RedDot;

RedDotSystem.Instance.InitSubsystem();   // 首次使用前一次
RedDotSystem.Instance.RegisterTree(new[]
{
    new RedDotTreeNodeDef("task"),
    new RedDotTreeNodeDef("task.reward", "task"),
});

RedDotNode node = RedDotSystem.Instance.RegisterNode("task.reward");
node.SetNumber(1);                        // 下一帧 LateUpdate 生效

RedDotSystem.Instance.BeginBatch();
node.SetNumber(2);
RedDotSystem.Instance.SetNumbers(new[]
{
    new KeyValuePair<string, int>("task.mail", 1),
});
RedDotSystem.Instance.EndBatch();          // 深度归零时统一 Flush
```

## API 速查

| 成员 | 作用 |
|---|---|
| `InitSubsystem(RedDotDirtySystem dirtySystem = null, RedDotBatchSystem batchSystem = null, RedDotEventSystem eventSystem = null)` | 初始化 / 注入子系统 |
| `RegisterNode(string key, string parentKey = null, ...)` | 注册或获取节点 |
| `RegisterTree(IReadOnlyList<RedDotTreeNodeDef> defs)` | 拓扑序批量注册，返回节点数 |
| `GetNode(key)` / `TryGetNode(key, out node)` / `UnregisterNode(key)` | 节点查询与移除 |
| `SetNumbers(IReadOnlyList<KeyValuePair<string,int>> values)` | 一次批量设值 |
| `BeginBatch()` / `EndBatch()` / `Flush()` | 批处理与立即刷新 |
| `SetResourceProvider(Func<string, UniTask<Sprite>>)` / `ClearSpriteCache()` | 贴图加载注入与缓存清理 |
| `RedDotNode.SetNumber(int)` / `SetOverride(int)` / `ClearOverride()` | 节点设值 / 强制态 / 恢复聚合 |
| `RedDotView.SetContext(IRedDotContext)` / `SetKey(string)` / `AddRenderer(...)` / `RemoveRenderer(...)` | 视图绑定 |
| `IRedDotContext` | `DirtySystem` / `EventSystem` / `LoadSpriteAsync` / `GetNode` |

## 配置与扩展点

- `RedDotTreeNodeDef(key, parentKey, displayType, imagePath)` 定义节点静数据；`RedDotDisplayType` 决定渲染形态。
- `SetResourceProvider` 注入项目自己的 Sprite 加载（可接 `AssetsManager`）；`ClearSpriteCache` 在资源热更后调用。
- 事件经 `RedDotEventSystem` 分发；自定义事件系统可替换默认实现。
- `Samples~/RedDotExample` 提供 `RedDotTreeSetup` 与 `RedDotTestUI` 两个可复制示例。

## 边界与注意

- `SetNumber` 之后子节点变化仍会重新聚合父节点；需要固定父态时用 `SetOverride`，并记得 `ClearOverride`。
- `BeginBatch` / `EndBatch` 必须成对；只有深度归零时才 Flush。
- `RegisterTree` 自动创建缺失的父占位节点，但不会覆盖已存在节点的显示类型。
- `RedDotView` 依赖 `IRedDotContext`；单元测试可注入 fake，无需启动 Unity 单例。

## 目录结构

```
cn.efefef.reddot/
├── Runtime/RedDotSystem.cs / RedDotNode.cs / RedDotTreeNodeDef.cs
├── Runtime/RedDotDirtySystem.cs / RedDotBatchSystem.cs / RedDotEventSystem.cs
├── Runtime/RedDotView.cs / RedDotRendererBase.cs / DotRenderer.cs / NumberRenderer.cs / TMPNumberRenderer.cs / ImageRenderer.cs
└── Samples~/RedDotExample
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.reddot": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.reddot"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.reddot": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.reddot&ref=cn.efefef.reddot-v0.1.0"
```

## 资料来源

- `package.json`：版本、依赖、samples
- `Runtime/RedDotSystem.cs:137,158,170,184,219,281,295,309,343,367,377,387`：公开 API
- `Runtime/RedDotNode.cs:88,114,135,145`：节点构造与设值语义
- `Runtime/IRedDotContext.cs:24,27,30,33,36`：解耦上下文
- `Runtime/RedDotTreeNodeDef.cs:18,40`：批量注册数据结构
