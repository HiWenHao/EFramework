/*
 * ================================================
 * Describe:      默认存档存储后端 —— 本地加密文件。
 *                每次写入：JSON序列化 → AES-256-CBC加密
 *                → HMAC-SHA256校验 → 临时文件 → 原子重命名。
 *                防止写入中断导致存档损坏。
 * Author:        Alvin5100
 * CreationTime:  2026-06-24 22:25:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-02 08:45:00
 * ScriptVersion: 0.2.0
 * Changelog:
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
    /// <para>文件结构：{root}/Slot_{id}/{key}.arc</para>
    /// <para>File header: [4B MAGIC][16B IV][4B len][N B ciphertext][32B HMAC-SHA256]</para>
    /// </summary>
    public class FileArchiveProvider : IArchiveProvider
    {
        private const uint FileMagic = 0x43524145;         // "EARC" — 文件魔数标识
        private const string ArchiveExtension = ".arc";    // 存档文件扩展名
        private const string BackupExtension = ".bak";     // 备份文件扩展名
        private const string MetaFile = "slot_meta.json";  // 槽位元数据文件名

        private const string FallbackSalt = "EF.Archive.DefaultSalt";

        private readonly string _rootPath;                  // 存档根目录
        private readonly ArchiveConfig _settings;           // 全局配置引用
        private readonly byte[] _salt;                      // 加密盐值（作为 PBKDF2 密钥材料）
        // PBKDF2 的固定域分离常量：不绑定设备，换设备/重装后仍能解密自己的存档。
        private static readonly byte[] KeyDerivationSalt = Encoding.UTF8.GetBytes("EF.Archive.v2.KeyDerivation");
        private volatile byte[] _cachedKey;                 // 缓存的 AES 密钥
        private volatile byte[] _cachedMacKey;              // 缓存的 HMAC-SHA256 密钥（与 AES 密钥同源但独立派生）
        private readonly object _keyLock = new();           // 保护密钥缓存的锁
        private readonly Aes _cachedAes = Aes.Create();     // 池化 AES 实例（减少 GC）

        /// <summary>
        /// 创建本地文件存档 Provider<para>Create a local file-based archive provider</para>
        /// </summary>
        /// <param name="settings">存档全局配置<para>Archive settings</para></param>
        public FileArchiveProvider(ArchiveConfig settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _rootPath = Path.Combine(Application.persistentDataPath, settings.fileStorageRoot);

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
            EnsureSlotDirectory(slotId);

            byte[] encrypted = Encrypt(data);
            byte[] checksum = ComputeChecksum(encrypted);
            byte[] fileData = PackFile(encrypted, checksum);

            string finalPath = GetArchivePath(slotId, key);

            // 启用备份时：先轮转旧备份链，再将当前 .arc 复制为最新 .bak
            if (_settings.enableAutoBackup && File.Exists(finalPath))
            {
                CleanupOldBackups(slotId, key); // 先移位旧备份链，防止旧的 .bak 被覆盖丢失
                File.Copy(finalPath, finalPath + BackupExtension, overwrite: true);
            }

            string tempPath = finalPath + ".tmp";
            await WriteAllBytesAsync(tempPath, fileData, cancellationToken);
            AtomicReplace(tempPath, finalPath);
        }

        /// <summary>
        /// 同步写入存档数据。<b>退出流程专用</b>，直接用 FileStream 同步写，不依赖 PlayerLoop。
        /// <para>Synchronous save. <b>For shutdown paths only</b> — uses FileStream synchronously, no PlayerLoop dependency.</para>
        /// </summary>
        public void SaveRawSync(int slotId, string key, byte[] data)
        {
            EnsureSlotDirectory(slotId);

            byte[] encrypted = Encrypt(data);
            byte[] checksum = ComputeChecksum(encrypted);
            byte[] fileData = PackFile(encrypted, checksum);

            string finalPath = GetArchivePath(slotId, key);

            if (_settings.enableAutoBackup && File.Exists(finalPath))
            {
                CleanupOldBackups(slotId, key);
                File.Copy(finalPath, finalPath + BackupExtension, overwrite: true);
            }

            string tempPath = finalPath + ".tmp";
            // 同步写,使用 FileOptions.WriteThrough 提示系统绕过缓存直接落盘
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write,
                       FileShare.None, bufferSize: 4096, options: FileOptions.WriteThrough))
            {
                fs.Write(fileData, 0, fileData.Length);
                fs.Flush(true); // flushToDisk = true
            }

            AtomicReplace(tempPath, finalPath);
        }

        /// <summary>
        /// 读取并校验一条存档数据。主文件损坏时自动沿备份链回退并自愈主文件。
        /// <para>Loads and verifies an archive entry; falls back through the backup chain and self-heals the main file when it is corrupted.</para>
        /// </summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="key">数据键名<para>Data key name</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>解密后的原始字节，不存在则返回 null<para>Decrypted raw bytes, or null if not found</para></returns>
        public async UniTask<byte[]> LoadRawAsync(int slotId, string key,
            CancellationToken cancellationToken = default)
        {
            string path = GetArchivePath(slotId, key);

            if (!File.Exists(path))
                return null;

            byte[] fileData = await ReadAllBytesAsync(path, cancellationToken);
            try
            {
                return DecryptAndVerify(fileData, path);
            }
            catch (Exception mainEx) when (mainEx is ArchiveCorruptedException or CryptographicException)
            {
                // 主文件校验/解密失败：沿备份链找一个仍然有效的版本
                BackupRecovery recovery = await TryRecoverFromBackupAsync(path, cancellationToken);
                if (recovery == null)
                    throw; // 无有效备份，保持原有异常契约

                ArchiveLog.Warning(
                    $"[ FileArchiveProvider ] 主存档校验失败，已从备份恢复: {recovery.SourcePath}",
                    _settings);

                // 自愈：用备份的原始字节原子替换损坏主文件。
                // 否则下次 SaveRawAsync 会把损坏主文件轮转进 .bak，令损坏扩散。
                try
                {
                    string tempPath = path + ".tmp";
                    await WriteAllBytesAsync(tempPath, recovery.RawFileData, cancellationToken);
                    AtomicReplace(tempPath, path);
                }
                catch (Exception healEx)
                {
                    // 自愈失败不影响本次读取：数据已成功恢复，下次仍会走备份链
                    ArchiveLog.Warning(
                        $"[ FileArchiveProvider ] 主存档自愈写入失败（不影响本次读取）: {healEx.Message}",
                        _settings);
                }

                return recovery.Decrypted;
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
        private async UniTask<BackupRecovery> TryRecoverFromBackupAsync(string mainPath,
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
                    byte[] decrypted = DecryptAndVerify(raw, backupPath);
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
            string path = GetArchivePath(slotId, key);
            return UniTask.FromResult(File.Exists(path));
        }

        /// <summary>删除存档文件及其所有备份<para>Delete the archive file and all its backups</para></summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="key">数据键名<para>Data key name</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        public UniTask DeleteAsync(int slotId, string key,
            CancellationToken cancellationToken = default)
        {
            string path = GetArchivePath(slotId, key);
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

        /// <summary>列出槽位中所有 .arc 文件名<para>List all .arc filenames in the slot</para></summary>
        /// <param name="slotId">槽位编号<para>Slot ID</para></param>
        /// <param name="cancellationToken">取消令牌<para>Cancellation token</para></param>
        /// <returns>键名数组<para>Array of key names</para></returns>
        public UniTask<string[]> ListKeysAsync(int slotId, CancellationToken cancellationToken = default)
        {
            string slotDir = GetSlotDirectory(slotId);
            if (!Directory.Exists(slotDir))
                return UniTask.FromResult(Array.Empty<string>());

            var files = Directory.GetFiles(slotDir, $"*{ArchiveExtension}");
            var keys = new string[files.Length];
            for (int i = 0; i < files.Length; i++)
                keys[i] = Path.GetFileNameWithoutExtension(files[i]);

            return UniTask.FromResult(keys);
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
            foreach (string file in Directory.GetFiles(slotDir, $"*{ArchiveExtension}"))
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

            string tempPath = metaPath + ".tmp";
            await WriteAllBytesAsync(tempPath, data, ct);
            AtomicReplace(tempPath, metaPath);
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

            string tempPath = metaPath + ".tmp";
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write,
                       FileShare.None, bufferSize: 4096, options: FileOptions.WriteThrough))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }

            AtomicReplace(tempPath, metaPath);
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
                    ArchiveLog.Warning($"[ FileArchiveProvider ] Failed to read slot meta '{metaPath}': {ex.Message}", _settings);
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
                _cachedMacKey = macKey;   // 先发布 MAC 密钥
                _cachedKey = aesKey;      // 最后发布旗标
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

        // 解析文件头 → 验证 HMAC-SHA256 → 解密，失败时抛出 ArchiveCorruptedException
        private byte[] DecryptAndVerify(byte[] fileData, string filePath)
        {
            if (fileData.Length < 56)
                throw new ArchiveCorruptedException(filePath, "File too small to contain valid header.");

            uint magic = BitConverter.ToUInt32(fileData, 0);
            if (magic != FileMagic)
                throw new ArchiveCorruptedException(filePath, $"Invalid magic number: 0x{magic:X8}");

            int dataLen = BitConverter.ToInt32(fileData, 20);
            // 用 long 计算，避免损坏文件把 dataLen 设成接近 int.MaxValue 时加法回绕为负、绕过检查
            long required = 20L + 4L + dataLen + 32L;
            if (dataLen <= 0 || required > fileData.Length)
                throw new ArchiveCorruptedException(filePath, $"Invalid data length: {dataLen}");

            byte[] iv = new byte[16];
            Buffer.BlockCopy(fileData, 4, iv, 0, 16);

            byte[] cipherOnly = new byte[dataLen];
            Buffer.BlockCopy(fileData, 24, cipherOnly, 0, dataLen);

            byte[] expectedChecksum = new byte[32];
            Buffer.BlockCopy(fileData, 24 + dataLen, expectedChecksum, 0, 32);

            // 校验和包含 IV，与写入时一致
            byte[] ivPlusCipher = new byte[16 + dataLen];
            Buffer.BlockCopy(iv, 0, ivPlusCipher, 0, 16);
            Buffer.BlockCopy(cipherOnly, 0, ivPlusCipher, 16, dataLen);

            byte[] actualChecksum = ComputeChecksum(ivPlusCipher);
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
                throw new ArchiveCorruptedException(filePath, "Decryption failed (key/salt mismatch or invalid padding).", ex);
            }
        }

        // AES-256-CBC 解密（复用缓存的 Aes 实例）
        private byte[] Decrypt(byte[] ciphertext, byte[] iv)
        {
            byte[] key = GetOrCreateKey();

            lock (_cachedAes)
            {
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

        // 封装文件：[MAGIC 4B][IV 16B][cipherLen 4B][密文][HMAC-SHA256 32B]
        private byte[] PackFile(byte[] encrypted, byte[] checksum)
        {
            byte[] iv = new byte[16];
            Buffer.BlockCopy(encrypted, 0, iv, 0, 16);

            int cipherLen = encrypted.Length - 16;
            byte[] cipherOnly = new byte[cipherLen];
            Buffer.BlockCopy(encrypted, 16, cipherOnly, 0, cipherLen);

            byte[] result = new byte[4 + 16 + 4 + cipherLen + 32];
            Buffer.BlockCopy(BitConverter.GetBytes(FileMagic), 0, result, 0, 4);
            Buffer.BlockCopy(iv, 0, result, 4, 16);
            Buffer.BlockCopy(BitConverter.GetBytes(cipherLen), 0, result, 20, 4);
            Buffer.BlockCopy(cipherOnly, 0, result, 24, cipherLen);
            Buffer.BlockCopy(checksum, 0, result, 24 + cipherLen, 32);

            return result;
        }

        #endregion

        #region Internal: Checksum

        // HMAC-SHA256 消息认证码：带密钥，攻击者篡改密文后无法在不知密钥的情况下重算有效校验值。
        // 安全修复：原实现用裸 SHA256，校验和不含任何秘密，篡改者可改密文并重算哈希绕过完整性校验。
        private byte[] ComputeChecksum(byte[] data)
        {
            using var hmac = new HMACSHA256(GetOrCreateMacKey());
            return hmac.ComputeHash(data);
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

        // 异步写入全部字节到指定路径
        private async UniTask WriteAllBytesAsync(string path, byte[] data, CancellationToken ct)
        {
            await UniTask.RunOnThreadPool(() =>
            {
                using var fs = new FileStream(path, FileMode.Create, FileAccess.Write,
                    FileShare.None, bufferSize: 4096, useAsync: true);
                fs.Write(data, 0, data.Length);
                fs.Flush();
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

        // 获取存档文件的完整路径（自动处理非法字符）
        private string GetArchivePath(int slotId, string key)
        {
            string safeKey = SanitizeKey(key);
            return Path.Combine(GetSlotDirectory(slotId), safeKey + ArchiveExtension);
        }

        // Windows 保留文件名（不区分大小写）
        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        // 过滤 key 中的非法文件名字符、控制字符，并防御 Windows 保留名
        private static string SanitizeKey(string key)
        {
            if (string.IsNullOrEmpty(key))
                return "_empty";

            var sb = new StringBuilder(key.Length);
            foreach (char c in key)
            {
                if (c < 0x20 || c == 0x7F)
                    sb.Append('_'); // 控制字符（含 DEL）
                else
                    sb.Append(c switch
                    {
                        '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' => '_',
                        _ => c
                    });
            }

            string sanitized = sb.ToString().TrimEnd('.', ' ');

            if (sanitized.Length == 0)
                return "_empty";

            // 仅由 . 和 _ 组成、或命中了 Windows 保留名 → 加前缀
            if (IsAllReplacementChars(sanitized) || ReservedNames.Contains(sanitized))
                return "_" + sanitized;

            return sanitized;
        }

        private static bool IsAllReplacementChars(string s)
        {
            foreach (char c in s)
                if (c != '.' && c != '_')
                    return false;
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

        // 原子替换文件（NTFS 级原子：File.Replace 保留文件身份不变，失败时回退 Delete+Move）
        private static void AtomicReplace(string sourcePath, string destPath)
        {
            if (!File.Exists(destPath))
            {
                File.Move(sourcePath, destPath);
                return;
            }

            try
            {
                File.Replace(sourcePath, destPath, null);
            }
            catch (PlatformNotSupportedException)
            {
                // 不支持 File.Replace 的平台：用覆盖式 Copy 回退。
                // 不能用「先 Delete 再 Move」——Move 失败时原存档已丢失。
                File.Copy(sourcePath, destPath, true);
                File.Delete(sourcePath);
            }
            // 不吞 IOException：磁盘满/权限不足时保留 sourcePath 供人工恢复，
            // 让异常上抛由调用方记录，绝不删除可能仍完好的原存档。
        }

        #endregion

        /// <summary>文件存储与加密资源清理<para>Release file storage and encryption resources</para></summary>
        public void Dispose()
        {
            _cachedAes?.Dispose();
        }
    }
}