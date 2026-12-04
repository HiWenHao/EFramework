我已审完全部 14 个 EF 包和 ExampleGame 的运行时代码，Editor 部分只做了抽查。下面是按模块和危险星级整理的审核报告。

**结论：现在不建议直接定为 1.0.0。** 一共发现 12 个阻断级问题（★★★★★ 和 ★★★★），主要集中在四个地方：
- **HybridCLR 热更边界**：真机上 YooAsset 资源系统注册不上，AOT 泛型补充元数据也不全。
- **资源生命周期**：UI 预制体打开后句柄立刻被释放；分包模式第二次启动不加载清单。
- **UI 渲染与适配**：UI 相机只在初始化时挂一次；CanvasScaler 实际没有做分辨率适配。
- **流程系统**：异步续体可能在后台线程执行，池化实例可能被复用串号。

Archive、FileToolkit、Net 底层、HTTP 缓存键这几块质量明显更高，主要是优化项。

---

## 星级定义

| 星级 | 含义 |
|---|---|
| ★★★★★ | 必然或高概率导致线上功能失效、数据丢失、黑屏，必须在 1.0 之前修 |
| ★★★★ | 常见用法下会出错，或会造成严重的资源/线程问题，1.0 之前修 |
| ★★★ | 特定条件下出错，或 API 语义有坑，建议 1.0 之前修 |
| ★★ | 健壮性、一致性或性能问题，可以放到 1.0.x |
| ★ | 代码风格、命名、小优化 |

下文用【B】表示 Bug，【O】表示优化，【歧】表示有歧义、需要你拍板，【验】表示需要在编辑器或真机上验证。

---

## 阻断项修复进度（2026-12-03 21:46 快照）

| # | 问题 | 状态 | 说明 |
|---|---|---|---|
| 1 | YooAsset 真机注册不上 | ✅ 已修复（d3020825） | 显式注册 + 门禁拦截，详见上文完成说明 |
| 2 | AOT 补充元数据不全 | ✅ 已修复 | patchAOTAssemblies 3→8 项；AOTGenericReferences.cs 待 Generate/All 生成 |
| 3 | 分包二次启动无清单 | ✅ 已修复（3ae5c73e） | 版本相同也执行清单更新 |
| 4 | UI 句柄提前释放 | ✅ 已修复 + 残留补齐 | 句柄登记至视图销毁；Update 内外部销毁路径两处泄漏已补 |
| 5 | UI 相机单次挂载 | ✅ 已修复（2026-12-04 最终） | Update 自动重挂 + 公开 SetRenderCamera 手动指定（旧栈剥离），指定后停止跟随 MainCamera，清空则回退，详见完成说明 |
| 6 | CanvasScaler 无适配 | ✅ 已修复（二次修正） | CanvasScaler 恒 scaleFactor=1 + DesignScale 节点自管缩放（Expand 语义），B/C 全屏恢复，详见完成说明 |
| 7 | OnLeave 超时后台线程 | ✅ 已修复（2026-12-04） | CancelAfter → CancelAfterSlim，取消回调回到 PlayerLoop 主线程 |
| 8 | 流程实例复用串号 | ✅ 已修复（2026-12-04） | await 后按 Uid/RuntimeVersion 校验陈旧引用，详见完成说明 |
| 9 | IgnoreAutoRegister 假 null | ✅ 已修复（2026-12-04） | 新建对象 DontDestroyOnLoad + 缓存按 fake-null 重建 |
| 10 | GetDefaultPackage 覆盖 | ✅ 已修复（2026-12-04） | 移除兜底新建 DefaultPackage，未找到时返回 null 并报错 |
| 11 | POST 自动重试 | ✅ 已修复（2026-12-04） | 默认仅重试幂等方法（GET/HEAD/PUT/DELETE），POST 需显式开启，详见完成说明 |
| 12 | 音效 ID 等播完返回 | ✅ 已修复（2026-12-04，用户已确认） | 非破坏性拆分 API：Play2D/3DEffectImmediate + WaitEffectComplete，原等待式方法保留；用户拍板维持现状 |

---

## 一、发布阻断清单（★★★★★ / ★★★★）

**1. ★★★★★ YooAsset 资源系统在真机热更环境下注册不上**【B】✅ 已修复（d3020825）
`EF.YooAsset` 被列在 HybridCLR 的热更程序集里（`ProjectSettings/HybridCLRSettings.asset` 第 19–29 行）。但它的工厂注册依赖 `RuntimeInitializeOnLoadMethod`。Unity 只对打进包里的程序集收集这个特性，通过 `Assembly.Load` 加载的热更 DLL 不会触发。

```26:30:Packages/cn.efefef.yooasset/Runtime/YooAssetPackageInitializer.cs
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            AssetsManager.RegisterAssetSystem(AssetsSystemType.YooAsset, () => new YooAssetsSystem());
        }
```

编辑器里一切正常，到了真机，`HotfixTest` 里的 `ConfirmAssetsManagerType(YooAsset)` 会报 "No factory registered"，资源系统会停在 Default（Resources）。
建议：改成显式注册（热更入口或 PatchManager 的 Init 里调用），或者在 `ConfirmAssetsManagerType` 里按需反射注册。同时把"热更程序集禁用 `RuntimeInitializeOnLoadMethod`"加进 `LauncherBoundaryValidator` 的检查规则。

> **完成说明（2026-12-03）**：修复方向采用「显式注册 + 门禁拦截」双管齐下：
> 1. 删除 `YooAssetPackageInitializer.cs`（整个 RuntimeInitializeOnLoadMethod 注册入口移除）；
> 2. 热更入口改为显式注册：`HotfixTest.Run()` 开头直接调用 `AssetsManager.RegisterAssetSystem(AssetsSystemType.YooAsset, () => new YooAssetsSystem())`；
> 3. `LauncherBoundaryValidator` 新增检查规则：热更程序集内使用 `RuntimeInitializeOnLoadMethod` 特性会被门禁拦截并指出问题脚本（含多语言文案）。
> 提交：d3020825（4 文件 +42/−47）。

**2. ★★★★★ AOT 补充元数据只有 mscorlib、System、System.Core**【B】【验】✅ 已修复
`ProjectSettings.asset` 里的 `il2cppCodeGeneration` 是默认值（OptimizeSpeed），不是完全泛型共享。而热更代码大量用 AOT 泛型去实例化热更里定义的值类型，例如 `EventManager.Subscribe<LanguageChangedEvent>`，以及 Release 构建下 UniTask 的结构体状态机。
目前补充元数据里缺 `EF.Core`、`UniTask`、`Newtonsoft.Json`、`YooAsset`、`UnityEngine.CoreModule` 等，真机上大概率出现 "ExecutionEngineException: metadata not found"。工程里也还没生成 `AOTGenericReferences.cs`。
建议：跑一次 HybridCLR 的 Generate/All，按生成结果补齐 `patchAOTAssemblies`，再用 `LauncherAotMetadataBinder` 同步到 `LauncherConfig`。

> **完成说明（2026-12-03）**：`HybridCLRSettings.asset` 的 `patchAOTAssemblies` 已从 3 项扩至 8 项：mscorlib、System、System.Core、**EF.Core、UniTask、Newtonsoft.Json、YooAsset、UnityEngine.CoreModule**，与建议清单一致。`AOTGenericReferences.cs` 已生成（`Assets/HybridCLRData/Generated/`，用户 2026-12-04 重跑 Generate All 验证通过）。

**3. ★★★★★ 分包模式第二次启动时，没有可用的清单**【B】【验】✅ 已修复（3ae5c73e）
`PatchManager.CheckSubPackageUpdate` 在版本相同（`!info.NeedUpdate`）时直接返回，跳过了 `UpdatePackageManifestAsync`。YooAsset 2.x 每次启动都要靠这一步加载当前清单，跳过之后，该包的所有加载都会失败。单包模式没有这个问题。

> **完成说明（2026-12-03）**：`CheckSubPackageUpdate` 中 `if (!info.NeedUpdate) return false` 分支已移除，改为**版本相同也执行 `UpdatePackageManifestAsync`**（YooAsset 的 `ActiveManifest` 唯一赋值点在清单更新操作里，`InitializeAsync` 不装载活动清单，跳过即 `ActiveManifest == null` 报错）。版本相同只是装载本地已有清单，无远端下载开销，与单包模式行为对齐；返回值仍为 `info.NeedUpdate`，下载流程语义不变。提交：3ae5c73e（PatchManager.cs +11/−9，注释中已写明机制）。

**4. ★★★★★ UI 预制体实例化后立刻释放了句柄**【B】【验】✅ 已修复（重估：修复成立，发现并补齐两处残留泄漏）
`ViewCreate` 里实例化完就调用 `prefabHandle.Dispose()`，引用计数归零后会释放 YooAsset 句柄。之后任何一次卸载未使用资源，都可能把 bundle 卸掉，已经打开的 UI 会丢贴图或材质（变粉、变白）。
建议：由视图持有句柄，视图销毁时再释放。

> **完成说明 + 重估（2026-12-03）**：核心修复成立——`ViewCreate` 不再立即 Dispose，改为登记到 `_prefabHandles`（view → handle），在 `ViewDestroy` / `DestroyChildView` 的 Quit/Dispose 之后释放（保证退出回调工作在完整资源上）；UiManager.Quit 兜底清空全部登记。
> **重估发现两处残留泄漏并已补齐**（视图 GameObject 被外部销毁成 fake-null 的路径不走 ViewDestroy）：
> 1. `UiManagerLogic.Update` 主视图栈清理：外部销毁的视图移出栈时未释放句柄 → 已补 `ReleasePrefabHandle(uiView)`；
> 2. `UiManagerLogic.Update` 子面板轮询：`child.View == null` 只 continue，字典与句柄双滞留 → 已补 `collection.Remove(child)` + 四字典摘除 + `ReleasePrefabHandle(child)`。
> 验证结论：修复后的生命周期覆盖 创建 → 缓存复用 → 正常关闭销毁 → 外部销毁 → Quit 兜底 全路径，引用计数不再泄漏。剩「同 prefab 开多个视图」场景由门面独立计数（每次 Load 各 +1）保证正确，无需处理。仍建议真机验证一次「打开 UI → 卸载未使用资源 → 检查贴图完好」。

**5. ★★★★ UI 相机只在初始化时挂进主相机栈一次**【B】
UI 相机是 URP Overlay 相机，只有 `UiManager` 初始化时、而且 `Camera.main` 不为空时，才会被加进 `Camera.main` 的相机栈（`UiManagerLogic.cs` 第 41–43 行）。如果初始化时还没有主相机，或者切场景后主相机换了，UI 就不渲染。
ExampleGame 里的 `DontDestroyOnLoad(Camera.main)` 正是在绕开这个问题。
建议：监听 `sceneLoaded` 或相机变化后重新挂载，或者改成 UI 相机独立渲染加 Base 相机的模式。

> **完成说明（2026-12-04，最终方案）**：
> 1. `UiManagerLogic` 用两个字段管理相机：`_renderCamera`（当前渲染目标，自动找到或用户指定）+ `_cameraModeManual`（是否用户接管模式）。取代早前的事件方案与双 Camera 字段方案——`_attachedMainCamera` 已合并进 `_renderCamera`，避免"意图/事实"两字段潜在不一致。
> 2. **公开 `SetRenderCamera(Camera target)`**：先从旧 `_renderCamera` 栈剥离 UICamera，再挂到新相机；`target != null` 进入接管模式（停止自动寻找 MainCamera，Update 每帧幂等挂载以覆盖渲染器晚就绪），传 null 退回自动模式。
> 3. **自动模式**：`Camera.main != _renderCamera` 时先 `DetachUICamera()` 再 `AttachUICameraTo(main)`——主相机被"替换而非销毁"时不双重渲染；两者都为空时报一次 Error（`_mainCameraMissingReported` 防刷屏，恢复后重置）。用户相机被销毁（fake-null）时清标记回退自动。Init 尊重接管模式，Quit 清理三个字段。
> ExampleGame 的 `DontDestroyOnLoad(Camera.main)` workaround 用户已清理（2026-12-04）。

**6. ★★★★ CanvasScaler 实际没有做分辨率适配**【B】✅ 已修复（重估：修复成立，已补非法值守卫）
代码里写的是 `referenceResolution = new Vector2(Screen.width, Screen.height)`，参考分辨率永远等于当前屏幕，相当于不缩放。
建议：从 `ProjectConfig` 读取设计分辨率和 match 值。

> **完成说明 + 重估（2026-12-03，当日二次修正）**：初版采用 CanvasScaler ScaleWithScreenSize + 设计分辨率 1920×1080，真机复测发现 **Screen Space - Camera 画布在 scaleFactor≠1 时不再铺满相机视锥**（画布世界尺寸 = 视锥 / scaleFactor）——同 16:9 下 2560×1440 相对 1920×1080 参考面板整体缩成 75%，非全屏。最终方案改为：
> 1. CanvasScaler 退回 `ConstantPixelSize`（scaleFactor 恒为 1，画布任何分辨率都铺满视锥，恢复"全屏"行为）；
> 2. 新增 `DesignScale` 节点（UIRoot 子、SafeArea 父）：`localScale = S = min(screen/design)`（Expand 语义），rect 以对称 offset 收窄到 `screen/S`（即设计坐标系，且 ≥ design 保证内容不裁切）——视觉效果与 ScaleWithScreenSize(Expand) 完全等效；
> 3. `Update` 中 `RefreshDesignScale` 检测分辨率变化时重算（拖拽窗口/分屏/旋转自动适配），无变化不写 Transform；
> 4. `ReadDesignResolution` 保留 0/负数/NaN 守卫回落屏幕宽高。
> 设计基准仍为 `ProjectConfig.AppConst.UIDesignWidth/Height`（1920×1080，Inspector 可改，旧资产缺字段自动取默认值）。
> 验证推导：2560×1440 下 S=1.333、rect=1920×1080、渲染=2560×1440 全屏；1280×720 下 S=0.667、rect=1920×1080、渲染=1280×720 全屏；拉伸锚点面板（如 UiCView）恒铺满屏幕，固定尺寸元素按设计比例缩放。ImagePro 的像素宽计算（lossyScale×canvas.scaleFactor）在新方案下 lossyScale 携带 S、scaleFactor=1，结果正确。仍需编辑器实测确认 B/C 恢复全屏。

**7. ★★★★ 流程的 OnLeave 超时可能让续体跑在后台线程**【B】
`leaveCts.CancelAfter` 的回调在线程池线程上触发，UniTask 的续体会因此在后台线程继续执行，后续的事件发布、`CompletionSource` 的用户回调都会在非主线程运行。
建议：改用 `CancelAfterSlim`，或者在 await 之后显式切回主线程。

> **完成说明（2026-12-04）**：`PopAndResumeInternal` 中 `leaveCts.CancelAfter(...)` 改为 `leaveCts.CancelAfterSlim(...)`——计时器挂在 PlayerLoop（主线程）上，超时取消与后续续体都回到主线程，事件发布与 CompletionSource 回调不再可能脱离主线程执行。

**8. ★★★★ 池化的 ProcedureInstance 在异步续体里被复用**【B】✅ 已修复（2026-12-04）
`OnEnter` 的 await 返回时，这个实例可能已经被 Reset 并分配给了新的流程（`Switch` 时最明显）。后果包括：把错误的流程标记为 Active、取消掉新流程的超时，或者因为 `EnterTimeoutCts` 为 null 而空引用。
建议：await 之后比对 Uid 或 RuntimeVersion，或者干脆不池化。

> **完成说明（2026-12-04）**：`StartProcedureInternal` 在入栈后捕获 `uid/runtimeVersion` 局部变量；`await OnEnter` 恢复后经新增的 `IsStaleInstance`（Uid 变更 / RuntimeVersion 不符 / 实例为 null）校验，陈旧续体直接返回、不再触碰复用对象。两个 catch 分支同样先判陈旧再行动，并消除了复用后 `EnterTimeoutCts` 为 null 的 NRE 风险。保留池化（未采用"不池化"方案）。

**9. ★★★★ 标了 `[IgnoreAutoRegister]` 的 MonoSingleton 切场景后变成假 null**【B】✅ 已修复（2026-12-04）
新建的 GameObject 没有 DontDestroyOnLoad，也没有挂到任何父节点下。切场景后对象被销毁，但 `Lazy` 缓存里还留着旧引用，`Instance` 会一直返回已销毁的对象。

> **完成说明（2026-12-04）**：`IgnoredCache` 重写——`Lazy<T>` 换为带锁的裸缓存；命中条件增加 Unity fake-null 判定（`_cached == null`），对象被销毁即按需重建；`CreateInstance(createdNew: true)` 时对新建 GameObject 执行 `DontDestroyOnLoad`（复用场景预置对象不强行改挂，保持其生命周期语义）。

**10. ★★★★ 没注册分包时，`GetDefaultPackage` 会新建并覆盖默认包**【B】✅ 已修复（2026-12-04）
没有注册分包时，它会回退到写死的 `"DefaultPackage"`，并且执行 `CreatePackage` 加 `SetDefaultPackage`。如果 Launcher 里配置的 PackageName 不叫 `DefaultPackage`，就会新建一个未初始化的包把默认包顶掉。

**11. ★★★★ HTTP 会对 POST 等非幂等请求自动重试**【B】✅ 已修复（2026-12-04）

```56:67:Packages/cn.efefef.http/Runtime/Defaults/DefaultHttpSender.cs
        // 仅对可恢复失败重试：网络错误（无 HTTP 状态）/5xx 服务端错误/408 超时/429 限流。
        ...
                <= 0 or >= 500 and <= 599 => true,
```

`SendWithRetryAsync` 不区分请求方法，POST 或 PUT 遇到 5xx 或网络错误时也会重发。下单、领奖、支付这类接口可能被执行多次。
建议：默认只重试 GET、HEAD、PUT、DELETE，POST 需要显式开启（或者要求带幂等键）。

> **完成说明（2026-12-04）**：`DefaultHttpSender.SendWithRetryAsync` 新增 `IsRetryAllowed` 门禁——默认仅幂等方法（GET/HEAD/PUT/DELETE）参与重试；POST（含 FormSections 表单路径，固定按 POST 处理）重试次数直接归零。业务方确认接口幂等或携带幂等键后，可设置请求级开关 `HttpRequest.AllowRetryOnNonIdempotent` 显式开启。对 GET/PUT/DELETE 的既有重试行为不变。

**12. ★★★★ 非循环音效的 ID 要等播完才返回**【B】【歧】✅ 已修复（2026-12-04，用户已确认 API 形态）
`Play2DEffect` 和 `Play3DEffect` 先 await `completion.Task`，然后才返回 `effect.ID`（`DefaultAudioPlayer.cs` 第 407–428 行）。调用方在音效播放期间拿不到 ID，所以 `StopEffect`、`PauseEffect`、`UnPauseEffect` 对非循环音效实际上用不了。
建议：拆成两个方法，一个立即返回句柄，另一个用于等待播放结束。

> **完成说明（2026-12-04，用户已拍板维持现状）**：采用非破坏性拆分——`IAudioPlayer` / `DefaultAudioPlayer` / `AudioManager` 新增三组 API：`Play2DEffectImmediate(clip, token, startTime)` 与 `Play3DEffectImmediate(...)` 同步启动并立即返回音效 ID；`WaitEffectComplete(id, token)` 按 ID 从 `_activeEffectDict` 查找完成源并等待（已结束/不存在/循环音效立即返回；取消等待不停止音效）。原有等待式 `Play2DEffect/Play3DEffect` 全部保留，无行为变更。若拍板后希望彻底替换旧签名（破坏性变更），按用户决定再做。

---

## 二、按模块明细

### 2.1 工程 / 包元数据 ⚠️ 已修复待审核（2026-12-04，暂存）
- ★★★【B】`manifest.json` 里 hybridclr 和 luban 用的是 git 地址，没有锁 tag 或 hash，构建不可复现。⚠️ 已修：锁定 `hybridclr_unity.git#v8.6.0`（经 GitHub API 核实当前锁定的 hash 01754c8f 正是 v8.6.0 release 提交，语义不变）与 `luban_unity.git#v1.1.1`（与当前缓存版本一致）。
- ★★★【B】UI 包依赖 URP 14.0.9（要求 Unity 2022.3），却声明支持 2021.3；UI 运行时直接引用了 `UnityEngine.Rendering.Universal`，内置管线的用户会被迫安装 URP。⚠️ 已修（元数据层面）：`unity` 最低版本改为 2022.3、删除失实的 `unityRelease: 10f1`（2021.3 patch 号）。URP 条件编译解除为长期方案（见 6.6 方案 B/C），未动代码。
- ★★★【B】core 的 `package.json` 声明依赖 hybridclr 和 luban，但 core 运行时并不用它们。`EF.Core.asmdef` 还引用了一个没有声明的外部程序集（GUID `e34a5702…`，推测是 YooAsset）【验】。⚠️ 已修：① GUID 核实确为 YooAsset 程序集，core 运行时零引用 YooAsset 类型（asmdef 引用删除）；② hybridclr 依赖**保留**——core 的 Editor 程序集（BuildPlayerCommand/BuildAssetsCommand）实际引用 `HybridCLR.Editor` 命名空间，UPM 依赖须整包声明，报告"完全不用"不成立；③ luban 依赖删除（core 全包零引用，luban 职责由 cn.efefef.datable 声明）。
- ★★【O】各包版本号混乱（0.0.1、0.0.2、0.1.0、0.1.1、0.2.0），最低 Unity 版本有的写 2021.3、有的写 2022.3，文档链接 github 和 gitee 混用，archive 包缺 `unityRelease` 字段。⚠️ 已修：14 包统一 `version=0.1.0`（packages 保持 0.1.1，其身份是包索引工具）、`unity=2022.3`、删除全部失实 `unityRelease: 10f1`、7 个包的 gitee 文档链接统一为 github（HiWenHao/EFramework）。跨包 `cn.efefef.core` 依赖本就全部一致为 0.1.0，未动。
- ★★【O】日志类 `D` 在闭源的 `EasyFrameworkTools.dll` 里，线程安全性未知（Net、Archive 都会在线程池上打日志）。**未动**（开源/文档属用户决策，见歧义清单）。
- ★★【歧】执行顺序（Order）区间的文档互相矛盾。方案见第六节 6.1，待拍板。
- AI 审核状态：GLM 额度 429 未派发，静态核验通过（GitHub API 核实 tag 归属、全包 JSON 合法性校验、asmdef 引用链核验），待补审。改动需 Unity 重开让 UPM 重新解析（首次解析 git tag 需联网）。

### 2.2 Core：EFC 与单例 ✅ 已完善（2026-12-04）
- ★★★【B】`QuitGames` 用 `List.Sort` 排序，这个排序不稳定，同优先级单例的销毁顺序不确定；也没有按 `[Dependency]` 依赖关系反向销毁。✅ 已修：`EFC.Public.cs` 新增 `BuildQuitOrder`，按 `[Dependency]` 做 Kahn 拓扑排序——**依赖方先于被依赖方退出**（A 依赖 B 时 A.Quit 先执行，B 仍在）；同层按 Order 升序，并用注册序号做末位比较消除 `List.Sort` 不稳定性；环由注册阶段 ResolvingSet 拦截，此处兜底防止漏退。删去不再引用的 `SingletonOrderComparison` / `CompareSingletonOrder`。
- ★★★【B】`CreateInstance` 用 `Destroy(candidate.gameObject)` 删除重复的候选实例，可能连带删掉同一 GameObject 上的其他组件。✅ 已修：改为 `candidate.enabled = false; Destroy(candidate)`，只销毁重复的单例组件，保留同 GO 上的其他业务组件。
- ★★★【B】场景里预置的单例：如果对象原本是禁用的，会出现 Init 早于 Awake；如果对象 activeSelf 为 true 但父节点未激活，`SetParent` 会在 Init 之前就触发 Awake 和 OnEnable，与新建实例的生命周期顺序不一致。✅ 已修：`RegisterAndInit(instance, needActivate)` 在 SetParent 前，若 `needActivate && activeSelf` 先 `SetActive(false)`，Init 完成后由 CreateInstance 统一恢复激活——Awake/OnEnable 不再早于 Init（"禁用预置对象"路径此前已由 needActivate 延迟激活修复）。
- ★★【B】`Prepare` 遇到同类型已注册时静默返回 true，重复实例不会有任何提示。✅ 已修：`EFC.Registry.cs` 改为 `TryGetValue`，同实例重复注册保持幂等，不同实例被丢弃时发 `D.Warning`。
- ★【B】`GetOrCreate` 重入时抛异常，而其他 API 都返回 default，风格不一致。`_mainThreadId` 如果在非主线程重启框架会记错。`IgnoredCache` 用 `Lazy` 会把构造异常永久缓存。`TryGet` 按接口查询时会遍历整张表并打错误日志。部分处理：`_mainThreadId` 改为首次记录且拒绝非主线程重启；`IgnoredCache` 的 `Lazy` 早已改为裸缓存 + fake-null 重建（前期已修）；重入 fail-fast 与 `MonoSingleton.Instance` 一致且能暴露循环依赖，保留；`TryGet` 仅在命中多个实现时告警（避免依赖字典遍历顺序的随机返回），保留。

### 2.3 Core：EventManager ✅ 已完善（2026-12-04）
- ★★★【B】处理器在锁外按快照执行：同一次 Publish 里被注销的处理器仍被调用。✅ 已修：`EventSubscriptionToken<T>` 暴露 `IsDisposed`，`ExecuteSyncHandlers` 与 Publish/PublishAsync 的异步循环在调用前跳过已注销处理器。
- ★★【B】令牌 Dispose 通过 `EventManager.Instance` 找管理器。✅ 已修：令牌构造接收 owner（管理器引用），Dispose 直接用 `_owner`。
- ★★【歧】`Enqueue` 延迟发送语义不清（不实现 IUpdate，需手动 Flush）。**待拍板**：当前保持手动 Flush，未改。
- ★★【B】`OpenDebug=false` 时处理器异常被吞、字符串拼接。✅ 已修：新增 `HandlerError(tag, e)` 用 `D.Exception(new InvalidOperationException(tag + e.Message, e))` 保留堆栈，不受 OpenDebug 门控。
- ★【B】Quit 后 Subscribe 空引用。✅ 已修：`GetOrCreateSubscriptions` 在 `_subscriptions==null` 时返回 null，两个 Subscribe 判空后将令牌 Invalidate 并返回（不抛异常）。

### 2.4 Core：对象池 ✅ 已完善（2026-12-04）
- ★★★【B】【验】`GetComponent<T>() ?? AddComponent<T>()` 假 null。**核实结论：非缺陷**——`Instantiate` 出的新对象上 GetComponent 找不到组件返回真 null，`??` 正常走 AddComponent；fake-null 只出现在已 Destroy 对象上，此场景不存在。未改。
- ★★【B】池根父节点为 null 时切场景被销毁。✅ 已修：构造时 parent 为空则 `DontDestroyOnLoad(_root)`；`Recycle(PooledObject m)` 已有 `IsInPool` 重复回收守卫（前期已修，核实确认）。
- ★★【歧】`initial <= 0` 静默改 4。✅ 折中：保留回退行为但构造时 `D.Warning` 提示（不在 OpenDebug 门控内，构造期仅一次）。
- ★【B】空闲清理用 timeScale 影响的 elapse。✅ 已修：`Time.time` → `Time.unscaledTime`（IdleEnterTime 两处记录 + PoolManager 调用点的 now）。

### 2.5 Core：流程系统（Procedure）✅ 已完善（2026-12-04，部分待拍板）
- 阻断 #7、#8。✅ 前期已修（CancelAfterSlim / IsStaleInstance）。
- ★★★【B】两次 Switch 并发无互斥。✅ 已修：新增 `SemaphoreSlim _switchLock`，`Switch<T>` 全程 `WaitAsync`/`Release` 串行化；Quit 同步路径不 Dispose 该锁（避免与在途 Switch 竞态）。
- ★★★【B】`StartSubProcedureAndWaitWithResult` 失败固定返回 NotRegistered。✅ 已修：`StartProcedureInternal` 失败时已 `TrySetResult` 真实错误码，改为 `if (started || resultSource.Task.IsCompleted) return await resultSource.Task`，保留 DepthExceeded / ChainRepeated / NotRegistered 真实原因。
- ★★【B】OnEnter 里启动子流程的父流程收不到 ActivateEvent、Quit 不调 OnLeave。**待拍板**：属生命周期契约变更（同步 Quit 无法安全等异步 OnLeave），未改；超时 `UniTask.Delay` 受 timeScale 影响 ✅ 已修（`ignoreTimeScale: true`）。
- ★【O】池容量 4096 过大 ✅ 改 128（受 maxDepth 100 限制，128 足够）；`Debug.LogError` ✅ 改 `D.Exception`；Context 为 null 时 GetParams 空引用 ✅ 加 `Context != null` 守卫。

### 2.6 Core：资源（AssetsManager）✅ 已完善（2026-12-04）
- ★★★【B】缓存键不区分类型。✅ 已修：**全链路加类型维度**——门面 `AssetKey(package, path, Type)`、`MakeKey`/`WrapHandle`/`ReleaseInternal`/`ReleaseUnderlyingAsync` 贯通；`AssetHandle.Dispose` 传 `typeof(T)`；`IAssetsSystem.Release` 加 `Type assetType` 参数；Default 的缓存改 `CacheKey(path, type)`；YooAsset 的 `HandleKey` 加 `_type`。同 path 不同 T 现在是不同条目，引用计数与底层释放一一对应。
- ★★【歧】"并发安全"注释误导。✅ 已修注释：明确 Interlocked 只保证句柄状态幂等/线程安全，释放会在调用线程触发 Unity 卸载接口，须主线程 Dispose。（彻底方案 `SwitchToMainThread` 未做，属行为变更。）
- ★【O】无泄漏追踪。**待拍板**：编辑器终结器告警/统计窗口未做（低成本但属新增诊断设施，建议单独批次）。

### 2.7 UI 系统 ⚠️ 修复已落地、待审核（2026-12-04，提交 58a7c858）
- ★★★【B】Update 倒序遍历视图栈时，如果某个视图的 Update 一次关闭了多个视图，索引会越界。⚠️ 修复已落地：`UiManagerLogic.Update` 在视图 Update 前记录列表长度，长度变化时用 `IndexOf(uiView)` 重定位索引（自身被移除则回退到新栈顶）。
- ★★★【B】重新打开一个不在栈顶的 Page 时，不会把它移到栈顶，也不会调整渲染顺序（整个 Runtime 都没有调用 `SetAsLastSibling`）。⚠️ 修复已落地：`ViewEnable` 增加 `bringToFront` 参数——重新打开时把视图移到类型栈顶并 `SetAsLastSibling`；关闭流程的前驱恢复（`CloseViewCore` / `CloseAndNotifyCore`）传 false，避免前驱置顶遮挡仍在播放的关闭动画（主控静态核验发现并回修的回归）。
- ★★★【B】场景里已有的 EventSystem 被挪进 UiManager（跟着进了 DontDestroyOnLoad）。后续场景自带 EventSystem 时会出现两个；UiManager 销毁时还会把它一起删掉。⚠️ 修复已落地：场景自带时只认不拿、不设 parent；仅场景缺失时自建并挂 UiManager 层级；Update 中若自建实例与 `EventSystem.current` 不同则销毁自建实例，避免双输入模块。
- **审核状态**：修复由主控执行（子代理额度已耗尽）。派独立 AI 审核代理两次均返回 429（额度用尽），直连审核调用同样被限流，**未取得审核通过结论**。按流程不标记「已修复」，待额度恢复后补审或人工复核；需 Unity 编译与编辑器实测（尤其 Page 置顶与切场景 EventSystem 切换）。
- ★★【B】带参数的 `CloseView` 在动画开始前就调用了 `Disable(args)`；如果关闭被"重新打开"中断，关闭钩子已经执行了，视图却还开着。父视图进缓存后，子面板仍在被 Update。整个 UI 根节点都受安全区约束，全屏背景在刘海区会露黑边。
- ★★【B】打开 UI 用的是同步 Load，WebGL 不支持。
- ★★【歧】`AutoDestroy=true` 的实际含义是"关闭后进缓存"，命名与行为相反。
- ★【O】对 Unity 对象用了 `is null` 判空；`CloseAllView` 标了 async 但没有任何异步操作。

### 2.8 UI 组件 ⚠️ 一项已落地待审核、一项核实为非缺陷（2026-12-04）
- ★★★【B】`ImagePro` 运行时用 `Shader.Find` 找圆角和灰度 shader。**核实结论：当前布局下非缺陷**——两个 shader 位于 `Packages/cn.efefef.ui/Resources/Shaders/`，UPM 包内 Resources 目录资产无条件随包构建（Unity 硬规则），`Shader.Find` 在真机可找到全部已进包 shader，不存在剔除后失效。未改。（若未来 shader 移出 Resources 目录，需改为序列化引用或加入 Always Included Shaders。）
- ★★【B】`ImagePro` 每次调用 `SpriteAtlas.GetSprite` 都会生成一个新的 Sprite 克隆，换图时只置空没有 Destroy，会持续累积 Sprite 对象。⚠️ 修复已落地（ImagePro.cs v0.3，暂存待提交）：`ClearCurrentSprite` 新增图集克隆分支——`DestroyAtlasSprite` 销毁克隆并释放句柄，覆盖换图/卸载/OnDestroy 全路径；`SetAtlasSpriteInternal` 加载失败或被新请求覆盖时对新产生的克隆就地 `Destroy`。静态核验通过；AI 审核因 GLM 额度 429 未派发，待补审。
- ★【O】`Slideshow` 和 `ScrollListPro.Motion` 用的是 `Time.deltaTime`，暂停（timeScale=0）时会停住；`ButtonPro` 用的是不受缩放影响的时间。两者行为不一致，需要统一约定。

### 2.9 YooAsset 包 ⚠️ 部分修复待审核（2026-12-04，PatchManager.cs v0.3 暂存）
- 阻断 #1、#3、#10。
- ★★★【B】在 YooAsset 自身缓存之外，又在 `persistentDataPath/yoo_versions` 维护了一份版本文件，清缓存后两边会不一致。**未修（复核否决初版方案）**：Manifest 更新成功后 `pkg.GetPackageVersion()` 恒等于 `RemoteVersion`，再与 `LocalVersion` 比较等价于前一行已有的 `LocalVersion != RemoteVersion`，无法发现“沙盒被清空但版本号相同”的场景；且提前 `SaveLocalVersion("")` 会违反“下载成功后再落盘”的既有约定。该段已删除，真正修复需改为检查沙盒内清单/资源是否实际存在。
- ★★【B】`GetPackage(name)` 遇到未知包名时静默回退到默认包，会从错误的包里加载。⚠️ 已修：仅"从未注册过分包"的单包模式才兜底 `_package`；分包模式下未注册返回 null + Warning，调用方（YooAssetsSystem 五处已核验全部判空）按"包不存在"处理。
- ★★【B】`StartDownloader` 没有文件需要下载时返回 false，而调用方把这种情况当成功，语义不一致。⚠️ 已修：0 文件按成功返回（资源已齐备即成功）；唯一调用方 `StartUpdatePatches` 外层本就先判 0 文件直接 return true，无行为回归。
- ★★【B】退出时如果正好在切换资源系统，延迟的销毁可能发生在 `YooAssets.Destroy` 之后。**核实：现有 Order 设计已规避**——PatchManager(99650) 晚于 AssetsManager(99600)，EFC 按 Order 升序 Quit，`YooAssets.Destroy` 时句柄已全部释放（类头注释已写明该链路）。未改。
- ★【B】`Destroy` 调用两次会空引用。**核实：非缺陷**——`YooAssets.Destroy` 内部 `_isInitialize` 幂等守卫（2.3.19 源码核实），且 ISingleton.Quit 仅 EFC 调用一次。
- ★【B】分包模式和单包模式的 `appendTimeTicks` 参数不一致。⚠️ 已修：单包模式 `RequestPackageVersionAsync` 统一为 `appendTimeTicks: true`，与分包一致，绕过 CDN 版本文件缓存避免陈旧版本号。
- AI 审核状态：GLM 额度 429 未派发，主控静态核验通过（YooAsset 2.3.19 源码级核实三处 API），待补审。需真机验证"清 YooAsset 缓存 → 启动 → 应触发重更新"场景。

### 2.10 Launcher ⚠️ 两项已修复待审核（2026-12-04，Launcher.cs v0.6 暂存）
- ★★★【B】【验】重试时会再次执行 `LoadMetadataForAOTAssembly`，同一份元数据第二次加载可能返回非 OK 的错误码。如果失败发生在元数据加载之后，之后每次重试都会失败。⚠️ 已修：新增 `_aotMetadataLoadedNames` 集合记录已成功补充的程序集（TextAsset.name），`TryLoadAotMetadata` 跳过已加载项——重试只补缺失部分，不再重复 Load。真机验证仍需做（HybridCLR 二次加载错误码行为）。
- ★★【歧】`package.json` 的描述写"纯 AOT、禁止引用 cn.efefef.*"，但实际引用了 EF.Core（Editor 校验器里也把 EF.Core 列为白名单）。描述需要改成与实现一致。方案见 6.5，待拍板（纯文案）。
- ★★【O】SHA-256 清单和 DLL 从同一个 CDN 下发，只能校验完整性，不能证明来源真实，文档里需要说明。方案见 6.9（纯文档）。
- ★【B】视图在 `OnError` 回调里同步调用重试时 `_running` 仍为 true，重试会被静默忽略。⚠️ 已修：`Fail` 下发给 view 的委托由 `Retry` 换成 `SafeRetry`——被 `_running` 拦下时记入 `_autoRetryRequested`（复用自动重试通道），管线 finally 复位后统一排程；管线已收口后调用则直接 Retry。主地址和备用地址的回退逻辑与 EF.YooAsset 的 `RemoteServices` 不一致。**未动**（涉及 Launcher 与 YooAsset 双侧 URL 策略统一，属行为变更，建议与 6.6 一并拍板）。
- AI 审核状态：GLM 额度 429 未派发，静态核验通过，待补审。

### 2.11 Net
- ★★★【歧】每个 opcode 只能有一个处理器，`RegisterHandler` 会静默覆盖旧的。多个模块监听同一条消息时会互相顶掉。要么改成多播，要么在文档里写明并在覆盖时告警。
- ★★【B】不带 Token 时，UDP 的"连接"一建立就立即报告 Connected（`NetConnection.TryConnect` 里直接调用 `OnConnected()`），服务器没开也会收到 NetConnectedEvent，要等心跳超时才会发现。
- ★★【B】`NetworkManager.Update` 里单条连接的 `Update()` 没有 try/catch，一条连接抛异常，本帧其余连接都不会被处理。类型化处理器遇到空载荷（`PayloadLength <= 0`）的合法消息会直接丢弃。超时后才到达的 RPC 响应会被当成服务器推送，交给同 opcode 的处理器。
- ★★【O】`UdpSocket.TryReceive` 用的 `UdpClient.Receive` 每个包都分配一个新数组，再加上 `TryDecodePacket` 里的一次拷贝，每个包两次 GC 分配。Token 走明文 UDP，KCP 也不加密，需要在文档里说明安全边界。
- ★【B】`CloseSession` 和 `CloseAll` 对从未连上的连接也会发布 Disconnected 事件。

### 2.12 HTTP
- 阻断 #11。✅ 已修复（2026-12-04），见上文完成说明。
- ★★★【B】`DownloadFileAsync` 用 `DownloadHandlerFile` 直接写到目标路径，失败或取消后会留下半截文件，下次可能被当成完整文件使用。✅ 已修复（2026-12-04）：下载先写 `<SavePath>.efdownload` 临时文件，成功后 `File.Move` 改名到目标路径（旧文件先删除再迁移）；失败（UnityWebRequestException）与取消（OperationCanceledException）路径均删除临时文件后返回/透传，目标路径不再出现半截文件。
- ★★【B】请求失败时，UniTask 抛出的异常被转成 `HttpResponse`，服务端返回的错误体丢了；`ThrowIfFailed` 抛出的 `HttpRequestException` 也不带状态码，业务层无法区分 401 和 500。✅ 已修复（2026-12-04）：`UnityWebRequestException` 捕获时保留 `ResponseCode` 并把 `e.Text` 写入 `HttpResponse.Text`；`ThrowIfFailed` 改抛新增的 `HttpResponseException`（携带 `StatusCode` 与 `ResponseText`）。**注意：原先 catch `HttpRequestException` 的业务代码需改为 catch `HttpResponseException`（破坏性变更，待复核）。**
- ★【O】`_context` 为空时会跳过超时设置，超时变成无限。✅ 已修复（2026-12-04）：`ApplyDefaults` 把超时设置提前到 `_context` 判空之前，兜底取包内常量 `HttpDefaults.TimeoutSeconds`，上下文缺失时请求不再无限等待。

### 2.13 Archive（整体质量最好）
- ★★★【歧】配置项 `warnOnUnknownFields` 名字写的是"警告"，开启后实际是抛异常；Tooltip 写"新增字段会导致 Load 失败"，实际是存档里有、类里已删除的字段才会失败。再加上 `LoadOrCreate` 遇到 JSON 错误会拒绝重建，一旦开启，删字段就会导致老存档无法读取。
- ★★【B】`DeleteSlotAsync` 不持有写锁，正在进行的保存会通过 `EnsureSlotDirectory` 把被删除的目录重新建出来。`providerTypeName` 反射创建失败时（找不到类型，或构造函数被 IL2CPP 裁剪）会静默回退到 `FileArchiveProvider`，没有任何提示。
- ★★【O】每次保存都要：完整解密并校验一遍旧档，读取 meta，扫描整个槽位目录算大小，再写两次强制落盘的文件，存档频繁时 IO 压力大。缓存淘汰时的同步刷盘在主线程上执行，可能卡帧。
- ★★【O】WebGL 上 `RunOnThreadPool` 和 `SemaphoreSlim.Wait` 的行为需要验证【验】。加密密钥完全由配置里的盐派生，而盐随包发布，本质上是混淆，文档需要说明。
- ★【B】Quit 时抛出的 IOException 会被 EFC 捕获，实际效果只是一条日志，与"显式上报"的注释不符。

### 2.14 Preference ✅ 已修复（2026-12-04）
- ★★★【B】只在 Quit 或显式 Flush 时落盘，没有实现 `IAppPause`。移动端切到后台后被系统杀掉不会触发 Quit，使用 `JsonFileStorage` 时数据会丢。文件头写的"生命周期自动落盘"与实际行为不符。✅ 已修：实现框架实际接口 `IOnAppPause`（非 IAppPause，位于 core Interface 目录），`OnAppPause(true)` 时 `Flush()` 落盘；EFC 注册链路自动派发（AddToPhases → PauseListeners → DispatchPause，已亲自核验 EFC.cs:450/212 与 Registry.cs:96）；文件头/类/AutoFlush 注释同步更新为「Quit / 退后台 / 显式 Flush」。
- ★【B】Quit 之后再调用 Get、Set 会空引用（`_types` 已被置为 null）。✅ 已修：Get/Set 增加 `_types == null` 守卫——Get 返回回退值、Set 忽略写入，双语 Warning（参照 EventManager Quit 后防御风格）；判据用 `_types` 而非 `_storage`，与 `SetStorage(null)` 合法禁用态不冲突。
- 审核方式说明：修复由 glm-5.3 子代理执行；独立 AI 交叉审核因 GLM 套餐额度耗尽（429）未能派发，改由主控逐链路静态核验（接口存在性/自动派发注册条件/Flush 空安全/守卫语义/命名冲突均确认）。**待 Unity 编译与真机切后台实测。**

### 2.15 Audio ✅ 已完善（2026-12-04）
- 阻断 #12。✅ 前期已修且用户已拍板 API 形态。
- ★★★【B】URL 音频每次播放重新下载、AudioClip 从不 Destroy。✅ 已修：`DefaultAudioClipLoader` 新增 `_urlClips` 缓存，命中直接返回；Dispose / Unload 时 `Object.Destroy(clip)` 释放原生内存。
- ★★【B】loader 对每路径永久持有句柄、无释放 API。✅ 已修：`IAudioClipLoader` 新增 `Unload(string keyOrUrl)`（资源键按 AudioPath 前缀归一后查句柄字典），`DefaultAudioClipLoader` 实现单项释放 + URL clip 释放。
- ★★【B】`PlayLoopEffect` 交出池化 Source、Tick 无 fake-null 防御。部分处理：Tick 已加 `effect.Source == null` 分支（清理完成源/字典条目，避免属性访问报错）；交出池化 Source 的契约风险以接口注释警示（只在循环播放期间传给 StopLoopEffect，不得长期持有）——改返回句柄属破坏性变更，待拍板。

### 2.16 Localization
- ★★★【B】【验】I18NManager 在 Init 时只加载一次语言表。如果那时资源系统还是 Default，它会去 Resources 根目录找 `l10n_tbtext_en`，而编辑器的约定是 `Resources/L10n/`；之后切到 YooAsset 也不会重新加载。结果是多语言静默不生效。
- ★★【B】只声明了对 EventManager 的依赖（`[Dependency(EventManager)]`），实际还依赖 PreferenceManager 和 AssetsManager。首次启动不会跟随系统语言，固定用英文。
- ★★【O】每个 `LocalizedText` 都常驻一个 Update（只用于重试订阅），界面上文本多时有不必要的开销。
- ★【歧】`SetFormatArgs` 会先把参数转成字符串，`{0:N2}` 这类格式说明符因此失效。

### 2.17 RedDot
- ★★【B】节点被注销后又以同一个 key 重新注册，已绑定的 `RedDotView` 仍然持有旧节点，不会自动重新绑定。`ImageRenderer` 的 await 之后没有检查 Image 组件是否已被销毁。
- ★★【O】默认的精灵加载只走 Resources，没有走 AssetsManager，与框架的资源体系不一致。
- ★【O】`RedDotSystem` 没有标 `[Manager]`，它的 LateUpdate 执行顺序不受控制。

### 2.18 GameMaster
- ★★【B】开发构建下它是继承 MonoSingleton 的类，Release 构建下是静态类，两者的 API 不一致。业务代码只要写了 `GameMasterManager.Instance`，开发构建能编译，Release 构建就会编译失败。

### 2.19 Editor / Packages / ExampleGame
- ★★【O】`ServerToolkit` 把 GitHub/Gitee 的 Token 明文存在 EditorPrefs（Windows 注册表）里，需要在文档里提示。
- ★★【B】ExampleGame 里 `EF.QuitGame` 先 fire-and-forget 地执行资源清理，再调用 `QuitGames`，两者会产生竞态；`HotfixTest` 用 `DontDestroyOnLoad(Camera.main)` 掩盖了阻断 #5 的问题。

---

## 复审记录（2026-12-04 11:40，改后交叉验证）

五个模块（2.3/2.4/2.5/2.6/2.15）修复落地后，派 3 个独立 AI 复审改后代码（R1 资源键 / R2 事件与流程 / R3 对象池与音频）。已回收的结论与处置：

- **R1（2.6）**：放行，无 P0/P1/P2。键在门面与两个实现间严格对称、引用计数不错位、Y3 双句柄与代际隔离未破坏、无编译风险。发现 1 项 P3 边缘场景：`Load<UnityEngine.Object>(path)` 与 `Load<Texture2D>(path)` 解析到同一对象实例时，Default 按类型分条目后先归零者可能提前 `UnloadAsset` 使另一句柄失效——当前工程无基类 T 加载用法，记录为后续加固项，未改。
- **R3（2.4/2.15）**：有条件放行。发现并已修 3 项：① URL 并发加载重复 new AudioClip（持续泄漏）——`_urlClips` 改存 `UniTask<AudioClip>` 含在飞任务去重，命中 await 同一任务；② PoolManager tick 累积用 `elapse`（timeScale=0 不触发清理）——改 `realElapse`，与 IdleEnterTime 的 unscaledTime 基准一致；③ `UniTask<T>.Result` 不存在（我引入的编译风险）——Dispose/Unload 改用 `task.GetAwaiter().GetResult()`（仅 Succeeded 时取）。
- **R2（2.3/2.5）**：**发现 1 个确凿 P0 回归并已修**——我此前把 `StartSubProcedureAndWaitWithResult` 改成 `if (started || IsCompleted) return await resultSource.Task`，当子流程前置校验失败（`started=false` 但 resultSource 已写入错误码）时会跳过父流程的 `Suspended→Active` 恢复，导致父流程永久冻结。修法：把父流程恢复移到返回判断之前，仅 `!started` 时恢复（started=true 由子流程退出路径恢复）。另修 1 项 P1：`HandlerError` 用 `D.Exception` 未兜底，若被配置为抛异常会中断后续处理器派发——加 try/catch 吞掉日志异常（对齐 EFC.LogException）。其余待 R2 完整结论：Switch 锁重入自锁（OnEnter 内调 Switch 会死锁，需文档约束或改队列模型）、WaitAsync 无取消令牌（退出时的在途 Switch）——均属设计层取舍；`!pushed` 分支经复查当前代码已返回 false（不 await resultSource），无挂起问题。

上述修复均为静态复核 + 3 AI 交叉验证，**仍需 Unity 编译与实测**（尤其 Procedure 子流程失败路径、Audio URL 并发）。

## 三、需要你拍板的歧义项（汇总）

1. 是否统一 Order 区间：框架、外部包、业务各用哪一段。
2. `AutoDestroy` 和 `warnOnUnknownFields` 是直接改名，还是先标 Obsolete 过渡。
3. 事件的 `Enqueue` 由框架每帧自动 Flush，还是保持手动。
4. Net 的处理器改成多播，还是保持单播加覆盖告警。
5. HTTP 默认的重试策略（我建议默认不重试 POST）。
6. 音效 API 拆成"立即返回句柄"和"等待播放结束"两个方法（这是破坏性变更）。
7. Launcher 的 AOT 边界：在描述里正式写明"只允许引用 EF.Core"。
8. UI 包是否解除对 URP 的硬依赖（例如通过条件编译）。

## 四、需要实际验证的项

请在编辑器或真机上验证以下几项，我再据此调整星级：阻断 #1、#2、#3、#4（需要 IL2CPP 加热更的真机包），对象池的 `GetComponent ??` 写法，HybridCLR 重复加载元数据返回的错误码，GUID `e34a5702…` 实际对应哪个程序集，I18N 在 Default 模式下的表路径，Archive 在 WebGL 上的表现。

## 五、建议的推进节奏

- **0.2（修阻断）**：完成阻断 #1–#12，以及 HTTP 下载半截文件、Preference 切后台落盘、URL 音频泄漏、I18N 重新加载这几项 ★★★。
- **0.5（统一规范）**：把版本号、包元数据、Order 区间、命名歧义、日志通道统一起来，依赖全部锁版本。
- **0.9（RC）**：补齐真机热更回归用例（Android、iOS 和 WebGL 各一套）、资源泄漏统计和文档。
- **1.0**：冻结公开 API，标出 Obsolete 项，发布迁移说明。

你看完后告诉我哪些采纳、哪些不改，以及先从哪个模块开始。现在是 Ask 模式，我不能改代码；需要我修改时，请切换到 Agent 模式。

---

## 六、歧义项处置方案落稿（2026-12-04 第二轮，待拍板，未动代码）

> 前提：以下均为方案稿，未做任何代码改动。第 5、6 条（HTTP POST 重试、音效 API 拆分）已按用户拍板完成修复，从待决清单划掉。

**6.1 Order 区间统一（对应 2.1 歧义项）**
现状实测（grep 全部 [Manager(Order=…)]）：负值区 GameMaster=-1000；88000 Net、89100 Http、89700 Audio；99100 Archive、99400 UI、99500 Tool、99600 Assets、99650 YooAsset、99700 I18N、99750 Procedure、99800 Event、99850 Preference、99900 Pool。与三处文档注释互相矛盾。
- 方案 A（推荐）：三段式——`<0` 开发期专用工具（GameMaster 等，Release 不参与）；`10000~89999` 外部包/业务区间（Net/Http/Audio 三个 EF 外围包视为"外圈包"留在此段，注释写明）；`≥90000` EF 框架核心保留段（现状 99100~99900 不动）。改动量：仅统一三处注释 + 新增一份区间表文档，无代码迁移。
- 方案 B：把 Http/Audio 迁入 90000+ 段以"包归属"划分。代价：改特性值有执行顺序回归风险，收益仅是分区语义更纯。不推荐。

**6.2 AutoDestroy 命名与行为相反（对应 2.7 歧义项）**
实际含义是"关闭后进缓存复用"，名字却暗示销毁。
- 方案 A（推荐）：新增 `CacheOnClose`（真语义），旧 `AutoDestroy` 标 `[Obsolete("语义反转，请改用 CacheOnClose")]` 委托到新属性，1.0 冻结时删除旧名。零破坏、有编译期提示。
- 方案 B：直接改名。0.x 阶段破坏面可控，但所有调用点要同步改，违背"增量演进"。
- 方案 C：保持现状仅文档说明。风险持续存在，不推荐。

**6.3 EventManager.Enqueue 自动 Flush（对应 2.3 歧义项）**
- 方案 A（推荐）：保持手动 Flush，接口注释写明"不实现 IUpdate，须宿主在主循环调用 Flush；否则队列滞留"。语义最小惊讶，零每帧成本。
- 方案 B：框架每帧自动 Flush（EFC 主循环挂接）。所有 Enqueue 用户强制承担每帧成本，且引入隐藏帧行为。
- 方案 C（折中）：懒挂接——首次 Enqueue 后若无 Flush 记录，注册一次性"下一帧 Flush"。实现复杂度略高，若要自动语义推荐此版。

**6.4 Net 处理器单播覆盖（对应 2.11 歧义项）**
- 方案 A（推荐，最小改动）：保持单播，`RegisterHandler` 覆盖已有处理器时 `D.Warning` 指出被顶掉的旧处理器。先观察是否真有多播需求再定 1.0 形态。
- 方案 B：改 `Dictionary<opcode, List<handler>>` 多播 + 顺序派发。破坏 Register/Unregister 现有语义与返回值约定，需同步改派发遍历与注销逻辑，改动面大。
- 注意：无论选哪个，2.11 的 ★★【B】三项（UDP 假 Connected / Update 无 try/catch / 空载荷丢弃）是独立缺陷，不在歧义范围，待额度恢复后按代码项修复。

**6.5 Launcher package.json 描述与 AOT 边界（对应 2.10 歧义项）**
- 方案：description 改为与实现一致：「AOT 阶段专用启动器；仅允许引用 EF.Core 与 UnityEngine 程序集（Editor 校验器白名单已含 EF.Core）」，同步修 `LauncherBoundaryValidator` 提示文案。纯元数据/文案改动，无行为变更。

**6.6 UI 包解除 URP 硬依赖（对应 2.1/三.8）**
- 方案 A（短期，先解安装门槛）：`cn.efefef.ui/package.json` 的 `unity` 最低版本改为 `2022.3`（与 URP 14.0.9 要求对齐），消除"声明 2021.3 却要求 URP 14"的矛盾——该项同时是 2.1 的 ★★★ 修复项，待额度恢复执行。
- 方案 B（长期，结构化）：拆出 `cn.efefef.ui.urp` 子包承载 URP 专属逻辑（UI 相机 Overlay 挂栈等），ui 本体回归纯 UGUI。1.0 前完成可保持公开 API 冻结后的稳定。
- 方案 C：asmdef versionDefines + 条件编译（`#if URP_14_0`）。编译复杂度高、双路径测试成本大，不推荐。

**6.7 warnOnUnknownFields 名实不符（对应 2.13 歧义项）**
名字是"警告"实际抛异常；Tooltip 又与实际触发条件相反。
- 方案 A（推荐）：行为向名字对齐——开启后仅 `D.Warning`（列出未知字段名），不抛异常；`LoadOrCreate` 遇 JSON 解析错误一律容错回退新建存档（存档打不开不应阻断启动），严格抛异常语义只留给显式 `Load`。同时修 Tooltip 措辞。
- 方案 B：改名 `ThrowOnUnknownFields` 保留抛异常行为。适合把"字段演进必须显式迁移"作为强约定的项目。
- 两案共同前置：删字段导致老存档拒读的问题，推荐由 `LoadOrCreate` 容错兜底，不依赖此项拍板结果。

**6.8 SetFormatArgs 格式说明符失效（对应 2.16 歧义项）**
根因：参数先 `ToString()` 再拼接，`{0:N2}` 说明符失去类型信息。
- 方案 A（推荐）：保留 `object[]` 重载（参数不预转字符串，`string.Format` 时保持原始类型），仅文档注明限制；顺带补一个 `SetFormatArgs(params string[])` 现状重载的注释。
- 方案 B：强制调用方自行格式化后传 string。零改动，但把负担推给用户。

**6.9 SHA-256 校验边界说明（对应 2.10 ★★【O】，纯文档）**
- 方案：在 Launcher/下载链路文档写明：清单与 DLL 同源 CDN 下发，SHA-256 仅证完整性（防传输损坏/镜像篡改无关的意外损坏），不证来源真实（防投包需 HTTPS + 签名或固定指纹）。一句话进文档即可。

---

## 七、第二轮执行记录（2026-12-04）

**额度状态**：GLM 套餐子代理额度于本轮中途耗尽（派发审核代理返回 429，需购买加量包；套餐 usage 接口探测 404 不可精确查询）。按既定规则停止开启新修复项，转入注释优化模式。

**本轮完成**：
1. **2.14 Preference 两项修复**（提交 f676d324）：★★★【B】实现 `IOnAppPause`（框架实际接口名，非报告笔误的 IAppPause）——`OnAppPause(true)` 即 `Flush()`，EFC 注册链路（AddToPhases→PauseListeners→DispatchPause）已逐行核验成立；★【B】Quit 后 Get/Set 空引用——`_types == null` 守卫，Get 返回回退值 / Set 忽略并双语告警。审核方式：修复由 glm-5.3 子代理执行，独立 AI 交叉审核因额度耗尽未派发，改由主控静态核验（接口存在性/自动派发注册条件/Flush 空安全/守卫语义/命名冲突），**待 Unity 编译与真机切后台实测**。
2. **注释优化模式落地**（提交 d70a7110，规则 a/b）：PreferenceManager.OnAppPause 实现注释收敛为中文单行；JsonFileStorage / PlayerPrefStorage / XorPreferenceCrypto 三个接口实现类的全部 `IKeyValueStorage` / `IPreferenceCrypto` 实现方法删除自身双语 XML 注释、仅在与接口约定有行为差异处保留中文单行说明（接口定义文件注释完整，未动）。
3. **【歧】项方案落稿**：第六节 6.1~6.9，均未动代码。
4. **2.7 UI 三项 ★★★ 修复落地**（提交 58a7c858，⚠️ 待审核）：Update 倒序索引收缩重定位；ViewEnable 新增 bringToFront 参数（前驱恢复路径传 false 避免遮挡关闭动画）；EventSystem 场景自带只认不拿、场景缺失才自建、双实例时销毁自建。详见 2.7 节。审核代理两次 429、直连审核同样限流，未取得通过结论；另有一批接口实现注释优化（CircularScrollItem / FileArchiveProvider / UdpSocket / RemoteServices）并入同一提交。
5. **2.8 ImagePro 处理**（2026-12-04 18:35，暂存待提交）：★★★ Shader.Find 核实为非缺陷（shader 在包内 Resources 目录，无条件进包）；★★ SpriteAtlas 克隆泄漏修复落地（ClearCurrentSprite 增图集克隆销毁分支 + 覆盖路径就地销毁）。详见 2.8 节。AI 审核 429 未派发，静态核验通过，待补审。
6. **2.9 YooAsset 处理**（2026-12-04 18:50，PatchManager.cs v0.3 暂存）：★★★ yoo_versions 双版本源——**复核否决，未修复**（Manifest 更新后 `GetPackageVersion` 恒等于 `RemoteVersion`，比较无效；提前清空本地版本还会破坏下载失败恢复，已删除该段）；★★ GetPackage 静默回退——分包模式未注册返回 null+Warning；★★ StartDownloader 0 文件语义——改按成功返回；★ appendTimeTicks 统一 true；★★ 延迟销毁竞态与 ★ Destroy 二次调用核实为非缺陷（Order 设计已规避 / YooAssets.Destroy 幂等）。详见 2.9 节。AI 审核 429 未派发，静态核验通过（YooAsset 2.3.19 源码级核实），待补审。
7. **2.1 工程/包元数据处理**（2026-12-04 19:05，暂存）：★★★ git 依赖锁 tag（hybridclr#v8.6.0 经 API 核实与现 hash 同源、luban#v1.1.1）；★★★ UI 包 unity=2022.3 对齐 URP 14 要求（删失实 unityRelease）；★★★ core：删 EF.Core.asmdef 的 YooAsset GUID 引用与 luban 依赖，hybridclr 保留（core Editor 实际引用 HybridCLR.Editor）；★★ 14 包版本统一 0.1.0 / unity 2022.3 / 删失实 unityRelease / 7 包 gitee→github 链接统一。详见 2.1 节。AI 审核 429 未派发，静态核验通过，待补审。
8. **2.10 Launcher 处理**（2026-12-04 19:15，Launcher.cs v0.6 暂存）：★★★ AOT 元数据重复加载——`_aotMetadataLoadedNames` 记录已补充程序集、重试跳过；★ OnError 同步重试被拦——`Fail` 下发 `SafeRetry`（被拦时入 `_autoRetryRequested` 队列，收口后自动执行）。主/备地址回退与 RemoteServices 不一致未动（行为变更待拍板）。详见 2.10 节。AI 审核 429 未派发，静态核验通过，待补审。

**剩余待办（额度恢复后按序执行）**：
- ★★★【B】代码项：2.7 三项已落地待审核（见上）；2.8 ImagePro Shader.Find；2.9 yoo_versions 双版本源（需缓存完整性校验）；2.1 工程/包元数据 3 项（git 依赖锁 tag、UI 包 unity 版本对齐、core 多余依赖与 asmdef 未声明引用）；2.10 Launcher AOT 元数据重复加载；2.16 I18N 语言表单次加载 + 系统语言跟随。
- ★★【B】代码项：2.7 两项（CloseView 时序等 3 合 1、同步 Load WebGL）；2.8 SpriteAtlas 克隆泄漏；2.9 GetPackage 静默回退等 3 合 1；2.11 Net 4 项；2.13 Archive 2 项；2.16 依赖声明；2.17 RedDot 2 项；2.18 GameMaster API 一致性；2.19 ExampleGame QuitGame 竞态。
- ★【B】/★【O】项：各模块零星项（2.9 Destroy 二次调用、2.10 OnError 同步重试、2.16 LocalizedText Update 常驻等）。
- 【歧】项：全部待用户拍板（见第六节，含推荐方案）。
- 注释优化模式可继续扩大范围：报告 ★ 级注释类问题尚未处理（额度持续受限时的备选工作面）。
​​​
Shift + Enter 换行
