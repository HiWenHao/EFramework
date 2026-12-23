---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.YooAsset 热更资源时使用，覆盖 PatchManager 版本检查与分包下载、YooAssetsSystem 加载与句柄释放、版本持久化、地址解析与 PlayMode 语义。输入是 Packages/cn.efefef.yooasset 下的 C# 代码或热更需求，输出符合句柄与校验约定的代码与修复方案。不用于 YooAsset 原生 API 直连或非 EF 资源系统任务。"
applyTo: "Packages/cn.efefef.yooasset/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-yooasset/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.YooAsset 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确检查版本、下载分包、加载资源、释放句柄，不踩未 Checked / 句柄泄漏 / 版本落盘时机的坑。

权威文档：`Packages/cn.efefef.yooasset/README.md`。依赖 core + yooasset + unitask。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.yooasset`，Runtime（5 个 .cs）+ 空 Editor 目录（无 MenuItem）
- 程序集 `EF.YooAsset`（`Runtime/EF.YooAsset.asmdef`）
- 命名空间 `EasyFramework.Managers.Assets`（与 core 的 `AssetsManager` 同命名空间）
- 依赖：`cn.efefef.core: 1.0.0`、`com.tuyoogame.yooasset: 2.3.19`、`com.cysharp.unitask: 2.5.10`
- 两个入口：`PatchManager`（`[Manager(Order = 99650)]`）管版本/分包/下载/版本持久化；`YooAssetsSystem`（`IAssetsSystem`，无 Manager 特性）管运行时加载/句柄缓存/释放
- 注意：README 提到 `YooAssetPackageInitializer`，**源码中未找到**；README 的 `GetPackage(name)` 实际有 `bool warn = true` 第二参数
- **EF.Launcher 管 AOT 元数据，本包只管资源包**（见 README）

## 2. 心智模型

1. `PatchManager.Order = 99650` 的语义：晚于 `AssetsManager`（99600）、早于 `I18NManager`（99700）。EFC 退出顺序由 `BuildQuitOrder` 的 Kahn 拓扑决定（**依赖方先于被依赖方退出**），**同一层内才按 Order 升序**——保证先 `AssetsManager.Quit → YooAssetsSystem.Destroy → ReleaseAll` 再 `YooAssets.Destroy`（`PatchManager.cs`、`core/Runtime/Managers/EFC/EFC.Public.cs`）。不要理解成"全局按 Order 升序 Quit"——`PatchManager.cs` 的源码注释仍写着旧说法，已过时，以 `EFC.Public.cs` 的实现为准。
2. 分包注册 `RegisterSubPackages(List<SubPackageConfig>)` 必须在 `Init` 之后——`Init` 无条件 `new` 字典会覆盖之前注册（`PatchManager.cs`，`new` 在；只是注释块）。
3. 版本持久化路径 `{persistentDataPath}/yoo_versions/{packageName}_version.txt`，**只在下载成功后写**。
4. `CompletedTagSets` / `CompletedTagVersion` **仅内存**（`SubPackageInfo.cs`），重启后首次按需下载仍会发一次 `RequestPackageVersionAsync(appendTimeTicks: true)`。
5. 引用计数由门面 `AssetsManager` 维护，本层只「一键一句柄」（`YooAssetsSystem.cs`）。

## 3. 硬性规则（不可违反）

- **必须先注册实现，再切换类型**：`AssetsManager.Init` 只自动注册 `DefaultAssetsSystem`（`AssetsManager.cs`），**框架不会自动注册 `YooAssetsSystem`**（全仓库唯一注册点是示例 `Assets/ExampleGame/ScriptsHotfix/HotfixTest.cs`）。因此用本包前必须 `await AssetsManager.Instance.Register<YooAssetsSystem>()`（`AssetsManager.cs`，`switchTo = true` 时内部已调用 `ConfirmAssetsManagerType`，无需再单独调）。
- **只调 `ConfirmAssetsManagerType(AssetsSystemType.YooAsset)` 而不先 `Register` 必然失败**：`Factories` 里没有该类型时直接 `Error("The YooAsset factory has not been registered. Please first call Register<T>() for registration.")` 并返回 **false**（`AssetsManager.cs`），之后 `Load` 会返回 null + `Error("Call ConfirmAssetsManagerType() before any asset operations.")`（`AssetsManager.cs`）。
- `AssetHandle<T>` **必须 `Dispose()` 且须主线程**；`IsValid` 检查后使用（`AssetHandle.cs`）。
- `RegisterSubPackages(null/空)` → `_registeredConfigs = null` + Error「子包配置列表为空，RegisterSubPackages 需要至少一个配置」；null 项/非法名跳过并 Error；重名告警后覆盖。
- `GetPackage(packageName, warn = true)`：命中注册包返回；否则仅 `_subPackages == null || Count == 0` 时回落单包 `_package`，再否则告警返回 **null**——**不静默回退错误包**。
- `CheckAllPackagesForUpdate` 未注册 → Error「未注册任何子包，请先调用 RegisterSubPackages()」+ false；任一包 `!info.Checked` 即 return false。它只查版本 + Manifest + 缺文件数，**不下发**。
- 检查失败（初始化/版本/空远端版本/Manifest/缺失检测）一律置 `info.Checked = false; info.NeedUpdate = true`——失败但保守。
- 地址解析：`cfg.RemoteMainUrl` 优先，否则 `EFC.Projects.ResourcesArea.InnerUrl`；备用同理取 `StandbyUrl`；仅 EditorSimulate/Offline 之外两地址皆空报明确 Error。
- `DownloadEssentialPackages` 顺序下载 `IsEssential = true` 的包且**不读取 `DownloadTags`**（恒全量）；`SubPackageConfig.DownloadTags` 是预留未生效字段。标签过滤用 `CreateDownloader(tags, ...)` 或 `DownloadPackageOnDemand(name, tags)`。
- `DownloadPackageOnDemand` 空 tags 数组归一为 null；部分 tag 命中 `CompletedTagSets` 会重跑 `TryCountMissingFiles`，仅 `detected && missingCount == 0` 才捷径返回 true；**部分成功只加 tagKey 不提交整包版本，全量成功才提交**。
- `CreateDownloader` 在 `_package == null` 时 Error「CreateDownloader: 请先调用 CheckForUpdatePatches(mode, packageName)」并返回 null；其余异常记 Error 后返回 null，但 **`OperationCanceledException` 原样重抛**。**分包路径不设 `_package`**，此 API 主要服务单包模式。
- `StartDownloader(null)` → Error + false；零文件 → true；否则检查 `Status == Succeed`。
- `StartUpdatePatches` 未 Checked 用 `CurrentPlayMode, PackageName ?? DefaultPackageName` 重查；**零文件且 `_packageVersion` 非空时落盘版本**。
- `CheckForUpdatePatches` 初始化/版本/Manifest 失败 → `IsChecked = false` + false；成功 → `IsChecked = true` + `_isNeedUpdate`；**`UpdatePackageManifestAsync` 不落盘版本**。
- `LoadLocalVersion` 包名非法/读失败 → Error/Warning + `""`；`SaveLocalVersion` 空版本 Error + return，写失败仅 Warning；`ClearLocalVersion` 删除失败仅 Warning 且是 **void 签名**——清后下次强制全下。
- **缓存命中的 `LoadAsyncInternal` 只检查 `handle.IsValid`，不检查 token**；token 只用于未命中时的 `await newHandle.ToUniTask(cancellationToken: token)`。并发同 key 由 await 后复用已有句柄。
- `Cleanup*` 三个方法均走 `UnloadUnusedAssetsAsync().ToUniTask()`，**完全绕过** `AutoUnloadBundleWhenUnused`（默认 false）（`YooAssetsSystem.cs`）。
- `PatchManager.OpenDebug = true` 但**不读该开关**，日志无条件输出；`YooAssetsSystem.OpenDebug` 默认 false 且门控 `Log`。

## 4. 标准流程

```csharp
using System.Collections.Generic;                    // List<SubPackageConfig>
using EasyFramework.Managers.Assets;
using Cysharp.Threading.Tasks;
using UnityEngine;                                    // GameObject / Instantiate
using YooAsset;                                       // EPlayMode

// 1. 先注册 YooAssetsSystem 实现（框架只自动注册 DefaultAssetsSystem，不会自动注册本实现）
//    switchTo 默认 true，注册成功后内部已完成类型切换，无需再调 ConfirmAssetsManagerType
bool ok = await AssetsManager.Instance.Register<YooAssetsSystem>();
if (!ok) return; // 注册或切换失败，后续加载只会返回 null

// 2. 注册分包（必须在 PatchManager.Init 之后）
PatchManager.Instance.RegisterSubPackages(new List<SubPackageConfig> {
    new SubPackageConfig { PackageName = "DefaultPackage", IsEssential = true }
});

// 3. 检查更新（只查不下发）
bool need = await PatchManager.Instance.CheckAllPackagesForUpdate(EPlayMode.HostPlayMode);

// 4. 下载必要包（版本只在成功后落盘）
await PatchManager.Instance.DownloadEssentialPackages(onProgress: data => { }, onFinish: data => { }); // 回调为单参 DownloadUpdateData / DownloaderFinishData

// 5. 加载资源（句柄必须 Dispose）
AssetHandle<GameObject> handle = await AssetsManager.Instance.LoadAsync<GameObject>("prefab_path");
if (handle != null && handle.IsValid) { Instantiate(handle.Asset); }
handle?.Dispose();
```

## 5. 易错细节（命名与作用域）

- `PatchManager.IsChecked` / `IsNeedUpdate` 是单包态；`SubPackageInfo.Checked` / `NeedUpdate` 是分包态（`SubPackageInfo.cs`）。
- `PatchManager.PackageName`（单包态）vs `SubPackageConfig.PackageName`（配置态）。
- `GetPackage` vs `GetSubPackage`（vs）。
- `VersionDir` 属性 vs `VersionDirName` 常量（vs）。
- `RemoteServices` 是 `internal class`（无 sealed，`RemoteServices.cs`）；备用地址空/空白时回落主地址，两端 `TrimEnd('/')`。
- `YooAssetsSystem.Active` / `UnreleasedHandleCount` 是 internal；`HandleKey` 是 private readonly struct。
- `IsValidPackageName` 长度 ≤ 64、禁 `..` / 非法文件名字符 / 斜杠 / 空白 / 控制字符；版本路径二次防目录穿越。
- 多核心包回调**不聚合**：进度反复 0→100% 且 `onFinish` 触发 N 次（见 README）。

## 6. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 未 Register<YooAssetsSystem> 就直接 Confirm | 框架不自动注册本实现，Confirm 会 Error 返回 false；先 `Register<YooAssetsSystem>()` |
| 未 ConfirmAssetsManagerType 就 Load | 先确认资源系统类型，否则加载返回 null |
| 加载后不 Dispose 句柄 | `AssetHandle<T>` 必须 Dispose，且须主线程 |
| 以为缓存命中会检查取消令牌 | 命中只查 IsValid，不检查 token |
| 以为 CheckForUpdatePatches 会落盘版本 | 它不落盘；版本只在下载成功后写 |
| `GetPackage` 未注册时以为会回退 | 仅单包态回落，分包态告警返回 null |
| 用 `DownloadEssentialPackages` 传 tags | 它不接受 tags 且恒全量；用 CreateDownloader/DownloadPackageOnDemand |
| 以为 DownloadTags 配置生效 | 预留未生效，标签过滤走 API 参数 |
| Init 前 RegisterSubPackages | Init 会重建字典覆盖，必须在 Init 后注册 |
| 以为 Cleanup 遵循 AutoUnloadBundleWhenUnused | 三个 Cleanup 都强制 UnloadUnusedAssets |
| 在玩家构建里调 CreateDownloader 而不先 Check | 它会 Error + 返回 null |

## 7. 自检清单

- [ ] 已 `await Register<YooAssetsSystem>()`（不是只调 ConfirmAssetsManagerType）
- [ ] 分包注册在 Init 之后
- [ ] 所有 AssetHandle 已 Dispose（主线程）
- [ ] 版本只在下载成功后落盘的语义已理解
- [ ] 标签过滤用对 API（不是 DownloadEssentialPackages）
- [ ] 未依赖 DownloadTags 配置
- [ ] 缓存命中不检查 token 的语义已理解
- [ ] 多核心包回调不聚合（不假设只触发一次）

## 8. 参考

- 版本/分包/下载：`Runtime/PatchManager.cs`
- 加载/句柄：`Runtime/YooAssetsSystem.cs`
- 配置：`Runtime/SubPackageConfig.cs`、`SubPackageInfo.cs`
- 地址：`Runtime/RemoteServices.cs`（internal）
- PlayMode 与边界：`README.md`（`EF.Launcher` 管 AOT、本包管资源包）
