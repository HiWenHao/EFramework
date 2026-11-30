# EF.GameMaster

游戏总控台（GM）：运行时命令总线 + Editor 可视化面板。包只提供机制，安装后需由业务注册命令。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.gamemaster` / EF.GameMaster |
| 版本 / Unity | 0.0.1 / 2022.3.10f1+ |
| 依赖 | `cn.efefef.core`、UniTask 2.5.10；示例面板另外依赖 EF.UI |
| 程序集 | `EF.GameMaster`（Runtime）、`EF.GameMaster.Editor`（Editor） |
| 命名空间 / 门面 | `EasyFramework.GameMaster` / `GameMasterManager`（静态门面 + `[Manager]` 单例） |
| 编译边界 | `UNITY_EDITOR || DEVELOPMENT_BUILD`：发布构建下为全空操作占位实现 |

## 核心能力

- 命令注册：`Register(id, display, risk, execute, paramHint, section)`，同 ID 幂等覆盖，支持域重载后重新注册。
- 执行：`Run(id, args)` / `RunAll()` 严格串行，带统一取消令牌与异常隔离；忙时返回 `Busy`，未知 ID 返回 `NotFound`。
- 会话：Init 创建 `GmSession`，Quit 取消并释放；Init 前的注册会暂存，Init 末尾回放，避免绑定到旧会话。
- 元数据与审计：`GetInfos()` 返回不含委托的快照，`GetHistory()` 返回带 UTC 时间戳的结果快照。
- 风险分级：`GmRisk.ReadOnly / Normal / Dangerous / Destructive`；Editor 面板对 Dangerous 及以上要求二次确认。
- Editor 面板：菜单 `EFTools/🎮 Game Master/Open Panel`，仅 Play 模式可用；支持分区折叠、过滤、参数输入、执行与历史查看。
- 示例：`Samples~/GmPanelExample` 含命令注册、分区列表、参数输入与执行面板（场景 + 预制体）。

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework;
using EasyFramework.GameMaster;
using UnityEngine.SceneManagement;

// 注册命令：Init 之前调用会暂存，框架起来后自动回放
GameMasterManager.Register(
    "flow.scene", "切换场景", GmRisk.Dangerous,
    ctx =>
    {
        if (string.IsNullOrEmpty(ctx.Args)) return UniTask.CompletedTask;
        SceneManager.LoadScene(ctx.Args);
        return UniTask.CompletedTask;
    },
    "要切换的场景名", "场景");

GameMasterManager.Register(
    "data.singletons", "统计单例数量", GmRisk.ReadOnly,
    ctx =>
    {
        D.Log("[ GM ] 已注册单例数：" + EFC.GetAllSingletons().Count);
        return UniTask.CompletedTask;
    }, null, "调试");

// 执行单条命令，结果含 Success / Message / TimestampUtc / Args
GmResult result = await GameMasterManager.Run("flow.scene", "MainScene");
```

## API 速查

| 成员 | 作用 |
|---|---|
| `Register(string id, string display, GmRisk risk, GmCommandDelegate execute, string paramHint = null, string section = "Common")` | 注册 / 覆盖命令；ID 正则 `^[A-Za-z_][A-Za-z0-9_.]*$` |
| `Remove(string id)` | 移除命令，返回是否成功 |
| `Run(string id, string args = null)` | 执行单条，返回 `UniTask<GmResult>` |
| `RunAll()` | 按注册顺序串行执行，返回 `UniTask<List<GmResult>>` |
| `CancelAll()` | 取消当前会话全部命令 |
| `GetInfos()` / `GetHistory()` | 元数据 / 历史快照 |
| `IsReady` | 门面是否就绪（Editor 面板据此判断 Play 模式数据是否可用） |
| `GmCommandDelegate(GmCommandContext context)` | 命令委托，返回 `UniTask`；非泛型，HybridCLR 跨程序集安全 |
| `GmCommandContext.Args` / `.Cancellation` | 原始参数文本 / 本次执行的取消标记 |
| `GmCommandInfo.Id / DisplayName / Section / Risk / ParamHint` | 只读元数据；`DefaultSection = Common` |
| `GmResult.Id / Success / Message / TimestampUtc / Args` | 执行结果 |
| `GmSession` | 内部会话：注册表、串行执行、取消与审计；不对外暴露 |

## 配置与扩展点

- `section` 决定 Editor 面板分区；未指定时用 `GmCommandInfo.DefaultSection`（`Common`）。
- `paramHint` 是参数输入框的占位文本，同时作为单值输入的默认键；多参数可由命令内部自行解析 JSON。
- 命令委托如需响应取消，应观察 `context.Cancellation` 或使用 `AttachExternalCancellation`；框架已在外层统一 attach。
- 事件与日志：`D.Log` / `D.Error` / `D.Exception`，日志前缀 `[ GM ]`。
- Editor 面板文本走 `LC.Combine("GameMaster.*")` 双语词条；命令 `display` 是注册时传入的原文，不做多语言解析。

## 边界与注意

- 非 Editor / 非 Development 构建下 `GameMasterManager` 是静态空实现：`Run` 返回失败结果 `DisabledInRelease`，`GetInfos` / `GetHistory` 返回空列表。业务代码无需 `#if` 分支。
- 命令 ID 非法、显示名为空或委托为 null 时 `Register` 会拒绝并输出警告。
- 执行是串行的：`_running` 为 true 时 `Run` / `RunAll` 直接返回 `Busy`。
- `RunAll()` 使用空参数文本；需要参数的命令请用 `Run(id, args)`。
- `CancelAll()` 取消整个会话，后续命令需要先重新进入 Play 或等待新的 Init。
- Editor 面板缓存元数据与历史快照，退出 Play 模式时清空，不跨会话持有运行时对象。

## 目录结构

```
cn.efefef.gamemaster/
├── Runtime/GameMasterManager.cs  # 静态门面 + 单例 / Release 占位
├── Runtime/GmSession.cs          # 注册表、串行执行、取消、审计
├── Runtime/GmCommandContext.cs / GmCommandDelegate.cs / GmCommandInfo.cs
├── Editor/GmWindow.cs            # Editor 面板
├── Editor Resources/Description/Editorlanguages.json
└── Samples~/GmPanelExample        # 命令注册与面板示例
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.gamemaster": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.gamemaster"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.gamemaster": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.gamemaster&ref=cn.efefef.gamemaster-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖、samples 描述
- `Runtime/GameMasterManager.cs:22,24,98,117,131,145,160,171,182,192,235`：门面 API 与 Release 占位
- `Runtime/GmSession.cs:33,89,146,170,205,216,230,258,268`：ID 校验、注册、串行执行与取消
- `Runtime/GmCommandInfo.cs:17,36,42,73`：风险枚举与元数据
- `Runtime/GmCommandDelegate.cs:21,27,52`：委托与结果
- `Editor/GmWindow.cs:77,118,254,270,333`：`EFTools/🎮 Game Master/Open Panel`、Play 模式限制与风险确认
- `Samples~/GmPanelExample/GmScripts/Examples/GmExample.cs:38,41,56,67,77`：注册示例
