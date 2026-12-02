# EF.Archive

游戏存档系统：多槽位、AES 加密、HMAC-SHA256 完整性校验、脏标记自动保存与备份。

**依赖**：`cn.efefef.core` ｜ **程序集**：`EF.Archive` / `EF.Archive.Editor` ｜ **门面**：`EasyFramework.ArchiveManager`（`[Manager]`）

## 特性

- 槽位：`CreateSlotAsync` / `DeleteSlotAsync` / `GetAllSlotsAsync`；`ActiveSlot` 为默认槽。
- 读写走内存缓存，`FlushAsync` 统一落盘；提供 `LoadOrDefaultAsync` / `LoadOrCreateAsync` 兜底。
- 脏标记：`MarkDirty` / `MarkDirtyWithData` + 自动保存（按 `autoSaveIntervalSeconds`）。
- 可替换存储：`SetProvider(IArchiveProvider)`，默认 `FileArchiveProvider`（`persistentDataPath`）。
- 加密：`ArchiveConfig` 配置 AES 密钥长度、PBKDF2 迭代与盐；写前自动备份。**不提供存档迁移**，修改盐/密钥或文件格式后旧档将不可解密。

## 安装

```json
"cn.efefef.archive": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.archive"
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

- `ArchiveCorruptedException` 表示校验失败（含 HMAC / 解密失败）。`LoadOrCreateAsync` 对“存在但不可读”的条目会**明确抛错并保留原文件**，不再静默重建默认档；只有 key 确实不存在才会创建默认值。
- `DeleteKeyAsync` 在 key 不存在时抛 `KeyNotFoundException`，不再静默成功。
- 文件格式为 v2，文件名是 `lowercase-hex(UTF-8 key).arc`。**v1 旧档不迁移**：`ListKeysAsync` 会跳过并按槽位告警一次，残留槽位也不会被 `CreateSlotAsync` 复用/删除。
- key 上限：UTF-8 最多 100 字节（约 100 ASCII / 33 中文），且完整路径（含 `.conflict.<timestamp>.bak` 等旁路后缀预算）必须不超过 Windows `MAX_PATH` 259。超限时 `Save/Load/Exists/Delete` 在写盘/探测前抛 `ArgumentException`；`persistentDataPath` 较长时可用 key 会更短。
- `warnOnUnknownFields = true` 会让新增字段导致旧档加载失败，需同时提升 `dataVersion`。
- 日志由 `ArchiveConfig.enableLog` 控制，错误始终输出；`ArchiveManager` 没有 `OpenDebug`。

## 变更记录

### 0.5.0（存档数据安全）

- **写入前完整校验**：旧档必须通过 HMAC + AES 解密校验才视为可覆盖；body 损坏、换盐、密钥不匹配都会按损坏档保留现场。
- **先临时文件、后原子替换**：写入顺序改为“临时文件成功 → 复制损坏现场 → 原子替换”，替换失败时旧主档仍在。
- **并发串行化**：按 key 分片加写锁；`ISingleton.Quit` 先 `WaitForPendingWrites` 再同步刷盘，失败抛 `IOException` 上报。
- **旧格式识别**：`ListKeysAsync` 完整校验并跳过 v1/损坏/文件名与内嵌 key 不一致的遗留文件，按槽位 `Error` 告警一次；残留槽位不会被复用。
- **不再静默重建**：`LoadOrCreateAsync` 遇到存在但不可读（`ArchiveCorruptedException` / `JsonException`）时明确抛错并保留文件。
- **DeleteKey 行为变更**：key 不存在抛 `KeyNotFoundException`，不再静默成功；接口 XML 已同步。
- **key 路径预算**：UTF-8 ≤ 100 字节，且完整路径 + 旁路后缀预算 ≤ 259；超限在读写前抛 `ArgumentException`。
