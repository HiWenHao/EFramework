# EF.GameMaster

游戏总控台（GM）：运行时命令总线 + Editor 可视化面板。包只提供机制，安装后需业务注册命令。

**依赖**：`cn.efefef.core`、UniTask 2.5.10 ｜ **程序集**：`EF.GameMaster` / `EF.GameMaster.Editor` ｜ **命名空间**：`EasyFramework.GameMaster`

## 特性

- `Register` / `Run` / `RunAll` / `CancelAll`：命令注册、串行执行、统一取消与异常隔离。
- Init 前的注册暂存，Init 末尾回放；同 ID 幂等覆盖，支持域重载后重新注册。
- `GetInfos()` / `GetHistory()` 返回不含委托的元数据 / 结果快照，带 UTC 时间戳。
- 风险分级 `GmRisk.ReadOnly / Normal / Dangerous / Destructive`；Editor 面板对 Dangerous 及以上要求二次确认。
- 面板菜单 `EFTools/🎮 Game Master/Open Panel`，仅 Play 模式可用；示例见 `Samples~/GmPanelExample`。

## 安装

```json
"cn.efefef.gamemaster": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.gamemaster"
```

## 使用

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.GameMaster;

GameMasterManager.Register(
    "flow.scene", "切换场景", GmRisk.Dangerous,
    ctx => UniTask.CompletedTask,
    "要切换的场景名", "场景");

GmResult result = await GameMasterManager.Run("flow.scene", "MainScene");
```

## 常用 API

| API | 说明 |
|---|---|
| `Register(id, display, GmRisk, GmCommandDelegate, paramHint = null, section = "Common")` | 注册 / 覆盖，ID 正则 `^[A-Za-z_][A-Za-z0-9_.]*$` |
| `Remove(id)` / `Run(id, args = null)` / `RunAll()` / `CancelAll()` | 移除 / 执行 / 取消 |
| `GetInfos()` / `GetHistory()` / `IsReady` | 快照与就绪状态 |
| `GmCommandDelegate(GmCommandContext context)` | 命令委托，返回 `UniTask` |
| `GmCommandContext.Args` / `.Cancellation` | 原始参数 / 取消标记 |
| `GmResult.Id / Success / Message / TimestampUtc / Args` | 执行结果 |

## 注意

- 非 Editor / 非 Development 构建下门面是空实现：`Run` 返回 `DisabledInRelease`，业务代码无需 `#if`。
- 非法 ID、空显示名或空委托会被拒绝；忙时 `Run` / `RunAll` 返回 `Busy`。
- `RunAll()` 使用空参数文本；需要参数的命令用 `Run(id, args)`。
- 命令 `display` 是注册时原文，不做多语言解析；面板文本走 `LC.Combine("GameMaster.*")`。
