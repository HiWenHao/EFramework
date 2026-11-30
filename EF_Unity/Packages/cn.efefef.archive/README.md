# EF.Archive

游戏存档系统：多槽位、AES 加密、SHA256 完整性校验、脏标记自动保存与备份。

**依赖**：`cn.efefef.core` ｜ **程序集**：`EF.Archive` / `EF.Archive.Editor` ｜ **门面**：`EasyFramework.ArchiveManager`（`[Manager]`）

## 特性

- 槽位：`CreateSlotAsync` / `DeleteSlotAsync` / `GetAllSlotsAsync`；`ActiveSlot` 为默认槽。
- 读写走内存缓存，`FlushAsync` 统一落盘；提供 `LoadOrDefaultAsync` / `LoadOrCreateAsync` 兜底。
- 脏标记：`MarkDirty` / `MarkDirtyWithData` + 自动保存（按 `autoSaveIntervalSeconds`）。
- 可替换存储：`SetProvider(IArchiveProvider)`，默认 `FileArchiveProvider`（`persistentDataPath`）。
- 加密：`ArchiveConfig` 配置 AES 密钥长度、PBKDF2 迭代与盐；写前自动备份，版本变更触发迁移。

## 安装

```json
"cn.efefef.archive": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.archive"
```

## 使用

```csharp
using EasyFramework;

int slot = await ArchiveManager.Instance.CreateSlotAsync("main");
ArchiveManager.Instance.ActiveSlot = slot;
await ArchiveManager.Instance.SaveAsync("gold", 1234);
int gold = await ArchiveManager.Instance.LoadAsync<int>("gold");

ArchiveManager.Instance.MarkDirtyWithData("level", 5);
await ArchiveManager.Instance.FlushAsync();
```

## 常用 API

| API | 说明 |
|---|---|
| `CreateSlotAsync(name, ct)` / `DeleteSlotAsync(id, ct)` / `GetAllSlotsAsync(ct)` | 槽位管理 |
| `SaveAsync<T>(key, data, ct)` / `LoadAsync<T>(key, ct)` | 默认槽读写（含 `...FromSlotAsync` 版本） |
| `LoadOrDefaultAsync<T>(key, ct)` / `LoadOrCreateAsync<T>(key, ct)` | 缺键兜底 |
| `MarkDirty(key)` / `MarkDirtyWithData<T>(key, data)` | 脏标记 |
| `FlushAsync(ct)` / `StartAutoSave()` / `StopAutoSave()` | 落盘与自动保存 |
| `SetProvider(IArchiveProvider)` | 注入存储后端 |

## 注意

- `ArchiveCorruptedException` 表示校验失败，不要静默覆盖该槽位。
- `warnOnUnknownFields = true` 会让新增字段导致旧档加载失败，需同时提升 `dataVersion`。
- 日志由 `ArchiveConfig.enableLog` 控制，错误始终输出；`ArchiveManager` 没有 `OpenDebug`。
