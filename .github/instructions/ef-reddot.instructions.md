---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.RedDot 树形红点时使用，覆盖 RedDotSystem 数据门面、RedDotView 组件门面、脏标记批处理、显式值与聚合值分离、可替换渲染器。输入是 Packages/cn.efefef.reddot 下的 C# 代码或红点需求，输出符合数值与生命周期语义的代码与修复方案。不用于非 EF 的红点实现或第三方 UI 徽标库任务。"
applyTo: "Packages/cn.efefef.reddot/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-reddot/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.RedDot 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确注册树、设置数值、绑定视图与渲染器，不踩 pending 值与批处理生命周期的坑。

权威文档：`Packages/cn.efefef.reddot/README.md`。依赖 core + textmeshpro。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.reddot`，Runtime（15 cs）+ Editor（1 cs）+ `Editor Resources/Description/Editorlanguages.json` + `Samples~/RedDotExample`
- 程序集 `EF.RedDot`（`Runtime/EF.RedDot.asmdef`）、`EF.RedDot.Editor`（Editor asmdef）
- 命名空间 `EasyFramework.RedDot`（`Runtime/RedDotSystem.cs`）
- 依赖 `cn.efefef.core: 1.0.0`、`com.unity.textmeshpro: 3.0.9`
- **两个门面**：`RedDotSystem`（数据门面，**无 `[Manager]` 特性**，`MonoSingleton`，`ISingleton` + `IRedDotContext` + `ILateUpdate`，`Runtime/RedDotSystem.cs`）；`RedDotView`（Unity 组件门面，`MonoBehaviour`，`Runtime/RedDotView.cs`）
- 生命周期是**显式接口实现**：`ISingleton.Init()` / `ILateUpdate.LateUpdate()` / `ISingleton.Quit()`

## 2. 心智模型

1. 树形结构由**注册时的 `parentKey` 显式表达**（不是点分路径自动解析）；子节点变化向上传播为父节点聚合值。
2. **显式值 vs 聚合值分离**：`Number` 是已应用的值，`SetNumber` 只写 `_pendingNumber` 并标脏——**立即读 `Number` 可能是旧值**（`RedDotNode.cs`、`README.md`）。`Refresh()` 是 internal，在 `Flush` 时应用 pending 再聚合。
3. 三个子系统：`RedDotDirtySystem`（脏标记 + Flush）、`RedDotBatchSystem`（批处理）、`RedDotEventSystem`（变更通知），由 `InitSubsystem(...)` 注入，**重入会 D.Error 并跳过**。
4. `RedDotDisplayType { Dot, Number, Image, ImageNumber }`（`RedDotDisplayType.cs`）。
5. 渲染器 `RedDotRendererBase : MonoBehaviour`（`abstract UniTask Render(RedDotNode)` / `abstract void Hide()`，`Runtime/RedDotRendererBase.cs`），四种默认实现：`DotRenderer`（`Image` + `GameObject target`）、`NumberRenderer`（`Text`，>99 显示 `"99+"`）、`TMPNumberRenderer`（TMP 同构）、`ImageRenderer`（按 `ImagePath` 加载 Sprite，带 `_renderVersion` 防旧请求）。

## 3. 硬性规则（不可违反）

- **未初始化任一操作会 D.Error 并返回 null/0/false**：`EnsureSubsystemsReady()` 打印 `[ RedDotSystem ] Subsystems not set. Call InitSubsystem before using red dot features. Operation ignored.`。
- `BeginBatch()` / `EndBatch()` **必须成对**，嵌套按深度计数，深度归零才 Flush（见 README）；`End()` 未配对只 `D.Warning("[ RedDotBatchSystem ] End() called without a matching Begin(). Ignored.")` 且不再减负/Flush（`RedDotBatchSystem.cs`）。
- `Flush` 有 `_isFlushing` 重入短路、按 `Depth` 降序、逐节点 `try/catch` 并 `Debug.LogError($"[RedDot] Refresh 节点 '{node.Key}' 抛异常：{e}")`（`RedDotDirtySystem.cs`）——单节点异常不影响其余。
- `RegisterNode` 对已存在 key **静默返回旧节点**；缺父 `D.Error($"Parent Node Not Found : {parentKey}")` 返回 null。
- `RegisterTree` 对**引用但未定义的父键会自动建 Dot 占位父节点**；已存在 key 幂等复用但**不计入 registered、不告警**；环/无进展逐条 `D.Error($"[ RedDotSystem ] RegisterNode cycle detected at: {nodeDef.Key}")` 并 break。
- `SetNumber` 归一化：**Dot 型钳为 1/0**，非 Dot 负数钳 0；与 `_hasPendingNumber ? _pendingNumber : Number` 比较。
- `SetOverride` 先 `SetNumber` 再 `_hasOverride = true`；`ClearOverride` 叶子无子节点时 `SetNumber(0)`，有子节点时仅标脏等下帧聚合。
- `Refresh()` 先应用 pending，再走 `!_hasOverride && _children.Count > 0` 聚合，Dot 子节点按 `child.Number > 0 ? 1 : 0` 计入；**仅值变化才标父脏，且先标脏后 `NotifyValueChanged`**。
- `UnregisterNode` **连带移除所有子节点**。
- `SetNumbers` 缺 key 静默 skip。
- `SetResourceProvider(null)` 回落默认加载器；`ClearSpriteCache()` 只清默认加载器的图片；`Quit` 后**不置 null** `LoadSpriteAsync`防在途回调 NRE。
- `NullRedDotContext` 是 `internal sealed`，三处惰性上下文均为 `_context ?? RedDotSystem.Instance ?? NullRedDotContext.Instance`（`RedDotNode.cs`、`RedDotView.cs`、`RedDotBatchSystem.cs`）——业务可用无 Unity 单例测试。
- `RedDotView.SetKey` 在 Start 前只记 `_pendingKey`；`BindNode` 缺节点 `D.Error($"RedDot Node Not Found : {targetKey}")` 返回 false。
- `AddRenderer` 已订阅时主动 `RefreshAsync`，`RemoveRenderer` 时调 `render.Hide()`；`RefreshAsync` 逐渲染器 catch 并 `D.Error($"[RedDotView] {render} Render failed: {e}")`。
- `ImageRenderer` 在 await 后判 `currentVersion != _renderVersion` 丢弃旧请求 + `!image` 防销毁（`ImageRenderer.cs`）。
- `IsPaused` 是**红点系统自身的暂停开关**（`public bool IsPaused { get; set; }`，`RedDotSystem.cs`）：置 true 后 EFC 的 ILateUpdate 循环会跳过本系统（`EFC.cs`），`RedDotSystem.LateUpdate` 自己也再查一次并直接 return（`RedDotSystem.cs`），于是**自动脏刷新整体停掉**。注意两点：① 它**只停自动轮询**，手动 `Flush()`与 `EndBatch()` 触发的 Flush **不查 IsPaused、仍然生效**；② 它**不是框架全局暂停**，其他管理器的 Update/LateUpdate 不受影响。

## 4. 标准流程

```csharp
using System.Collections.Generic;   // KeyValuePair
using EasyFramework.RedDot;
using Cysharp.Threading.Tasks;

var red = RedDotSystem.Instance;

// 必须显式调用（包内不会自动调用！ISingleton.Init 反而把子系统置 null）；早于任何操作
red.InitSubsystem();

// 注册树（parentKey 显式指定）
red.RegisterTree(new[] {
    new RedDotTreeNodeDef("mail", null, RedDotDisplayType.Number),
    new RedDotTreeNodeDef("mail.system", "mail", RedDotDisplayType.Dot),
});

// 设数值（注意 Number 不会立即变）
var node = red.GetNode("mail.system");
node.SetNumber(3);
red.Flush();                     // 应用 pending + 聚合到父

// 批处理（必须成对）
red.BeginBatch();
red.SetNumbers(new[] { new KeyValuePair<string,int>("mail.system", 5) });
red.EndBatch();
```

## 5. View 绑定（Unity 组件侧）

```csharp
using EasyFramework.RedDot;
using UnityEngine;

// RedDotView 挂在 UI 物体上，Inspector 配 key 或代码设置
RedDotView view = GetComponent<RedDotView>();
view.SetKey("mail.system");
view.AddRenderer(numberRenderer);   // 实现 RedDotRendererBase
// 不需要时 view.RemoveRenderer(numberRenderer);
```

四渲染器前置：`DotRenderer` 需 `Image` + `target`；`NumberRenderer` 需 `Text`（`MaxDisplay=99`）；`TMPNumberRenderer` 需 `TextMeshProUGUI`；`ImageRenderer` 需 `Image` 且 `ImagePath` 非空。四者 `Reset()` 均在 `#if UNITY_EDITOR` 内，运行时 `AddComponent` 靠 `!target` / `!text` / `!image` 防御。

## 6. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 用点分 key 期待自动建树 | 树由注册时 parentKey 显式表达 |
| SetNumber 后立即读 Number 期待新值 | Number 是已应用值，SetNumber 只写 pending；Flush 后才更新 |
| BeginBatch 不配 EndBatch | 必须成对，否则不 Flush 且告警 |
| 以为 Dot 型能显示大于 1 的数 | Dot 钳为 1/0，用 Number/ImageNumber 显示计数 |
| 把 IsPaused 当框架全局暂停开关 | 它只停红点系统自己的自动脏刷新；手动 Flush/EndBatch 仍生效，其他管理器不受影响 |
| 未 InitSubsystem 就操作 | 会 D.Error 并返回 null/0/false |
| 重复 RegisterNode 期待新节点 | 已存在 key 静默返回旧节点 |
| 期待 RegisterTree 对重复 key 告警 | 幂等复用但不计入 registered、不告警 |
| 依赖 RedDotSystem 的 [Manager] 自动初始化 | 它没有 Manager 特性，按需访问 Instance 触发 |
| 非 Play 模式在 Inspector 期待数据 | Editor Inspector 提示 `NoDataOutsidePlayMode` |

## 7. 自检清单

- [ ] 树用 parentKey 显式注册，未依赖点分路径
- [ ] 理解 Number 是已应用值、pending 需 Flush
- [ ] BeginBatch / EndBatch 成对
- [ ] Dot 型数值按 1/0 语义使用
- [ ] 未把 IsPaused 当框架全局开关（它只停本系统自动脏刷新，手动 Flush 仍生效）
- [ ] 操作前子系统已初始化
- [ ] 渲染器前置组件已配置
- [ ] 自定义渲染器有 Hide 实现

## 8. 参考

- 数据门面：`Runtime/RedDotSystem.cs`；节点：`Runtime/RedDotNode.cs`
- 组件门面：`Runtime/RedDotView.cs`；上下文：`Runtime/IRedDotContext.cs`、`NullRedDotContext.cs`
- 子系统：`Runtime/RedDotDirtySystem.cs`、`RedDotBatchSystem.cs`、`RedDotEventSystem.cs`
- 渲染器：`Runtime/RedDotRendererBase.cs`、`DotRenderer.cs`、`NumberRenderer.cs`、`TMPNumberRenderer.cs`、`ImageRenderer.cs`
- 类型：`Runtime/RedDotDisplayType.cs`、`RedDotTreeNodeDef.cs`
- 编辑器：`Editor/RedDotSystemInspector.cs`；示例 `Samples~/RedDotExample`
