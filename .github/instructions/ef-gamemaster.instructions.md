---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.GameMaster 调试命令时使用，覆盖静态门面注册/执行、GmRisk 风险分级、GmCommandContext 取消令牌、执行历史与 Editor 面板。输入是 Packages/cn.efefef.gamemaster 下的 C# 代码或 GM 命令需求，输出符合命令注册约定的代码与修复方案。不用于非 EF 的调试面板或第三方 GM 框架任务。"
applyTo: "Packages/cn.efefef.gamemaster/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-gamemaster/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.GameMaster 使用技能

面向任何 AI 编码工具的可执行指南。目标：在本仓库中用 EF.GameMaster 正确注册、执行、排查 GM 命令，不绕过门面，不误判风险等级，不破坏命令的跨程序集契约。

所有路径均为仓库根目录相对路径。权威文档：`Packages/cn.efefef.gamemaster/README.md`（含完整 API 签名）。本技能给出心智模型、硬性规则和落地流程；API 细节以 README 和源码为准，拿不准时先读源码再写代码。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.gamemaster`（Runtime + Editor + Samples）
- 命名空间：`EasyFramework.GameMaster`；编辑器命名空间：`EasyFramework.GameMaster.Editor`
- 异步模型：`Cysharp.Threading.Tasks.UniTask`
- 依赖程序集：业务代码 asmdef 引用 `EF.GameMaster`；Editor 引用 `EF.GameMaster.Editor`
- 包依赖：`cn.efefef.core`、`com.cysharp.unitask`
- 入口类：`GameMasterManager`（`[Manager(Order = -1000)]`，`MonoSingleton`），**按需初始化**——EFC 不自动实例化 `[Manager]`，只有访问 `Instance` 才走注册→Init 链

## 2. 心智模型

1. `GameMasterManager` 是唯一静态门面；业务通过 `Register` / `Run` / `RunAll` / `CancelAll` / `GetInfos` / `GetHistory` / `IsReady` 操作，不直接 new 管理器。
2. 命令模型三件套：
   - `GmCommandDelegate`：`UniTask GmCommandDelegate(GmCommandContext context)`（**非泛型委托，刻意跨 HybridCLR 程序集边界安全**）。
   - `GmCommandContext`：携带 `Args`（参数文本）与 `Cancellation`（当前会话令牌）。
   - `GmResult`：`Id` / `Success` / `Message` / `TimestampUtc` / `Args`。
3. `GmCommandInfo` 是只读元数据（`Id` / `DisplayName` / `Section` / `Risk` / `ParamHint`），**不含委托**，Editor 与 Runtime 共用；`Section` 默认 `"Common"`。
4. `GmRisk` 四级：`ReadOnly`（只读）/ `Normal`（副作用可恢复）/ `Dangerous`（副作用显著，需确认）/ `Destructive`（可能数据丢失）。
5. Editor 面板 `GmWindow`：菜单 `EFTools/🎮 Game Master/Open Panel`（`MenuItemToolkit.GameMaster + "Open Panel"`），**仅 Play 模式可用**；对 `Dangerous` 及以上命令要求二次确认。
6. 非 Editor / 非 Development 构建下门面是**条件编译的空实现**（`#if UNITY_EDITOR || DEVELOPMENT_BUILD` 互斥两套类，发布版内部用 `Dummy` 字段提供 Instance 兼容），业务代码无需 `#if` 包裹。

## 3. 硬性规则（不可违反）

- 命令 delegate 必须是 `UniTask GmCommandDelegate(GmCommandContext)` 形态——**不要用泛型委托**，那是跨 HybridCLR 程序集边界的安全契约。
- `Register` 参数：`id`（唯一标识，须匹配 `^[A-Za-z_][A-Za-z0-9_.]*$`）、`display`（展示名原文）、`GmRisk`、`GmCommandDelegate`、可选 `paramHint` 与 `section`；**非法 ID、空显示名、空委托会被拒绝**；Init 前注册会暂存、Init 末尾回放，支持域重载后重新注册。
- `display` 是注册时原文，**不做多语言解析**；面板自身的文本才走 `LC.Combine("GameMaster.*")`。
- `Run(id, args)` 串行执行并异常隔离：单条命令失败不影响后续命令；`RunAll()` 用空参数文本，需要参数的命令用 `Run(id, args)`。
- `_running` 忙时 `Run` / `RunAll` 返回 `Busy`，**不并发执行**；框架未就绪时 `Run` 返回 `Success=false` + `Message="NotInitialized"`，`RunAll` 返回单条同内容失败结果。
- `CancelAll` 取消当前会话全部命令（仅 `_running` 时取消并换新 CTS）——门面已用 `AttachExternalCancellation(linked.Token)` 统一中断整条 await 链，业务 delegate 传给底层 I/O 只是优化，不是取消生效的前提。
- 历史上限 **200**（`MaxHistoryCount`），超出从头部环形丢弃；`GetHistory()` 返回快照，**无去重**；不要按旧索引长期持有。
- 重复注册同一 `id` **覆盖旧委托**：替换委托与元数据，条目保留首次注册的位置（不改变注册顺序）；`Remove(id)` 返回是否移除成功。
- `Run` 返回 `GmResult`，**失败不抛异常**（异常被收敛进 `Success=false` + `Message`）；不要在外面套 `try/catch` 期待捕获业务异常。
- 命令不要依赖「一次性执行」标记：失败后由调用方再次 `Run` 会再调一次 delegate（框架自身不做自动重试）。
- 破坏性命令（`Dangerous` / `Destructive`）在 Editor 面板必须二次确认；**非面板路径（代码直接 `Run`）没有这道门禁**，业务自行负责。
- 本包只提供机制，安装后需业务注册命令；面板命令列表来自 `GetInfos()`，未注册的命令面板看不到。

## 4. 标准流程：注册并执行一条命令

### 4.1 业务侧注册

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.GameMaster;

GameMasterManager.Register(
    "flow.scene", "切换场景", GmRisk.Dangerous,
    ctx => UniTask.CompletedTask,   // 实际用 ctx.Args 拿参数、ctx.Cancellation 传取消
    "要切换的场景名", "场景");
```

- 注册时机：可在任意初始化阶段调用；若发生在 `GameMasterManager.Init` 之前会暂存并在 Init 末尾回放，域重载后业务重新注册即可。
- 参数文本约定：`args` 是原始字符串，解析规则由命令自己定；`ParamHint` 只用于面板提示，不自动解析。

### 4.2 执行与查询

```csharp
GmResult result = await GameMasterManager.Run("flow.scene", "MainScene");
if (!result.Success) { /* result.Message 是失败原因 */ }

List<GmResult>      all     = await GameMasterManager.RunAll();  // 空参数执行全部
List<GmCommandInfo> infos   = GameMasterManager.GetInfos();      // 面板列表
List<GmResult>      history = GameMasterManager.GetHistory();    // 执行历史快照
GameMasterManager.CancelAll();                                   // 取消当前会话
bool ready = GameMasterManager.IsReady;                          // 是否已就绪
```

### 4.3 Editor 面板

- 菜单 `EFTools/🎮 Game Master/Open Panel` 打开（Play 模式）；注册的命令按 `Section` 分组展示，`ParamHint` 显示在参数输入框。
- `Dangerous` / `Destructive` 命令点执行后弹 `EditorUtility.DisplayDialog` 二次确认。
- 示例工程：`Samples~/GmPanelExample`（命令注册、分区列表、参数输入与执行面板，含场景与预制体）。

## 5. 运行时用法模板

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.GameMaster;
using UnityEngine.SceneManagement;

// 带取消与参数的命令
GameMasterManager.Register(
    "flow.scene", "切换场景", GmRisk.Dangerous,
    async ctx =>
    {
        // 参数校验：静默 return 会被记为 Success=true，要可读失败须抛异常（门面收敛为 Success=false+Message）
        if (string.IsNullOrWhiteSpace(ctx.Args))
            throw new ArgumentException("scene name required");
        if (!Application.CanStreamedLevelBeLoaded(ctx.Args))
            throw new ArgumentException("scene not in build settings: " + ctx.Args);
        await SceneManager.LoadSceneAsync(ctx.Args);
    },
    "要切换的场景名", "场景");

// 只读命令
GameMasterManager.Register(
    "debug.fps", "查询帧率", GmRisk.ReadOnly,
    ctx => UniTask.CompletedTask,
    section: "调试");
```

## 6. 风险与执行语义要点

- 四级风险只有 Editor 面板消费（`Dangerous` 及以上弹确认）；Runtime 门面不因 `GmRisk` 改变执行行为。
- `Run` / `RunAll` 是**串行**的：前一条没完成前不启动下一条；忙时返回 `Busy` 结果（不是异常）。
- `GmResult.TimestampUtc` 是 UTC 时间，面板展示需自行转本地。
- 取消由门面用 `AttachExternalCancellation(linked.Token)` 统一中断整条 await 链；delegate 额外检查/传递 `ctx.Cancellation` 只优化底层 I/O，不是取消生效的前提。
- 历史上限 200 且**无去重**（环形丢弃最旧）；`GetHistory()` 是快照，不要长期持有同一 List 引用期待它自动更新。

## 7. Editor 面板要点

- `GmWindow` 是 `EditorWindow`，菜单路径 `EFTools/🎮 Game Master/Open Panel`（`MenuItemToolkit.GameMaster` 常量 = `EFTools/🎮 Game Master/`）。
- 面板数据源是 `GameMasterManager.GetInfos()`（元数据）与 `GetHistory()`（结果）；只展示已注册命令。
- 面板自身文案走 `LC.Combine("GameMaster.*")`，命令 `DisplayName` 保持注册原文（不做 i18n）。
- 面板仅 Play 模式可用：非 Play 模式注册的命令元数据仍在，但执行依赖运行时门面。
- 示例 `Samples~/GmPanelExample` 含场景与预制体（**没有独立 asmdef**，其脚本会落在示例默认程序集），复制时按需自建程序集边界。

## 8. 常见错误对照

| 错误写法 | 正确做法 |
| --- | --- |
| 用 `Func<GmCommandContext, UniTask>` 等泛型委托注册 | 用 `GmCommandDelegate`（非泛型，跨 HybridCLR 安全） |
| 业务代码用 `#if UNITY_EDITOR` 包裹 GM 注册 | 门面在非 Editor/非 Development 下是空实现，直接调用即可 |
| 期待 `Run` 抛异常来捕获命令失败 | 失败收敛进 `GmResult.Success=false` + `Message` |
| `ctx.Args` 当结构化对象用 | 它是原始字符串，解析规则由命令自己定 |
| 以为 `CancelAll` 要靠 delegate 透传才生效 | 门面已 `AttachExternalCancellation` 统一中断 await 链；delegate 透传只优化底层 I/O |
| 在 delegate 里用一次性「已执行」标记 | 框架无自动重试，但调用方再次 Run 会重调 delegate，别永久跳过 |
| 给命令 `display` 写两种语言 | display 是原文；面板文本才走 `LC.Combine` |
| 期待 Editor 面板的二次确认覆盖代码直接 `Run` | 确认只在面板路径，代码直接调用无门禁 |
| 在非 Play 模式期望面板能执行命令 | 面板仅 Play 模式可用 |

## 9. 自检清单

完成一次 EF.GameMaster 改动前逐项确认：

- [ ] 命令 delegate 为 `GmCommandDelegate` 形态（非泛型）
- [ ] `id` 唯一、`display` 非空、委托非空
- [ ] 风险等级如实标注（`Dangerous` / `Destructive` 需确认）
- [ ] 参数解析与校验在命令内部完成，失败给可读 Message
- [ ] 取消依赖门面 `AttachExternalCancellation`，未误以为 delegate 必须自己透传才生效
- [ ] 历史按 200 上限环形丢弃、无去重，未长期持有快照索引
- [ ] 失败按 `GmResult.Success` 判断，未套 try/catch 等异常
- [ ] 没有用 `#if UNITY_EDITOR` 包裹业务侧注册
- [ ] Editor 面板走 `LC.Combine("GameMaster.*")`，命令 display 保持原文

## 10. 参考

- 完整 API 与边界：`Packages/cn.efefef.gamemaster/README.md`、`README.en.md`
- 静态门面（发布构建是条件编译空实现，非 partial）：`Runtime/GameMasterManager.cs`
- 命令委托与结果：`Runtime/GmCommandDelegate.cs`（`GmCommandDelegate` / `GmResult`）
- 上下文：`Runtime/GmCommandContext.cs`（`GmCommandContext.Args` / `Cancellation`）
- 元数据与风险：`Runtime/GmCommandInfo.cs`（`GmRisk` / `GmCommandInfo`）
- Editor 面板：`Editor/GmWindow.cs`（菜单 `EFTools/🎮 Game Master/Open Panel`）
- 示例：`Samples~/GmPanelExample`（命令注册、分区、参数面板）
