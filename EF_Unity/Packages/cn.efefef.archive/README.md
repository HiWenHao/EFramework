# EF.Archive

游戏存档系统：多槽位管理、可替换存储后端、AES 加密、SHA256 完整性校验、脏标记自动保存与备份。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.archive` / EF.Archive |
| 版本 / Unity | 0.1.0 / 2022.3+ |
| 依赖 | `cn.efefef.core` |
| 程序集 | `EF.Archive`（Runtime）、`EF.Archive.Editor`（Editor） |
| 门面 | `EasyFramework.ArchiveManager`（`[Manager]`，`MonoSingleton<ArchiveManager>`） |
| 配置 / 后端命名空间 | `EasyFramework.Archive` |

## 核心能力

- 槽位：`CreateSlotAsync` / `DeleteSlotAsync` / `GetAllSlotsAsync`；`ActiveSlot` 为默认槽，无后缀 API 都作用于它。
- 读写：`SaveAsync<T>` / `LoadAsync<T>` 及其 `...FromSlotAsync` 版本；`LoadOrDefaultAsync<T>` / `LoadOrCreateAsync<T>` 提供兜底。
- 脏标记：`MarkDirty` / `MarkDirtyWithData` 记录变更，`FlushAsync` 统一落地；自动保存按 `autoSaveIntervalSeconds` 运行。
- 可替换后端：`SetProvider(IArchiveProvider)`；默认 `FileArchiveProvider` 基于 `persistentDataPath`。
- 加密与校验：`ArchiveConfig` 配置 AES 密钥长度、PBKDF2 迭代与盐；写入前自动备份旧版本，版本变更触发迁移。
- 编辑器：`EFTools/⚙️ Settings &E` 中的配置面板、`📂 Open Archives Folder`、`🗑️ Clear All Archives`，以及 `Assets/Create/EF/Archive Config`。

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework;

int slot = await ArchiveManager.Instance.CreateSlotAsync("main");
ArchiveManager.Instance.ActiveSlot = slot;

await ArchiveManager.Instance.SaveAsync("gold", 1234);
int gold = await ArchiveManager.Instance.LoadAsync<int>("gold");

// 只标记脏数据，随后统一落盘
ArchiveManager.Instance.MarkDirtyWithData("level", 5);
await ArchiveManager.Instance.FlushAsync();
```

## API 速查

| 成员 | 作用 |
|---|---|
| `ActiveSlot` | 当前默认槽 ID（读写属性） |
| `CreateSlotAsync(string slotName, CancellationToken ct = default)` | 创建槽位，返回槽 ID |
| `GetAllSlotsAsync(ct)` / `DeleteSlotAsync(int slotId, ct)` | 槽位枚举 / 删除 |
| `SaveAsync<T>(string key, T data, ct)` / `SaveToSlotAsync<T>(slotId, key, data, ct)` | 写存档 |
| `LoadAsync<T>(key, ct)` / `LoadFromSlotAsync<T>(slotId, key, ct)` | 读存档 |
| `LoadOrDefaultAsync<T>(key, ct)` / `LoadOrCreateAsync<T>(key, ct)` | 缺键兜底（`T : new()` 用于 Create） |
| `ExistsAsync(key, ct)` / `DeleteKeyAsync(key, ct)` / `ListKeysAsync(ct)` | 键管理 |
| `GetSlotSizeAsync(ct)` / `FlushAsync(ct)` | 容量查询 / 落盘 |
| `MarkDirty(key)` / `MarkDirtyWithData<T>(key, data)` | 脏标记（含 `slotId` 重载） |
| `StartAutoSave()` / `StopAutoSave()` | 自动保存开关 |
| `SetProvider(IArchiveProvider)` | 注入存储后端 |

## 配置与扩展点

`ArchiveConfig`（ScriptableObject）关键字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `maxSlots` | 10 | 最大槽位数（1-99） |
| `autoSaveIntervalSeconds` | 120 | 自动保存间隔秒数，0 关闭 |
| `autoSaveOnlyDirty` | true | 自动保存只写脏数据 |
| `encryptionSalt` | `EF.Archive.DefaultSalt` | AES 派生盐，编辑器创建时改为唯一值 |
| `aesKeySize` | `Bits256` | 128 / 192 / 256 |
| `pbkdf2Iterations` | 100000 | 迭代次数，越高越慢 |
| `dataVersion` | 1 | 数据格式版本，变更触发旧档迁移 |
| `warnOnUnknownFields` | false | 开启后未知 JSON 字段会导致加载失败 |
| `enableAutoBackup` / `maxBackupCount` | true / 3 | 写前备份与保留数量 |
| `providerTypeName` | 空 | 自定义 Provider 类型名，空则 `FileArchiveProvider` |
| `fileStorageRoot` | `Archives` | 相对 `persistentDataPath` 的根目录 |

## 边界与注意

- 所有 API 均为 `UniTask` 异步；同步读只走内存缓存，落盘需 `FlushAsync`。
- `warnOnUnknownFields = true` 会让新增字段导致旧存档加载失败，除非同时提升 `dataVersion`。
- `ArchiveCorruptedException` 表示校验失败，不要静默覆盖该槽位。
- `FileArchiveProvider` 使用 `persistentDataPath`，编辑器与真机路径不同，迁移存档时需显式拷贝。
- 日志统一走 `ArchiveLog`，由 `ArchiveConfig.enableLog` 控制警告与信息级输出，错误始终输出；`ArchiveManager` 没有 `OpenDebug` 属性。

## 目录结构

```
cn.efefef.archive/
├── Runtime/ArchiveManager.cs          # 门面
├── Runtime/ArchiveConfig.cs           # 配置 SO
├── Runtime/IArchiveProvider.cs / FileArchiveProvider.cs
├── Runtime/ArchiveSlotMeta.cs / ArchiveCorruptedException.cs
├── Editor/ArchiveSettingsConfigPanel.cs / ArchiveMenuItems.cs / ConfigToolkit.cs
└── Samples~/ArchiveExample            # 多槽位、读写、自动保存示例
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.archive": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.archive"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.archive": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.archive&ref=cn.efefef.archive-v0.1.0"
```

## 资料来源

- `package.json`：版本、依赖、samples
- `Runtime/ArchiveManager.cs:55,492,513,545,558,585,604,651,672,698,723,755,787,802,847`：门面 API
- `Runtime/ArchiveConfig.cs:20,31,41,48,54,64,71,78,87,94,103,110,119,126`：配置项与默认值
- `Editor/ArchiveMenuItems.cs:26,33,58`：编辑器菜单
