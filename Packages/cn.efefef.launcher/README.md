# EF.Launcher

Unity 热更的 **AOT 启动内核**：YooAsset 初始化 → 版本检查 → 下载 → 补 AOT 元数据 → 加载热更程序集 → 调热更入口。

---

## 核心概念

`Launcher` 是挂在场景物体上的 `MonoBehaviour`，按状态机顺序执行 8 段流水线。Runtime 只引用 `EF.Core` 与第三方 AOT 程序集；热更层通过 `ILauncherView` 等接口注入，AOT 侧不认识热更类型。

- **状态机**：`LauncherState` 共 12 态，主链 `Idle → Booting → Initializing → CheckingVersion → Downloading → LoadingMetadata → LoadingHotfix → Invoking → Completed`；失败可进 `Failed → Retrying → Idle`，就绪后可选 `WaitingForConfirm`。
- **注入接口**：`ILauncherView`（界面反馈）、`ILauncherHook`（资源系统初始化前的项目钩子）、`ILauncherEnterConfirm`（进入热更前的确认闸门），均为可选，挂在实现它们的 `MonoBehaviour` 上由 `Launcher` 自动解析。
- **完整性清单**：热更 DLL 加载前比对 SHA-256 清单，缺失 / 解析失败 / 地址或哈希不一致统一失败（`HotfixIntegrityFailed`）。
- **远端地址**：独立实现 `IRemoteServices`，地址唯一真源是 `ProjectConfig.ResourcesArea` 的 `InnerUrl` / `StandbyUrl`，不复用热更层的 `EF.YooAsset`。

> 全流程 `async UniTask`；取消令牌来自 `GetCancellationTokenOnDestroy()`，宿主销毁即静默取消。

## 特性

- **8 段流水线**：Boot → 资源初始化 → 版本检查 → 下载 → AOT 元数据 → 热更程序集 → 入口 → 完成。
- **界面契约**：`ILauncherView` 只下发状态 / 进度 / 错误码，文案由实现方解析；实现必须放在 AOT 程序集，用 UGUI / TMP，不能用 `EF.UI`。
- **边界门禁**：`LauncherBoundaryValidator` 在重编译、打包前与 CI 三处校验 AOT 边界；`HybridCLRSettings` 经 `SerializedObject` 读取，解析失败直接阻断。
- **完整性校验**：清单条目记录 `name` / `location` / `sha256`；`location` 必须由 YooAsset collector 实际解析到资产，错误含程序集名、条目地址、实际地址与期望 / 实际哈希。
- **重试与进度**：失败按退避重试（次数受 `MaxRetryCount` 限制）；进度按 10Hz 广播，避免界面每帧拼字符串。

## 安装

在 `Packages/manifest.json` 中加入：

```json
"cn.efefef.launcher": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.launcher"
```

依赖 `cn.efefef.core`、YooAsset、HybridCLR、UniTask 会由包管理器自动解析。

## 快速开始

1. 场景建空物体 → Add Component → 搜索 `Launcher`（类 `EasyFramework.Launcher.Launcher`）。
2. `Assets/Create/EF/Launcher Config` 创建 `LauncherConfig`，拖到 `Launcher` 的配置字段。
3. 同一物体挂 `ILauncherView` 的实现（参考 `Samples~/BootScene` 的 `SampleLauncherView`）。
4. 填 `PlayMode`（编辑器 `EditorSimulateMode`，出包 `HostPlayMode`）、`PackageName`、`AotMetadataDlls`、拓扑序 `HotfixDlls`、`EntryType` / `EntryMethod`。
5. 执行 `EFTools/🚀 Launcher/🔄 Sync Hotfix Dll Entries`（或 `🧾 Generate Hotfix Dll Manifest`）：在热更 `.dll.bytes` 同目录生成清单，自动绑定 `HotfixManifestFallback`。
6. 清单资产必须位于 YooAsset 收集范围内且地址可解析；CDN 地址只在 `ProjectConfig.ResourcesArea` 配置；确认 `EF.Launcher` 不在 HybridCLR 热更列表。

```csharp
using EasyFramework.Launcher;

// 代码动态挂载时，AddComponent 后立即注入配置
var launcher = gameObject.AddComponent<Launcher>();
launcher.Configure(config);

// 失败重试：次数与退避间隔在 LauncherConfig 里配置
launcher.Retry();
```

---

## API 参考

公开成员按启动控制、注入接口、配置类型、枚举与编辑器工具分组；签名取自源码，注释含源码原文与行为说明。

### 启动控制

```csharp
/// <summary>启动。重复调用会被忽略</summary>
/// <remarks>ContextMenu: Run Launcher</remarks>
void Run();

/// <summary>运行时注入配置（供代码动态 AddComponent 使用）</summary>
/// <param name="config">启动配置；为空时保留 Inspector 中已配置的值</param>
/// <remarks>流程运行中调用会被忽略并打 Warning，配置只可在启动前注入</remarks>
void Configure(LauncherConfig config);

/// <summary>失败后按退避重试，次数受 LauncherConfig.MaxRetryCount 限制</summary>
/// <remarks>次数用尽时广播 RetryExhausted；首次重试不等待</remarks>
void Retry();
```

### 注入接口

```csharp
/// <summary>启动界面契约。实现方必须放在 AOT 程序集，且不能引用 EF.UI</summary>
public interface ILauncherView
{
    /// <summary>状态切换时回调。文案由实现方按 state 自行解析</summary>
    /// <param name="state">当前状态</param>
    void OnStateChanged(LauncherState state);

    /// <summary>下载进度回调（没有下载任务时 totalCount 为 0）</summary>
    /// <param name="currentCount">已完成数量</param>
    /// <param name="totalCount">总数量，无下载时为 0</param>
    /// <param name="currentBytes">已完成字节数</param>
    /// <param name="totalBytes">总字节数</param>
    void OnProgress(long currentCount, long totalCount, long currentBytes, long totalBytes);

    /// <summary>启动失败回调，可调用 retry 重试。文案由实现方按 code 自行解析</summary>
    /// <param name="code">失败原因</param>
    /// <param name="retry">重试回调，可为空（重试次数用尽时为 null）</param>
    void OnError(LauncherErrorCode code, Action retry);
}

/// <summary>项目侧插入点：隐私协议、渠道 SDK 初始化、登录、埋点等必须早于资源系统的逻辑</summary>
public interface ILauncherHook
{
    /// <summary>在 YooAsset 初始化之前调用。完成后必须调用 onComplete，否则按 TimeoutSeconds 超时失败</summary>
    /// <param name="onComplete">完成回调</param>
    void OnBoot(Action onComplete);
}

/// <summary>进入游戏前的确认流程</summary>
public interface ILauncherEnterConfirm
{
    /// <summary>已就绪、等待用户确认。用户确认后必须调用 onComplete，否则按 TimeoutSeconds 超时失败</summary>
    /// <param name="onComplete">确认完成回调</param>
    void OnReadyToEnter(Action onComplete);
}
```

### 配置类型

```csharp
/// <summary>一个热更程序集的来源</summary>
public sealed class HotUpdateDllEntry
{
    public string Name = string.Empty;          // 名称，建议与 dll 同名；影响重试去重与拓扑排序
    public string Location = string.Empty;      // 定位地址，空则用 FallbackAsset
    public TextAsset FallbackAsset;             // 随包兜底资源（编辑器模拟 / 离线包）
    public bool Enabled = true;                 // 启用
}

/// <summary>启动配置（CreateAssetMenu: EF/Launcher Config）</summary>
public sealed class LauncherConfig : ScriptableObject
{
    // 资源包
    public EPlayMode PlayMode = EPlayMode.HostPlayMode;  // 运行模式，编辑器模拟 / 出包主机
    public string PackageName = "DefaultPackage";        // 资源包名，与构建配置一致
    public int TimeoutSeconds = 60;                      // 请求超时（秒），同时作为 Hook 超时兜底
    public int DownloadingMaxNumber = 10;                // 最大并发下载数
    public int FailedTryAgain = 3;                       // 单文件下载重试次数

    // 重试
    public int MaxRetryCount = 0;                        // 最大重试次数，0 = 默认 3 次
    public float RetryDelaySeconds = 0f;                 // 重试间隔（秒），0 = 默认 2 秒；首次不等待
    public bool AutoRetryOnFailure = false;              // 失败后自动退避重试，默认关，通常由界面触发

    // 程序集
    public TextAsset[] AotMetadataDlls;                  // AOT 元数据，与 HybridCLR patchAOTAssemblies 一致
    public HotUpdateDllEntry[] HotfixDlls;               // 热更程序集，顺序 = 拓扑加载序（被依赖者在前）

    // 完整性
    public string HotfixManifestLocation = string.Empty; // 清单的 YooAsset 地址，随热更资源下发
    public TextAsset HotfixManifestFallback;             // 清单随包兜底（离线 / 编辑器模拟）

    // 入口
    public string EntryType = string.Empty;              // 热更入口类型全名（如 EFExample.HotfixTest）
    public string EntryMethod = "Init";                  // 入口方法，public/private static 无参；返回 void / IEnumerator / Task / UniTask / UniTask<T> 会被等待
}

/// <summary>热更 DLL 的 SHA-256 清单，随热更资源一同下发</summary>
public sealed class HotfixDllManifest
{
    public const int CurrentVersion = 2;                 // 当前清单格式版本
    public int version = 0;                              // 运行时必须与 CurrentVersion 一致；缺 version 字段解析为 0 即被拒
    public HotfixDllHashEntry[] assemblies;              // 每个热更程序集的程序集名与 SHA-256
}

/// <summary>单条热更程序集哈希</summary>
public sealed class HotfixDllHashEntry
{
    public string name;      // 程序集名，不含路径与 .dll / .bytes 后缀
    public string location;  // 该哈希对应的 YooAsset 地址，必须与运行时实际加载的 Location 一致
    public string sha256;    // 小写十六进制 SHA-256
}

/// <summary>热更条目地址解析：运行时加载与构建期生成清单共用这一份口径</summary>
/// <param name="entry">热更程序集条目</param>
/// <returns>实际用于 LoadAssetAsync 的地址；空串表示走 FallbackAsset 直读</returns>
string HotfixDllLocation.Resolve(HotUpdateDllEntry entry);
```

### 枚举

```csharp
/// <summary>启动流程状态（12 态）</summary>
public enum LauncherState
{
    Idle = 0,              // 未启动
    Booting = 1,           // 项目钩子：隐私协议 / 渠道 SDK / 登录
    Initializing = 2,      // YooAsset 资源包初始化
    CheckingVersion = 3,   // 请求远端版本 + 更新清单
    Downloading = 4,       // 下载资源
    LoadingMetadata = 5,   // 加载 AOT 补充元数据
    LoadingHotfix = 6,     // 加载热更程序集
    Invoking = 7,          // 调用热更入口
    Completed = 8,         // 启动完成，控制权已交给热更层
    Failed = 9,            // 启动失败，可通过 Launcher.Retry() 重试
    Retrying = 10,         // 失败后等待退避，即将重试
    WaitingForConfirm = 11 // 资源与程序集就绪，等待用户确认（可选闸门）
}

/// <summary>启动失败原因（14 项）</summary>
public enum LauncherErrorCode
{
    ConfigInvalid = 0,         // 配置缺失或不合法
    PackageInitFailed = 1,     // YooAsset 资源包创建 / 初始化失败
    VersionRequestFailed = 2,  // 请求资源版本失败
    ManifestUpdateFailed = 3,  // 更新资源清单失败
    DownloadFailed = 4,        // 资源下载失败
    MetadataLoadFailed = 5,    // AOT 补充元数据加载失败
    AssemblyLoadFailed = 6,    // 热更程序集加载失败
    EntryNotFound = 7,         // 找不到热更入口类型或方法
    EntryThrew = 8,            // 热更入口执行时抛出异常
    HookFailed = 9,            // 项目启动钩子抛出异常或超时
    RetryExhausted = 10,       // 重试次数已用尽
    Unexpected = 11,           // 启动流程抛出未预期的异常
    ConfirmFailed = 12,        // 进入游戏前的确认钩子抛出异常或超时
    HotfixIntegrityFailed = 13 // 热更 DLL 完整性校验失败
}
```

### 编辑器工具

```csharp
/// <summary>CI 边界校验入口；边界被破坏时以退出码 1 结束</summary>
/// <remarks>Unity -batchmode -quit -projectPath &lt;proj&gt; -executeMethod EasyFramework.Launcher.Editor.LauncherBoundaryValidator.ValidateFromCommandLine</remarks>
void LauncherBoundaryValidator.ValidateFromCommandLine();

// EFTools/🚀 Launcher/ 菜单项：
// 🔄 Sync Hotfix Dll Entries             同步热更条目 + AOT 元数据 + 生成清单
// 🧾 Generate Hotfix Dll Manifest        仅生成 SHA-256 清单
// 🔍 Validate AOT Boundary               手动校验 AOT 边界
// ➕ Add All EF Assemblies To Hot Update  将 EF 程序集加入热更列表
// 🗑️ Remove All EF Assemblies From Hot Update  从热更列表移除 EF 程序集
// Play Launcher Scene                    打开启动场景
```

---

## 流水线与清单

- 主链 8 段状态：`Booting → Initializing → CheckingVersion → Downloading → LoadingMetadata → LoadingHotfix → Invoking → Completed`；`WaitingForConfirm` 为可选闸门，位于 `LoadingHotfix` 与 `Invoking` 之间。
- 热更入口必须是无参 `static`（public / private 均可）：返回 `void` 立即完成且**不打告警**；返回 `IEnumerator` / `Task` / `UniTask` / `UniTask<T>` 会被等待后再标 `Completed`（`UniTask<T>` 经反射取 `AsUniTask()`）；返回其它类型只打 Warning 并立即完成。入口必须可重入：失败后重试会再次调用 `ILauncherHook.OnBoot` 与热更入口，Launcher 不做「已调用」标记。
- 清单校验在加载前进行：清单缺失 / 无法解析 / 版本不符 / 条目缺 `name` 或 `sha256` / 地址不一致 / 哈希不一致一律失败。
- 配了 `HotfixManifestLocation` 却加载失败时**不会**回落到 `HotfixManifestFallback`，避免把「远端清单缺失」静默降级成通过；回退仅用于未配置 Location 的离线 / 编辑器模拟场景。
- AOT 元数据不在 SHA-256 清单范围内：`AotMetadataDlls` 是配置直接引用的 `TextAsset`，经 `RuntimeApi.LoadMetadataForAOTAssembly` 加载，既不走 Location 的 CDN 下载路径，也不走 `Assembly.Load(byte[])`；二次加载返回非 OK 时会跳过已加载项，不误报失败。**这是安全边界而非实现细节：`AotMetadataDlls` 当前不参与任何完整性校验**，若它与热更 DLL 被打进同一个 bundle 并随热更下发，校验强度与热更 DLL 不对称。

## 边界与注意

- Runtime 只引用 `EF.Core` 与第三方 AOT 程序集；引用热更程序集会在打包前被门禁拦下。
- AOT 元数据必须在热更程序集之前加载；`HotfixDlls` 按拓扑序，且**不能包含 `EF.Core`**。
- CDN 地址唯一真源是 `ProjectConfig.ResourcesArea`（`InnerUrl` / `StandbyUrl`）；资产缺失时可能为 null，读取需判空。
- 边界按「热更列表 + 程序集名」判定，不按包路径；`EF.Editor` 在编辑器侧，不进包体。
- SHA-256 清单是**完整性校验，不是签名**：防下载损坏、误替换、CDN 回源错文件；无法防御能同时改写清单与 DLL 的攻击者，该威胁模型需另加公钥签名。
- 资源地址不做 scheme / host 校验：非 https 的主 / 备地址只在 `LauncherRemoteServices` 构造时打 `D.Warning`，**不会被拒绝**（内网 http 调试需要）；主备地址不同且都非 https 时各打一条，地址为空则不打。是否强制 https、是否加 host 白名单、是否给清单加公钥签名，均属尚未落地的安全决策。
- 配了 `HotfixManifestLocation` 却加载失败不会静默回退；`HotfixManifestFallback` 仅用于未配置 Location 的场景。
- 打包前 `LauncherHotfixManifestBuildGate` 会重新生成清单；条目 Location 解析不到、多个条目共用同一 Location、清单资产不在 collector 中或对应多个地址，均中止出包。`Location` 过期时按 collector 的唯一实际地址自动更新并打 Warning。
- 出包前必须手动执行一次 `EFTools/🚀 Launcher/🔄 Sync Hotfix Dll Entries`：它会补齐缺失的热更条目、**默认只补空字段**（已填的 Location / FallbackAsset 不覆盖，只在结果里标为「⚠ 保留（与规则不符）」，勾选绑定选项「覆盖已填的 Location / FallbackAsset」才会重写）、绑定 AOT 元数据（`AotMetadataDlls`；只要有一项缺失就整体不写盘，只列出缺失名）、重新生成清单。**当前版本没有构建期门禁校验 AOT 元数据是否与热更程序集同步**——`LauncherBoundaryBuildGate` 只校验热更边界，`LauncherHotfixManifestBuildGate` 只重新生成清单，两者都不检查 `AotMetadataDlls`，绑定过期不会在出包时被拦下。构建期门禁计划在 1.0.1 补齐。
- 生成器解析 Location 与运行时一致，接受三种形态：资产路径、`SupportExtensionless` 开启时的无后缀路径、collector 的 Address；同一 Location 命中多个不同资产时直接失败。
- 更换 YooAsset 地址规则后，生成器按新规则重新解析并更新 `HotfixManifestLocation`；旧清单 `location` 与新地址不一致时运行时明确报错。
- `ILauncherView` 实现必须放在 AOT 程序集且只用 UGUI / TMP；`EF.UI` 在热更层，启动时不可用。
- `ILauncherHook.OnBoot` / `ILauncherEnterConfirm.OnReadyToEnter` 未回调时按 `TimeoutSeconds` 超时失败（对应 `HookFailed` / `ConfirmFailed`）；`TimeoutSeconds == 0` 时不启用超时，会一直等待（负值已在启动前被拦成 `ConfigInvalid`）。
- 启动前会拦下取值非法的配置（`ConfigInvalid`）：`TimeoutSeconds < 0`、`DownloadingMaxNumber < 1`、`FailedTryAgain < 0`。`TimeoutSeconds == 0` 仍按「不启用超时」放行，Inspector 会打一条告警。
- `Samples~/BootScene` 的示例需保留独立 asmdef：否则脚本掉进 `Assembly-CSharp` 并自动引用 `autoReferenced` 程序集（含 `EF.Core`），AOT 边界会被破坏。
