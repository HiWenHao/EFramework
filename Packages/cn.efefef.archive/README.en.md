# EF.Archive

Game save system: multiple slots, AES encryption, HMAC-SHA256 integrity checks, dirty-flag auto-save and backups.

---

## Core Concepts

`ArchiveManager` is the global facade marked `[Manager(Order = 99100)]` in namespace `EasyFramework`; config, interfaces, exceptions and related types live in `EasyFramework.Archive`. The manager handles slot routing, JSON serialization, encryption coordination and auto-save scheduling, delegating all storage to `IArchiveProvider`.

- **Slots**: `ActiveSlot` is the current slot (default 0; out-of-range assignments are rejected and logged). `CreateSlotAsync` auto-assigns the lowest free ID and switches to it.
- **Read / write path**: `SaveAsync` / `LoadAsync` go through an in-memory cache; `FlushAsync` writes everything to disk. `LoadOrDefaultAsync` returns `default(T)` on a missing key, while `LoadOrCreateAsync` creates a default instance and saves it (`T : new()` required).
- **Encryption and integrity**: JSON serialize → AES-256-CBC encrypt → HMAC-SHA256 → temp file → atomic rename. Format version 2 embeds the original key in the header for verification.
- **Storage backend**: `FileArchiveProvider` by default, rooted at `persistentDataPath/fileStorageRoot`; `SetProvider` swaps in a SQLite / cloud implementation, disposing the old provider without migrating existing data.
- **Shutdown path**: `ISingleton.Quit` calls `WaitForPendingWrites` first, then uses synchronous flushing (`SaveRawSync` / `SaveMetaSync` / `FlushSync`), independent of PlayerLoop to avoid UniTask deadlocks.

> Before each write, the previous save is fully verified (decrypt + HMAC). Corrupted or re-salted saves are preserved as isolated copies rather than overwritten.

## Features

- **Multiple slots**: `CreateSlotAsync` / `DeleteSlotAsync` / `GetAllSlotsAsync`; `maxSlots` is configurable (default 10, range 1–99).
- **Dirty flags**: `MarkDirty` / `MarkDirtyWithData` plus auto-save (interval from `autoSaveIntervalSeconds`, default 120 s, 0 disables).
- **Backups**: the previous version is backed up automatically before each write, up to `maxBackupCount` per slot (default 3). If the main file is corrupted, the chain `.bak → .bak.1 → ...` is searched for the first backup that passes verification and the save self-heals.
- **Replaceable storage**: implement `IArchiveProvider` to plug in any engine; the manager is unaware of the backend.
- **Data safety**: explicit failure semantics — corrupted saves are never silently rebuilt, deleting a missing key throws, and write conflicts preserve the `.bak`.

## Installation

Add to `Packages/manifest.json`:

```json
"cn.efefef.archive": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.archive"
```

Dependency `cn.efefef.core` is resolved automatically by the package manager.

## Quick Start

```csharp
using EasyFramework;
using EasyFramework.Archive;

int slot = await ArchiveManager.Instance.CreateSlotAsync("main");
ArchiveManager.Instance.ActiveSlot = slot;

await ArchiveManager.Instance.SaveAsync("gold", 1234);
int gold = await ArchiveManager.Instance.LoadAsync<int>("gold");

// Value types must use MarkDirtyWithData, otherwise auto-save sees a stale snapshot
ArchiveManager.Instance.MarkDirtyWithData("level", 5);
await ArchiveManager.Instance.FlushAsync();
```

Editor menu `EFTools/🗃️ Archive/`: open the config panel, open the archives folder, clear all archives. Create the config asset via `Assets/Create/EF/Archive Config`.

---

## API Reference

Public members are grouped by facade, slots, read / write, cache and auto-save, storage backend, and configuration / exceptions. Signatures come from the source, with comments combining source text and behavior notes.

### Facade Properties

```csharp
/// <summary>Currently active slot index (default 0). Out-of-range assignments are rejected and logged.</summary>
int ActiveSlot { get; set; }

/// <summary>Reference to the archive system configuration.</summary>
ArchiveConfig Settings { get; }
```

### Slot Management

```csharp
/// <summary>Create a new archive slot (auto-assigns the lowest free ID) and switch to it.</summary>
/// <param name="slotName">Slot display name (e.g. "Main Save")</param>
/// <param name="ct">Cancellation token</param>
/// <returns>The newly created slot ID</returns>
/// <exception cref="InvalidOperationException">Thrown when all slots are occupied</exception>
UniTask<int> CreateSlotAsync(string slotName, CancellationToken ct = default);

/// <summary>Get metadata for all existing archive slots (used for save-selection UI).</summary>
/// <returns>Array of slot metadata</returns>
UniTask<ArchiveSlotMeta[]> GetAllSlotsAsync(CancellationToken ct = default);

/// <summary>Delete a slot and all its archived data.</summary>
/// <param name="slotId">ID of the slot to delete</param>
/// <param name="ct">Cancellation token</param>
UniTask DeleteSlotAsync(int slotId, CancellationToken ct = default);
```

### Read / Write

```csharp
/// <summary>Save data to the currently active slot.</summary>
/// <typeparam name="T">Serializable data type</typeparam>
/// <param name="key">Data key name (e.g. "player_data")</param>
/// <param name="data">The data object to save</param>
/// <param name="ct">Cancellation token</param>
UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default);

/// <summary>Save data to a specific slot.</summary>
/// <typeparam name="T">Serializable data type</typeparam>
/// <param name="slotId">Target slot ID</param>
/// <param name="key">Data key name</param>
/// <param name="data">The data object to save</param>
/// <param name="ct">Cancellation token</param>
UniTask SaveToSlotAsync<T>(int slotId, string key, T data, CancellationToken ct = default);

/// <summary>Load data from the currently active slot.</summary>
/// <typeparam name="T">Target type for deserialization</typeparam>
/// <param name="key">Data key name</param>
/// <param name="ct">Cancellation token</param>
/// <returns>Deserialized data object</returns>
/// <exception cref="KeyNotFoundException">Thrown when the key does not exist</exception>
UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default);

/// <summary>Load data from a specific slot.</summary>
/// <typeparam name="T">Target type for deserialization</typeparam>
/// <param name="slotId">Source slot ID</param>
/// <param name="key">Data key name</param>
/// <param name="ct">Cancellation token</param>
/// <returns>Deserialized data object</returns>
/// <exception cref="KeyNotFoundException">Thrown when the key does not exist</exception>
UniTask<T> LoadFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default);

/// <summary>Load from the active slot, returning default(T) if the key does not exist.</summary>
UniTask<T> LoadOrDefaultAsync<T>(string key, CancellationToken ct = default);

/// <summary>Load from a specific slot, returning default(T) if the key does not exist.</summary>
UniTask<T> LoadOrDefaultFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default);

/// <summary>Load from the active slot; if not found, create a default instance, save and return it.</summary>
UniTask<T> LoadOrCreateAsync<T>(string key, CancellationToken ct = default) where T : new();

/// <summary>Load from a specific slot; if not found, create a default instance, save and return it.</summary>
/// <exception cref="ArchiveCorruptedException">Entry exists but is unreadable; the file is preserved.</exception>
/// <exception cref="JsonException">Entry is decryptable but JSON is invalid; the file is preserved.</exception>
UniTask<T> LoadOrCreateFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default) where T : new();

/// <summary>Check whether a key exists in the active slot.</summary>
UniTask<bool> ExistsAsync(string key, CancellationToken ct = default);

/// <summary>Delete a key from the active slot.</summary>
/// <exception cref="KeyNotFoundException">Thrown when the key does not exist; deletion no longer succeeds silently.</exception>
UniTask DeleteKeyAsync(string key, CancellationToken ct = default);

/// <summary>List all key names in the active slot.</summary>
UniTask<string[]> ListKeysAsync(CancellationToken ct = default);

/// <summary>Get the total byte size of all archive data in the active slot.</summary>
UniTask<long> GetSlotSizeAsync(CancellationToken ct = default);
```

### Cache and Auto-Save

```csharp
/// <summary>Force-flush all caches to disk and clear dirty flags.</summary>
UniTask FlushAsync(CancellationToken ct = default);

/// <summary>Mark a key in the active slot as dirty. For value types (struct), use MarkDirtyWithData or auto-save sees a stale snapshot.</summary>
void MarkDirty(string key);

/// <summary>Mark a key in a specific slot as dirty. Auto-save needs cached data; for value types (struct), use MarkDirtyWithData.</summary>
void MarkDirty(int slotId, string key);

/// <summary>Mark a key in the active slot as dirty AND update the cached reference. Use for a fresh data object that has not been saved yet.</summary>
void MarkDirtyWithData<T>(string key, T data);

/// <summary>Mark a key in a specific slot as dirty AND update the cached reference.</summary>
void MarkDirtyWithData<T>(int slotId, string key, T data);

/// <summary>Start the auto-save loop (already called in Init). Interval from ArchiveConfig.autoSaveIntervalSeconds.</summary>
void StartAutoSave();

/// <summary>Stop the auto-save loop.</summary>
void StopAutoSave();

/// <summary>Replace the storage backend at runtime (File / SQLite / Cloud). Takes effect immediately; existing data is not migrated. The old provider is disposed.</summary>
/// <param name="provider">The new storage provider instance; null throws ArgumentNullException</param>
void SetProvider(IArchiveProvider provider);
```

### Storage Backend Interface

```csharp
/// <summary>Abstract storage backend interface. Implement to plug in any storage engine.</summary>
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

    // Shutdown-only synchronous variants: independent of PlayerLoop, must block until data is on disk
    void SaveRawSync(int slotId, string key, byte[] data);
    void SaveMetaSync(ArchiveSlotMeta meta);
    void FlushSync();
}
```

### Configuration and Exceptions

```csharp
/// <summary>Valid AES key sizes as defined by the AES standard.</summary>
public enum AesKeySize { Bits128 = 128, Bits192 = 192, Bits256 = 256 }

/// <summary>Archive system global settings (Assets/Create/EF/Archive Config).</summary>
public class ArchiveConfig : ScriptableObject
{
    public int maxSlots = 10;                                // Maximum slots, Range 1–99
    public int autoSaveIntervalSeconds = 120;                // Auto-save interval (s), 0 = disabled
    public bool autoSaveOnlyDirty = true;                    // Save only dirty data on auto-save
    public string encryptionSalt = "EF.Archive.DefaultSalt";  // Unique per game; empty fails initialization
    public AesKeySize aesKeySize = AesKeySize.Bits256;       // AES key size
    public int pbkdf2Iterations = 100000;                    // PBKDF2 iterations, Range 1000–100000
    public int dataVersion = 1;                              // Data format version; no migration provided
    public bool warnOnUnknownFields = false;                 // true: new fields break old saves; bump dataVersion
    public bool enableAutoBackup = true;                     // Back up the previous version before each write
    public int maxBackupCount = 3;                           // Backups per slot, Range 0–10
    public string providerTypeName = string.Empty;           // Provider type name; empty = default FileArchiveProvider
    public string fileStorageRoot = "Archives";              // File storage root (relative to persistentDataPath)
    public bool enableLog = true;                            // Debug log flag; warnings/info obey it, errors always output
}

/// <summary>Thrown on HMAC-SHA256 or format failure; .bak recovery is available when backups are enabled.</summary>
public class ArchiveCorruptedException : Exception
{
    public string FilePath { get; } // Path of the corrupted file
    public ArchiveCorruptedException(string filePath, string message);
    public ArchiveCorruptedException(string filePath, string message, Exception inner);
}

/// <summary>Slot metadata.</summary>
public sealed class ArchiveSlotMeta
{
    public readonly DateTime CreatedAt => new DateTime(createdAtTicks, DateTimeKind.Utc);           // Creation time (UTC)
    public readonly DateTime LastModifiedAt => new DateTime(lastModifiedAtTicks, DateTimeKind.Utc); // Last modification time (UTC)
    public void SetCreatedNow();  // Set creation time to current UTC
    public void SetModifiedNow(); // Set last-modified time to current UTC
}
```

---

## Data Safety

- File layout: `{root}/Slot_{id}/{lowercase-hex(UTF-8 key)}.arc`. Header: `[4B MAGIC][4B VERSION][4B keyLen][N B UTF-8 key][16B IV][4B len][N B ciphertext][32B HMAC-SHA256]`, format version 2.
- Write order: full verification of the old save (decrypt + HMAC) → temp file → quarantine the damaged copy → atomic replace. Concurrent writes are serialized with per-key shard locks.
- `ArchiveCorruptedException` signals verification failure (HMAC / decryption). `LoadOrCreateAsync` explicitly throws and preserves the file for entries that exist but are unreadable; default values are created only when the key genuinely does not exist.
- `DeleteKeyAsync` throws `KeyNotFoundException` when the key does not exist; it no longer succeeds silently.
- If the main file is corrupted, the `.bak → .bak.1 → ...` chain is searched for the first verified backup and the save self-heals. Conflict / quarantine copies use timestamped names and never overwrite an existing `.bak`.
- **No save migration**: v1 saves are not migrated. `ListKeysAsync` skips legacy / corrupt / filename-key mismatch files and logs one warning per slot; residual slots are neither reused nor deleted by `CreateSlotAsync`.
- Changing the salt, key or format version makes old saves undecryptable. With `warnOnUnknownFields = true`, adding a field breaks loading of old saves; bump `dataVersion` at the same time.

## Caveats

- `ArchiveManager` lives in namespace `EasyFramework` (`[Manager(Order = 99100)]`); `ArchiveConfig`, `IArchiveProvider`, `ArchiveCorruptedException` and `ArchiveSlotMeta` live in `EasyFramework.Archive` — both `using` directives are needed.
- Key limit: at most 100 UTF-8 bytes (~100 ASCII / 33 Chinese characters), and the full path including sidecar suffix budget (`.conflict.` plus a timestamp plus `.bak`, etc.) must stay within Windows `MAX_PATH` 259. Over-limit `Save/Load/Exists/Delete` calls throw `ArgumentException` before any disk access; a long `persistentDataPath` leaves less room for keys.
- Cache limit is 50 entries (`MaxCachedEntries`). Value types (struct) are boxed as copies in the cache; modifying the original variable is not reflected — use `MarkDirtyWithData`.
- Auto-save is started in `Init`; `StartAutoSave()` normally needs no manual call. `autoSaveIntervalSeconds = 0` disables it.
- Debug logs are controlled by `ArchiveConfig.enableLog`; errors always output. `ArchiveManager` has no `OpenDebug`.
- Shutdown must use provider synchronous variants (`SaveRawSync` / `SaveMetaSync` / `FlushSync`); UniTask depends on PlayerLoop and awaiting after it shuts down deadlocks.
- `SetProvider(null)` throws `ArgumentNullException`; replacing a backend does not migrate existing data — handle format compatibility in your own code.
- `encryptionSalt` has a placeholder default `EF.Archive.DefaultSalt` used only when the editor creates the asset. Configure a unique salt per game; leaving it empty fails initialization.
