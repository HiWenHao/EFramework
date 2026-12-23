---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Core 核心库时使用，覆盖 EFC 生命周期与单例底座、事件总线、对象池、流程栈、资源门面、工具门面与编辑器配置面板。输入是 Packages/cn.efefef.core 下的 C# 代码或框架使用需求，输出符合生命周期与契约约定的代码与修复方案。不用于业务包自身的纯逻辑或第三方框架任务。"
applyTo: "Packages/cn.efefef.core/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-core/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Core 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确使用 EFC 生命周期、core 五大门面与编辑器工具，不踩显式接口实现、代际隔离、事件 struct 约束的坑。

权威文档：`Packages/cn.efefef.core/README.md`。**除 `cn.efefef.analyzers` 外的 EF 包都依赖本包**（analyzers 无 dependencies 且被 core 依赖）；`EF.Core` 常驻 AOT，不进热更列表（见 README）。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.core`（Runtime / Editor / Editor Resources / Documentation / Plugins）
- 程序集 `EF.Core`（`Runtime/EF.Core.asmdef`）、`EF.Editor`（`Editor/EF.Editor.asmdef`）
- 命名空间：**`EFC` 在全局命名空间**（`Runtime/Managers/EFC/EFC.cs`）；其余 `EasyFramework`、`EasyFramework.Managers`、`EasyFramework.Managers.Assets`、`EasyFramework.Events`、`EasyFramework.Pool`、`EasyFramework.Procedure`；编辑器 `EasyFramework.Edit` / `EasyFramework.Edit.Windows.ConfigPanel`
- 依赖：`cn.efefef.analyzers`、`com.code-philosophy.hybridclr`、`com.cysharp.unitask`、`com.unity.nuget.newtonsoft-json`、`com.unity.textmeshpro`（`package.json`）
- **注意**：README 写 hybridclr 8.11.0，与 `package.json` 的 **8.6.0** 不一致——以 package.json 为准

## 2. EFC 生命周期（底座）

- `public sealed partial class EFC : MonoBehaviour`（`EFC.cs`），私有构造。
- `[RuntimeInitializeOnLoadMethod(AfterAssembliesLoaded)] public static void Initialize()`；`[BeforeSplashScreen] private static void BeforeSplashScreen()`。
- `Initialize` 幂等（`_inRunning && _monoEfc != null`）；`_quitting` 时记 `[ EFC ] 框架正在退出，忽略本次 Initialize 调用。`；非主线程记 `[ EFC ] Initialize 必须在主线程调用（工作线程重启会记错主线程标识）。`。
- 配置缺失记 `[ EFC ] 找不到 Resources/Configs/ProjectConfig，语言默认值与内置资源路径不可用...`。
- `RebuildLifetime()` 重建 CTS 并**缓存 CancellationToken 值到 `_lifetimeToken`**（`EFC.Public.cs`）——防止工作线程读到已 Dispose 的 CTS。
- `QuitGames()` 非主线程记 `[ EFC ] QuitGames 必须在主线程调用。`（`EFC.Public.cs`）；锁内 `CancelLifetime()`；`IOnAppQuit` 逆序通知；`BuildQuitOrder` Kahn 拓扑：依赖方先于被依赖方退、同层 Order 升序；`Generation++`；销毁两个根节点；`finally` 复位 `_quitting=false`。**退出后再次使用须显式 `Initialize()`**（`README.md`）。
- 公共静态 API（`EFC.Public.cs`）：`T GetOrCreate<T>() where T:class,ISingleton,new()`、`void Register(ISingleton)`、`void Unregister(ISingleton, bool destroyGameObject=true)`、`bool TryGetSingleton<T>(out T) where T : ISingleton`、`IReadOnlyList<ISingleton> GetAllSingletons()`、`void QuitGames()`、`void RunOnMainThread(Action)`。
- 属性：`Transform Manager/Singleton`、`ProjectConfig Projects`、`bool IsRunning`、`CancellationToken LifetimeToken`（`EFC.Public.cs`）。
- `GetOrCreate<T>` 未运行返回 null + `D.Error`；**同线程重入**抛 `InvalidOperationException`；**`[Dependency]` 环是 `D.Error("检测到循环依赖：...")` 并返回 false、不抛**（`EFC.Registry.cs`）；Init 失败回滚后返回 null。
- `RunOnMainThread` 未运行/退出中**丢弃**并 `D.Warning("[ EFC ] 框架未运行，RunOnMainThread 的任务已丢弃；请先调用 EFC.Initialize。")`。

## 3. 单例与契约

- `MonoSingleton<T>.Instance` 以 EFC 注册表为唯一真源（`Runtime/Framework/Base/SingletonMono.cs`）；框架未运行返回 `default` + `[ EFC ] 框架未运行，拒绝创建 MonoSingleton ...`；重入抛 `InvalidOperationException`；已创建未注册抛；**Awake 内请直接用 `this`**。
- `[Manager]` 继承 `SingletonPriorityAttribute`：`public int Order { get; set; }` 默认 0，**数值越大更新越靠前、退出越靠后**，80000 以上为框架内置（`ManagerAttribute.cs`、`SingletonPriorityAttribute.cs`）。`[Manager(Inherited=false)]` vs `[SingletonPriorityAttribute(Inherited=true)]`。
- `[Dependency]`（`DependencyAttribute.cs`）、`[IgnoreAutoRegister]`（`IgnoreAutoRegisterAttribute.cs`）。
- `ISingleton.Init()/Quit()`（`Runtime/Framework/Interface/ISingleton.cs`）——**core 五大门面全是显式接口实现，外部不可直接调用**；`I18NManager` 在 localization 包，是 public 例外。
- `IUpdate.Update(float elapse, float realElapse)`（`IUpdate.cs`）：EFC 传 `Time.deltaTime, Time.unscaledDeltaTime`（`EFC.cs`），跳过 `listener.IsPaused`，逐项 try/catch `LogException`。`ILateUpdate` 同构。
- **`IUpdate.IsPaused` 只表示实现方自身暂停轮询**：由实现方自己置位，EFC 只读取、不改写；**不要当全局暂停开关**（`IUpdate.cs`）。
- `BindableProperty<T>` **无 `IEquatable` 约束**，用 `EqualityComparer<T>.Default`，订阅者异常逐项隔离（`BindableProperty.cs`）——README 说须实现 IEquatable 是错的。
- `EventSubscriptionToken<T>` 是 `internal sealed`（`EventSubscriptionToken.cs`）；`Register` / `Unregister` 有主线程校验（`EFC.Registry.cs`）；EFC 帧函数 `Update` / `FixedUpdate` / `LateUpdate` 均为私有（`EFC.cs`）。
- **OpenDebug 默认值**：`AssetsManager` / `PoolManager` 默认 false（`AssetsManager.cs`、`PoolManager.cs`），`EventManager` / `ProcedureManager` / `I18NManager` 默认 true（`EventManager.cs`、`ProcedureManager.cs`）。
- **事件类型必须是 `struct`**（`README.md`）。

## 4. 门面（core 五个 + I18NManager 在 localization 包）

| 门面 | Order | 特性 | 入口 |
|---|---|---|---|
| `AssetsManager` | 99600 | 非 sealed | `Runtime/Managers/Assets/AssetsManager.cs` |
| `EventManager` | 99800 | `[Dependency(PoolManager)]`、sealed | `Runtime/Managers/Event/EventManager.cs` |
| `PoolManager` | 99900 | 实现 IUpdate | `Runtime/Managers/Pool/PoolManager.cs` |
| `ProcedureManager` | 99750 | `[Dependency(PoolManager/EventManager)]` | `Runtime/Managers/Procedure/ProcedureManager.cs` |
| `ToolManager` | 99500 | **纯 C# 非 MonoBehaviour** | `Runtime/Managers/Tool/ToolManager.cs` |
| `I18NManager` | 99700 | 见 ef-localization skill | localization 包 |

**AssetsManager**：`SetOpenDebug(bool)`、`UniTask<bool> Register<T>(bool switchTo=true) where T : IAssetsSystem, new()`、`UniTask<bool> ConfirmAssetsManagerType(AssetsSystemType)`、`AssetHandle<T> Load<T>(string)`、`UniTask<AssetHandle<T>> LoadAsync<T>(string, CancellationToken=default)`、`LoadFromPackage<T>` / `LoadAsyncFromPackage<T>`、`ReleaseAll()` / `CleanupUnusedAssets()`。加载约束 `where T : UnityEngine.Object`。`AssetHandle<T>` **必须 Dispose 且须主线程**（`AssetHandle.cs`）。**`Register<T>` 已是目标返回 true**，而 `ConfirmAssetsManagerType` 已是目标返回 **false** 并 `Warning($"Already using [{CurrentSystemType}], no switch needed.")`——两者语义不同。未初始化返回 null + `Error("Call ConfirmAssetsManagerType() before any asset operations.")`。代际 `_generation` 在 Init 中**不重置**。

**EventManager**：`IDisposable Subscribe<T>(Action<T>, string group=null) where T:struct`、`Subscribe<T>(Func<T,UniTask>, string group=null)`、`Publish<T>(T)`、`UniTask PublishAsync<T>(T, CancellationToken=default)`、`Enqueue<T>` / `Flush()`、`UnsubscribeAll<T>()` / `UnsubscribeGroup(string)` / `UnsubscribeGroup<T>(string)`、`ClearDelayedEvents()`。handler 为 null 抛 `ArgumentNullException`；Quit 后返回已 Invalidate 的非 null token 并 `Error("Subscribe after Quit is ignored: ...")`；处理器异常走 `D.Exception(new InvalidOperationException(tag + e.Message, e))` 且忽略其抛出；`OpenDebug` 只 gate `Error`。`OpenDebug` 默认 true，日志前缀常量是 `"[ EventSystem ]"` 不是类名。

**PoolManager**：`ClearAll()`、`CreateGameObjectPool(GameObject, Transform, int initial, int max, float idleTimeout=-1f)`、`Spawn(GameObject)` / `Despawn(GameObject)`、`DestroyGameObjectPool` / `HasGameObjectPool`、`WarmupGameObjectPoolAsync(...)`、`CreateObjectPool<T>(int max, Func<T>, Action<T>) where T : class` / `GetFromPool<T>() where T : class` / `ReturnToPool<T>(T) where T : class`、`Pause()` / `Resume()`、`SetOpenDebug(bool)`。`Spawn` 未建池 `D.Error($"Pool for prefab {prefab.name} not created. Please call CreateGameObjectPool first.")` 返回 null；`CreateObjectPool<T>` 重复只 `Warning("Object pool already exists.")` 不覆盖；`Despawn` 非池对象直接 `Destroy`。`CreateGameObjectPool` 复用时只补 `initial` 差额，`max/idleTimeout/parent` 以首次建池为准。`CleanupTick = 5` 是自动属性，**不是 SerializeField**。`Pause/Resume` 只置 `IsPaused`，由 EFC 跳过 Update。

**ProcedureManager**：`Register<T>()` / `Register<T>(Func<T>)`、`UniTask Switch<T>(object parameters=null)`、`Pause()` / `Resume()`；内部 `StartSubProcedureAndWait<T>` / `StartSubProcedureAndWaitWithResult<T>` / `EndProcedureInternal` / `GetInstanceByUidInternal` 是 internal。`[SerializeField]` 阈值：`maxDepth=100`、`maxChainRepeat=5`、`defaultTimeoutSeconds=300f`、`leaveTimeoutSeconds=30f`；`OpenDebug` 默认 **true**。`Switch` 启动失败仅 `Error(...)` 不抛；非栈顶退出被拒并 Error。**Quit 不走异步 OnLeave**。陈旧实例靠 `Uid + RuntimeVersion` 识别。

**ToolManager**：`Find(Transform,string)` / `Find<T>`、`AudioClipToBytes` / `BytesToAudioClip` / `GetAudioClipWithPath` / `Screenshots` 等。`Find<T>` 精确错误 `The object of name:{name} has been found, but the type of {typeof(T)} component not found. ` 与 `The object of name:{name} has been not found.`。`GetAudioClipWithPath` 目标路径不在许可根下（`persistentDataPath` / `dataPath` 及其子目录）时 `D.Warning("This only supports files that are stored using Unity's Application data path. ...")` 返回 null，catch `D.Error($"[ToolManager] Load audio '{name}' failed: {e.Message}")` 返回 null。

## 5. 编辑器配置面板

- 宿主：`EFConfigsPanel.cs` `[MenuItem(MenuItemToolkit.Settings, priority = SettingPriority)]` → `EFTools/⚙️ Settings &E`；`OpenWindow()` 调 `Open<EFProjectConfigPanel>()`。
- `LoadWindowData()`用 `TypeCache.GetTypesWithAttribute<EFConfigPanelAttribute>()`，过滤抽象/非 `EFConfigPanelBase`/继承获得特性/无参构造，按 `Priority` 升序（默认 9999，`EFConfigPanelAttribute.cs`）。`public static void Open<T>() where T:EFConfigPanelBase`。
- 配置根 `Packages/cn.efefef.core/Editor Resources`，不存在仅 `D.Warning`——**配置面板包实体不在 `Packages/` 下时子面板失效**。
- `ConfigManager.Get<T>(string path=null, Action<T> onCreated=null, bool forceCreate=false, bool focusExisting=false) where T:ScriptableObject,new()`（`Editor/Config/ConfigManager.cs`）；`ConfigEditPath="Assets/Editor Resources/Configs"`、`ConfigRuntimePath="Assets/Resources/Configs"`；`CreateAsset` 主动 `ImportAsset` 取稳定引用。

## 6. 编辑器菜单（节选，逐字符）

- `EFTools/⚙️ Settings &E`（`EFConfigsPanel.cs`）
- `EFTools/🎈 Utility/✍️ Update Edit Language`（`EF.LanguageConfig.cs`）、`🌐 Language Entries`（`EF.LanguageEntryWindow.cs`）
- `EFTools/🛠️ Tools/📝 Asset Checker`（`AssetOverviewEditor.cs`）、`🔍 Script Tools`（`ScriptToolsWindow.cs`）、`✏️ Assets Rename`（`AssetRenameWindow.cs`）、`⚖️ Prefabs Compare`（`CompareEditorWindow.cs`）、`🎨 PlayerPrefs Editor`（`PlayerPrefsEditor.cs`）、`💾 Project File Size`（`FileInformationToolkit.cs`）、`🔍 Singleton Inspector`（`SingletonInspectorWindow.cs`）
- `EFTools/📂 Folders/Assets|Library|StreamingAssets|PersistentData|TemporaryCache|EFTools`（`OpenFolderToolkit.cs`）
- `Assets/Create/EF/Project Config|Path Config|Todo List Config`（`ConfigManager.cs`）；`Assets/Create/EF/C# Scripts/...`（`CreateTemplateScript.cs`）
- `Assets/EF/Animation/Compress One Clip|Compress All Clips|Extract Clips Compress`（`AnimationsToolkit.cs`）
- `HybridCLR/Build/BuildAssetsAndCopyToStreamingAssets`（`BuildAssetsCommand.cs`）、`HybridCLR/Build/Win64`（`BuildPlayerCommand.cs`）

## 7. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 直接调 `manager.Init()` / `Quit()` | 五个门面是显式接口实现，走 `Instance` 触发注册→Init |
| 依赖 `IUpdate.IsPaused` 做全局暂停 | 它只表示实现方自身暂停轮询 |
| 用 class 当事件类型 | 事件必须是 struct |
| `AssetHandle<T>` 不 Dispose / 工作线程 Dispose | 必须 Dispose 且须主线程 |
| 未 ConfirmAssetsManagerType 就 Load | 先确认类型，否则返回 null |
| 以为 Register 与 Confirm 返回语义相同 | Register 已是目标 true，Confirm 已是目标 false |
| `EventManager.Subscribe` 传 null handler | 抛 ArgumentNullException |
| 以为 `OpenDebug=false` 静默所有日志 | 只 gate 部分通道；多个门面默认值不同 |
| 把 `[Manager]` 与 `[SingletonPriorityAttribute]` 的 Inherited 混为一谈 | 前者 false、后者 true |
| Awake 里用 `Instance` | Awake 内直接用 `this` |
| 退出后不 Initialize 就继续用 | 必须显式 Initialize() |

## 8. 自检清单

- [ ] 单例访问走 `Instance`，未直接调 Init/Quit
- [ ] 事件类型为 struct
- [ ] 所有 AssetHandle 已 Dispose（主线程）
- [ ] 未把 IsPaused 当全局开关
- [ ] 资源操作前 ConfirmAssetsManagerType
- [ ] 池/事件/流程按门面 API 操作，未绕过
- [ ] 新增单例标了 `[Manager(Order=...)]` 且 Order > 80000 需谨慎
- [ ] 退出路径同步刷盘（存档类）
- [ ] 编辑器文案进对应包 json，未硬编码 LC.Tr

## 9. 参考

- EFC：`Runtime/Managers/EFC/`（EFC.cs / EFC.Public.cs / EFC.Registry.cs / EFC.State.cs）
- 底座：`Runtime/Framework/`（Attribute / Base / Interface）+ `Runtime/StateMachine/` + `Runtime/Utils/`（后两者在 `Runtime/` 根下，不在 `Framework/` 内）
- 五大门面：`Runtime/Managers/{Assets,Event,Pool,Procedure,Tool}`——**core 内没有 I18N**，`I18NManager` 在 `Packages/cn.efefef.localization/Runtime/I18NManager.cs`（见 ef-localization skill）
- 编辑器：`Editor/Config/`、`Editor/Windows/ConfigPanel/`、`Editor/MenuToolkit/`、`Editor/Utility/`
- 菜单常量：`Editor/Utility/MenuItemToolkit.cs`
