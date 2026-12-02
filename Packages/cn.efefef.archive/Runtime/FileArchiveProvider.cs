/*
 * ================================================
 * Describe:      默认存档存储后端 —— 本地加密文件。
 *                每次写入：JSON序列化 → AES-256-CBC加密
 *                → HMAC-SHA256校验 → 临时文件 → 原子重命名。
 *                防止写入中断导致存档损坏。
 * Author:        Alvin5100
 * CreationTime:  2026-06-24 22:25:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-02 18:00:00
 * ScriptVersion: 0.5.0
 * Changelog:
 *   0.5.0  终审数据安全修复：
 *          - H-01：写入前对旧档做完整校验（解密 + HMAC），body 损坏/换盐不再判 Valid 后直接覆盖；
 *          - H-02：改为“先写临时文件成功 → 保留损坏现场 → 原子替换”，写失败不再让主文件消失；
 *          - H-03：写入加全局锁，SaveRawSync 与异步写串行；新增 WaitForPendingWrites 供退出流程等待；
 *          - B-01：槽位扫描识别 v1/文件名不匹配的遗留 v2 并按槽位告警；不可用条目不计入可复用槽位；
 *          - key 校验统一到读/写/删/Exists，并按完整路径 + 侧车后缀预算拦截 MAX_PATH 溢出；
 *          - DeleteAsync 不存在的 key 抛 KeyNotFoundException（公开行为变更）。
 *   0.4.0  按复审意见回修：
 *          - 文件名改为小写十六进制(UTF-8 key)，彻底消除大小写不敏感文件系统上的碰撞；
 *          - 写入侧校验 key 的 UTF-8 字节长度与可逆性，null key 统一按空 key 处理；
 *          - 区分“key 不匹配”与“头部损坏/被占用”：前者保留冲突副本并拒绝写入，
 *            损坏文件先隔离再允许重建，被占用则抛可重试的 IOException；
 *          - 冲突/隔离副本使用时间戳命名，不再覆盖已有 .bak；
 *          - ListKeys 跳过非 v2/不可读文件并按槽位告警一次，不再返回不可 round-trip 的假 key；
 *          - DeleteAsync 对不存在的 key 抛 KeyNotFoundException，不再静默成功。
 *   0.3.0  修复 ARC-01/ARC-02：
 *          - 文件名改为 base64url(UTF-8 key)，消除非法字符清洗导致的多对一碰撞；
 *          - 文件头内嵌原 key（格式 v2），ListKeysAsync 返回原 key，支持 round-trip；
 *          - 写入前校验目标文件内嵌 key，不一致则拒绝覆盖并保留 .bak，明确报错。
 *          注意：文件格式由 v1 升至 v2，旧格式不再支持，无自动迁移。
 *   0.2.0  安全加固：密钥派生移除设备 ID 绑定（换设备不再无法解密），校验和由裸 SHA256
 *          改为 HMAC-SHA256（密文篡改可被检出）。注意：此版本格式与 0.1.x 不兼容，旧存档需迁移。
 *   0.1.2  新增 SaveRawSync / SaveMetaSync / FlushSync 同步写入路径。
 *          退出时走这些同步方法,完全不依赖 PlayerLoop,避免 UniTask 死锁。
 *   0.1.1  增加 ScanSlotDirectoryIds 公共辅助,用于 FindFreeSlotIdAsync 防御残留目录。
 *          GetOrCreateKey 增加空设备 ID 防御,防止 SystemInfo 异常导致空密钥。
 *   0.1.0  首版
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.Archive
{
    /// <summary>
    /// 基于本地文件系统的存档 Provider。每项数据加密存储为 .arc 文件，采用"临时文件 + 原子重命名"防写入中断。
    /// <para>Local filesystem archive provider. Each entry stored as an encrypted .arc file with temp-file + atomic rename.</para>
    /// <para>文件结构：{root}/Slot_{id}/{lowercase-hex(UTF-8 key)}.arc（原 key 同时写入文件头用于校验）</para>
    /// <para>File header: [4B MAGIC][4B FORMAT_VERSION][4B keyLen][N B UTF-8 key][16B IV][4B len][N B ciphertext][32B HMAC-SHA256]</para>
    /// <para>key 约束：UTF-8 ≤ 100 字节，且“完整主档路径 + 40 字符临时候缀预算”≤ 259（Windows MAX_PATH）。
    /// 根路径较长时可用 key 会更短；超限在写盘/探测前抛 <see cref="ArgumentException"/>。</para>
    /// </summary>
    public class FileArchiveProvider : IArchiveProvider
    {
        private const uint FileMagic = 0x43524145; // "EARC" — 文件魔数标识

        private const int FileFormatVersion = 2; // 文件格式版本：v2 起文件头内嵌原 key

        // key 的 UTF-8 字节上限。100 字节 ≈ 100 个 ASCII / 33 个中文；
        // 实际可用长度还会被下面的完整路径预算进一步收紧（长 persistentDataPath 场景）。
        private const int MaxKeyBytes = 100;

        // Windows 传统 MAX_PATH=260（含结尾 \0）。所有路径（主档、临时档、冲突/隔离副本）都必须落在此预算内。
        private const int MaxFullPathLength = 259;

        // 为 ".conflict.<17位时间戳>_n.bak" 与 ".<32位guid>.tmp" 预留的路径长度。
        private const int PathSuffixReserve = 40;
        private const string ArchiveExtension = ".arc"; // 存档文件扩展名
        private const string BackupExtension = ".bak"; // 备份文件扩展名
        private const string MetaFile = "slot_meta.json"; // 槽位元数据文件名

        private const string FallbackSalt = "EF.Archive.DefaultSalt";

        // 严格 UTF-8 解码：文件头里的 key 若被篡改/损坏，宁可判定不可读也不返回替换字符造成的假 key
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

        // ListKeys 对非 v2/不可读文件的告警只按槽位输出一次，避免编辑器面板周期刷新刷屏
        private readonly object _scanWarnLock = new();
        private readonly HashSet<int> _nonV2WarnedSlots = new();

        private readonly string _rootPath; // 存档根目录
        private readonly ArchiveConfig _settings; // 全局配置引用

        private readonly byte[] _salt; // 加密盐值（作为 PBKDF2 密钥材料）

        // PBKDF2 的固定域分离常量：不绑定设备，换设备/重装后仍能解密自己的存档。
        private static readonly byte[] KeyDerivationSalt = Encoding.UTF8.GetBytes("EF.Archive.v2.KeyDerivation");
        private volatile byte[] _cachedKey; // 缓存的 AES 密钥
        private volatile byte[] _cachedMacKey; // 缓存的 HMAC-SHA256 密钥（与 AES 密钥同源但独立派生）
        private readonly object _keyLock = new(); // 保护密钥缓存的锁

        private readonly Aes _cachedAes = Aes.Create(); // 池化 AES 实例（减少 GC）

        // H-03：按 key 串行化写入（守卫校验 → 临时文件 → 备份轮转 → 原子替换）。
        // 用固定分片锁代替字典，避免 key 无限增长导致锁对象泄漏；不同 key 大多可并行，同 key 必串行。
        // SaveRawSync 与异步写共用同一分片，退出流程可安全等待在飞写完成。
        private const int WriteLockStripes = 64;
        private readonly SemaphoreSlim[] _writeLocks;
        private bool _disposed;

        /// <summary>
        /// 创建本地文件存档 Provider<para>Create a local file-based archive provider</para>
        /// </summary>
        /// <param name="settings">存档全局配置<para>Archive settings</para></param>
        public FileArchiveProvider(ArchiveConfig settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _rootPath = Path.Combine(Application.persistentDataPath, settings.fileStorageRoot);

            _writeLocks = new SemaphoreSlim[WriteLockStripes];
            for (int i = 0; i < _writeLocks.Length; i++)
                _writeLocks[i] = new SemaphoreSlim(1, 1);

            string salt = string.IsNullOrEmpty(settings.encryptionSalt)
                ? FallbackSalt
                : settings.encryptionSalt;
            _salt = Encoding.UTF8.GetBytes(salt);

            // 默认盐仅作示例值，所有未修改配置的存档共享它。这里只提示，不擅自更换默认值——
            // 更换会使已有存档的派生密钥改变、导致旧存档无法解密（需业务自行规划迁移）
            if (salt == FallbackSalt)
                ArchiveLog.Warning(
                    "[ FileArchiveProvider ] Using the default encryption salt. Configure a unique salt in ArchiveConfig for production. Changing it will make existing archives undecryptable; plan data migration first.",
                    settings);

            if (!Directory.Exists(_rootPath))
                Directory.CreateDirectory(_rootPath);
        }

        /// <summary>
        /// 扫描物理目录中所有 Slot_N 目录，返回解析出的 N 整数集合。
        /// 用于 ArchiveManager.FindFreeSlotIdAsync 防御 "目录存在但无有效 meta" 的残留场景。
        /// <para>Scan physical Slot_N directories and return parsed N integers.
        /// Used by ArchiveManager.FindFreeSlotIdAsync to recover from residual slot dirs without valid meta.</para>
        /// </summary>
        public HashSet<int> ScanSlotDirectoryIds()
        {
            var result = new HashSet<int>();
            if (!Directory.Exists(_rootPath)) return result;

            foreach (string dir in Directory.GetDirectories(_rootPath, "Slot_*"))
            {
                string name = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(name)) continue;
                if (name.Length < 6 || !name.StartsWith("Slot_", StringComparison.Ordinal)) continue;
                string idPart = name[5..];
                if (int.TryParse(idPart, out int id) && id >= 0)
                    result.Add(id);
            }

            return result;
        }

        #region IArchiveProvider Implementation

        /// <summary>
        /// 加密并写入一条存档数据<para>Encrypt and write an archive entry</para>
        /// </summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="key">数据键名<para>Data key name</para></param>
        /// <param name="data">已序列化的 JSON 字节<para>Serialized JSON bytes</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        public async UniTask SaveRawAsync(int slotId, string key, byte[] data,
            CancellationToken cancellationToken = default)
        {
            key ??= string.Empty;
            ValidateKey(slotId, key);

            // 全部写入逻辑放到线程池，并在 SaveCore 内持有该 key 的写锁：
            // 这样退出流程在主线程 WaitForPendingWrites / SaveRawSync 时不会被“等待主线程的 UniTask 续体”死锁。
            await UniTask.RunOnThreadPool(
                () => SaveCore(slotId, key, data),
                cancellationToken: cancellationToken);
        }

        /// <summary>
        /// 同步写入存档数据。<b>退出流程专用</b>，直接用 FileStream 同步写，不依赖 PlayerLoop。
        /// 与异步写入共用同一把 key 分片写锁，退出刷盘会等待在飞写完成。
        /// <para>Synchronous save. <b>For shutdown paths only</b> — shares the same write lock with async saves.</para>
        /// </summary>
        public void SaveRawSync(int slotId, string key, byte[] data)
        {
            key ??= string.Empty;
            ValidateKey(slotId, key);
            SaveCore(slotId, key, data);
        }

        /// <summary>
        /// 等待当前在飞的写入完成（退出流程使用）。返回时保证没有 SaveCore 持有写锁。
        /// <para>Waits until no in-flight save holds the provider write lock.</para>
        /// </summary>
        public void WaitForPendingWrites()
        {
            // 按固定顺序占用全部分片：任一分片被在飞写占用时会等待其释放；
            // 顺序一致可避免多个等待者之间互相死锁。
            foreach (var slim in _writeLocks)
            {
                slim.Wait();
            }

            foreach (var slim in _writeLocks)
            {
                slim.Release();
            }
        }

        // 写入核心：完整校验旧档 → 先写临时文件 → 成功后才保留/轮转旧档 → 最后原子替换。
        // 任何一步失败都不会让“唯一旧档”消失：主档只在最后一步被替换，损坏档在替换前已复制为侧车副本。
        private void SaveCore(int slotId, string key, byte[] data)
        {
            SemaphoreSlim keyLock = GetWriteLock(slotId, key);
            keyLock.Wait();
            try
            {
                EnsureSlotDirectory(slotId);
                string finalPath = GetArchivePath(slotId, key);

                // H-01：完整校验（解密 + HMAC），不仅看文件头；body 损坏/换盐也会被判 Corrupt
                ArchiveInspection oldState = InspectTargetForSave(
                    slotId, key, finalPath, out _, out int oldVersion);

                // H-02：先准备新数据到唯一临时文件，成功前绝不移动/覆盖旧主档
                byte[] encrypted = Encrypt(data);
                byte[] checksum = ComputeChecksum(key, encrypted);
                byte[] fileData = PackFile(key, encrypted, checksum);

                string tempPath = FileToolkit.CreateTempPath(finalPath);
                try
                {
                    WriteTempFile(tempPath, fileData);
                }
                catch
                {
                    FileToolkit.DeleteTempIfExists(tempPath);
                    throw;
                }

                try
                {
                    switch (oldState)
                    {
                        // 旧档损坏/旧格式：必须先把现场复制到时间戳侧车，再允许替换
                        case ArchiveInspection.Corrupt or ArchiveInspection.NotV2:
                        {
                            string quarantinePath = CreateSidecarPath(finalPath, "corrupt");
                            try
                            {
                                File.Copy(finalPath, quarantinePath, overwrite: false);
                            }
                            catch (Exception ex)
                            {
                                throw new IOException($"[ FileArchiveProvider ] 无法保留损坏/旧格式旧档 {finalPath}，本次写入已中止：{ex.Message}", ex);
                            }

                            ArchiveLog.Error(
                                $"[ FileArchiveProvider ] 旧档校验失败（v{oldVersion}），已保留现场为 {quarantinePath}，将写入新 v2 档：{finalPath}",
                                _settings);
                            break;
                        }
                        // 旧档可读且同 key：按配置维护备份链。备份失败不能阻断主数据落盘。
                        case ArchiveInspection.Valid when
                            _settings.enableAutoBackup && _settings.maxBackupCount > 0:
                            try
                            {
                                CleanupOldBackups(slotId, key);
                                File.Copy(finalPath, finalPath + BackupExtension, overwrite: true);
                            }
                            catch (Exception ex)
                            {
                                ArchiveLog.Error($"[ FileArchiveProvider ] 备份轮转失败，但主存档仍将继续写入 {finalPath}：{ex.Message}", _settings);
                            }

                            break;
                    }

                    // 最后一步：原子替换。失败时旧主档仍在，临时文件会被清理。
                    FileToolkit.ReplaceTempFile(tempPath, finalPath);
                }
                catch
                {
                    FileToolkit.DeleteTempIfExists(tempPath);
                    throw;
                }
            }
            finally
            {
                keyLock.Release();
            }
        }

        /// <summary>
        /// 读取并校验存档；主文件损坏时（若已启用备份）沿备份链回退并自愈
        /// <para>Loads and verifies an entry; falls back through backups on corruption when backups are enabled.</para>
        /// </summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="key">数据键名<para>Data key name</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>解密后的原始字节，不存在则返回 null<para>Decrypted raw bytes, or null if not found</para></returns>
        public async UniTask<byte[]> LoadRawAsync(int slotId, string key,
            CancellationToken cancellationToken = default)
        {
            key ??= string.Empty;
            ValidateKey(slotId, key);
            string path = GetArchivePath(slotId, key);

            if (!File.Exists(path))
                return null;

            byte[] fileData = await ReadAllBytesAsync(path, cancellationToken);
            try
            {
                return DecryptAndVerify(fileData, path, key);
            }
            catch (Exception mainEx) when (mainEx is ArchiveCorruptedException or CryptographicException)
            {
                // 主文件校验/解密失败：沿备份链找一个仍然有效的版本
                BackupRecovery recovery = await TryRecoverFromBackupAsync(path, key, cancellationToken);
                if (recovery == null)
                    throw; // 无有效备份，保持原有异常契约

                ArchiveLog.Warning($"[ FileArchiveProvider ] 主存档校验失败，已从备份恢复: {recovery.SourcePath}", _settings);

                // 自愈：用备份的原始字节原子替换损坏主文件。
                // 必须与 Save/Delete 共用同一 key 写锁，并把整个“检查 + 写入”放在线程池内：
                // 1) 避免自愈覆盖另一个在飞 Save 刚写入的新档；
                // 2) 不在 await 期间持锁，退出流程等待写锁时不会因 UniTask 续体依赖主线程而卡死。
                await UniTask.RunOnThreadPool(
                    () => HealFromBackup(slotId, key, path, recovery.RawFileData),
                    cancellationToken: cancellationToken);

                return recovery.Decrypted;
            }
        }

        // 主档自愈（线程池 + 同 key 写锁）。持锁后二次确认主档仍然不可用，
        // 防止读取期间另一个 Save 已写入新数据时，用旧备份把它覆盖回去。
        private void HealFromBackup(int slotId, string key, string path, byte[] rawFileData)
        {
            SemaphoreSlim keyLock = GetWriteLock(slotId, key);
            keyLock.Wait();
            try
            {
                ArchiveInspection current = InspectArchive(path, key, validateBody: true,
                    out _, out _);
                if (current is ArchiveInspection.Valid or ArchiveInspection.KeyMismatch)
                    return;

                FileToolkit.WriteAllBytesAtomic(path, rawFileData, keepTempOnFailure: true);
            }
            catch (Exception ex)
            {
                // 自愈失败不影响本次读取（数据已从备份恢复，下次读取仍会走备份链）
                ArchiveLog.Warning(
                    $"[ FileArchiveProvider ] 主存档自愈写入失败（不影响本次读取）: {ex.Message}",
                    _settings);
            }
            finally
            {
                keyLock.Release();
            }
        }

        // 备份恢复结果：解密数据、备份原始文件字节（用于自愈主文件）、来源路径
        private sealed class BackupRecovery
        {
            public byte[] Decrypted;
            public byte[] RawFileData;
            public string SourcePath;
        }

        /// <summary>
        /// 沿 .bak → .bak.1 → ... 备份链查找第一个通过校验的备份。
        /// <para>Walks the .bak → .bak.1 → ... chain and returns the first backup that passes verification.</para>
        /// </summary>
        private async UniTask<BackupRecovery> TryRecoverFromBackupAsync(string mainPath, string key,
            CancellationToken ct)
        {
            if (!_settings.enableAutoBackup || _settings.maxBackupCount <= 0)
                return null;

            int count = _settings.maxBackupCount;
            for (int i = 0; i < count; i++)
            {
                string backupPath = i == 0
                    ? mainPath + BackupExtension
                    : $"{mainPath}{BackupExtension}.{i}";

                if (!File.Exists(backupPath))
                    continue;

                try
                {
                    byte[] raw = await ReadAllBytesAsync(backupPath, ct);
                    byte[] decrypted = DecryptAndVerify(raw, backupPath, key);
                    return new BackupRecovery
                    {
                        Decrypted = decrypted,
                        RawFileData = raw,
                        SourcePath = backupPath
                    };
                }
                catch (Exception ex) when (ex is ArchiveCorruptedException || ex is CryptographicException)
                {
                    ArchiveLog.Warning(
                        $"[ FileArchiveProvider ] 备份 {backupPath} 不可用，继续尝试: {ex.Message}",
                        _settings);
                }
            }

            return null;
        }

        /// <summary>
        /// 检查存档文件是否存在<para>Check whether the archive file exists</para>
        /// </summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="key">数据键名<para>Data key name</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>存在返回 true<para>true if found</para></returns>
        public UniTask<bool> ExistsAsync(int slotId, string key,
            CancellationToken cancellationToken = default)
        {
            key ??= string.Empty;
            ValidateKey(slotId, key);
            string path = GetArchivePath(slotId, key);

            // 十六进制文件名是单射，路径本身已唯一对应 key。
            // 文件存在但头部损坏/旧格式/被占用时仍视为“存在”（只是不可读），
            // 避免 Exists=false 与 Load/Save 行为互相矛盾。
            ArchiveInspection state = InspectArchive(path, key, validateBody: false,
                out string storedKey, out _);
            return state switch
            {
                ArchiveInspection.Missing => UniTask.FromResult(false),
                ArchiveInspection.KeyMismatch => UniTask.FromResult(false),
                ArchiveInspection.Valid => UniTask.FromResult(
                    string.Equals(storedKey, key, StringComparison.Ordinal)),
                _ => UniTask.FromResult(true)
            };
        }

        /// <summary>删除存档文件及其所有备份<para>Delete the archive file and all its backups</para></summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="key">数据键名<para>Data key name</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <exception cref="KeyNotFoundException">目标 key 不存在时抛出（不再静默成功）<para>Thrown when the key does not exist; no longer silent.</para></exception>
        public UniTask DeleteAsync(int slotId, string key,
            CancellationToken cancellationToken = default)
        {
            key ??= string.Empty;
            ValidateKey(slotId, key);
            string path = GetArchivePath(slotId, key);

            SemaphoreSlim keyLock = GetWriteLock(slotId, key);
            keyLock.Wait();
            try
            {
                ArchiveInspection state = InspectArchive(path, key, validateBody: false,
                    out string storedKey, out _);
                switch (state)
                {
                    case ArchiveInspection.Missing:
                        // 目标不存在不能静默成功，否则上层删除 UI/状态机会误判
                        throw new KeyNotFoundException(
                            $"[ FileArchiveProvider ] Archive key '{key}' not found in slot {slotId}.");

                    case ArchiveInspection.KeyMismatch:
                        // 十六进制命名下正常不会发生；若出现说明文件被手工替换/复制，拒绝误删
                        throw new InvalidOperationException(
                            $"[ FileArchiveProvider ] 拒绝删除 {path}：文件内嵌 key '{storedKey}' 与请求 key '{key}' 不一致。");

                    case ArchiveInspection.IOError:
                        throw new IOException(
                            $"[ FileArchiveProvider ] 无法读取 {path}，删除中止（文件可能被占用），请重试。");
                }

                // Valid（同 key）/ NotV2 / Corrupt：路径由当前 key 唯一确定，损坏档也允许清理
                if (File.Exists(path))
                    File.Delete(path);

                // 删除 .bak（最新备份）
                string backupPath = path + BackupExtension;
                if (File.Exists(backupPath))
                    File.Delete(backupPath);

                // 删除编号备份 .bak.1 ~ .bak.(maxBackupCount-1)
                for (int i = 1; i < _settings.maxBackupCount; i++)
                {
                    string numberedBak = $"{path}{BackupExtension}.{i}";
                    if (File.Exists(numberedBak))
                        File.Delete(numberedBak);
                }
            }
            finally
            {
                keyLock.Release();
            }

            return UniTask.CompletedTask;
        }

        /// <summary>删除整个槽位目录<para>Delete the entire slot directory</para></summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        public UniTask DeleteSlotAsync(int slotId, CancellationToken cancellationToken = default)
        {
            string slotDir = GetSlotDirectory(slotId);
            if (Directory.Exists(slotDir))
                Directory.Delete(slotDir, recursive: true);

            return UniTask.CompletedTask;
        }

        /// <summary>列出槽位中所有 .arc 文件对应的<b>原始 key</b><para>List the original keys stored in all .arc files in the slot</para></summary>
        /// <remarks>
        /// 非 v2 / 头部损坏 / 文件名与 key 不匹配的文件无法保证 key round-trip，会被跳过并按槽位告警一次，
        /// 不会返回文件名之类的假 key。
        /// <para>Non-v2/corrupt files are skipped (and warned once per slot) because their keys cannot round-trip.</para>
        /// </remarks>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>可 round-trip 的原始 key 数组<para>Array of round-trippable original key names</para></returns>
        public UniTask<string[]> ListKeysAsync(int slotId, CancellationToken cancellationToken = default)
        {
            ScanSlotEntries(slotId, out string[] keys, out List<string> unavailable);

            // 无法还原原 key 的条目一律不返回假 key（文件名无法 round-trip），按槽位明确告警一次
            if (unavailable.Count > 0)
                WarnUnavailableFilesOnce(slotId, unavailable);

            return UniTask.FromResult(keys);
        }

        /// <summary>
        /// 扫描槽位中“存在但不可用”的 .arc 文件数量（v1 旧格式、头部/body 损坏、文件名与内嵌 key 不一致）。
        /// 供 ArchiveManager 判断残留槽位是否可安全复用；非 IArchiveProvider 契约，仅文件 Provider 提供。
        /// <para>Counts existing-but-unusable .arc files (legacy/corrupt/filename-key mismatch).</para>
        /// </summary>
        public int GetUnavailableEntryCount(int slotId)
        {
            ScanSlotEntries(slotId, out _, out List<string> unavailable);
            return unavailable.Count;
        }

        // 槽位扫描：完整校验每个 .arc（解密 + HMAC），只返回可 round-trip 的 key；
        // 其余条目按“不可用”收集，供 ListKeys 告警和残留槽位判断。
        private void ScanSlotEntries(int slotId, out string[] keys, out List<string> unavailable)
        {
            unavailable = new List<string>();
            string slotDir = GetSlotDirectory(slotId);
            if (!Directory.Exists(slotDir))
            {
                keys = Array.Empty<string>();
                return;
            }

            string[] files = GetArchiveFiles(slotDir);
            var keyList = new List<string>(files.Length);
            foreach (string file in files)
            {
                // H-01/M-02：body 损坏或换盐导致的不可解密不能被当作“看得到”的 key
                ArchiveInspection state = InspectArchive(file, null, validateBody: true,
                    out string originalKey, out int version);
                switch (state)
                {
                    // 文件名必须与 key 的新编码一致，否则该 key 无法通过 Load/Delete 的路径回查
                    // 用 Ordinal 精确比较：在大小写敏感文件系统（Linux）上，大小写不同的文件名无法被 Load 回查
                    case ArchiveInspection.Valid when string.Equals(
                        Path.GetFileNameWithoutExtension(file),
                        EncodeKeyToFileName(originalKey),
                        StringComparison.Ordinal):
                        keyList.Add(originalKey);
                        break;
                    case ArchiveInspection.Valid:
                        unavailable.Add($"{Path.GetFileName(file)} (filename/key mismatch)");
                        break;
                    case ArchiveInspection.NotV2:
                        unavailable.Add($"{Path.GetFileName(file)} (v{version})");
                        break;
                    default:
                        unavailable.Add(Path.GetFileName(file));
                        break;
                }
            }

            keys = keyList.ToArray();
        }

        /// <summary>计算槽位中所有存档文件的总大小<para>Calculate total size of all archive files in the slot</para></summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>总字节数<para>Total size in bytes</para></returns>
        public UniTask<long> GetSlotSizeAsync(int slotId, CancellationToken cancellationToken = default)
        {
            string slotDir = GetSlotDirectory(slotId);
            if (!Directory.Exists(slotDir))
                return UniTask.FromResult(0L);

            long totalSize = 0;
            foreach (string file in GetArchiveFiles(slotDir))
                totalSize += new FileInfo(file).Length;

            return UniTask.FromResult(totalSize);
        }

        /// <summary>文件存储无需额外刷新<para>File storage requires no extra flush</para></summary>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        public UniTask FlushAsync(CancellationToken cancellationToken = default)
        {
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 同步刷盘占位（FileStream.WriteThrough + Flush(true) 已在 SaveRawSync / SaveMetaSync 中完成），
        /// <b>退出流程专用</b>。
        /// <para>Synchronous flush no-op. WriteThrough + Flush(true) already done in SaveRawSync/SaveMetaSync.
        /// <b>For shutdown paths only</b>.</para>
        /// </summary>
        public void FlushSync()
        {
            // File 写入已经在 SaveRawSync/SaveMetaSync 中通过 FileOptions.WriteThrough + Flush(true) 落盘
        }

        #endregion

        #region Slot Meta

        /// <summary>
        /// 保存槽位元数据（JSON 明文）<para>Save slot metadata (plain JSON)</para>
        /// </summary>
        /// <param name="meta">槽位元数据<para>Slot metadata</para></param>
        /// <param name="ct">取消令牌<para>Cancellation token</para></param>
        public async UniTask SaveMetaAsync(ArchiveSlotMeta meta, CancellationToken ct = default)
        {
            string slotDir = GetSlotDirectory(meta.slotId);
            if (!Directory.Exists(slotDir))
                Directory.CreateDirectory(slotDir);

            string metaPath = Path.Combine(slotDir, MetaFile);
            string json = JsonUtility.ToJson(meta, prettyPrint: true);
            byte[] data = Encoding.UTF8.GetBytes(json);

            string tempPath = FileToolkit.CreateTempPath(metaPath);
            try
            {
                await WriteAllBytesAsync(tempPath, data, ct);
                FileToolkit.ReplaceTempFile(tempPath, metaPath);
            }
            catch
            {
                FileToolkit.DeleteTempIfExists(tempPath);
                throw;
            }
        }

        /// <summary>
        /// 同步保存槽位元数据。<b>退出流程专用</b>，不依赖 PlayerLoop。
        /// <para>Synchronous save metadata. <b>For shutdown paths only</b>.</para>
        /// </summary>
        public void SaveMetaSync(ArchiveSlotMeta meta)
        {
            string slotDir = GetSlotDirectory(meta.slotId);
            if (!Directory.Exists(slotDir))
                Directory.CreateDirectory(slotDir);

            string metaPath = Path.Combine(slotDir, MetaFile);
            string json = JsonUtility.ToJson(meta, prettyPrint: true);
            byte[] data = Encoding.UTF8.GetBytes(json);

            // 统一原子写（退出流程同步专用）
            FileToolkit.WriteAllBytesAtomic(metaPath, data, keepTempOnFailure: true);
        }

        /// <summary>
        /// 读取槽位元数据<para>Load slot metadata</para>
        /// </summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="ct">取消令牌<para>Cancellation token</para></param>
        /// <returns>元数据，不存在则返回 null<para>Metadata, or null if not found</para></returns>
        public async UniTask<ArchiveSlotMeta?> LoadMetaAsync(int slotId, CancellationToken ct = default)
        {
            string metaPath = Path.Combine(GetSlotDirectory(slotId), MetaFile);
            if (!File.Exists(metaPath))
                return null;

            byte[] data = await ReadAllBytesAsync(metaPath, ct);
            string json = Encoding.UTF8.GetString(data);
            return JsonUtility.FromJson<ArchiveSlotMeta>(json);
        }

        /// <summary>
        /// 列出所有有效的存档槽位（异步，文件 I/O 放在线程池）。
        /// <para>List all valid archive slots asynchronously.</para>
        /// </summary>
        public async UniTask<ArchiveSlotMeta[]> ListSlotsAsync(CancellationToken ct = default)
        {
            return await UniTask.RunOnThreadPool(ListSlotsSync, cancellationToken: ct);
        }

        /// <summary>
        /// 列出所有有效的存档槽位元数据（同步实现，内部使用）。
        /// <para>List all valid archive slot metadata synchronously (internal).</para>
        /// </summary>
        private ArchiveSlotMeta[] ListSlotsSync()
        {
            if (!Directory.Exists(_rootPath))
                return Array.Empty<ArchiveSlotMeta>();

            var dirs = Directory.GetDirectories(_rootPath, "Slot_*");
            var result = new System.Collections.Generic.List<ArchiveSlotMeta>();

            foreach (string dir in dirs)
            {
                string metaPath = Path.Combine(dir, MetaFile);
                if (!File.Exists(metaPath))
                    continue;

                try
                {
                    string json = File.ReadAllText(metaPath, Encoding.UTF8);
                    var meta = JsonUtility.FromJson<ArchiveSlotMeta>(json);
                    if (meta.isValid)
                        result.Add(meta);
                }
                catch (Exception ex)
                {
                    ArchiveLog.Warning($"[ FileArchiveProvider ] Failed to read slot meta '{metaPath}': {ex.Message}",
                        _settings);
                }
            }

            return result.ToArray();
        }

        #endregion

        #region Internal: Encryption

        // 派生 AES 密钥与 HMAC 密钥（PBKDF2 + 盐值，缓存复用，线程安全）
        // 安全修复：不再绑定 SystemInfo.deviceUniqueIdentifier —— 设备 ID 换机/重装会变，
        // 导致旧存档永久无法解密。改以配置的加密盐作为密钥材料、固定域常量作 PBKDF2 salt，
        // 派生结果只取决于配置；一次派生足够字节，前段作 AES 密钥、后段作独立 HMAC 密钥
        // （加解密与认证使用不同密钥材料，避免密钥复用）。
        private byte[] GetOrCreateKey()
        {
            if (_cachedKey != null)
                return _cachedKey;

            lock (_keyLock)
            {
                if (_cachedKey != null)
                    return _cachedKey;

                int aesKeyBytes = (int)_settings.aesKeySize / 8;
                const int macKeyBytes = 32; // HMAC-SHA256 密钥长度
                using var derive = new Rfc2898DeriveBytes(
                    _salt,
                    KeyDerivationSalt,
                    _settings.pbkdf2Iterations,
                    HashAlgorithmName.SHA256);

                byte[] all = derive.GetBytes(aesKeyBytes + macKeyBytes);
                // 先后台填好两个局部数组，再按 _cachedMacKey → _cachedKey 顺序发布。
                // _cachedKey 是"发布旗标"：无锁快路径只在它非 null 时才返回，此时 MAC 密钥已就绪。
                // 若先发布 _cachedKey 再填内容，并发线程可能拿到全 0 的 key 或 null 的 MAC key，
                // 写出永久无法读取的存档。
                var aesKey = new byte[aesKeyBytes];
                Buffer.BlockCopy(all, 0, aesKey, 0, aesKeyBytes);
                var macKey = new byte[macKeyBytes];
                Buffer.BlockCopy(all, aesKeyBytes, macKey, 0, macKeyBytes);
                Array.Clear(all, 0, all.Length); // 清零含完整密钥材料的临时数组（兼容 .NET Standard 2.1）
                _cachedMacKey = macKey; // 先发布 MAC 密钥
                _cachedKey = aesKey; // 最后发布旗标
                return aesKey;
            }
        }

        // 获取 HMAC 密钥：与 AES 密钥在同一次 PBKDF2 派生中产生
        private byte[] GetOrCreateMacKey()
        {
            GetOrCreateKey();
            // GetOrCreateKey 保证 _cachedKey 发布时 _cachedMacKey 已就绪
            return _cachedMacKey ?? throw new InvalidOperationException("HMAC key not initialized.");
        }

        // AES-256-CBC 加密，返回 IV + 密文（复用缓存的 Aes 实例）
        private byte[] Encrypt(byte[] plaintext)
        {
            byte[] key = GetOrCreateKey();

            lock (_cachedAes)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(FileArchiveProvider));

                _cachedAes.KeySize = (int)_settings.aesKeySize;
                _cachedAes.Key = key;
                _cachedAes.Mode = CipherMode.CBC;
                _cachedAes.Padding = PaddingMode.PKCS7;
                _cachedAes.GenerateIV();

                using var encryptor = _cachedAes.CreateEncryptor();
                byte[] ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);

                byte[] result = new byte[_cachedAes.IV.Length + ciphertext.Length];
                Buffer.BlockCopy(_cachedAes.IV, 0, result, 0, _cachedAes.IV.Length);
                Buffer.BlockCopy(ciphertext, 0, result, _cachedAes.IV.Length, ciphertext.Length);

                return result;
            }
        }

        #endregion

        #region Internal: Decryption & Verification

        // 解析文件头 → 校验内嵌 key → 验证 HMAC-SHA256 → 解密，失败时抛出 ArchiveCorruptedException
        private byte[] DecryptAndVerify(byte[] fileData, string filePath, string expectedKey)
        {
            expectedKey ??= string.Empty;

            // 最小长度对应 keyLen == 0（虽然正常 key 非空），用于防御截断文件
            if (fileData.Length < 12 + 16 + 4 + 32)
                throw new ArchiveCorruptedException(filePath, "File too small to contain valid header.");

            uint magic = BitConverter.ToUInt32(fileData, 0);
            if (magic != FileMagic)
                throw new ArchiveCorruptedException(filePath, $"Invalid magic number: 0x{magic:X8}");

            int version = BitConverter.ToInt32(fileData, 4);
            if (version != FileFormatVersion)
                throw new ArchiveCorruptedException(filePath,
                    $"Unsupported archive format version: {version}. Expected {FileFormatVersion}.");

            int keyLen = BitConverter.ToInt32(fileData, 8);
            if (keyLen < 0 || keyLen > MaxKeyBytes)
                throw new ArchiveCorruptedException(filePath, $"Invalid key length: {keyLen}");

            int ivOffset = 12 + keyLen;
            // 用 long 计算，避免损坏文件把长度字段设成接近 int.MaxValue 时加法回绕为负、绕过检查
            if ((long)ivOffset + 16 + 4 + 32 > fileData.Length)
                throw new ArchiveCorruptedException(filePath, "Truncated file header.");

            string storedKey;
            try
            {
                storedKey = keyLen == 0 ? string.Empty : StrictUtf8.GetString(fileData, 12, keyLen);
            }
            catch (DecoderFallbackException)
            {
                throw new ArchiveCorruptedException(filePath, "Stored key is not valid UTF-8.");
            }

            // ARC-01：文件头 key 与请求 key 不一致说明撞名（如大小写不敏感文件系统），绝不能把别人的数据当成自己的
            if (!string.Equals(storedKey, expectedKey, StringComparison.Ordinal))
                throw new ArchiveCorruptedException(filePath,
                    $"Stored key '{storedKey}' does not match requested key '{expectedKey}' (filename collision).");

            int dataLen = BitConverter.ToInt32(fileData, ivOffset + 16);
            long required = (long)ivOffset + 16 + 4 + dataLen + 32;
            if (dataLen <= 0 || required > fileData.Length)
                throw new ArchiveCorruptedException(filePath, $"Invalid data length: {dataLen}");

            byte[] iv = new byte[16];
            Buffer.BlockCopy(fileData, ivOffset, iv, 0, 16);

            byte[] cipherOnly = new byte[dataLen];
            Buffer.BlockCopy(fileData, ivOffset + 20, cipherOnly, 0, dataLen);

            byte[] expectedChecksum = new byte[32];
            Buffer.BlockCopy(fileData, ivOffset + 20 + dataLen, expectedChecksum, 0, 32);

            // 校验和覆盖 key + IV + 密文，与写入时一致
            byte[] keyBytes = new byte[keyLen];
            if (keyLen > 0)
                Buffer.BlockCopy(fileData, 12, keyBytes, 0, keyLen);

            byte[] ivPlusCipher = new byte[16 + dataLen];
            Buffer.BlockCopy(iv, 0, ivPlusCipher, 0, 16);
            Buffer.BlockCopy(cipherOnly, 0, ivPlusCipher, 16, dataLen);

            byte[] actualChecksum = ComputeChecksum(keyBytes, ivPlusCipher);
            if (!ConstantTimeEquals(actualChecksum, expectedChecksum))
                throw new ArchiveCorruptedException(filePath,
                    "HMAC-SHA256 checksum mismatch. File may be corrupted or tampered.");

            // 密钥/配置变更后 TransformFinalBlock 会抛原始 CryptographicException；
            // 统一包装为 ArchiveCorruptedException，让调用方能用单一异常类型处理损坏存档。
            try
            {
                return Decrypt(cipherOnly, iv);
            }
            catch (CryptographicException ex)
            {
                throw new ArchiveCorruptedException(filePath,
                    "Decryption failed (key/salt mismatch or invalid padding).", ex);
            }
        }

        // AES-256-CBC 解密（复用缓存的 Aes 实例）
        private byte[] Decrypt(byte[] ciphertext, byte[] iv)
        {
            byte[] key = GetOrCreateKey();

            lock (_cachedAes)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(FileArchiveProvider));

                _cachedAes.KeySize = (int)_settings.aesKeySize;
                _cachedAes.Key = key;
                _cachedAes.Mode = CipherMode.CBC;
                _cachedAes.Padding = PaddingMode.PKCS7;
                _cachedAes.IV = iv;

                using var decryptor = _cachedAes.CreateDecryptor();
                return decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
            }
        }

        #endregion

        #region Internal: File Format

        // 封装文件：[MAGIC 4B][VERSION 4B][keyLen 4B][UTF-8 key N B][IV 16B][cipherLen 4B][密文][HMAC-SHA256 32B]
        private byte[] PackFile(string key, byte[] encrypted, byte[] checksum)
        {
            byte[] keyBytes = Encoding.UTF8.GetBytes(key ?? string.Empty);
            int ivOffset = 12 + keyBytes.Length;

            byte[] iv = new byte[16];
            Buffer.BlockCopy(encrypted, 0, iv, 0, 16);

            int cipherLen = encrypted.Length - 16;
            byte[] cipherOnly = new byte[cipherLen];
            Buffer.BlockCopy(encrypted, 16, cipherOnly, 0, cipherLen);

            byte[] result = new byte[ivOffset + 16 + 4 + cipherLen + 32];
            Buffer.BlockCopy(BitConverter.GetBytes(FileMagic), 0, result, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(FileFormatVersion), 0, result, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(keyBytes.Length), 0, result, 8, 4);
            if (keyBytes.Length > 0)
                Buffer.BlockCopy(keyBytes, 0, result, 12, keyBytes.Length);
            Buffer.BlockCopy(iv, 0, result, ivOffset, 16);
            Buffer.BlockCopy(BitConverter.GetBytes(cipherLen), 0, result, ivOffset + 16, 4);
            Buffer.BlockCopy(cipherOnly, 0, result, ivOffset + 20, cipherLen);
            Buffer.BlockCopy(checksum, 0, result, ivOffset + 20 + cipherLen, 32);

            return result;
        }

        #endregion

        #region Internal: Checksum

        // HMAC-SHA256 消息认证码：带密钥，攻击者篡改密文后无法在不知密钥的情况下重算有效校验值。
        // 安全修复：原实现用裸 SHA256，校验和不含任何秘密，篡改者可改密文并重算哈希绕过完整性校验。
        // v2 起校验范围包含文件头中的 key，防止 key 被单独篡改。
        private byte[] ComputeChecksum(string key, byte[] encrypted)
            => ComputeChecksum(Encoding.UTF8.GetBytes(key ?? string.Empty), encrypted);

        private byte[] ComputeChecksum(byte[] keyBytes, byte[] data)
        {
            using var hmac = new HMACSHA256(GetOrCreateMacKey());

            if (keyBytes == null || keyBytes.Length == 0)
                return hmac.ComputeHash(data);

            byte[] buffer = new byte[keyBytes.Length + data.Length];
            Buffer.BlockCopy(keyBytes, 0, buffer, 0, keyBytes.Length);
            Buffer.BlockCopy(data, 0, buffer, keyBytes.Length, data.Length);
            return hmac.ComputeHash(buffer);
        }

        // 常量时间比较（防时序攻击）
        private static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];

            return diff == 0;
        }

        #endregion

        #region Internal: File I/O

        // 同步写入临时文件并强制落盘（WriteThrough + Flush(true)）。
        // SaveCore 运行在线程池；先写临时文件，成功后才允许替换主档。
        private static void WriteTempFile(string path, byte[] data)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write,
                FileShare.None, bufferSize: 4096, options: FileOptions.WriteThrough);
            fs.Write(data, 0, data.Length);
            fs.Flush(true);
        }

        // 异步写入全部字节到指定路径（WriteThrough + Flush(true) 与同步路径/FileToolkit 对齐落盘强度）
        private async UniTask WriteAllBytesAsync(string path, byte[] data, CancellationToken ct)
        {
            await UniTask.RunOnThreadPool(() =>
            {
                using var fs = new FileStream(path, FileMode.Create, FileAccess.Write,
                    FileShare.None, bufferSize: 4096,
                    options: FileOptions.WriteThrough | FileOptions.Asynchronous);
                fs.Write(data, 0, data.Length);
                fs.Flush(true); // flushToDisk = true
            }, cancellationToken: ct);
        }

        // 异步读取指定路径的全部字节（循环读取，防止部分读取）
        private async UniTask<byte[]> ReadAllBytesAsync(string path, CancellationToken ct)
        {
            return await UniTask.RunOnThreadPool(() =>
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, bufferSize: 4096, useAsync: true);
                byte[] result = new byte[fs.Length];
                int offset = 0;
                int remaining = result.Length;
                while (remaining > 0)
                {
                    int read = fs.Read(result, offset, remaining);
                    if (read == 0) throw new EndOfStreamException($"Unexpected end of file: {path}");
                    offset += read;
                    remaining -= read;
                }

                return result;
            }, cancellationToken: ct);
        }

        #endregion

        #region Internal: Path Helpers

        // 获取槽位目录路径
        private string GetSlotDirectory(int slotId)
            => Path.Combine(_rootPath, $"Slot_{slotId}");

        // 确保指定槽位的存储目录存在
        private void EnsureSlotDirectory(int slotId)
        {
            string dir = GetSlotDirectory(slotId);
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }

        // 取 key 对应的写锁分片。同一 (slot, key) 必落到同一分片，从而串行化；
        // 不同 key 即便偶发落到同一分片也只会退化为串行，不影响正确性。
        private SemaphoreSlim GetWriteLock(int slotId, string key)
        {
            unchecked
            {
                int hash = slotId * 397;
                hash ^= StringComparer.Ordinal.GetHashCode(key ?? string.Empty);
                return _writeLocks[(hash & int.MaxValue) % WriteLockStripes];
            }
        }

        // 获取存档文件的完整路径。
        // ARC-01：文件名使用小写十六进制(UTF-8 key)。十六进制字符集只有 [0-9a-f]，
        // 不同 key 的编码在大小写不敏感文件系统上也不会相同，彻底消除 "\0" vs "h" 这类碰撞。
        private string GetArchivePath(int slotId, string key)
            => Path.Combine(GetSlotDirectory(slotId), EncodeKeyToFileName(key) + ArchiveExtension);

        // 小写十六进制编码。空 key 用 "-" 占位（"-" 不属于十六进制字符集，不会与任何非空 key 碰撞）。
        // 十六进制只含 [0-9a-f]，不存在大小写差异，也不可能是 CON/NUL 等 Windows 设备保留名。
        private static string EncodeKeyToFileName(string key)
        {
            if (string.IsNullOrEmpty(key))
                return "-";

            byte[] bytes = Encoding.UTF8.GetBytes(key);
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        // key 入口校验（读/写/删/Exists 共用）：
        // 1) UTF-8 字节长度 ≤ MaxKeyBytes；2) UTF-8 必须可逆；3) 完整路径（含临时/侧车后缀预算）不得超 MAX_PATH。
        private void ValidateKey(int slotId, string key)
        {
            key ??= string.Empty;
            byte[] bytes = Encoding.UTF8.GetBytes(key);

            if (bytes.Length > MaxKeyBytes)
                throw new ArgumentException(
                    $"Archive key is too long: {bytes.Length} UTF-8 bytes (max {MaxKeyBytes}).", nameof(key));

            // 含孤立代理项等非法 UTF-16 时，UTF-8 编码会替换为 U+FFFD，读回后与原文不等
            string roundTrip = Encoding.UTF8.GetString(bytes);
            if (!string.Equals(roundTrip, key, StringComparison.Ordinal))
                throw new ArgumentException(
                    "Archive key contains invalid UTF-16 sequences and cannot be stored reversibly.", nameof(key));

            string fullPath = GetArchivePath(slotId, key);
            int finalPathBudget = MaxFullPathLength - PathSuffixReserve;
            if (fullPath.Length > finalPathBudget)
                throw new ArgumentException(
                    $"Archive key path is too long for the current archive root: {fullPath.Length} chars " +
                    $"(max {finalPathBudget}; MAX_PATH {MaxFullPathLength}, reserve {PathSuffixReserve} for temp/sidecar). " +
                    $"Root '{_rootPath}', slot {slotId}, key {bytes.Length} UTF-8 bytes. " +
                    "Use a shorter key or move persistentDataPath to a shorter path.", nameof(key));
        }

        private enum ArchiveInspection
        {
            Missing,
            Valid,
            NotV2,
            Corrupt,
            KeyMismatch,
            IOError
        }

        // 检查存档文件：
        // - validateBody=false：只解析头部（Exists/Delete 用，文件存在即可处理）；
        // - validateBody=true ：继续完整解密 + HMAC 校验（保存守卫/ListKeys 用，H-01 要求 body 损坏不能算 Valid）。
        // expectedKey 为 null 时不校验归属；否则内嵌 key 不一致返回 KeyMismatch（绝不误判为损坏后覆盖）。
        private ArchiveInspection InspectArchive(string path, string expectedKey, bool validateBody,
            out string key, out int version)
        {
            key = null;
            version = 0;

            try
            {
                if (!File.Exists(path))
                    return ArchiveInspection.Missing;

                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length < 12)
                        return ArchiveInspection.Corrupt;

                    byte[] header = new byte[12];
                    if (!TryReadExact(fs, header, 0, header.Length))
                        return ArchiveInspection.Corrupt;

                    if (BitConverter.ToUInt32(header, 0) != FileMagic)
                        return ArchiveInspection.Corrupt;

                    version = BitConverter.ToInt32(header, 4);
                    if (version != FileFormatVersion)
                        return ArchiveInspection.NotV2;

                    int keyLen = BitConverter.ToInt32(header, 8);
                    if (keyLen < 0 || keyLen > MaxKeyBytes || keyLen > fs.Length - 12)
                        return ArchiveInspection.Corrupt;

                    if (keyLen == 0)
                    {
                        key = string.Empty;
                    }
                    else
                    {
                        byte[] keyBytes = new byte[keyLen];
                        if (!TryReadExact(fs, keyBytes, 0, keyLen))
                            return ArchiveInspection.Corrupt;
                        key = StrictUtf8.GetString(keyBytes);
                    }
                }

                if (expectedKey != null &&
                    !string.Equals(key, expectedKey, StringComparison.Ordinal))
                    return ArchiveInspection.KeyMismatch;

                if (!validateBody)
                    return ArchiveInspection.Valid;

                byte[] all;
                try
                {
                    all = File.ReadAllBytes(path);
                }
                catch (IOException)
                {
                    return ArchiveInspection.IOError;
                }
                catch (UnauthorizedAccessException)
                {
                    return ArchiveInspection.IOError;
                }

                try
                {
                    // 完整校验：长度字段 + HMAC + AES 解密（换盐/密钥也会在此暴露）
                    DecryptAndVerify(all, path, key);
                    return ArchiveInspection.Valid;
                }
                catch (Exception ex) when (ex is ArchiveCorruptedException or CryptographicException)
                {
                    return ArchiveInspection.Corrupt;
                }
            }
            catch (IOException)
            {
                return ArchiveInspection.IOError;
            }
            catch (UnauthorizedAccessException)
            {
                return ArchiveInspection.IOError;
            }
            catch (DecoderFallbackException)
            {
                return ArchiveInspection.Corrupt;
            }
            catch
            {
                return ArchiveInspection.Corrupt;
            }
        }

        // 获取槽位目录下的 .arc 文件。Directory.GetFiles 的 Windows 通配符可能匹配到
        // *.arc.<guid>.tmp 之类的短名，这里再做一次扩展名精确过滤。
        private static string[] GetArchiveFiles(string slotDir)
        {
            string[] candidates = Directory.GetFiles(slotDir, $"*{ArchiveExtension}");
            var result = new List<string>(candidates.Length);
            foreach (string file in candidates)
            {
                if (string.Equals(Path.GetExtension(file), ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                    result.Add(file);
            }

            return result.ToArray();
        }

        // 生成不覆盖已有文件的旁路备份路径（冲突/隔离用）。
        // 使用 ".conflict.<timestamp>.bak" / ".corrupt.<timestamp>.bak"，不与 .bak / .bak.N 轮转链互相覆盖。
        private static string CreateSidecarPath(string finalPath, string kind)
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            string candidate = $"{finalPath}.{kind}.{stamp}{BackupExtension}";
            int suffix = 1;
            while (File.Exists(candidate))
                candidate = $"{finalPath}.{kind}.{stamp}_{suffix++}{BackupExtension}";
            return candidate;
        }

        // 非 v2/不可读文件的告警只按槽位输出一次，避免编辑器面板周期刷新刷屏
        private void WarnUnavailableFilesOnce(int slotId, List<string> files)
        {
            bool first;
            lock (_scanWarnLock)
                first = _nonV2WarnedSlots.Add(slotId);
            if (!first) return;

            const int maxSample = 5;
            string sample = string.Join(", ", files.GetRange(0, Math.Min(maxSample, files.Count)));
            string more = files.Count > maxSample ? $" 等 {files.Count} 个" : string.Empty;

            // 用 Error 而非 Warning：enableLog=false 时错误仍会输出，确保旧档残留不会被静默忽略
            ArchiveLog.Error(
                $"[ FileArchiveProvider ] 槽位 {slotId} 检测到非 v2/不可读的 .arc 文件：{sample}{more}。" +
                "这些条目无法还原原始 key，已从 ListKeysAsync 跳过（旧档不迁移）；" +
                "该槽位不会被当作空槽复用；如需清理请删除整个槽位或手工移除对应文件。",
                _settings);
        }

        // ARC-01/H-01/H-02 写入前检查（不做任何文件移动）：
        // - 同 key 且完整可读：允许后续正常轮转/替换；
        // - key 不匹配：复制时间戳冲突副本后拒绝写入（绝不覆盖任何已有 .bak）；
        // - 旧格式/头部或 body 损坏：返回状态，由 SaveCore 在“新临时文件写好之后”再复制现场并替换；
        // - 文件被占用：抛可重试的 IOException（不误判为撞名）。
        private ArchiveInspection InspectTargetForSave(int slotId, string key, string finalPath,
            out string existingKey, out int version)
        {
            ArchiveInspection state = InspectArchive(finalPath, key, validateBody: true,
                out existingKey, out version);
            switch (state)
            {
                case ArchiveInspection.Missing:
                case ArchiveInspection.Valid:
                case ArchiveInspection.NotV2:
                case ArchiveInspection.Corrupt:
                    return state;

                case ArchiveInspection.KeyMismatch:
                {
                    string conflictPath = CreateSidecarPath(finalPath, "conflict");
                    bool preserved = TryCopyFile(finalPath, conflictPath, out string copyError);
                    string message =
                        $"[ FileArchiveProvider ] 拒绝覆盖存档 {finalPath}（槽位 {slotId}）：目标文件内嵌 key '{existingKey}' " +
                        $"与请求 key '{key}' 不一致。旧档" +
                        (preserved ? $"已保留为 {conflictPath}。" : $"保留失败：{copyError}");
                    ArchiveLog.Error(message, _settings);
                    throw new InvalidOperationException(message);
                }

                case ArchiveInspection.IOError:
                    throw new IOException(
                        $"[ FileArchiveProvider ] 无法读取 {finalPath}（槽位 {slotId}），文件可能正被占用。" +
                        "本次写入中止，请重试；不会覆盖或删除该文件。");

                default:
                    return state;
            }
        }

        private static bool TryCopyFile(string source, string dest, out string error)
        {
            try
            {
                // overwrite:false —— CreateSidecarPath 已确保目标不存在，绝不覆盖已有备份
                File.Copy(source, dest, overwrite: false);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // 尽量读满指定字节数（FileStream.Read 可能短读）
        private static bool TryReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                    return false;
                total += read;
            }

            return true;
        }

        // 轮转备份链：.bak → .bak.1 → .bak.2 → ... → 删除最旧的 .bak.N。
        // 在 SaveRawAsync 创建新的 .bak 之前调用，确保旧 .bak 被正确移位而非丢失。
        // <para>Rotate backup chain so that at most maxBackupCount backups are kept,
        // including the latest .bak.</para>
        private void CleanupOldBackups(int slotId, string key)
        {
            if (_settings.maxBackupCount <= 0) return;

            string basePath = GetArchivePath(slotId, key);

            // maxBackupCount == 1: 只保留 .bak，删除所有编号备份
            if (_settings.maxBackupCount == 1)
            {
                string bakPath1 = $"{basePath}{BackupExtension}.1";
                if (File.Exists(bakPath1))
                    File.Delete(bakPath1);
                return; // .bak 将由 SaveRawAsync 的 File.Copy 直接覆盖
            }

            // 通用情况：保留 maxBackupCount 个备份（.bak + .bak.1 ~ .bak.(maxBackupCount-1)）
            int maxIndex = _settings.maxBackupCount - 1;

            // ① 删除最旧的编号备份（溢出）
            string overflowPath = $"{basePath}{BackupExtension}.{maxIndex}";
            if (File.Exists(overflowPath))
                File.Delete(overflowPath);

            // ② 将每个编号备份向上移位：.bak.(N) → .bak.(N+1)
            for (int i = maxIndex - 1; i >= 1; i--)
            {
                string srcPath = $"{basePath}{BackupExtension}.{i}";
                if (File.Exists(srcPath))
                    File.Move(srcPath, $"{basePath}{BackupExtension}.{i + 1}");
            }

            // ③ .bak → .bak.1（为即将创建的新 .bak 腾出位置）
            string bakPath = basePath + BackupExtension;
            if (File.Exists(bakPath))
                File.Move(bakPath, $"{basePath}{BackupExtension}.1");
        }

        #endregion

        /// <summary>
        /// 文件存储与加密资源清理。先等待在飞写入完成，再释放 AES，避免退出时与 Encrypt/Decrypt 竞争。
        /// <para>Waits for in-flight writes, then releases the AES instance.</para>
        /// </summary>
        public void Dispose()
        {
            WaitForPendingWrites();

            lock (_cachedAes)
            {
                if (_disposed) return;
                _disposed = true;
                _cachedAes.Dispose();
            }
        }
    }
}