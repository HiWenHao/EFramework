---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Launcher 启动管线时使用，覆盖八阶段状态机、YooAsset 初始化与更新、AOT 补充元数据、热更程序集加载、SHA-256 完整性清单、入口反射调用与编辑器工具链。输入是 Packages/cn.efefef.launcher 下的 C# 代码或启动需求，输出符合 AOT 边界约定的启动代码与修复方案。不用于非 EF 的 YooAsset 直连或 HybridCLR 原生接入任务。"
applyTo: "Packages/cn.efefef.launcher/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-launcher/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Launcher 使用技能

面向任何 AI 编码工具的可执行指南。目标：在本仓库中用 EF.Launcher 正确搭建、修改、排查启动管线，不破坏 AOT 边界，不跳过完整性校验，不绕过构建门禁。

所有路径均为仓库根目录相对路径。权威文档：`Packages/cn.efefef.launcher/README.md`（含完整 API 签名与边界注意）。本技能给出心智模型、硬性规则和落地流程；API 细节以 README 和源码为准，拿不准时先读源码再写代码。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.launcher`（Runtime 纯 AOT + Editor 工具链 + Samples）
- 运行时命名空间：`EasyFramework.Launcher`；编辑器命名空间：`EasyFramework.Launcher.Editor`
- 异步模型：`Cysharp.Threading.Tasks.UniTask`（管线内部 async，对外接口同步触发）
- 依赖程序集：Runtime 引用 `YooAsset` / `HybridCLR.Runtime` / `UniTask` / `EF.Core`（asmdef `EF.Launcher`，以 GUID 引用；**禁引热更程序集**与白名单外的 EF 程序集，EF.Core 是唯一被引用的 EF 程序集——AOT 常驻，`EFC.Projects` 取 CDN 地址与日志语言都靠它）；Editor 引用 `EF.Launcher.Editor`
- 包依赖：`cn.efefef.core`、`com.tuyoogame.yooasset`、`com.code-philosophy.hybridclr`、`com.cysharp.unitask`、`com.unity.ugui`
- 入口组件：场景里挂 `Launcher`（MonoBehaviour），`Start()` 时按 `_runOnStart` 自动 `Run()`

## 2. 心智模型

1. `Launcher` 主链 **8 段**：`Booting → Initializing → CheckingVersion → Downloading → LoadingMetadata → LoadingHotfix → Invoking → Completed`；`WaitingForConfirm` 是可选闸门（位于 `LoadingHotfix` 与 `Invoking` 之间），`Idle` / `Failed` / `Retrying` 为辅助态，不计入 8 段。内部用 FSM 只记录阶段（不承载业务），任一阶段可转 `Failed`；`Failed → Retrying/Booting` 可重试。
2. 各阶段职责：

| 阶段 | 职责 | 典型错误码 |
| --- | --- | --- |
| Booting | 项目钩子 `ILauncherHook.OnBoot`（隐私 / 渠道 / 登录） | `HookFailed` |
| Initializing | YooAsset 资源包初始化（按 `PlayMode` 建参） | `PackageInitFailed` |
| CheckingVersion | 请求远端版本 + 更新清单 | `VersionRequestFailed` / `ManifestUpdateFailed` |
| Downloading | 下载资源（含清单内热更 DLL） | `DownloadFailed` |
| LoadingMetadata | `RuntimeApi.LoadMetadataForAOTAssembly`（AOT 补充元数据） | `MetadataLoadFailed` |
| LoadingHotfix | SHA-256 清单校验 + `Assembly.Load(byte[])` | `HotfixIntegrityFailed` / `AssemblyLoadFailed` |
| WaitingForConfirm | 可选 `ILauncherEnterConfirm.OnReadyToEnter` | `ConfirmFailed` |
| Invoking | 反射调用热更入口 | `EntryNotFound` / `EntryThrew` |

3. 三个注入点都以 MonoBehaviour 组件形式挂在 `Launcher` 同物体或子物体上，Inspector 引用：`ILauncherView`（界面状态）、`ILauncherHook`（架构启动前钩子）、`ILauncherEnterConfirm`（进入热更前确认）。
4. `LauncherConfig`（ScriptableObject）是唯一配置源：`PlayMode` / `PackageName` / `TimeoutSeconds` / `DownloadingMaxNumber` / `FailedTryAgain` / 重试策略（`MaxRetryCount` / `RetryDelaySeconds` / `AutoRetryOnFailure`）/ `AotMetadataDlls`（TextAsset 数组）/ `HotfixDlls`（`Name` + `Location` + `FallbackAsset` + `Enabled`，`Enabled=false` 的条目运行时跳过）/ `HotfixManifestLocation` / `EntryType` + `EntryMethod`。
5. 状态由私有 `_fsm` 托管、只经私有 `SetState` 变更并回调 `_view.OnStateChanged`（`Launcher` 无公开状态属性/setter，业务侧不能改状态）；进度走 `ILauncherView.OnProgress(currentCount, totalCount, currentBytes, totalBytes)`。

## 3. 硬性规则（不可违反）

- **Runtime 引用白名单只有 4 个程序集**：`YooAsset` / `HybridCLR.Runtime` / `UniTask` / `EF.Core`（唯一 EF 程序集，AOT 常驻）。**引用热更程序集或其余 EF 程序集**（EF.UI 等热更层包）会被 `LauncherBoundaryValidator` 门禁在打包前拦下（按「热更列表 + 程序集名」判定，不按包路径）。
- **AOT 元数据必须先于热更程序集加载**（管线阶段顺序固定）；`AotMetadataDlls` **不能包含 `EF.Core`**（当前仅文档约束，运行时与门禁都不检查；`LauncherBoundaryValidator` 只查 HybridCLR 热更列表里有没有 `EF.Core`）；`HotfixDlls` 按拓扑序。
- **SHA-256 清单是完整性校验不是签名**：防下载损坏 / 误替换 / CDN 回源错文件；防不了能同时改清单与 DLL 的攻击者。缺失 / 损坏一律失败（`HotfixIntegrityFailed`），**不静默放行**。
- 配了 `HotfixManifestLocation` 却加载失败**不会静默回退**；`HotfixManifestFallback` 仅用于未配置 Location 的场景。
- 入口方法约定：`EntryType` / `EntryMethod` 必须是**无参 static 方法**（public/private 均可）；返回 `void` 立即完成（不打告警），返回 `IEnumerator`（协程）、`Task`、`UniTask` / `UniTask<T>` 都会被 await（`UniTask<T>` 经 `AsUniTask()` 反射取值）。
- `ILauncherHook.OnBoot` / `ILauncherEnterConfirm.OnReadyToEnter` 未回调时按 `TimeoutSeconds` 超时失败；**`TimeoutSeconds == 0` = 不启用超时一直等**；负值启动前拦成 `ConfigInvalid`。
- 启动前 `ValidateConfig` 拦非法配置 → `ConfigInvalid`：`_config` 为 null、`PackageName` / `EntryType` / `EntryMethod` 为空、`TimeoutSeconds < 0`、`DownloadingMaxNumber < 1`、`FailedTryAgain < 0`、`PlayMode == HostPlayMode` 但 `ResourcesArea.InnerUrl` 为空（`TimeoutSeconds == 0` 仍合法 = 不启用超时）。
- `Run()` 重复调用被忽略（`_running` / `_retryScheduled` / 已 Completed 守卫）；`Retry()` 按 `MaxRetryCount` 限次退避（`MaxRetryCount = 0` 回落默认 3 次；`RetryDelaySeconds = 0` 回落默认 2 秒，首次不等待、仅重试等待），`AutoRetryOnFailure = false` 时失败只停在 `Failed` 不自动重试；`TimeoutSeconds` 默认 60。
- 重试的幂等性由 Launcher 自己保证：HybridCLR 二次 `LoadMetadataForAOTAssembly` 跳过已加载项；`Assembly.Load` 重试时跳过已加载同名 dll（避免第二份类型身份）；完整性清单在任何 `Assembly.Load` 之前就位。
- CDN 地址唯一真源是 `ProjectConfig.ResourcesArea`（`InnerUrl` / `StandbyUrl`）；资产缺失时可能为 null，**读取需判空**；`HostPlayMode` 无地址直接报错。资源地址不做 scheme / host 校验，非 https 只打 `D.Warning` 不拒绝（内网 http 调试需要）。
- **`ILauncherView` 实现必须放在 AOT 程序集且只用 UGUI / TMP**——`EF.UI` 在热更层，启动时不可用。
- `Samples~/BootScene` 示例必须保留独立 asmdef：否则脚本掉进 `Assembly-CSharp` 自动引用 `autoReferenced` 程序集（含 `EF.Core`），AOT 边界被破坏。
- 出包前必须手动执行 `EFTools/🚀 Launcher/🔄 Sync Hotfix Dll Entries`：补齐热更条目（**默认只补空字段**，已填的 Location / FallbackAsset 不覆盖，勾选「覆盖」才重写）、绑定 AOT 元数据（**只要一项缺失就整体不写盘**）、重新生成清单。
- **当前版本没有构建期门禁校验 `AotMetadataDlls` 是否与热更程序集同步**——绑定过期不会在出包时被拦下（`LauncherBoundaryBuildGate` 只验边界、`LauncherHotfixManifestBuildGate` 只重生成清单）；门禁计划 1.0.1 补齐。
- `LauncherHotfixManifestBuildGate` 打包前重生成清单时：Location 解析不到、多条目共用同一 Location、清单资产不在 collector 或对应多地址 → 中止出包；`Location` 过期按 collector 唯一实际地址自动更新并打 Warning。
- 菜单路径前缀统一 `EFTools/🚀 Launcher/`（6 项）：`Play Launcher Scene`（工具栏按钮）、`🔍 Validate AOT Boundary`、`➕ Add All EF Assemblies To Hot Update`、`🗑️ Remove All EF Assemblies From Hot Update`、`🔄 Sync Hotfix Dll Entries`、`🧾 Generate Hotfix Dll Manifest`。
- 不给 `Launcher` 加新的公共序列化字段承载业务配置——一切可变配置走 `LauncherConfig` 与三个注入接口。

## 4. 标准流程：搭建一条启动管线

### 4.1 场景侧

1. 建 Boot 场景，`Launcher` 组件挂到常驻 GameObject，Inspector 拖入 `LauncherConfig` 资产、三个注入点引用（Hook / View 可选，View 建议必配）。`_dontDestroyOnLoad = true` 默认开启，无父物体时 `Awake` 自动 `DontDestroyOnLoad`（`Launcher.cs:88-89/:172-173`）。
2. 实现界面：`SampleLauncherView`（`Samples~/BootScene`）可复制改——`OnStateChanged(state)` 更新阶段文案、`OnProgress` 更新进度条、`OnError(code, retry)` 弹失败 + 重试按钮（retry 是现成 Action，但可能为 null，接按钮前判空）。
3. 需要启动前合规（隐私 / 渠道）就实现 `ILauncherHook.OnBoot(Action onComplete)`；需要「进入热更前最后确认」就实现 `ILauncherEnterConfirm.OnReadyToEnter(Action onComplete)`。
4. `_runOnStart` 勾上即 `Start()` 自动跑；不勾由外部调 `Run()`。

### 4.2 配置侧

1. 建 `LauncherConfig` 资产，先定 `PlayMode`（编辑器联调用 `EditorSimulateMode`，真机走 `HostPlayMode`）与 `PackageName`。
2. 出包前跑 `🔄 Sync Hotfix Dll Entries` 填 `HotfixDlls` 与 `AotMetadataDlls`（见硬性规则），跑 `🧾 Generate Hotfix Dll Manifest` 产清单。
3. 热更侧入口类写静态无参方法，`EntryType` 填全名（含命名空间）、`EntryMethod` 默认 `"Init"`：

```csharp
// 热更程序集内
public static class GameEntry
{
    // 多入口示例：async UniTask 会被 await（也可返回 void / IEnumerator / Task / UniTask<T>）
    public static async UniTask Init()
    {
        // 进热更层了：这里起才能用 EF.Core / EF.UI
        EFC.Initialize(); // 注意：EFC.Initialize() 返回 void，不能 await
        await UniTask.Yield();
    }
}
```

### 4.3 排查失败

1. 先看 `LauncherErrorCode`（`OnError` 回调带）：0~13 依次是 `ConfigInvalid` / `PackageInitFailed` / `VersionRequestFailed` / `ManifestUpdateFailed` / `DownloadFailed` / `MetadataLoadFailed` / `AssemblyLoadFailed` / `EntryNotFound` / `EntryThrew` / `HookFailed` / `RetryExhausted` / `Unexpected` / `ConfirmFailed` / `HotfixIntegrityFailed`。
2. `Failed` 状态按 `Retry()`（或 View 的 retry 按钮）重试；重试语义见硬性规则（已加载项跳过，不重复加载）。
3. 编辑器里跑 `🔍 Validate AOT Boundary` 验证 asmdef 边界。

## 5. 运行时用法模板

```csharp
using EasyFramework.Launcher;
using Cysharp.Threading.Tasks;
using UnityEngine;

// 场景组件方式（推荐）：Inspector 配好一切，Start() 自动跑
// 代码触发 / 重试：
launcher.Run();          // 重复调用被忽略
launcher.Retry();        // Failed 后按 MaxRetryCount 退避重试
launcher.Configure(configAsset); // 仅启动前有效；运行中调用被忽略并 Warn，传 null 不生效

// View 实现（AOT 程序集，只用 UGUI/TMP）
public sealed class MyLauncherView : MonoBehaviour, ILauncherView
{
    public void OnStateChanged(LauncherState state) { /* 文案 / 阶段提示 */ }
    public void OnProgress(long currentCount, long totalCount, long currentBytes, long totalBytes)
    { /* 进度条 = currentCount / (float)totalCount */ }
    public void OnError(LauncherErrorCode code, Action retry)
    {
        // retry 可能为 null（Failed 态下部分路径传 null），接按钮前判空
        if (retry != null) retryButton.onClick.AddListener(() => retry());
    }
}

// Hook：架构启动前（隐私协议 / 渠道 SDK / 登录）
public sealed class MyBootHook : MonoBehaviour, ILauncherHook
{
    public void OnBoot(Action onComplete) { ShowPrivacyDialog(() => onComplete()); }
}
```

## 6. YooAsset 接线要点

- `PlayMode` 直传 `EPlayMode`：`EditorSimulateMode`（`EditorSimulateModeHelper.SimulateBuild`，**仅 `UNITY_EDITOR` 下可用**）/ `HostPlayMode`（远端 CDN，需 `ResourcesArea` 地址）/ `OfflinePlayMode`（内置包）/ `WebPlayMode`（Web 服务器）；`CustomPlayMode` 及未知值**直接抛 `NotSupportedException`**（`Launcher.cs:894-899`），在 `Initializing` 阶段被 catch 成 **`PackageInitFailed`**（不是 `Unexpected`）。
- `PackageName` 对应 YooAsset 包名（默认 `"DefaultPackage"`），与 AssetBundleCollector 配置一致。
- 下载并发 `DownloadingMaxNumber`（默认 10）、失败重试 `FailedTryAgain`（默认 3）由 `LauncherConfig` 直接控制。
- 远端服务由包内 `internal sealed` 的 `LauncherRemoteServices(mainHost, fallbackHost)` 包装 `IRemoteServices`（主备双地址，构造时只对非 https 打 `D.Warning`、不校验 scheme/host）；该类不对业务程序集开放，业务只通过 `ProjectConfig.ResourcesArea` 配地址。
- 下载内容含清单内声明的热更 DLL（**阶段 6 从下载产物取字节**；阶段 5 的 AOT 元数据来自配置里的 `TextAsset`，本地随包）。

## 7. AOT / 热更加载要点

- `AotMetadataDlls` 是 `TextAsset[]`，按 HybridCLR `patchAOTAssemblies` 对应；`LoadMetadataForAOTAssembly(asset.bytes, HomologousImageMode.SuperSet)` 逐项加载，非 OK 判失败。
- 空的 `AotMetadataDlls` 是**合法配置**（工程确无补充需求），运行时直接跳过该阶段——但注意 `LauncherAotMetadataBinder`（Editor 侧 `Sync` 菜单）对 **HybridCLR 设置里的 `patchAOTAssemblies` 为空**是 fail-closed 中止绑定并报错（`Launcher.AotListEmpty`），这里拦的是「设置留空导致绑定被静默跳过」的配置错误形态；真正不需要补充元数据时应清空 `LauncherConfig.AotMetadataDlls`（运行时空列表合法）。两者判据不同。
- 热更 DLL 加载顺序：SHA-256 清单校验（`HotfixDllManifest`，Location 解析三种形态：资产路径 / `SupportExtensionless` 无后缀路径 / collector Address）→ 按拓扑序 `Assembly.Load(byte[])`。
- **清单与 DLL 必须同源**：清单里没有的 DLL 不加载，清单校验不过的 DLL 整体失败（不跳过继续）。

## 8. 编辑器工具链要点

- `EFTools/🚀 Launcher/Play Launcher Scene`：一键打开并运行 Boot 场景（工具栏按钮同款）。
- `EFTools/🚀 Launcher/🔍 Validate AOT Boundary`：校验 Runtime asmdef 边界（热更列表 + EF 程序集白名单外引用都算违例），菜单与命令行入口都会失败即报。
- `EFTools/🚀 Launcher/🔄 Sync Hotfix Dll Entries`：出包前必跑（详见硬性规则）。
- `EFTools/🚀 Launcher/🧾 Generate Hotfix Dll Manifest`：重新生成 SHA-256 清单；Location 解析规则与运行时一致，同一 Location 命中多资产直接失败。
- `LauncherToolbarButton` 会往主工具栏加快捷按钮，路径同 `Play Launcher Scene`。

## 9. 常见错误对照

| 错误写法 | 正确做法 |
| --- | --- |
| Runtime 代码 `using EasyFramework.Ui;`（引热更层包） | Launcher Runtime 只能引 YooAsset/HybridCLR/UniTask/EF.Core；EF.UI 等热更层类型等进 Invoking 之后再碰 |
| View 实现里用 `EF.UI` 控件 | View 放 AOT 程序集，只用 UGUI / TMP |
| 把示例脚本挪出 `Samples~` 的独立 asmdef | 保留 `EF.LauncherSample` asmdef，防 `Assembly-CSharp` 自动引用破坏边界 |
| 入口方法写成实例方法 / 带参 | 无参 static（public/private 均可），返回 void / IEnumerator / Task / UniTask / UniTask&lt;T&gt; |
| `HotfixDlls` 里塞 `EF.Core` | EF.Core 是 AOT 恒在，绝不能进热更列表 |
| 期待 `HotfixManifestFallback` 兜住 Location 加载失败 | 配了 Location 失败即失败；Fallback 只服务「未配置 Location」 |
| 期待 https 强制校验 | 非 https 只告警不拒绝（内网调试需要） |
| 给 `Launcher` 加公开状态 setter / 试图直接改状态 | 状态变更统一走包内私有 `SetState`，由它触发 `_view.OnStateChanged` |
| 跳过 `Sync Hotfix Dll Entries` 直接出包 | 必跑（补条目 + 绑 AOT + 生成清单）；门禁不校验 AOT 同步性 |
| 依赖构建门禁拦下过期 AOT 绑定 | 当前无此门禁（1.0.1 计划）；出包前自查 `AotMetadataDlls` |
| `TimeoutSeconds` 设 0 期待「立即超时失败」 | 0 = 不启用超时一直等；负值才是 ConfigInvalid |
| 失败后手动 `Run()` 重跑 | 用 `Retry()`：`Run()` 能从 `Failed` 重跑（`Failed→Booting` 合法），但绕过 `MaxRetryCount` 预算与退避 |

## 10. 自检清单

完成一次 EF.Launcher 改动前逐项确认：

- [ ] Runtime 侧未引入白名单外程序集（EF.Core 之外的一切 `cn.efefef.*`，asmdef 与 using 双查）
- [ ] 新配置项加在 `LauncherConfig`，未给 `Launcher` 加公共序列化字段
- [ ] `AotMetadataDlls` 不含 `EF.Core`，且与热更程序集同步（当前无门禁，手动确认）
- [ ] 入口方法为无参 static，返回 void / IEnumerator / Task / UniTask / UniTask<T> 之一
- [ ] View / Hook / Confirm 实现放 AOT 程序集，回调里调 `onComplete` 而非自己推进状态
- [ ] 状态变更走 `SetState`，进度走 `OnProgress`
- [ ] 热更清单校验失败路径没有被改成「跳过继续」
- [ ] Samples 的独立 asmdef 未被合并
- [ ] 出包前跑过 `Sync Hotfix Dll Entries` 与 `Generate Hotfix Dll Manifest`

## 11. 参考

- 完整 API 与边界：`Packages/cn.efefef.launcher/README.md`、`README.en.md`
- 管线主体：`Runtime/Launcher.cs`（八阶段 / FSM / 重试语义）
- 类型与错误码：`Runtime/LauncherTypes.cs`（`LauncherState` / `LauncherErrorCode`）
- 配置：`Runtime/LauncherConfig.cs`；清单：`Runtime/HotfixDllManifest.cs`
- 注入接口：`Runtime/ILauncherView.cs`、`ILauncherHook.cs`、`ILauncherEnterConfirm.cs`
- 远端服务：`Runtime/LauncherRemoteServices.cs`
- 编辑器工具：`Editor/LauncherToolbarButton.cs`、`LauncherBoundaryValidator.cs`、`LauncherHotfixDllFillTool.cs`、`LauncherHotfixManifestGenerator.cs`、`LauncherAotMetadataBinder.cs`
- 示例：`Samples~/BootScene/SampleLauncherView.cs`
