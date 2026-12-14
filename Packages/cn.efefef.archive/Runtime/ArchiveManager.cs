/*
 * ================================================
 * Describe:      存档系统主管理器。负责槽位路由、序列化/反序列化、
 *                加密协调、自动保存调度。底层存储全委托给 IArchiveProvider。
 * Author:        Alvin5100
 * CreationTime:  2026-06-24 22:25:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-10 14:35:19
 * ScriptVersion: 0.1.4
 * Changelog:
 *   0.1.4  修复存档往返被字段初始化器静默改写数据（F-203 / F-304 实测确认）：
 *          - _jsonSettings 的 NullValueHandling / DefaultValueHandling 由 Ignore 改为 Include；
 *          - 原因：Ignore 会省略（写侧）/ 跳过赋值（读侧）"值等于类型默认值"的字段，
 *            数据类只要用了字段初始化器（public int level = 1;），读回就被初始化器覆盖；
 *          - 代价：存档体积上升；旧档已缺失的默认值字段无法恢复（当时未落盘）。
 *   0.1.3  终审数据安全回修：
 *          - Quit 先 WaitForPendingWrites 再同步刷盘；刷盘失败用 Error 汇总并抛 IOException 上报；
 *          - LoadOrCreate 遇到存在但不可读（损坏/JSON 无效）时明确失败并保留文件，不再重建默认档；
 *          - 槽位扫描把旧格式/损坏/文件名不匹配的残留文件视为已占用，禁止复用（B-01）；
 *          - DeleteKeyAsync 文档补充 KeyNotFoundException。
 *   0.1.2  修复退出时 UniTask "Not yet completed" 错误:
 *          - 删除 OnApplicationQuit 里的 UniTask 投递(EFC.OnApplicationQuit 也会触发
 *            ISingleton.Quit,两者重叠会在 PlayerLoop 关闭后产生死锁)。
 *          - ISingleton.Quit 走真同步路径,直接调 provider.SaveRawSync(),
 *            不依赖 PlayerLoop,不会触发 UniTask 死锁。
 *   0.1.1  修复缓存淘汰静默丢数据 / Quit 同步等待死锁 /
 *          FindFreeSlotId 不防御残留 / struct 缓存过期值 /
 *          MarkClean 语义混乱 / Settings 校验 / 退出时优先走异步协程。
 *   0.1.0  首版
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using EasyFramework.Archive;
using Newtonsoft.Json;
using UnityEngine;

namespace EasyFramework
{
    /// <summary>
    /// 存档系统主管理器，负责槽位路由、JSON 序列化、加密协调与自动保存调度。
    /// <para>Archive system main manager. Handles slot routing, JSON serialization,
    /// encryption coordination, and auto-save scheduling.</para>
    /// </summary>
    [Manager(Order = 99100)]
    public class ArchiveManager : MonoSingleton<ArchiveManager>, ISingleton
    {
        // 存档存储后端 / Archive storage backend
        private IArchiveProvider _provider;
        // ActiveSlot 的后备字段，始终保持 [0, Settings.maxSlots)
        // Backing field for ActiveSlot, always kept within [0, Settings.maxSlots)
        private int _activeSlot;
        // 脏标记（槽位 → 已变动的 key 集合）/ Dirty flags (slot → set of changed keys)
        private readonly Dictionary<int, HashSet<string>> _dirtyKeys = new();

        // 数据缓存（槽位 → key → 对象引用），用于自动保存重放
        // Data cache (slot → key → object reference) for auto-save replay
        private readonly Dictionary<int, Dictionary<string, object>> _dataCache = new();

        // 注意：缓存中只保存引用类型 / 可变对象。值类型(struct)在 MarkDirty 时
        // 必须配合 MarkDirtyWithData 重新装箱，否则会读到旧快照。
        // Cache holds reference types only; value types (struct) must use MarkDirtyWithData to be re-boxed.
        // 缓存上限（防止内存无限增长）/ Cache entry cap to prevent unbounded memory growth
        private const int MaxCachedEntries = 50;
        // 自动保存取消令牌 / Auto-save cancellation token source
        private CancellationTokenSource _autoSaveCts;
        // 自动保存"本轮无脏数据可写"是否已提示过（避免每个间隔刷屏）
        // Whether the "no dirty keys this round" auto-save notice was already logged (avoids spamming every interval)
        private bool _autoSaveIdleLogged;
        // JSON 序列化设置（循环引用处理、字段忽略策略）/ JSON settings (loop handling, field-ignore policy)
        private JsonSerializerSettings _jsonSettings;

        /// <summary>
        /// 当前激活的槽位编号（默认 0）。越界赋值会被拒绝并记录错误日志。
        /// <para>Currently active slot index (default 0). Out-of-range assignments are rejected and logged.</para>
        /// </summary>
        public int ActiveSlot
        {
            get => _activeSlot;
            set
            {
                if (!ValidateSlotId(value, "ActiveSlot assignment")) return;
                _activeSlot = value;
            }
        }

        /// <summary>
        /// 存档系统全局配置引用
        /// <para>Reference to the archive system configuration</para>
        /// </summary>
        public ArchiveConfig Settings { get; private set; }

        #region Singleton Lifecycle

        void ISingleton.Init()
        {
            LoadSettings();
            ValidateSettingsOrThrow();

            _provider = CreateProvider();
            // 序列化与反序列化必须共用"全量落盘"设置：DefaultValueHandling / NullValueHandling 用 Ignore 时，
            // 值等于类型默认值的字段会被整体省略（写侧）或跳过赋值（读侧）；数据类只要用了字段初始化器
            // （如 public int level = 1;），读回就会被初始化器的值覆盖 —— 存档数据被静默改写。
            // 只有两侧都用 Include 才能保证往返无损；代价是存档体积上升。
            // Both sides must use Include: with Ignore, members equal to the type default are omitted on write
            // and skipped on read, so any data class using field initializers would be silently rewritten on load.
            _jsonSettings = new JsonSerializerSettings
            {
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                MissingMemberHandling = Settings.warnOnUnknownFields
                    ? MissingMemberHandling.Error
                    : MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Include,
                DefaultValueHandling = DefaultValueHandling.Include,
                // Json.NET 默认把形如 ISO 8601 的字符串解析成 DateTime：object / Dictionary<string,object> 这类
                // 无类型成员里存的日期串会被悄悄换掉类型，带时区偏移的写法还会在下次落盘时按本地时区重写，
                // 存档文本被静默改写。关闭后强类型 DateTime / DateTimeOffset 字段不受影响（已实测）。
                // Json.NET parses ISO-8601-looking strings into DateTime by default: untyped members silently change
                // type and offset forms get rewritten to local time on the next save. Typed date members are unaffected.
                DateParseHandling = DateParseHandling.None
            };

            StartAutoSave();
        }

        void ISingleton.Quit()
        {
            // ⚠ 关键设计:退出流程必须走"真同步"路径,绝不能用 UniTask。
            //
            // 原因:UniTask 完全在 PlayerLoop 上调度(Cysharp 官方说明),
            // 退出时 PlayerLoop 已停,任何 GetAwaiter().GetResult() 都会死锁主线程,
            // 而已投递的 UniTask 永远跑不完,后续 await 会抛 "Not yet completed"。
            //
            // EFC.OnApplicationQuit 也会触发 ISingleton.Quit —— 如果再叠一个
            // MonoBehaviour.OnApplicationQuit 投递 UniTask,会双重死锁。
            //
            // 解决方案:遍历 _dirtyKeys,直接调 provider.SaveRawSync() 同步写。
            // 同步路径用 FileOptions.WriteThrough + Flush(true),绕过系统缓存。
            StopAutoSave();

            // H-03：等待在飞异步写完成（FileArchiveProvider 的写锁在线程池上释放，不会因主线程阻塞而死锁），
            // 再做同步刷盘。失败必须显式上报，不能只留一条日志后让内存脏数据随进程消失。
            int failedCount = 0;
            try
            {
                if (_provider is FileArchiveProvider fileProvider)
                    fileProvider.WaitForPendingWrites();

                failedCount = FlushDirtyKeysSync();
            }
            finally
            {
                DisposeProvider();
            }

            if (failedCount > 0)
            {
                throw new IOException(
                    $"[ ArchiveManager ] Shutdown sync flush failed for {failedCount} key(s). " +
                    "The latest in-memory data could not be persisted and will be lost when the process exits.");
            }
        }

        // 释放当前 provider 持有的资源（AES 实例、数据库连接等）。
        // Quit 后本实例的生命周期结束，不保留 provider 引用。
        // Once Quit completes this instance's lifecycle ends; the provider reference is not retained.
        private void DisposeProvider()
        {
            if (_provider == null) return;
            try
            {
                _provider.Dispose();
            }
            catch (Exception ex)
            {
                LogWarning($"[ ArchiveManager ] Failed to dispose archive provider: {ex.Message}");
            }
            finally
            {
                _provider = null;
            }
        }

        #endregion

        #region Private

        // 日志统一走 ArchiveLog：受 ArchiveConfig.enableLog 开关控制
        // All logs go through ArchiveLog, gated by ArchiveConfig.enableLog.
        private static void Log(string msg) => ArchiveLog.Log(msg, Instance?.Settings);

        private static void LogWarning(string msg) => ArchiveLog.Warning(msg, Instance?.Settings);

        // 错误级日志（不受 enableLog 开关影响）/ Error log (not gated by enableLog)
        private static void LogError(string msg) => ArchiveLog.Error(msg, Instance?.Settings);

        // 加载 ArchiveConfig 配置资产（从 Resources/Configs 读取，不存在则使用默认值）
        // Load the ArchiveConfig asset from Resources/Configs, falling back to defaults.
        private void LoadSettings()
        {
            Settings = Resources.Load<ArchiveConfig>("Configs/" + nameof(ArchiveConfig));
            if (Settings != null) return;
            Settings = ScriptableObject.CreateInstance<ArchiveConfig>();
            LogWarning("[ ArchiveManager ] ArchiveConfig not found at Resources/Configs/ArchiveConfig. Using defaults.");
        }

        // 校验 Settings 的关键字段。无效值抛异常，防止后续静默错误。
        // Validate critical settings fields; invalid values throw to prevent silent errors later.
        private void ValidateSettingsOrThrow()
        {
            if (Settings == null)
            {
                throw new InvalidOperationException("[ ArchiveManager ] Settings is null after LoadSettings.");
            }

            if (string.IsNullOrEmpty(Settings.fileStorageRoot))
                throw new InvalidOperationException("[ ArchiveManager ] fileStorageRoot cannot be empty.");

            if (string.IsNullOrEmpty(Settings.encryptionSalt))
                throw new InvalidOperationException("[ ArchiveManager ] encryptionSalt cannot be empty.");
        }

        // 根据配置创建存储后端（默认 FileArchiveProvider，可通过 providerTypeName 反射创建自定义后端）
        // Create the storage backend (default FileArchiveProvider; custom backends via providerTypeName).
        private IArchiveProvider CreateProvider()
        {
            if (string.IsNullOrEmpty(Settings.providerTypeName)) return new FileArchiveProvider(Settings);
            var type = Type.GetType(Settings.providerTypeName, throwOnError: false);
            if (type == null) return new FileArchiveProvider(Settings);
            if (Activator.CreateInstance(type, Settings) is IArchiveProvider instance)
                return instance;

            return new FileArchiveProvider(Settings);
        }

        // 查找最小的空闲槽位编号。
        // 防御性策略：除了元数据中"isValid=true"占用的 ID 之外，
        // 还扫描物理目录 Slot_*，把"残留目录但无有效 meta"的 ID 也视为可回收槽位。
        // 残留目录会在 CreateSlotAsync 之后被覆盖写新 meta，不会造成文件污染。
        // Residual directories are overwritten with fresh meta by CreateSlotAsync, so no file pollution occurs.
        private async UniTask<int> FindFreeSlotIdAsync()
        {
            var takenIds = new HashSet<int>();
            var slots = await GetAllSlotsAsync();
            if (slots != null)
            {
                foreach (var s in slots)
                    takenIds.Add(s.slotId);
            }

            // 防御：扫描物理目录，回收"目录存在但元数据缺失或无效"的 ID
            if (_provider is FileArchiveProvider provider)
            {
                try
                {
                    var physicalIds = provider.ScanSlotDirectoryIds();
                    foreach (var id in physicalIds)
                    {
                        // 残留目录的编号必须落在合法槽位范围内。Slot_99 之类的孤儿目录
                        // 绝不能作为可用槽位返回，否则 ActiveSlot 会被设成越界值。
                        if (id < 0 || id >= Settings.maxSlots) continue;
                        if (takenIds.Contains(id)) continue;

                        var residualKeys = await _provider.ListKeysAsync(id);
                        int unavailable = provider.GetUnavailableEntryCount(id);
                        if (residualKeys is not { Length: > 0 } && unavailable == 0)
                            return id;

                        // 旧格式/损坏文件虽然不在 ListKeys 中，但仍是残留数据，绝不能当作空槽复用
                        takenIds.Add(id);
                    }
                }
                catch (Exception ex)
                {
                    LogWarning($"[ ArchiveManager ] Failed to scan physical slot directories: {ex.Message}. Falling back to metadata-only allocation.");
                }
            }

            for (int i = 0; i < Settings.maxSlots; i++)
                if (!takenIds.Contains(i))
                    return i;

            return -1;
        }

        // 校验槽位编号是否处于 [0, Settings.maxSlots)。越界时记录错误并返回 false，
        // 由调用方拒绝写入，避免越界 slotId 进入 ActiveSlot / 脏标记 / 缓存。
        private bool ValidateSlotId(int slotId, string operation)
        {
            if (Settings == null)
            {
                LogError($"[ ArchiveManager ] {operation} rejected: archive settings are not initialized (slot id {slotId}).");
                return false;
            }

            if (slotId < 0 || slotId >= Settings.maxSlots)
            {
                LogError($"[ ArchiveManager ] {operation} rejected: slot id {slotId} is outside the valid range [0, {Settings.maxSlots}).");
                return false;
            }

            return true;
        }

        // 清除指定 key 的脏标记（显式保存与自动保存成功后均调用）
        // Clear the dirty flag for a key (called after both explicit and auto saves).
        private void MarkClean(int slotId, string key)
        {
            if (!_dirtyKeys.TryGetValue(slotId, out var set))
            {
                // 不警告：SaveToSlotAsync 会无副作用地调用 MarkClean（用户未标脏）
                return;
            }

            set.Remove(key);
            if (set.Count == 0) _dirtyKeys.Remove(slotId);
        }

        // 保存后更新槽位元数据（修改时间、数据版本、总大小）并缓存数据供自动保存使用
        // Update slot metadata after saving (modified time, data version, total size) and cache data for auto-save.
        private async UniTask UpdateSlotMetaAfterSave(int slotId)
        {
            var metaNullable = await _provider.LoadMetaAsync(slotId);

            ArchiveSlotMeta meta;
            if (metaNullable.HasValue)
            {
                meta = metaNullable.Value;
            }
            else
            {
                // meta 文件不存在（跳过 CreateSlotAsync 直接保存的场景），补建一条最小 meta
                meta = new ArchiveSlotMeta
                {
                    slotId = slotId,
                    slotName = $"Slot {slotId}",
                    progressDescription = string.Empty,
                    isValid = true
                };
                meta.SetCreatedNow();
            }

            meta.SetModifiedNow();
            meta.dataVersion = Settings.dataVersion;
            meta.totalSizeBytes = await _provider.GetSlotSizeAsync(slotId);
            await _provider.SaveMetaAsync(meta);
        }

        // 缓存最近一次保存的数据（供自动保存重放），超出上限时淘汰最早条目。
        // 关键修复：淘汰时如果该条目处于 dirty 状态，先同步刷盘，绝不静默丢弃。
        private void CacheData<T>(int slotId, string key, T data)
        {
            if (!_dataCache.TryGetValue(slotId, out var slotCache))
                _dataCache[slotId] = slotCache = new Dictionary<string, object>();
            slotCache[key] = data;

            EvictIfNeeded();
        }

        // 缓存条目数超过上限时，从最先找到的非空槽位中淘汰一条（近似 FIFO）。
        // 关键修复：淘汰前如果该 key 处于 dirty 状态，必须先把它刷到磁盘再移除缓存，
        // 否则自动保存线程 2 分钟后跑 FlushDirtyKeysAsync 会发现缓存中无数据，
        // 静默调用 MarkClean，造成玩家数据丢失。
        private void EvictIfNeeded()
        {
            int totalCount = 0;
            foreach (var sc in _dataCache.Values)
                totalCount += sc.Count;

            while (totalCount > MaxCachedEntries)
            {
                bool removed = false;
                foreach (var (slotId, slotCache) in _dataCache)
                {
                    if (slotCache.Count == 0) continue;

                    // 找到最旧的一条（FIFO 近似：字典遍历顺序）
                    string oldestKey = null;
                    foreach (var k in slotCache.Keys)
                    {
                        oldestKey = k;
                        break;
                    }

                    if (oldestKey == null) continue;

                    // 关键修复点：淘汰前检查 dirty
                    if (IsDirty(slotId, oldestKey))
                    {
                        // 使用 SaveRawSync 同步写,不依赖 PlayerLoop,不会触发 UniTask 死锁。
                        // 此路径在 PlayerLoop 正常运行期间被调用,GetAwaiter().GetResult() 也能用,
                        // 但统一用 SaveRawSync 更安全、行为更可预测。
                        try
                        {
                            if (slotCache.TryGetValue(oldestKey, out var pending))
                            {
                                string json = JsonConvert.SerializeObject(pending, _jsonSettings);
                                byte[] raw = Encoding.UTF8.GetBytes(json);
                                _provider.SaveRawSync(slotId, oldestKey, raw);
                                MarkClean(slotId, oldestKey);
                                LogWarning($"[ ArchiveManager ] Cache eviction for dirty key '{oldestKey}' in slot {slotId} triggered a synchronous flush. Consider raising MaxCachedEntries to avoid this.");
                            }
                        }
                        catch (Exception ex)
                        {
                            // 刷盘失败：绝不能移除缓存中的 dirty 数据，宁可保留并警告
                            LogError($"[ ArchiveManager ] Failed to flush dirty key '{oldestKey}' in slot {slotId} during cache eviction: {ex.Message}. Keeping in cache to avoid data loss.");
                            // 跳出淘汰循环，让缓存略微超限
                            return;
                        }
                    }

                    slotCache.Remove(oldestKey);
                    totalCount--;
                    removed = true;
                    break;
                }

                // 防御：若所有槽位均为空但 totalCount 仍 > 0（极端情况），跳出避免死循环
                if (!removed) break;
            }
        }

        // 检查指定 key 是否处于 dirty 状态
        // Check whether a key is marked dirty.
        private bool IsDirty(int slotId, string key)
        {
            return _dirtyKeys.TryGetValue(slotId, out var set) && set.Contains(key);
        }

        // 移除指定 key 的缓存数据（删除 key 或槽位时调用，释放内存）
        // Remove cached data for a key (called when deleting a key or slot to free memory).
        private void RemoveCachedData(int slotId, string key)
        {
            if (_dataCache.TryGetValue(slotId, out var slotCache))
                slotCache.Remove(key);
        }

        // 自动保存循环：遍历脏 key，用缓存的数据重放保存
        // Auto-save loop: iterate dirty keys and replay saves using cached data.
        private async UniTask AutoSaveLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(Settings.autoSaveIntervalSeconds),
                        cancellationToken: ct);
                }
                catch (OperationCanceledException)
                {
                    return; // 正常停止
                }

                // 脏集合为空时本轮不会写盘（autoSaveOnlyDirty 开启时直接跳过，关闭时 FlushDirtyKeysAsync 也立即返回）。
                // 静默不写盘容易被误判成"自动保存失效"，因此进入空闲态时提示一次，有脏数据后复位。
                // Nothing is written when the dirty set is empty (skipped when autoSaveOnlyDirty is on; with it off
                // FlushDirtyKeysAsync also returns immediately). A silent no-op is easily mistaken for "auto-save is broken",
                // so log once when entering the idle state and reset it once there is dirty data again.
                bool nothingToWrite = _dirtyKeys.Count == 0;
                if (nothingToWrite)
                {
                    if (!_autoSaveIdleLogged)
                    {
                        _autoSaveIdleLogged = true;
                        Log($"[ ArchiveManager ] Auto-save idle: no dirty keys, nothing written this round (autoSaveOnlyDirty={Settings.autoSaveOnlyDirty}).");
                    }
                }
                else
                {
                    _autoSaveIdleLogged = false;
                }

                if (Settings.autoSaveOnlyDirty && nothingToWrite)
                    continue;

                // 先快照脏 key 列表，防止枚举过程中外部 MarkDirty 修改字典
                try
                {
                    await FlushDirtyKeysAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    LogError($"[ ArchiveManager ] Auto-save loop iteration failed: {ex.Message}");
                }
            }
        }

        // 遍历所有槽位的脏 key，从缓存取出数据重放保存。
        // 若缓存中没有数据（如仅调用 MarkDirty 而未先 Save/Load），跳过并保留 dirty 标记。
        // 关键修复：之前会在缓存缺失时静默 MarkClean 丢数据，现改为保留并要求用户补救。
        private async UniTask FlushDirtyKeysAsync(CancellationToken ct)
        {
            if (_dirtyKeys.Count == 0) return;

            // 快照：防止枚举过程中被 MarkDirty / MarkClean 修改
            var snapshot = new Dictionary<int, string[]>();
            foreach (var (slotId, keySet) in _dirtyKeys)
                snapshot[slotId] = new List<string>(keySet).ToArray();

            foreach (var (slotId, keys) in snapshot)
            {
                if (ct.IsCancellationRequested) return;

                if (!_dataCache.TryGetValue(slotId, out var slotCache))
                {
                    // 槽位缓存为空：所有属于该槽位的脏 key 都无法保存。
                    // 关键修复：保留 dirty 标记，绝不静默 MarkClean。
                    foreach (var key in keys)
                    {
                        LogError($"[ ArchiveManager ] Slot {slotId} key '{key}' marked dirty but slot cache is empty. Auto-save SKIPPED and dirty flag PRESERVED to prevent data loss. Use SaveToSlotAsync to provide data, or MarkDirtyWithData to provide current data.");
                    }

                    continue;
                }

                foreach (var key in keys)
                {
                    if (ct.IsCancellationRequested) return;

                    if (!slotCache.TryGetValue(key, out var cached))
                    {
                        // 关键修复：保留 dirty 标记，绝不静默 MarkClean。
                        LogError($"[ ArchiveManager ] Key '{key}' in slot {slotId} marked dirty but not in cache. Auto-save SKIPPED and dirty flag PRESERVED to prevent data loss. Use MarkDirtyWithData to provide current data.");
                        continue;
                    }

                    try
                    {
                        string json = JsonConvert.SerializeObject(cached, _jsonSettings);
                        byte[] raw = Encoding.UTF8.GetBytes(json);
                        await _provider.SaveRawAsync(slotId, key, raw, ct);
                        // 落盘成功后清脏标记
                        MarkClean(slotId, key);
                    }
                    catch (OperationCanceledException)
                    {
                        // 取消时不要 MarkClean，让下次循环重试
                        return;
                    }
                    catch (Exception ex)
                    {
                        // 写入失败：保留 dirty 标记，下次循环重试
                        LogError($"[ ArchiveManager ] Auto-save of key '{key}' in slot {slotId} failed: {ex.Message}. Dirty flag preserved for retry.");
                    }
                }
            }
        }

        // 同步刷盘:仅在 ISingleton.Quit 退出流程调用。
        // 关键设计:不走 UniTask,不依赖 PlayerLoop,直接调 provider.SaveRawSync()
        // 内部 FileStream + FileOptions.WriteThrough + Flush(true) 同步落盘。
        // 这是唯一不会触发 "Not yet completed" UniTask 死锁的退出路径。
        //
        // ⚠ 性能警告:PBKDF2 派生 10 万次迭代 + AES-256 加密 + 同步文件 I/O
        // 单个 key 大约 100-300ms;10 个 key 可能阻塞主线程 1-3 秒。
        // 但这是退出流程,可接受短时阻塞以保证数据安全。
        private int FlushDirtyKeysSync()
        {
            if (_provider == null) return 0;
            if (_dirtyKeys.Count == 0) return 0;

            int flushedCount = 0;
            int failedCount = 0;

            // 快照:防止枚举过程中被 MarkDirty / MarkClean 修改
            var snapshot = new List<KeyValuePair<int, string>>();
            foreach (var (slotId, keySet) in _dirtyKeys)
            foreach (var key in keySet)
                snapshot.Add(new KeyValuePair<int, string>(slotId, key));

            foreach (var pair in snapshot)
            {
                int slotId = pair.Key;
                string key = pair.Value;

                if (!_dataCache.TryGetValue(slotId, out var slotCache) ||
                    !slotCache.TryGetValue(key, out var cached))
                {
                    // 缓存缺失:保留 dirty 标记,等下次进程启动时用户补救
                    failedCount++;
                    LogError($"[ ArchiveManager ] Sync flush: key '{key}' in slot {slotId} not in cache. Dirty flag preserved.");
                    continue;
                }

                try
                {
                    string json = JsonConvert.SerializeObject(cached, _jsonSettings);
                    byte[] raw = Encoding.UTF8.GetBytes(json);
                    _provider.SaveRawSync(slotId, key, raw);
                    MarkClean(slotId, key);
                    flushedCount++;
                }
                catch (Exception ex)
                {
                    failedCount++;
                    LogError($"[ ArchiveManager ] Sync flush of key '{key}' in slot {slotId} failed: {ex.Message}. Dirty flag preserved for next session.");
                }
            }

            if (failedCount > 0)
            {
                // 退出刷盘失败必须用 Error 上报（enableLog 关闭时错误仍会输出）
                ArchiveLog.Error(
                    $"[ ArchiveManager ] Shutdown sync flush: {flushedCount} keys saved, {failedCount} FAILED. " +
                    "Dirty data remains only in memory and cannot be retried after quit.",
                    Settings);
            }
            else if (flushedCount > 0)
            {
                ArchiveLog.Log($"[ ArchiveManager ] Shutdown sync flush: {flushedCount} keys saved.", Settings);
            }

            // 注意:不在 finally 里清 _dataCache —— FlushAsync 公开 API 也用它,
            // 仅在 quit 流程中清掉 dirty 标记即可。
            // 实际在 ISingleton.Quit 之后 GameObject 会被 EFC 销毁,字段随对象释放。
            return failedCount;
        }

        #endregion

        #region Public — Provider

        /// <summary>
        /// 运行时替换存储后端（文件 / SQLite / 云端）。调用后立即生效，已有数据不会自动迁移。
        /// <para>Replace the storage backend at runtime (File / SQLite / Cloud).
        /// Takes effect immediately; existing data is not migrated automatically.</para>
        /// </summary>
        /// <param name="provider">新的存储后端实例
        /// <para>The new storage provider instance</para></param>
        public void SetProvider(IArchiveProvider provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (ReferenceEquals(provider, _provider)) return;

            // 旧 provider 持有资源（FileArchiveProvider 的 AES 实例、云客户端连接等），
            // 替换前必须释放，否则域重载/切换后端后泄漏。
            if (_provider != null)
            {
                try
                {
                    _provider.Dispose();
                }
                catch (Exception ex)
                {
                    LogWarning($"[ ArchiveManager ] Failed to dispose old archive provider: {ex.Message}");
                }
            }

            _provider = provider;
        }

        #endregion

        #region Public — Slot

        /// <summary>
        /// 创建新存档槽位（自动分配最小可用编号），并切换为当前激活槽位。
        /// <para>Create a new archive slot (auto-assigns the lowest free ID) and switch to it.</para>
        /// </summary>
        /// <param name="slotName">槽位名称（如 "主存档"）
        /// <para>Slot display name (e.g. "Main Save")</para></param>
        /// <param name="ct">取消令牌
        /// <para>Cancellation token</para></param>
        /// <returns>新创建的槽位编号
        /// <para>The newly created slot ID</para></returns>
        /// <exception cref="InvalidOperationException">所有槽位已满时抛出
        /// <para>Thrown when all slots are occupied</para></exception>
        public async UniTask<int> CreateSlotAsync(string slotName, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(slotName))
                throw new ArgumentException("Slot name cannot be empty.", nameof(slotName));

            int slotId = await FindFreeSlotIdAsync();
            if (slotId < 0)
                throw new InvalidOperationException($"All {Settings.maxSlots} slots are full. Delete a slot first.");
            if (slotId >= Settings.maxSlots)
                throw new InvalidOperationException(
                    $"Resolved slot id {slotId} is outside the valid range [0, {Settings.maxSlots}).");

            // FindFreeSlotIdAsync 会把"有物理目录但无有效 meta"的残留 ID 视为可回收。
            // 但残留目录可能只是 meta 损坏、存档数据仍完好：直接 DeleteSlotAsync(recursive)
            // 会永久删除数据且失去备份恢复机会。先探测是否有数据，有则拒绝复用该槽位。
            try
            {
                var residualKeys = await _provider.ListKeysAsync(slotId, ct);
                int unavailable = _provider is FileArchiveProvider fileProvider
                    ? fileProvider.GetUnavailableEntryCount(slotId)
                    : 0;
                if (residualKeys is { Length: > 0 } || unavailable > 0)
                {
                    throw new InvalidOperationException(
                        $"Slot {slotId} has residual data ({residualKeys?.Length ?? 0} readable keys, " +
                        $"{unavailable} legacy/unreadable files) but no valid meta. " +
                        "Refusing to reuse it to avoid permanent data loss. Remove or recover it manually.");
                }

                // 目录为空或仅含 meta/备份残留，安全清空
                await _provider.DeleteSlotAsync(slotId, ct);
            }
            catch (InvalidOperationException)
            {
                throw; // 上面主动抛出的保护性异常，必须让调用方知道创建失败
            }
            catch (Exception ex)
            {
                LogWarning($"[ ArchiveManager ] Failed to clean residual slot {slotId} before creation: {ex.Message}");
            }

            var meta = new ArchiveSlotMeta
            {
                slotId = slotId,
                slotName = slotName,
                progressDescription = "New Game",
                dataVersion = Settings.dataVersion,
                isValid = true
            };
            meta.SetCreatedNow();
            meta.SetModifiedNow();

            await _provider.SaveMetaAsync(meta, ct);

            // 返回前再校验一次：兜底保证写进 ActiveSlot 的编号始终合法。
            if (slotId < 0 || slotId >= Settings.maxSlots)
                throw new InvalidOperationException(
                    $"Resolved slot id {slotId} is outside the valid range [0, {Settings.maxSlots}).");

            ActiveSlot = slotId;
            return slotId;
        }

        /// <summary>
        /// 获取所有已存在的存档槽位元数据（用于存档选择界面）
        /// <para>Get metadata for all existing archive slots (used for save-selection UI)</para>
        /// </summary>
        /// <returns>槽位元数据数组
        /// <para>Array of slot metadata</para></returns>
        public async UniTask<ArchiveSlotMeta[]> GetAllSlotsAsync(CancellationToken ct = default)
        {
            var slots = await _provider.ListSlotsAsync(ct);
            if (slots == null || slots.Length == 0) return slots;

            var filtered = new List<ArchiveSlotMeta>(slots.Length);
            foreach (var slot in slots)
            {
                // 残留的 Slot_99/slot_meta.json 可能带着 isValid=true 被 provider 原样返回，
                // 这里必须过滤，避免上层拿越界 slotId 去设置 ActiveSlot 或标脏。
                if (slot.slotId < 0 || slot.slotId >= Settings.maxSlots)
                {
                    LogWarning($"[ ArchiveManager ] Ignoring out-of-range slot metadata: slotId={slot.slotId}, valid range [0, {Settings.maxSlots}).");
                    continue;
                }

                filtered.Add(slot);
            }

            return filtered.Count == slots.Length ? slots : filtered.ToArray();
        }

        /// <summary>
        /// 删除指定槽位及其所有存档数据
        /// <para>Delete a slot and all its archived data</para>
        /// </summary>
        /// <param name="slotId">要删除的槽位编号
        /// <para>ID of the slot to delete</para></param>
        /// <param name="ct">取消令牌
        /// <para>Cancellation token</para></param>
        public async UniTask DeleteSlotAsync(int slotId, CancellationToken ct = default)
        {
            if (slotId < 0 || slotId >= Settings.maxSlots)
                throw new ArgumentOutOfRangeException(nameof(slotId),
                    $"slotId must be in [0, {Settings.maxSlots - 1}], got {slotId}.");

            await _provider.DeleteSlotAsync(slotId, ct);
            _dirtyKeys.Remove(slotId);
            _dataCache.Remove(slotId);
        }

        #endregion

        #region Public — Save & Load

        /// <summary>
        /// 将数据保存到当前激活槽位
        /// <para>Save data to the currently active slot</para>
        /// </summary>
        /// <typeparam name="T">可序列化的数据类型
        /// <para>Serializable data type</para></typeparam>
        /// <param name="key">数据键名（如 "player_data"）
        /// <para>Data key name (e.g. "player_data")</para></param>
        /// <param name="data">要保存的数据对象
        /// <para>The data object to save</para></param>
        /// <param name="ct">取消令牌
        /// <para>Cancellation token</para></param>
        public async UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default)
        {
            await SaveToSlotAsync(ActiveSlot, key, data, ct);
        }

        /// <summary>
        /// 将数据保存到指定槽位
        /// <para>Save data to a specific slot</para>
        /// </summary>
        /// <typeparam name="T">可序列化的数据类型
        /// <para>Serializable data type</para></typeparam>
        /// <param name="slotId">目标槽位编号
        /// <para>Target slot ID</para></param>
        /// <param name="key">数据键名
        /// <para>Data key name</para></param>
        /// <param name="data">要保存的数据对象
        /// <para>The data object to save</para></param>
        /// <param name="ct">取消令牌
        /// <para>Cancellation token</para></param>
        public async UniTask SaveToSlotAsync<T>(int slotId, string key, T data, CancellationToken ct = default)
        {
            if (slotId < 0 || slotId >= Settings.maxSlots)
                throw new ArgumentOutOfRangeException(nameof(slotId),
                    $"slotId must be in [0, {Settings.maxSlots - 1}], got {slotId}.");
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be empty.", nameof(key));
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            string json = JsonConvert.SerializeObject(data, _jsonSettings);
            byte[] raw = Encoding.UTF8.GetBytes(json);
            await _provider.SaveRawAsync(slotId, key, raw, ct);

            // Meta 更新为 best-effort：数据已安全落盘，meta 失败不影响数据正确性
            try
            {
                await UpdateSlotMetaAfterSave(slotId);
            }
            catch (Exception ex)
            {
                LogWarning($"[ ArchiveManager ] Meta update for '{key}' in slot {slotId} failed: {ex.Message}. Data is safe, meta will be corrected on next save.");
            }

            // 保存成功后清除脏标记，避免用户既 Save 又 MarkDirty 时自动保存重复写一次
            MarkClean(slotId, key);

            CacheData(slotId, key, data);
        }

        /// <summary>
        /// 从当前激活槽位读取数据
        /// <para>Load data from the currently active slot</para>
        /// </summary>
        /// <typeparam name="T">反序列化的目标类型
        /// <para>Target type for deserialization</para></typeparam>
        /// <param name="key">数据键名
        /// <para>Data key name</para></param>
        /// <param name="ct">取消令牌
        /// <para>Cancellation token</para></param>
        /// <returns>反序列化后的数据对象
        /// <para>Deserialized data object</para></returns>
        /// <exception cref="KeyNotFoundException">键不存在时抛出
        /// <para>Thrown when the key does not exist</para></exception>
        public async UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default)
        {
            return await LoadFromSlotAsync<T>(ActiveSlot, key, ct);
        }

        /// <summary>
        /// 从指定槽位读取数据
        /// <para>Load data from a specific slot</para>
        /// </summary>
        /// <typeparam name="T">反序列化的目标类型
        /// <para>Target type for deserialization</para></typeparam>
        /// <param name="slotId">源槽位编号
        /// <para>Source slot ID</para></param>
        /// <param name="key">数据键名
        /// <para>Data key name</para></param>
        /// <param name="ct">取消令牌
        /// <para>Cancellation token</para></param>
        /// <returns>反序列化后的数据对象
        /// <para>Deserialized data object</para></returns>
        /// <exception cref="KeyNotFoundException">键不存在时抛出
        /// <para>Thrown when the key does not exist</para></exception>
        public async UniTask<T> LoadFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default)
        {
            if (slotId < 0 || slotId >= Settings.maxSlots)
                throw new ArgumentOutOfRangeException(nameof(slotId),
                    $"slotId must be in [0, {Settings.maxSlots - 1}], got {slotId}.");
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be empty.", nameof(key));

            // 关键修复：该 key 若有未保存修改（dirty），必须返回缓存中的最新对象，
            // 不能用磁盘上的旧数据覆盖 —— 否则 Load 会让 MarkDirty 后的修改静默丢失。
            if (IsDirty(slotId, key) &&
                _dataCache.TryGetValue(slotId, out var dirtySlot) &&
                dirtySlot.TryGetValue(key, out var cached) && cached is T cachedData)
                return cachedData;

            byte[] raw = await _provider.LoadRawAsync(slotId, key, ct);
            if (raw == null)
                throw new KeyNotFoundException($"Archive key '{key}' not found in slot {slotId}.");

            string json = Encoding.UTF8.GetString(raw);
            T data = JsonConvert.DeserializeObject<T>(json, _jsonSettings);

            // 关键修复：对值类型(struct)，不缓存。避免 MarkDirty 后读到的还是旧快照。
            // 引用类型(class)才缓存到 _dataCache，以便 MarkDirty + 自动保存重放。
            if (data != null && !typeof(T).IsValueType)
                CacheData(slotId, key, data);
            return data;
        }

        /// <summary>
        /// 从当前激活槽位读取数据，若键不存在则返回 default(T)
        /// <para>Load data from the active slot, returning default(T) if the key does not exist</para>
        /// </summary>
        public async UniTask<T> LoadOrDefaultAsync<T>(string key, CancellationToken ct = default)
        {
            return await LoadOrDefaultFromSlotAsync<T>(ActiveSlot, key, ct);
        }

        /// <summary>
        /// 从指定槽位读取数据，若键不存在则返回 default(T)
        /// <para>Load data from a specific slot, returning default(T) if the key does not exist</para>
        /// </summary>
        public async UniTask<T> LoadOrDefaultFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default)
        {
            try
            {
                return await LoadFromSlotAsync<T>(slotId, key, ct);
            }
            catch (KeyNotFoundException)
            {
                return default;
            }
            catch (ArchiveCorruptedException ex)
            {
                // 存档损坏（含备份也不可用）时按"安全加载"契约返回默认值，不让崩溃向上冒
                LogWarning($"[ ArchiveManager ] Corrupted archive for key '{key}' in slot {slotId}: {ex.Message}. Returning default.");
                return default;
            }
            catch (JsonException ex)
            {
                LogWarning($"[ ArchiveManager ] Invalid JSON for key '{key}' in slot {slotId}: {ex.Message}. Returning default.");
                return default;
            }
        }

        /// <summary>
        /// 从当前激活槽位读取数据，若不存在则创建默认值并自动保存
        /// <para>Load data from the active slot; if not found, create a default instance, save and return it</para>
        /// </summary>
        public async UniTask<T> LoadOrCreateAsync<T>(string key, CancellationToken ct = default) where T : new()
        {
            return await LoadOrCreateFromSlotAsync<T>(ActiveSlot, key, ct);
        }

        /// <summary>
        /// 从指定槽位读取数据，若不存在则创建默认值并自动保存
        /// <para>Load data from a specific slot; if not found, create a default instance, save and return it</para>
        /// </summary>
        /// <exception cref="ArchiveCorruptedException">条目存在但不可读（损坏/换盐）；原文件保留，不会重建默认档<para>Thrown when an existing entry is unreadable; the file is preserved.</para></exception>
        /// <exception cref="JsonException">条目可解密但 JSON 无效；原文件保留，不会重建默认档<para>Thrown when an existing entry has invalid JSON; the file is preserved.</para></exception>
        public async UniTask<T> LoadOrCreateFromSlotAsync<T>(int slotId, string key, CancellationToken ct = default)
            where T : new()
        {
            try
            {
                return await LoadFromSlotAsync<T>(slotId, key, ct);
            }
            catch (KeyNotFoundException)
            {
                return await CreateDefaultAndSaveAsync<T>(slotId, key, ct);
            }
            catch (ArchiveCorruptedException ex)
            {
                // B-01：条目存在但不可读时绝不静默重建默认档，明确失败并保留原文件。
                // 只有 KeyNotFoundException（确实不存在）才允许创建默认值。
                ArchiveLog.Error(
                    $"[ ArchiveManager ] Refusing to recreate unreadable archive for key '{key}' in slot {slotId}: " +
                    $"{ex.Message}. The existing file is preserved; repair or delete it explicitly.",
                    Settings);
                throw;
            }
            catch (JsonException ex)
            {
                // B-01：能解密但内容无法反序列化，同样视为“存在但不可读”，不覆盖原文件。
                ArchiveLog.Error(
                    $"[ ArchiveManager ] Refusing to recreate archive with invalid JSON for key '{key}' in slot {slotId}: " +
                    $"{ex.Message}. The existing file is preserved; repair or delete it explicitly.",
                    Settings);
                throw;
            }
        }

        // 仅在 key 确实不存在时创建默认值并写回；损坏/不可读条目不会走到这里
        // Create a default value and save only when the key truly does not exist; unreadable entries never reach here.
        private async UniTask<T> CreateDefaultAndSaveAsync<T>(int slotId, string key, CancellationToken ct)
            where T : new()
        {
            var data = new T();
            await SaveToSlotAsync(slotId, key, data, ct);
            return data;
        }

        #endregion

        #region Public — Operations

        /// <summary>
        /// 检查当前激活槽位中是否存在指定键的数据
        /// <para>Check whether a key exists in the active slot</para>
        /// </summary>
        public UniTask<bool> ExistsAsync(string key, CancellationToken ct = default)
            => _provider?.ExistsAsync(ActiveSlot, key, ct) ?? UniTask.FromResult(false);

        /// <summary>
        /// 从当前激活槽位删除指定键的数据
        /// <para>Delete a key from the active slot</para>
        /// </summary>
        /// <exception cref="KeyNotFoundException">
        /// key 不存在时抛出，不再静默成功。
        /// <para>Thrown when the key does not exist; deletion no longer succeeds silently.</para>
        /// </exception>
        public async UniTask DeleteKeyAsync(string key, CancellationToken ct = default)
        {
            // 顺序修正：先落盘删除，成功后才清脏标记与缓存。
            // 原实现先 MarkClean + RemoveCachedData，删除失败时未保存的修改会静默丢失且不会重试。
            if (_provider == null)
                return;

            await _provider.DeleteAsync(ActiveSlot, key, ct);
            MarkClean(ActiveSlot, key);
            RemoveCachedData(ActiveSlot, key);
        }

        /// <summary>
        /// 列出当前激活槽位中所有的键名
        /// <para>List all key names in the active slot</para>
        /// </summary>
        public UniTask<string[]> ListKeysAsync(CancellationToken ct = default)
            => _provider?.ListKeysAsync(ActiveSlot, ct) ?? UniTask.FromResult(Array.Empty<string>());

        /// <summary>
        /// 获取当前激活槽位中所有存档数据的总字节数
        /// <para>Get the total byte size of all archive data in the active slot</para>
        /// </summary>
        public UniTask<long> GetSlotSizeAsync(CancellationToken ct = default)
            => _provider?.GetSlotSizeAsync(ActiveSlot, ct) ?? UniTask.FromResult(0L);

        /// <summary>
        /// 强制刷新所有缓存到磁盘，并清空脏标记
        /// <para>Force-flush all caches to disk and clear dirty flags</para>
        /// </summary>
        public async UniTask FlushAsync(CancellationToken ct = default)
        {
            await FlushDirtyKeysAsync(ct);
            await _provider.FlushAsync(ct);
        }

        #endregion

        #region Public — Dirty

        /// <summary>
        /// 标记当前激活槽位的某条数据为脏（有未保存的变动）。自动保存会根据此标记决定是否写入。
        /// <para>Mark a key in the active slot as dirty. Auto-save uses this flag to decide whether to write.</para>
        /// <para>⚠ 对值类型(struct)，必须配合 MarkDirtyWithData 使用 —— 否则自动保存会读到旧快照。</para>
        /// </summary>
        public void MarkDirty(string key) => MarkDirty(ActiveSlot, key);

        /// <summary>
        /// 标记指定槽位的某条数据为脏（有未保存的变动）。
        /// 自动保存需要缓存中有对应数据引用 —— 请确保在 MarkDirty 之前已调用过 SaveAsync 或 LoadAsync，
        /// 或者使用 MarkDirtyWithData 同时传入当前数据。
        /// <para>Mark a key as dirty. Auto-save needs cached data — call SaveAsync/LoadAsync first,
        /// or use MarkDirtyWithData to provide current data directly.</para>
        /// <para>⚠ 对值类型(struct)，必须使用 MarkDirtyWithData —— struct 在 CacheData 中会装箱为副本，
        /// 后续修改原变量不会反映到缓存中。</para>
        /// </summary>
        public void MarkDirty(int slotId, string key)
        {
            // 越界槽位既不能进入脏标记，也不能被自动保存写盘。
            if (!ValidateSlotId(slotId, "MarkDirty")) return;

            if (!_dirtyKeys.ContainsKey(slotId))
                _dirtyKeys[slotId] = new HashSet<string>();
            _dirtyKeys[slotId].Add(key);
        }

        /// <summary>
        /// 标记当前激活槽位的某条数据为脏，同时更新缓存中的引用。
        /// 适用于"创建新数据对象后直接标记脏"的场景，无需先调用 SaveAsync。
        /// <para>Mark a key as dirty AND update the cached reference.
        /// Use this when you have a fresh data object that hasn't been saved yet.</para>
        /// </summary>
        public void MarkDirtyWithData<T>(string key, T data) => MarkDirtyWithData(ActiveSlot, key, data);

        /// <summary>
        /// 标记指定槽位的某条数据为脏，同时更新缓存中的引用。
        /// <para>Mark a key in a specific slot as dirty AND update the cached reference.</para>
        /// </summary>
        public void MarkDirtyWithData<T>(int slotId, string key, T data)
        {
            // 先校验再写缓存：越界槽位不应污染 _dataCache。
            if (!ValidateSlotId(slotId, "MarkDirtyWithData")) return;

            // 即便是 struct，也保存用户传入的最新值（这样 struct 也能正确走自动保存）
            CacheData(slotId, key, data);
            MarkDirty(slotId, key);
        }

        #endregion

        #region Public — Auto Save

        /// <summary>
        /// 启动自动保存（已内置在 Init 中自动调用）。间隔由 ArchiveConfig.autoSaveIntervalSeconds 控制。
        /// <para>Start the auto-save loop. Interval controlled by ArchiveConfig.autoSaveIntervalSeconds.</para>
        /// </summary>
        public void StartAutoSave()
        {
            StopAutoSave();
            if (Settings.autoSaveIntervalSeconds <= 0) return;
            _autoSaveCts = new CancellationTokenSource();
            AutoSaveLoopAsync(_autoSaveCts.Token).Forget();
        }

        /// <summary>
        /// 停止自动保存循环
        /// <para>Stop the auto-save loop</para>
        /// </summary>
        public void StopAutoSave()
        {
            _autoSaveCts?.Cancel();
            _autoSaveCts?.Dispose();
            _autoSaveCts = null;
        }

        #endregion
    }
}