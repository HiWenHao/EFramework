# EF.Launcher

Unity 热更的 **AOT 启动内核**（Core 留 AOT）：YooAsset 初始化 → 版本检查 → 下载 → 补 AOT 元数据 → 加载热更程序集 → 调热更入口。

**依赖**：`cn.efefef.core`、YooAsset 2.3.19、HybridCLR 8.11.0、UniTask 2.5.10 ｜ **程序集**：`EF.Launcher`（Runtime / AOT）、`EF.Launcher.Editor` ｜ **命名空间**：`EasyFramework.Launcher`

## 特性

- 8 段流水线：Boot → 资源初始化 → 版本检查 → 下载 → AOT 元数据 → 热更程序集 → 入口 → 完成。
- 全流程 `async UniTask`；取消令牌来自 `GetCancellationTokenOnDestroy()`，销毁即静默取消。
- `ILauncherView` 只下发状态 / 进度 / 错误码，界面文案由实现方自行解析；界面必须用 AOT 侧的 UGUI / TMP。
- 内置 `LauncherBoundaryValidator`：重编译、打包前与 CI 三处校验 AOT 边界；`HybridCLRSettings` 通过 `SerializedObject` 读取，解析失败直接阻断，不再静默放行。
- 热更 DLL 加载前比对 SHA-256 清单：清单缺失 / 无法解析 / 地址不一致 / 哈希不一致一律失败（`LauncherErrorCode.HotfixIntegrityFailed`）。清单条目同时记录 `location`，其哈希只可能来自该 `Location` 在 YooAsset collector 里实际解析到的资产；错误包含程序集名、条目地址、实际地址与期望/实际哈希。

## 使用

1. 场景空物体挂 `Launcher`（菜单 `EF/Launcher`），创建 `LauncherConfig`（`Assets/Create/EF/Launcher Config`）并拖入。
2. 同一物体挂一个 `ILauncherView` 实现，参考 `Samples~/BootScene`。
3. 运行时 `AddComponent<Launcher>()` 后立即 `Configure(config)`；流程开始后不再接受注入。
4. 填 `PlayMode`（编辑器 `EditorSimulateMode`，出包 `HostPlayMode`）、`PackageName`、`AotMetadataDlls`、拓扑序 `HotfixDlls`、`EntryType` / `EntryMethod`。
5. 执行 `EF.Launcher/🔄 Sync Hotfix Dll Entries`（或 `🧾 Generate Hotfix Dll Manifest`）：在热更 `.dll.bytes` 同目录生成 `<配置名>.HotfixDllManifest.json`，自动绑定 `HotfixManifestFallback`。清单的哈希输入不是 `FallbackAsset` / 同名查找，而是每个条目 `Location` 经 YooAsset collector 解析到的资产；`HotfixManifestLocation` 同样由 collector 的实际地址推导并校验，不再按文件名猜测。
6. 清单资产必须位于 YooAsset 收集范围内且地址可解析，否则生成与打包都会失败；CDN 地址只在 `ProjectConfig.ResourcesArea` 配置；确认 `EF.Launcher` 不在 HybridCLR 热更列表。

## 安装

```json
"cn.efefef.launcher": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.launcher"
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
| `LauncherConfig.HotfixManifestLocation` / `HotfixManifestFallback` | 热更 DLL 的 SHA-256 清单地址 / 随包兜底；地址必须由 collector 解析到清单资产，缺失或解析失败会中止启动 |
| `LauncherBoundaryValidator.ValidateFromCommandLine()` | CI 校验，退出码 1 表示边界被破坏 |

## 注意

- `EF.Launcher` 的 Runtime 只引用 `EF.Core` 与第三方 AOT 程序集；引用热更程序集会被门禁在打包前拦下。
- AOT 元数据必须在热更程序集之前加载；`HotfixDlls` 按拓扑序，且**不能包含 `EF.Core`**。
- 热更入口必须是无参 `static`；返回 `IEnumerator` / `Task` 会被等待，返回 `UniTask` 会打 Warning 后立即完成。
- CDN 地址唯一真源是 `ProjectConfig.ResourcesArea`；资产缺失时它可能为 null，读取需判空。
- 边界按「热更列表 + 程序集名」判定，不按包路径；`EF.Editor` 在编辑器侧，不进包体。
- SHA-256 清单是**完整性校验，不是签名**：它防下载损坏、误替换、CDN 回源错文件；无法防御能同时改写清单与 DLL 的攻击者。需要该威胁模型时请在清单上加公钥签名。
- 配了 `HotfixManifestLocation` 却加载失败时不会回落到 `HotfixManifestFallback`，避免把「远端清单缺失」静默降级成通过；回退仅用于未配置 Location 的离线 / 编辑器模拟场景。
- 打包前 `LauncherHotfixManifestBuildGate` 会重新生成清单；以下任一情况直接中止出包：条目 `Location` 在 YooAsset collector 中解析不到、多个条目共用同一 `Location`、清单资产不在 collector 中、清单资产对应多个地址。`HotfixManifestLocation` 过期时会按 collector 的唯一实际地址自动更新并打 Warning。
- AOT 元数据 DLL 不在 SHA-256 清单范围内：`AotMetadataDlls` 是 `LauncherConfig` 直接引用的 `TextAsset`，通过 `RuntimeApi.LoadMetadataForAOTAssembly` 加载，既不经过 `Location` 的 CDN 下载路径，也不走 `Assembly.Load(byte[])`；它随主包/配置资产一起构建，若威胁模型要求覆盖它，应改为对配置资产或整包签名。
- 若更换 YooAsset 地址规则（例如全路径 / GUID / 自定义规则），生成器会按新规则重新解析并更新 `HotfixManifestLocation`；旧清单的 `location` 与新地址不一致时运行时会明确报错，不会用旧哈希继续校验。
- 生成器解析 `Location` 的口径与 YooAsset 运行时一致，同时接受三种形态：资产路径（如 `Assets/.../EF.Archive.dll.bytes`）、`SupportExtensionless` 开启时的无后缀路径（如 `Assets/.../EF.Archive.dll`）、collector 的 Address（如 `EF.Archive.dll`）。同一 `Location` 命中多个不同资产时直接失败，不做猜测。
