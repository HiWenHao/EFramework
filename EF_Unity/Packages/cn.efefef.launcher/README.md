# EF.Launcher

Unity 热更的 **AOT 启动内核**（Core 留 AOT）：YooAsset 初始化 → 版本检查 → 下载 → 补 AOT 元数据 → 加载热更程序集 → 调热更入口。

**依赖**：`cn.efefef.core`、YooAsset 2.3.19、HybridCLR 8.11.0、UniTask 2.5.10 ｜ **程序集**：`EF.Launcher`（Runtime / AOT）、`EF.Launcher.Editor` ｜ **命名空间**：`EasyFramework.Launcher`

## 特性

- 8 段流水线：Boot → 资源初始化 → 版本检查 → 下载 → AOT 元数据 → 热更程序集 → 入口 → 完成。
- 全流程 `async UniTask`；取消令牌来自 `GetCancellationTokenOnDestroy()`，销毁即静默取消。
- `ILauncherView` 只下发状态 / 进度 / 错误码，界面文案由实现方自行解析；界面必须用 AOT 侧的 UGUI / TMP。
- 内置 `LauncherBoundaryValidator`：重编译、打包前与 CI 三处校验 AOT 边界。

## 使用

1. 场景空物体挂 `Launcher`（菜单 `EF/Launcher`），创建 `LauncherConfig`（`Assets/Create/EF/Launcher Config`）并拖入。
2. 同一物体挂一个 `ILauncherView` 实现，参考 `Samples~/BootScene`。
3. 运行时 `AddComponent<Launcher>()` 后立即 `Configure(config)`；流程开始后不再接受注入。
4. 填 `PlayMode`（编辑器 `EditorSimulateMode`，出包 `HostPlayMode`）、`PackageName`、`AotMetadataDlls`、拓扑序 `HotfixDlls`、`EntryType` / `EntryMethod`。
5. CDN 地址只在 `ProjectConfig.ResourcesArea` 配置；确认 `EF.Launcher` 不在 HybridCLR 热更列表。

## 安装

```json
"cn.efefef.launcher": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.launcher"
```

## 常用 API

| API | 说明 |
|---|---|
| `Launcher.Run()` / `Configure(LauncherConfig)` / `Retry()` | 启动 / 注入配置 / 重试 |
| `ILauncherView.OnStateChanged(LauncherState)` | 状态回调，文案由实现方解析 |
| `ILauncherView.OnProgress(currentCount, totalCount, currentBytes, totalBytes)` | 下载进度，无下载时 totalCount=0 |
| `ILauncherView.OnError(LauncherErrorCode, Action retry)` | 失败回调，retry 可为空 |
| `ILauncherHook.OnBoot(Action onComplete)` | 资源系统初始化前插入点，**必须调用 onComplete** |
| `LauncherConfig.MaxRetryCount` / `RetryDelaySeconds` / `AutoRetryOnFailure` | 重试参数；0 走内置默认（3 次 / 2 秒） |
| `LauncherBoundaryValidator.ValidateFromCommandLine()` | CI 校验，退出码 1 表示边界被破坏 |

## 注意

- `EF.Launcher` 的 Runtime 只引用 `EF.Core` 与第三方 AOT 程序集；引用热更程序集会被门禁在打包前拦下。
- AOT 元数据必须在热更程序集之前加载；`HotfixDlls` 按拓扑序，且**不能包含 `EF.Core`**。
- 热更入口必须是无参 `static`；返回 `IEnumerator` / `Task` 会被等待，返回 `UniTask` 会打 Warning 后立即完成。
- CDN 地址唯一真源是 `ProjectConfig.ResourcesArea`；资产缺失时它可能为 null，读取需判空。
- 边界按「热更列表 + 程序集名」判定，不按包路径；`EF.Editor` 在编辑器侧，不进包体。
