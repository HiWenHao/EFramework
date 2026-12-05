# EF.GameMaster

游戏总控台（GM）：运行时命令总线 + Editor 可视化面板。包只提供机制，安装后需业务注册命令。

---

## 核心概念

`GameMasterManager` 是静态门面，`GmSession` 是命令执行会话。发布构建下门面是空实现，业务代码无需 `#if` 条件编译。

- **命令** `Register` 注册 / 覆盖一条命令，ID 须匹配 `^[A-Za-z_][A-Za-z0-9_.]*$`；Init 前的注册暂存，Init 末尾回放。
- **执行** `Run` 单条执行、`RunAll` 严格串行批量执行、`CancelAll` 统一取消；异常隔离，单条失败不影响后续。
- **上下文** `GmCommandContext` 提供 `Args` 原始参数文本与 `Cancellation` 取消标记。
- **结果** `GmResult` 含 `Id` / `Success` / `Message` / `TimestampUtc` / `Args`，带 UTC 时间戳。
- **风险** `GmRisk` 四级分级；Editor 面板对 `Dangerous` 及以上要求二次确认。

> 非 Editor / 非 Development 构建下门面是空实现：`Run` 返回 `DisabledInRelease`，`RunAll` 返回空列表，`IsReady` 恒为 false。

## 特性

- **幂等注册**：同 ID 覆盖，支持域重载后重新注册；非法 ID、空显示名或空委托会被拒绝。
- **忙时保护**：`_running` 期间 `Run` / `RunAll` 返回 `Busy`，不并发执行。
- **快照 API**：`GetInfos()` / `GetHistory()` 返回不含委托的元数据 / 结果快照，便于 Editor 面板消费。
- **面板菜单**：`EFTools/🎮 Game Master/Open Panel`，仅 Play 模式可用；示例见 `Samples~/GmPanelExample`。
- **非泛型委托**：`GmCommandDelegate(GmCommandContext)` 返回 `UniTask`，HybridCLR 跨程序集安全。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core` 与 `com.cysharp.unitask`）：

```json
"cn.efefef.gamemaster": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.gamemaster"
```

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.GameMaster;

GameMasterManager.Register(
    "flow.scene", "切换场景", GmRisk.Dangerous,
    ctx => UniTask.CompletedTask,
    "要切换的场景名", "场景");

GmResult result = await GameMasterManager.Run("flow.scene", "MainScene");
```

---

## API 参考

### 静态门面 `GameMasterManager`

```csharp
/// <summary>注册或覆盖一条 GM 命令；Init 之前调用会暂存，Init 末尾统一应用</summary>
/// <param name="id">命令 ID，须匹配 [A-Za-z_][A-Za-z0-9_.]*</param>
/// <param name="display">面板显示名原文</param>
/// <param name="risk">风险等级 GmRisk</param>
/// <param name="execute">执行委托</param>
/// <param name="paramHint">参数提示文本（可选）</param>
/// <param name="section">面板分区名，默认 Common</param>
void Register(string id, string display, GmRisk risk, GmCommandDelegate execute, string paramHint = null, string section = "Common");

/// <summary>移除一条命令</summary>
/// <param name="id">命令 ID</param>
/// <returns>是否移除成功</returns>
bool Remove(string id);

/// <summary>执行指定命令（串行，带统一取消与异常隔离）</summary>
/// <param name="id">命令 ID</param>
/// <param name="args">参数原始文本（可选）</param>
/// <returns>执行结果；框架未就绪时返回失败结果</returns>
UniTask<GmResult> Run(string id, string args = null);

/// <summary>按注册顺序批量执行全部命令（严格串行）</summary>
/// <returns>结果列表</returns>
UniTask<List<GmResult>> RunAll();

/// <summary>取消当前会话全部命令</summary>
void CancelAll();

/// <summary>获取命令元数据快照（供 Editor 面板使用，不含委托）</summary>
/// <returns>元数据列表；未就绪时为空列表</returns>
List<GmCommandInfo> GetInfos();

/// <summary>获取执行历史快照</summary>
/// <returns>结果列表</returns>
List<GmResult> GetHistory();

/// <summary>兼容开发分支的 Instance 写法；发布构建下返回空对象，静态 API 仍为空操作</summary>
GameMasterManager Instance { get; }

/// <summary>是否就绪；发布构建中始终未就绪</summary>
bool IsReady { get; }
```

### 委托与上下文

```csharp
/// <summary>GM 命令执行委托（非泛型，HybridCLR 跨程序集安全）</summary>
/// <param name="context">本次执行的上下文</param>
/// <returns>命令异步操作</returns>
delegate UniTask GmCommandDelegate(GmCommandContext context);

/// <summary>命令参数（用户输入的原始文本）</summary>
string GmCommandContext.Args { get; }

/// <summary>本次执行的取消标记</summary>
CancellationToken GmCommandContext.Cancellation { get; }
```

### 结果 `GmResult`

```csharp
/// <summary>命令 ID</summary>
string Id { get; }

/// <summary>是否成功</summary>
bool Success { get; }

/// <summary>失败或取消原因；成功时为 null</summary>
string Message { get; }

/// <summary>执行时刻（UTC）</summary>
System.DateTime TimestampUtc { get; }

/// <summary>执行时的参数原始文本</summary>
string Args { get; }
```

### 元数据 `GmCommandInfo`

```csharp
/// <summary>默认面板分区名</summary>
const string DefaultSection = "Common";

/// <summary>稳定命令 ID</summary>
string Id { get; }

/// <summary>显示名：注册时传入的原文，直接展示不做多语言解析</summary>
string DisplayName { get; }

/// <summary>面板分区名，用于编辑器折叠；未指定时为 DefaultSection</summary>
string Section { get; }

/// <summary>风险等级</summary>
GmRisk Risk { get; }

/// <summary>参数提示文本（单输入框的占位提示，同时作为单值输入的默认键）</summary>
string ParamHint { get; }
```

---

## 风险与执行语义

- `GmRisk`：`ReadOnly` / `Normal` / `Dangerous` / `Destructive`；Editor 面板对 `Dangerous` 及以上要求二次确认。
- `Run` 串行执行并做异常隔离：单条命令失败不影响后续命令；`CancelAll` 取消当前会话全部命令。
- `_running` 忙时 `Run` / `RunAll` 返回 `Busy`，不并发执行。
- `RunAll()` 用空参数文本；需要参数的命令用 `Run(id, args)`。

## 边界与注意

> 非 Editor / 非 Development 构建下门面是空实现，业务代码无需 `#if`。

- 命令 `display` 是注册时原文，不做多语言解析；面板文本走 `LC.Combine("GameMaster.*")`。
- 非法 ID、空显示名或空委托会被拒绝；Init 前注册暂存，Init 末尾回放，支持域重载后重新注册。
- 本包只提供机制，安装后需业务注册命令；面板仅 Play 模式可用。
