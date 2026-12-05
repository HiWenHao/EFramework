# EF.Archive

游戏存档系统：多槽位、AES 加密、HMAC-SHA256 完整性校验、脏标记自动保存与备份。

---

## 核心概念

`ArchiveManager` 是 `[Manager(Order = 99100)]` 全局门面，位于命名空间 `EasyFramework`；配置、接口、异常等类型在 `EasyFramework.Archive`。管理器负责槽位路由、JSON 序列化、加密协调与自动保存调度，底层存储全委托给 `IArchiveProvider`。

- **槽位**：`ActiveSlot` 为当前激活槽（默认 0，越界赋值被拒绝并记录错误）；`CreateSlotAsync` 自动分配最小可用编号并切换过去。
- **读写路径**：`SaveAsync` / `LoadAsync` 走内存缓存，`FlushAsync` 统一落盘；`LoadOrDefaultAsync` 缺键返回 `default(T)`，`LoadOrCreateAsync` 缺键创建默认实例并自动保存（需 `T : new()`）。
- **加密与完整性**：写前 JSON 序列化 → AES-256-CBC 加密 → HMAC-SHA256 → 临时文件 → 原子重命名；文件格式 v2，头内嵌原始 key 用于校验。
- **存储后端**：默认 `FileArchiveProvider`，根目录为 `persistentDataPath/fileStorageRoot`；`SetProvider` 可换成 SQLite / 云端实现，替换时释放旧 provider 且不迁移已有数据。
- **退出路径**：`ISingleton.Quit` 先 `WaitForPendingWrites` 再走同步刷盘（`SaveRawSync` / `SaveMetaSync` / `FlushSync`），不依赖 PlayerLoop，避免 UniTask 死锁。

> 写前会对旧档做完整校验（解密 + HMAC）；损坏或换盐的旧档保留现场为隔离副本，不会被直接覆盖。

## 特性

- **多槽位**：`CreateSlotAsync` / `DeleteSlotAsync` / `GetAllSlotsAsync`，`maxSlots` 可配（默认 10，范围 1–99）。
- **脏标记**：`MarkDirty` / `MarkDirtyWithData` + 自动保存（间隔由 `autoSaveIntervalSeconds` 控制，默认 120 秒，0 关闭）。
- **备份**：每次写入前自动备份上一版本，每槽最多 `maxBackupCount` 份（默认 3）；主档损坏时沿 `.bak → .bak.1 → ...` 链找第一个通过校验的备份并自愈。
- **可替换存储**：实现 `IArchiveProvider` 即可接入任意引擎，管理器不感知底层。
- **数据安全**：显式失败语义——损坏档不静默重建、删除不存在的 key 抛异常、写入冲突保留 `.bak`。

## 安装

在 `Packages/manifest.json` 中加入：

```json
"cn.efefef.archive": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.archive"
```

依赖 `cn.efefef.core` 会由包管理器自动解析。

## 快速开始

```csharp
using EasyFramework;
using EasyFramework.Archive;

int slot = await ArchiveManager.Instance.CreateSlotAsync("main");
ArchiveManager.Instance.ActiveSlot = slot;

await ArchiveManager.Instance.SaveAsync("gold", 1234);
int gold = await ArchiveManager.Instance.LoadAsync<int>("gold");

// 值类型必须用 MarkDirtyWithData，否则自动保存读到旧快照
ArchiveManager.Instance.MarkDirtyWithData("level", 5);
await ArchiveManager.Instance.FlushAsync();
```

编辑器菜单 `EFTools/🗃️ Archive/`：打开配置面板、打开存档目录、清空全部存档；配置资产从 `Assets/Create/EF/Archive Config` 创建。

---

## API 参考

公开成员按门面、槽位、读写、缓存与自动保存、后端接口、配置与异常分组；签名取自源码，注释含源码原文与行为说明。

### 门面属性

```csharp
/// <summary>当前激活的槽位编号（默认 0）。越界赋值会被拒绝并记录错误日志</summary>
int ActiveSlot { get; set; }

/// <summary>存档系统全局配置引用</summary>
ArchiveConfig Settings { get; }
```

### 槽位管理

```csharp
/// <summary>创建新存档槽位（自动分配最小可用编号），并切换为当前激活槽位</summary>
/// <param name="slotName">槽位名称（如 "主存档"）</param>
/// <param name="ct">取消令牌</param>
/// <returns>新创建的槽位编号</returns>
/// <exception cref="InvalidOperationException">所有槽位已满时抛出</exception>
UniTask<int> CreateSlotAsync(string slotName, CancellationToken ct = default);

/// <summary>获取所有已存在的存档槽位元数据（用于存档选择界面）</summary>
/// <returns>槽位元数据数组</returns>
UniTask<ArchiveSlotMeta[]> GetAllSlotsAsync(CancellationToken ct = default);

/// <summary>删除指定槽位及其所有存档数据</summary>
/// <param name="slotId">要删除的槽位编号</param>
/// <param name="ct">取消令牌</param>
UniTask DeleteSlotAsync(int slotId, CancellationToken ct = default);
```

### 读写

```csharp
/// <summary>将数据保存到当前激活槽位</summary>
/// <typeparam name="T">可序列化的数据类型</typeparam>
/// <param name="key">数据键名（如 "player_data"）</param>
/// <param name="data">要保存的数据对象</param>
/// <param name="ct">取消令牌</param>
UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default);

/// <summary>将数据保存到指定槽位</summary>
/// <typeparam name="T">可序列化的数据类型</typeparam>
/// <param name="slotId">目标槽位编号</param>
/// <param name="key">数据键名</param>
/// <param name="data">要保存的数据对象</param>
/// <param name="ct">取消令牌</param>
UniTask SaveToSlotAsync<T>(int slotId, string key, T data, CancellationToken ct = default);

/// <summary>从当前激活槽位读取数据</summary>
/// <typeparam name="T">反序列化的目标类型</typeparam>
/// <param name="key">数据键名</param>
/// <param name="ct">取消令牌</param>
/// <returns>反序列化后的数据对象</returns>
/// <exception cref="KeyNotFoundException">键不存在时抛出</exception>
UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default);

/// <summary>从指定槽位读取数据</summary>
/// <typeparam name="T">反序列化的目标类型</typeparam>
/// <param name="slotId">源槽位编号</param>
/// <param name="key">数据键名</param>
/// <param name="ct">取消令牌</param>
/// <returns>反序列化后的数据对象</returns>
/// <exception cref="KeyNotFoundException">键不存在时抛出</exception>
UniTask<T> LoadFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default);

/// <summary>从当前激活槽位读取数据，若键不存在则返回 default(T)</summary>
UniTask<T> LoadOrDefaultAsync<T>(string key, CancellationToken ct = default);

/// <summary>从指定槽位读取数据，若键不存在则返回 default(T)</summary>
UniTask<T> LoadOrDefaultFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default);

/// <summary>从当前激活槽位读取数据，若不存在则创建默认值并自动保存</summary>
UniTask<T> LoadOrCreateAsync<T>(string key, CancellationToken ct = default) where T : new();

/// <summary>从指定槽位读取数据，若不存在则创建默认值并自动保存</summary>
/// <exception cref="ArchiveCorruptedException">条目存在但不可读（损坏/换盐）；原文件保留，不会重建默认档</exception>
/// <exception cref="JsonException">条目可解密但 JSON 无效；原文件保留，不会重建默认档</exception>
UniTask<T> LoadOrCreateFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default) where T : new();

/// <summary>检查当前激活槽位中是否存在指定键的数据</summary>
UniTask<bool> ExistsAsync(string key, CancellationToken ct = default);

/// <summary>从当前激活槽位删除指定键的数据</summary>
/// <exception cref="KeyNotFoundException">key 不存在时抛出，不再静默成功</exception>
UniTask DeleteKeyAsync(string key, CancellationToken ct = default);

/// <summary>列出当前激活槽位中所有的键名</summary>
UniTask<string[]> ListKeysAsync(CancellationToken ct = default);

/// <summary>获取当前激活槽位中所有存档数据的总字节数</summary>
UniTask<long> GetSlotSizeAsync(CancellationToken ct = default);
```

### 缓存与自动保存

```csharp
/// <summary>强制刷新所有缓存到磁盘，并清空脏标记</summary>
UniTask FlushAsync(CancellationToken ct = default);

/// <summary>标记当前激活槽位的某条数据为脏。对值类型(struct)必须配合 MarkDirtyWithData，否则自动保存会读到旧快照</summary>
void MarkDirty(string key);

/// <summary>标记指定槽位的某条数据为脏。自动保存需要缓存中有对应数据引用；对值类型(struct)必须使用 MarkDirtyWithData</summary>
void MarkDirty(int slotId, string key);

/// <summary>标记当前激活槽位的某条数据为脏，同时更新缓存中的引用。适用于创建新数据对象后直接标记脏</summary>
void MarkDirtyWithData<T>(string key, T data);

/// <summary>标记指定槽位的某条数据为脏，同时更新缓存中的引用</summary>
void MarkDirtyWithData<T>(int slotId, string key, T data);

/// <summary>启动自动保存（已内置在 Init 中自动调用）。间隔由 ArchiveConfig.autoSaveIntervalSeconds 控制</summary>
void StartAutoSave();

/// <summary>停止自动保存循环</summary>
void StopAutoSave();

/// <summary>运行时替换存储后端（文件 / SQLite / 云端）。立即生效，已有数据不会自动迁移；旧 provider 会被释放</summary>
/// <param name="provider">新的存储后端实例，null 时抛 ArgumentNullException</param>
void SetProvider(IArchiveProvider provider);
```

### 存储后端接口

```csharp
/// <summary>存档存储后端抽象接口，实现此接口即可接入任意存储引擎</summary>
public interface IArchiveProvider : IDisposable
{
    UniTask SaveRawAsync(int slotId, string key, byte[] data, CancellationToken cancellationToken = default);
    UniTask<byte[]> LoadRawAsync(int slotId, string key, CancellationToken cancellationToken = default);
    UniTask<bool> ExistsAsync(int slotId, string key, CancellationToken cancellationToken = default);
    UniTask DeleteAsync(int slotId, string key, CancellationToken cancellationToken = default);
    UniTask DeleteSlotAsync(int slotId, CancellationToken cancellationToken = default);
    UniTask<string[]> ListKeysAsync(int slotId, CancellationToken cancellationToken = default);
    UniTask<long> GetSlotSizeAsync(int slotId, CancellationToken cancellationToken = default);
    UniTask FlushAsync(CancellationToken cancellationToken = default);
    UniTask<ArchiveSlotMeta[]> ListSlotsAsync(CancellationToken ct = default);
    UniTask SaveMetaAsync(ArchiveSlotMeta meta, CancellationToken ct = default);
    UniTask<ArchiveSlotMeta?> LoadMetaAsync(int slotId, CancellationToken ct = default);

    // 退出流程专用同步变体：不依赖 PlayerLoop，必须阻塞直到数据落盘
    void SaveRawSync(int slotId, string key, byte[] data);
    void SaveMetaSync(ArchiveSlotMeta meta);
    void FlushSync();
}
```

### 配置与异常

```csharp
/// <summary>AES 密钥长度枚举（128 / 192 / 256 位）</summary>
public enum AesKeySize { Bits128 = 128, Bits192 = 192, Bits256 = 256 }

/// <summary>存档系统全局可调参数（Assets/Create/EF/Archive Config）</summary>
public class ArchiveConfig : ScriptableObject
{
    public int maxSlots = 10;                              // 最大槽位数，Range 1–99
    public int autoSaveIntervalSeconds = 120;              // 自动保存间隔（秒），0 = 禁用
    public bool autoSaveOnlyDirty = true;                  // 自动保存只写脏数据
    public string encryptionSalt = "EF.Archive.DefaultSalt"; // 每款游戏应使用不同值，留空初始化失败
    public AesKeySize aesKeySize = AesKeySize.Bits256;     // AES 密钥长度
    public int pbkdf2Iterations = 100000;                  // PBKDF2 迭代次数，Range 1000–100000
    public int dataVersion = 1;                            // 数据格式版本；框架不提供迁移
    public bool warnOnUnknownFields = false;               // true 时新增字段会导致旧档 Load 失败，需提升 dataVersion
    public bool enableAutoBackup = true;                   // 每次写入前自动备份
    public int maxBackupCount = 3;                         // 每槽备份上限，Range 0–10
    public string providerTypeName = string.Empty;         // 存储后端类型名，空 = 默认 FileArchiveProvider
    public string fileStorageRoot = "Archives";            // 文件存储根目录（相对 persistentDataPath）
    public bool enableLog = true;                          // 调试日志开关；警告与信息受控，错误始终输出
}

/// <summary>存档损坏异常，HMAC-SHA256 校验失败或格式错误时抛出；启用备份时可从 .bak 回退</summary>
public class ArchiveCorruptedException : Exception
{
    public string FilePath { get; } // 损坏文件的路径
    public ArchiveCorruptedException(string filePath, string message);
    public ArchiveCorruptedException(string filePath, string message, Exception inner);
}

/// <summary>槽位元数据</summary>
public sealed class ArchiveSlotMeta
{
    public readonly DateTime CreatedAt => new DateTime(createdAtTicks, DateTimeKind.Utc);      // 创建时间（UTC）
    public readonly DateTime LastModifiedAt => new DateTime(lastModifiedAtTicks, DateTimeKind.Utc); // 最后修改时间（UTC）
    public void SetCreatedNow();  // 设置创建时间为当前 UTC
    public void SetModifiedNow(); // 设置最后修改时间为当前 UTC
}
```

---

## 数据安全

- 文件结构：`{root}/Slot_{id}/{lowercase-hex(UTF-8 key)}.arc`；文件头为 `[4B MAGIC][4B VERSION][4B keyLen][N B UTF-8 key][16B IV][4B len][N B ciphertext][32B HMAC-SHA256]`，格式版本 v2。
- 写入顺序：旧档完整校验（解密 + HMAC）→ 临时文件 → 备份损坏现场 → 原子替换；替换失败时旧主档仍在。按 key 分片加写锁串行化并发写入。
- `ArchiveCorruptedException` 表示校验失败（含 HMAC / 解密失败）。`LoadOrCreateAsync` 对"存在但不可读"的条目**明确抛错并保留原文件**；只有 key 确实不存在才创建默认值。
- `DeleteKeyAsync` 在 key 不存在时抛 `KeyNotFoundException`，不静默成功。
- 主档损坏时沿 `.bak → .bak.1 → ...` 备份链查找第一个通过校验的备份自愈；冲突 / 隔离副本用时间戳命名，不覆盖已有 `.bak`。
- **不提供存档迁移**：v1 旧档不迁移。`ListKeysAsync` 会跳过 v1 / 损坏 / 文件名与内嵌 key 不一致的遗留文件，按槽位告警一次；残留槽位不会被 `CreateSlotAsync` 复用或删除。
- 修改盐 / 密钥 / 格式版本后旧档不可解密；`warnOnUnknownFields = true` 时新增字段会导致旧档加载失败，需同时提升 `dataVersion`。

## 边界与注意

- `ArchiveManager` 在命名空间 `EasyFramework`（`[Manager(Order = 99100)]`）；`ArchiveConfig`、`IArchiveProvider`、`ArchiveCorruptedException`、`ArchiveSlotMeta` 在 `EasyFramework.Archive`，使用时需要两个 `using`。
- key 上限：UTF-8 最多 100 字节（约 100 ASCII / 33 中文），且完整路径（含 `.conflict.` + 时间戳 + `.bak` 等旁路后缀预算）必须不超过 Windows `MAX_PATH` 259。超限时 `Save/Load/Exists/Delete` 在写盘 / 探测前抛 `ArgumentException`；`persistentDataPath` 较长时可用 key 会更短。
- 缓存上限 50 条（`MaxCachedEntries`）；值类型（struct）在缓存中装箱为副本，修改原变量不会反映到缓存——必须配合 `MarkDirtyWithData`。
- 自动保存在 `Init` 时已启动，`StartAutoSave()` 一般无需手动调用；`autoSaveIntervalSeconds = 0` 禁用。
- 日志由 `ArchiveConfig.enableLog` 控制，错误始终输出；`ArchiveManager` 没有 `OpenDebug`。
- 退出流程必须走 provider 的同步变体（`SaveRawSync` / `SaveMetaSync` / `FlushSync`）；UniTask 依赖 PlayerLoop，在 PlayerLoop 关闭后 await 会死锁。
- `SetProvider(null)` 抛 `ArgumentNullException`；替换后端不迁移已有数据，需业务自行处理格式兼容。
- `encryptionSalt` 的占位默认值 `EF.Archive.DefaultSalt` 仅用于编辑器创建时占位，每款游戏应配置唯一盐；留空会导致初始化失败。
