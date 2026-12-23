---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Archive 存档系统时使用，覆盖多槽位管理、AES 加密与 HMAC 完整性校验、脏标记自动保存、原子写与备份、可替换存储provider。输入是 Packages/cn.efefef.archive 下的 C# 代码或存档需求，输出符合安全与落盘语义的代码与修复方案。不用于非 EF 的 PlayerPrefs 存档或第三方存档库任务。"
applyTo: "Packages/cn.efefef.archive/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-archive/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Archive 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确存档/读档、管理槽位、理解自动保存与失败语义，不踩键名限制和退出落盘的坑。

权威文档：`Packages/cn.efefef.archive/README.md`。依赖 core + unitask + newtonsoft-json。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.archive`，Runtime（7 cs）+ Editor（4 cs）+ `Editor Resources/Description/Editorlanguages.json` + `Samples~/ArchiveExample`
- 程序集 `EF.Archive`（`Runtime/EF.Archive.asmdef`）、`EF.Archive.Editor`（`Editor/EF.Archive.Editor.asmdef`）
- 命名空间：`EasyFramework`（`ArchiveManager.cs`）、`EasyFramework.Archive`（`ArchiveConfig.cs`、`IArchiveProvider.cs` 等）
- 入口：`ArchiveManager.Instance`（`[Manager(Order = 99100)]`，`MonoSingleton`，`ISingleton`）（`ArchiveManager.cs`）
- 定位：多槽位管理、AES 加密、HMAC-SHA256 完整性校验（`package.json`）

## 2. 心智模型

1. `ArchiveManager` 是门面：`SaveAsync → SaveToSlotAsync → provider.SaveRawAsync`、`LoadAsync → LoadFromSlotAsync`；`ExistsAsync` / `ListKeysAsync` / `GetSlotSizeAsync` 是 `_provider?.X(...) ?? 默认值` 的空安全包装；`DeleteKeyAsync` 是「`_provider == null` 早退 + `await _provider.DeleteAsync`」；**`FlushAsync` 不是直调**——它先 `await FlushDirtyKeysAsync(ct)` 重放脏键，再 `_provider.FlushAsync(ct)`。
2. **加密/HMAC/文件原子替换全在 `FileArchiveProvider`**（`SaveCore` / `Encrypt` / `DecryptAndVerify` / `PackFile`），不在门面。
3. `IArchiveProvider : IDisposable` 有 14 个方法，含 3 个同步变体（`SaveRawSync` / `FlushSync` / `SaveMetaSync`）——**退出时必须走同步变体避免 UniTask 死锁**（见 README）。
4. `ISingleton.Init` 加载配置 → 校验 → 建 provider → 建 `_jsonSettings` → `StartAutoSave`；`Quit` 停循环 → `WaitForPendingWrites`（仅 FileArchiveProvider）→ `FlushDirtyKeysSync` → `DisposeProvider`。
5. 缓存上限 50（`MaxCachedEntries` 是 private const）；**值类型不缓存**，故 struct 改动需 `MarkDirtyWithData`。

## 3. 硬性规则（不可违反）

- **键名限制**：key > 100 UTF-8 字节、非法 UTF-16、完整路径 > 219 字符（259-40）均抛 `ArgumentException`——校验在 **`FileArchiveProvider.cs`**（`ArchiveManager.cs` 同段是 MarkDirty）；null key 归一为空串但 Manager 层拒绝空 key。
- 三个槽位方法**越界都抛 `ArgumentOutOfRangeException`**；其中「空 key 抛 `ArgumentException`、data == null 抛 `ArgumentNullException`」**只适用于 `SaveToSlotAsync` / `LoadFromSlotAsync`**——`DeleteSlotAsync(int slotId, ct)` 没有 key / data 参数——**与 `ActiveSlot` setter 越界只 LogError 不同**。
- `LoadAsync` 仅转发 `LoadFromSlotAsync`，**两者缺档都抛 `KeyNotFoundException`**；返回 null 的是 provider 的 `LoadRawAsync`（`FileArchiveProvider.cs`）。`LoadOrDefault*` 捕获 KeyNotFound/ArchiveCorrupted/JsonException → `default`；**`LoadOrCreate*` 仅 KeyNotFound 才创建默认，损坏/JsonException 打 Error 并 rethrow**。
- `DeleteKeyAsync` 先删盘成功才清脏/缓存，provider 缺 key 抛 `KeyNotFoundException`。
- `CreateSlotAsync` 空名 `ArgumentException`、满槽 `InvalidOperationException`、残留数据 `InvalidOperationException`。
- `SetProvider(null)` 抛 `ArgumentNullException`；`providerTypeName` 解析失败**回落 FileArchiveProvider**——不是报错。
- Init 空 `fileStorageRoot` / `encryptionSalt` 抛 `InvalidOperationException`；缺配置资产会创建实例并警告。
- **Quit 刷盘失败抛 `IOException`**（消息含 `Shutdown sync flush failed for {n} key(s)...`）——退出路径不能吞。
- `_jsonSettings` 读写均须 `Include` 否则字段初始化器静默改写数据；关闭 `DateParseHandling` 防 ISO 串被改成 DateTime。
- 默认盐是占位（`ArchiveConfig.cs` 的 `encryptionSalt = "EF.Archive.DefaultSalt"`，`FileArchiveProvider.cs` 的 `FallbackSalt` 同值）；provider 检测到仍在用默认盐只 `ArchiveLog.Warning` 提示、**不擅自更换**（`FileArchiveProvider.cs`），**更换盐会使旧档不可解密**；面板 Reset 保留当前盐（`Editor/ArchiveSettingsConfigPanel.cs`）。
- **v1 不迁移**（`FileArchiveProvider.cs`、`ArchiveConfig.cs`）；损坏文件先复制 `.corrupt.<时间戳>.bak` 现场再替换，复制失败抛 IOException（`FileArchiveProvider.cs`、隔离路径）；`ArchiveManager.cs` 是残留目录扫描。
- PBKDF2 10 万次单 key 约 100-300ms、10 key 阻塞 1-3 秒（`ArchiveManager.cs`）——别在主线程批量刷脏。
- **切后台丢写风险**：包内无 `IOnAppPause` / `OnApplicationPause` 实现，仅 Quit 同步刷盘与定时自动保存落盘；移动端切后台被杀时未落盘脏数据会丢失（未实测，记为已知限制）。

## 4. 标准流程

```csharp
using EasyFramework;          // ArchiveManager 在 EasyFramework 命名空间
using EasyFramework.Archive;  // 配置/元数据/异常类型
using Cysharp.Threading.Tasks;

var archive = ArchiveManager.Instance;

// 槽位
int slot = await archive.CreateSlotAsync("Save1");
archive.ActiveSlot = slot;
ArchiveSlotMeta[] slots = await archive.GetAllSlotsAsync();

// 存 / 读（按当前槽）
await archive.SaveAsync("player", new PlayerData { Level = 5 });
PlayerData data = await archive.LoadOrDefaultAsync<PlayerData>("player");

// 脏标记（struct 必须带数据）
archive.MarkDirty("player");
archive.MarkDirtyWithData("player", new PlayerData { Level = 6 });

// 显式落盘 / 自动保存
await archive.FlushAsync();
archive.StartAutoSave();
archive.StopAutoSave();
```

## 5. 配置默认值（均为普通 public 字段，部分带 `[Range]/[Tooltip]`，非 const）

`maxSlots=10`、`autoSaveIntervalSeconds=120`、`autoSaveOnlyDirty=true`、`encryptionSalt="EF.Archive.DefaultSalt"`、`aesKeySize=Bits256`、`pbkdf2Iterations=100000`、`dataVersion=1`、`warnOnUnknownFields=false`、`enableAutoBackup=true`、`maxBackupCount=3`、`providerTypeName=""`、`fileStorageRoot="Archives"`、`enableLog=true`（`ArchiveConfig.cs`）。

私有常量（`FileArchiveProvider.cs`）：`FileMagic=0x43524145`("EARC")、`FileFormatVersion=2`、`MaxKeyBytes=100`、`MaxFullPathLength=259`、`".arc"`、`".bak"`、`"slot_meta.json"`、`PathSuffixReserve=40`、`FallbackSalt`、`WriteLockStripes=64`；`KeyDerivationSalt="EF.Archive.v2.KeyDerivation"` 是 **`private static readonly byte[]`**不是 const。`ConfigToolkit.InitSalt` 生成 `EF.Archive.{Guid:N}`。

## 6. 易错细节（命名与作用域）

- `ActiveSlot` 属性 vs 私有 `_activeSlot`。
- `SaveAsync` / `SaveToSlotAsync`（`ArchiveManager.cs`）与 `SaveRawAsync` / `SaveRawSync` / `SaveMetaAsync` / `SaveMetaSync`（`FileArchiveProvider.cs`）是六个不同层级的方法。
- `FlushAsync` / `FlushDirtyKeysAsync` / `FlushDirtyKeysSync`（`ArchiveManager.cs`）与 `FlushSync`（`FileArchiveProvider.cs`）同理。
- `MarkDirty` / `MarkDirtyWithData`。
- `encryptionSalt`（配置）vs `FileArchiveProvider.FallbackSalt`（代码回退）。
- `warnOnUnknownFields` → `MissingMemberHandling.Error`。
- `ArchiveLog` 是 `internal static` 且 `Error` 忽略 config 始终输出（`ArchiveLog.cs`）；**本包无 OpenDebug 开关**（见 README）。
- `SaveToSlotAsync` 直接落盘再 best-effort 更新 meta / 清脏 / 缓存——README 说「SaveAsync/LoadAsync 走内存缓存」与实现不完全一致。
- `LoadFromSlotAsync` 仅 `IsDirty(slotId,key)` 且缓存命中且 `cached is T` 才返回缓存，**该分支不检查 ct**。
- `autoSaveOnlyDirty` 仅 `_dirtyKeys.Count == 0` 决定是否 continue，而 `FlushDirtyKeysAsync` 自身在该条件立即返回，**开关对写盘无实际差异**。
- `StartAutoSave` 先 StopAutoSave，`interval <= 0` 直接返回，Init 已调用。

## 7. 菜单路径

- `EFTools/🗃️ Archive/⚙️ Open Config Panel`（`Editor/ArchiveMenuItems.cs`，priority 80001）
- `EFTools/🗃️ Archive/📂 Open Archives Folder`（80002）
- `EFTools/🗃️ Archive/🗑️ Clear All Archives`（80003）
- `Assets/Create/EF/Archive Config`（`Editor/ConfigToolkit.cs`，priority 311）

## 8. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 用超长 key 或含非法字符的 key | ≤100 UTF-8 字节、合法 UTF-16，路径 ≤219 |
| struct 存档只 MarkDirty | 用 `MarkDirtyWithData` 带数据 |
| 退出时用 UniTask 刷盘 | 走同步变体 `FlushDirtyKeysSync` / `SaveRawSync` |
| 更换 encryptionSalt 期待旧档可读 | 换盐旧档不可解密；保留原盐 |
| 以为 LoadOrCreate 能修复损坏档 | 只在 KeyNotFound 创建，损坏会 rethrow |
| 在主线程批量刷大量脏 key | PBKDF2 10 万次，10 key 阻塞 1-3 秒 |
| 以为 autoSaveOnlyDirty 能跳过写盘 | 实际开关无差异（FlushDirtyKeysAsync 自身早退） |
| 期望 OpenDebug 控制日志 | 本包无 OpenDebug；ArchiveLog.Error 始终输出 |
| 依赖切后台自动落盘 | 无 OnApplicationPause，切后台被杀会丢脏数据 |

## 9. 自检清单

- [ ] 键名符合长度与字符限制
- [ ] struct 改动用了 MarkDirtyWithData
- [ ] 退出路径走同步刷盘
- [ ] 盐值固定未随意更换
- [ ] LoadOrCreate 的损坏分支有处理
- [ ] 未在主线程批量刷脏
- [ ] 切后台丢写风险已知悉（移动端）
- [ ] 关键数据在退出前 Flush

## 10. 参考

- 门面：`Runtime/ArchiveManager.cs`
- 存储实现：`Runtime/FileArchiveProvider.cs`（加密/HMAC/原子写/备份）
- 配置：`Runtime/ArchiveConfig.cs`；槽位元数据：`Runtime/ArchiveSlotMeta.cs`
- 接口：`Runtime/IArchiveProvider.cs`；异常：`Runtime/ArchiveCorruptedException.cs`
- 编辑器：`Editor/ArchiveMenuItems.cs`、`ConfigToolkit.cs`、`ArchiveSettingsConfigPanel.cs`、`ArchiveManagerInspector.cs`
