/*
 * ================================================
 * Describe:        玩家偏好管理器：存储可替换、变更通知、生命周期自动落盘（Quit / 移动端退后台 / 显式 Flush）
 * Author:          Alvin5100
 * CreationTime:    2026-11-03 13:25:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-05 13:36:33
 * ScriptVersion:   0.2
 * ===============================================
 */

using System;
using System.Collections.Generic;
using EasyFramework.Managers;
using Newtonsoft.Json;
using UnityEngine;

namespace EasyFramework.Preference
{
    /// <summary>
    /// 玩家偏好管理器：在存储契约之上提供类型化读写、键级变更通知与自动落盘（Quit、退后台与显式 Flush 时触发）
    /// <para>Preference manager: typed read/write, per-key change notification and lifecycle auto flush (on Quit, app pause and explicit Flush) on top of the storage contract</para>
    /// </summary>
    [Manager(Order = 99850)]
    public sealed class PreferenceManager : MonoSingleton<PreferenceManager>, ISingleton, IOnAppPause
    {
        // 退订句柄：包装退订动作，交还调用方管理生命周期
        private sealed class Subscription : IDisposable
        {
            // 退订动作
            private readonly Action _dispose;

            public Subscription(Action dispose) => _dispose = dispose;

            public void Dispose() => _dispose?.Invoke();
        }

        #region 字段 / Fields

        // 调试日志默认开关（原由全局 EFC.EnableDebug 提供，现下放到各包）/ Default debug-log toggle (formerly global EFC.EnableDebug, now per-package)
        private const bool DefaultOpenDebug = true;

        // 存储实现，默认 PlayerPrefs，可在启动早期替换 / Storage implementation, defaults to PlayerPrefs, replaceable early at startup
        private IKeyValueStorage _storage;

        // 偏好加密器，null 表示不加密 / Preference crypto, null means no encryption
        private IPreferenceCrypto _crypto;

        // 键级变更通知缓存，懒创建 / Per-key change-notification cache, lazily created
        private Dictionary<string, BindableProperty<string>> _properties;

        // 键类型注册表，用于写入与读取时的类型守卫 / Key type registry for type guarding on read/write
        private Dictionary<string, Type> _types;

        #endregion

        #region 属性 / Properties

        /// <summary>
        /// 是否开启调试日志（类型守卫、解密失败等提示）
        /// <para>Whether debug logs are enabled (type guard, decrypt failure notices)</para>
        /// </summary>
        public bool OpenDebug { get; set; } = DefaultOpenDebug;

        /// <summary>
        /// 每次 Set 后立即落盘（默认关闭：仅在 Quit / 退后台 / 显式 Flush 时落盘，避免频繁写盘）。
        /// 开启后进程被强杀也只丢失最后一次写入，适合关键偏好。
        /// <para>Flush storage after every Set (off by default; writes only on Quit / app pause / explicit Flush).</para>
        /// </summary>
        public bool AutoFlush { get; set; }

        #endregion

        #region 方法 / Methods

        void ISingleton.Init()
        {
            _properties = new Dictionary<string, BindableProperty<string>>();
            _types = new Dictionary<string, Type>();
            _storage ??= new PlayerPrefStorage();
        }

        void ISingleton.Quit()
        {
            Flush();
            _properties.Clear();
            _types.Clear();
            _properties = null;
            _types = null;
            _storage = null;
            _crypto = null;
        }

        // 退后台立即落盘：移动端切后台被系统杀死不会触发 Quit，未写盘数据会随进程丢失
        public void OnAppPause(bool paused)
        {
            if (paused) Flush();
        }

        // 获取键级通知属性，首次访问时从存储回填当前值 / Get the per-key notification property, backfilled from storage on first access
        private BindableProperty<string> GetProperty(string key, string initial)
        {
            if (_properties.TryGetValue(key, out var property))
                return property;

            if (initial == null && _storage != null && _storage.ExistKey(key))
                initial = Decrypt(_storage.GetString(key));

            property = new BindableProperty<string> { Value = initial };
            _properties[key] = property;
            return property;
        }

        // 反序列化，空串或失败时返回回退值 / Deserialize; returns the fallback on empty or failure
        private T Deserialize<T>(string raw, T fallback)
        {
            if (string.IsNullOrEmpty(raw))
                return fallback;
            try
            {
                return JsonConvert.DeserializeObject<T>(raw, PreferenceJson.Settings);
            }
            catch (Exception e)
            {
                Error($"类型 [ {typeof(T).Name} ] 反序列化失败:{e.Message}",
                    $"Failed to deserialize [ {typeof(T).Name} ] : {e.Message}");
                return fallback;
            }
        }

        // 探测存储值的类型：数字→long/double、布尔→bool、字符串→string、复合节点统一为 object
        // Probe the stored type: number -> long/double, bool -> bool, string -> string, composite -> object
        private static Type ProbeType(string raw)
        {
            try
            {
                // 这里必须沿用默认的日期解析：日期串读成 DateTime 后落到 object，而 object 与任何请求类型都兼容；
                // 若按 string 探测，跨会话的 Get<DateTime> / Set<DateTime> 会被类型守卫判为不符而读不到、写不进。
                // Must keep default date parsing: date strings land in object, which the type guard accepts for any
                // requested type; probing them as string would make cross-session DateTime reads and writes mismatch.
                var value = JsonConvert.DeserializeObject<object>(raw);
                return value switch
                {
                    null => typeof(object),
                    string => typeof(string),
                    bool => typeof(bool),
                    long => typeof(long),
                    double => typeof(double),
                    _ => typeof(object)
                };
            }
            catch
            {
                return typeof(object);
            }
        }

        // 类型友好名：.NET 类型名转 C# 关键字别名（Single→float、Int32→int 等）/ Friendly type name: .NET names to C# keywords (Single->float, Int32->int)
        private static string FriendlyName(Type type) =>
            type == typeof(int) ? "int" :
            type == typeof(long) ? "long" :
            type == typeof(float) ? "float" :
            type == typeof(double) ? "double" :
            type == typeof(bool) ? "bool" :
            type == typeof(string) ? "string" : type.Name;

        // 数值族：JSON 数字无法区分 int/long/float/double，互相视为兼容 / Numeric family: JSON numbers cannot distinguish int/long/float/double, treated as compatible
        private static bool IsNumeric(Type type) =>
            type == typeof(int) || type == typeof(long)
                                || type == typeof(float) || type == typeof(double);

        // 判断存储类型与请求类型是否兼容（数值族互相兼容，其余要求严格相等）
        // 写入后 _types 保存的是业务声明类型（如 float），探测得到的只有 long/double，两侧都必须覆盖
        private static bool IsCompatible(Type stored, Type requested)
        {
            // object 表示复合节点或探测失败，JSON 还原不出确切类型，沿用单键单类型约定放行
            if (stored == typeof(object) || requested == typeof(object))
                return true;
            if (IsNumeric(stored) && IsNumeric(requested))
                return true;
            return stored == requested;
        }

        // 加密，未设置加密器时原样返回 / Encrypt; returns the input unchanged when no crypto is set
        private string Encrypt(string plain) => _crypto != null ? _crypto.Encrypt(plain) : plain;

        // 解密，未设置加密器时原样返回，解密失败时返回 null 走回退值 / Decrypt; passthrough without crypto, null on failure to trigger the fallback
        private string Decrypt(string cipher)
        {
            if (_crypto == null || string.IsNullOrEmpty(cipher))
                return cipher;
            try
            {
                return _crypto.Decrypt(cipher);
            }
            catch (Exception e)
            {
                Warning($"解密失败,已回退默认值:{e.Message}",
                    $"Decryption failed, fallback to default: {e.Message}");
                return null;
            }
        }

        // 打印调试警告：仅 OpenDebug 开启时输出，按系统语言选择中英文 / Debug warning: only when OpenDebug is on, language follows the system
        private void Warning(string zh, string en)
        {
            if (OpenDebug) D.Warning("[ PreferenceManager ] " + (IsZh() ? zh : en));
        }

        // 打印调试错误：仅 OpenDebug 开启时输出，按系统语言选择中英文 / Debug error: only when OpenDebug is on, language follows the system
        private void Error(string zh, string en)
        {
            if (OpenDebug) D.Error("[ PreferenceManager ] " + (IsZh() ? zh : en));
        }

        // 判断当前生效语言是否为中文（AutoLanguage 开启时跟随系统语言）/ Whether the effective language is Chinese (system language when AutoLanguage is on)
        private static bool IsZh()
        {
            var language = EFC.Projects != null && !EFC.Projects.AutoLanguage
                ? EFC.Projects.DisplayLanguage
                : Application.systemLanguage;
            return language is SystemLanguage.Chinese
                or SystemLanguage.ChineseSimplified
                or SystemLanguage.ChineseTraditional;
        }

        /// <summary>
        /// 替换存储实现，须在任何读写前调用；框架内置两种实现：<see cref="PlayerPrefStorage"/>（默认，平台托管）与 <see cref="JsonFileStorage"/>（本地 JSON 文件，位于 persistentDataPath/Preference 下）；传 null 将禁用存储（读取返回回退值、写入为空操作），恢复默认需重新传入具体实现
        /// <para>Replaces the storage; call before any read/write. Two built-in implementations: <see cref="PlayerPrefStorage"/> (default, platform-managed) and <see cref="JsonFileStorage"/> (local JSON file under persistentDataPath/Preference); pass null to disable storage (reads return fallback, writes are no-ops), pass a concrete implementation again to restore the default</para>
        /// </summary>
        /// <param name="storage">新的存储实现<para>The new storage implementation</para></param>
        public void SetStorage(IKeyValueStorage storage)
        {
            // 替换前先落盘旧存储中的待写入数据，避免切换实现导致数据丢失。
            // Flush 内部已处理 I/O 异常，这里再兜一层防止自定义实现抛出中断启动流程。
            FlushOldStorage();
            _storage = storage;
            _properties.Clear();
            _types.Clear();
        }

        /// <summary>
        /// 设置偏好加密器，传 null 关闭加密（默认不加密）；框架内置一种实现：<see cref="XorPreferenceCrypto"/>（XOR+Base64 简单混淆，仅防明文直接可见，非安全实现）；切换会清空已缓存的通知值，建议仅启动早期调用
        /// <para>Sets the preference crypto, pass null to disable (off by default). One built-in implementation: <see cref="XorPreferenceCrypto"/> (simple XOR+Base64 obfuscation, hides plain text only, NOT secure); switching clears cached values, call early at startup only</para>
        /// </summary>
        /// <param name="crypto">加密器实例<para>The crypto instance</para></param>
        public void SetCrypto(IPreferenceCrypto crypto)
        {
            // 加密器切换会使旧密文失去意义，先落盘再切换，避免待写入数据残留。
            FlushOldStorage();
            _crypto = crypto;
            _properties.Clear();
            _types.Clear();
        }

        // 替换存储/加密器前的保护性落盘：异常只告警，不中断配置流程 / Protective flush before swapping storage/crypto: errors only warn, never break the flow
        private void FlushOldStorage()
        {
            if (_storage == null) return;
            try
            {
                _storage.Flush();
            }
            catch (Exception e)
            {
                D.Error($"[ PreferenceManager ] 替换前落盘失败: {e.Message}");
            }
        }

        /// <summary>
        /// 判断指定偏好键是否存在
        /// <para>Returns whether the given preference key exists</para>
        /// </summary>
        /// <param name="key">偏好键名<para>The preference key</para></param>
        /// <returns>键是否存在<para>Whether the key exists</para></returns>
        public bool Exist(string key) => _storage != null && _storage.ExistKey(key);

        /// <summary>
        /// 读取偏好值，键不存在、类型不符或反序列化失败时返回回退值并告警
        /// <para>Reads the preference value; returns the fallback with a warning when the key is missing, the type mismatches or deserialization fails</para>
        /// </summary>
        /// <typeparam name="T">偏好值类型，须可被 Newtonsoft 序列化<para>The value type, must be Newtonsoft-serializable</para></typeparam>
        /// <param name="key">偏好键名<para>The preference key</para></param>
        /// <param name="fallback">回退值<para>The fallback value</para></param>
        /// <returns>偏好值<para>The preference value</para></returns>
        public T Get<T>(string key, T fallback = default)
        {
            // Quit 后 _types 为 null：安全返回回退值而非空引用（参照 EventManager Quit 后 Subscribe 的防御风格）
            if (_types == null)
            {
                Warning($"Quit 后读取 [ {key} ] 已被忽略，返回回退值",
                    $"Get [ {key} ] after Quit is ignored, fallback returned");
                return fallback;
            }

            if (_storage == null || !_storage.ExistKey(key))
                return fallback;

            string raw = Decrypt(_storage.GetString(key));
            if (string.IsNullOrEmpty(raw))
                return fallback;

            // 类型守卫：首次访问时探测存储类型并记录，与请求类型不符则提示并返回回退值
            if (!_types.TryGetValue(key, out var stored))
                _types[key] = stored = ProbeType(raw);
            if (!IsCompatible(stored, typeof(T)))
            {
                Warning($"[ {key} ] 键已有 {FriendlyName(stored)} 类型数据，与请求的 {FriendlyName(typeof(T))} 不符，返回回退值",
                    $"The key [ {key} ] already has {FriendlyName(stored)} typed data, mismatched with requested {FriendlyName(typeof(T))}, fallback returned");
                return fallback;
            }

            return Deserialize(raw, fallback);
        }

        /// <summary>
        /// 写入偏好值并广播变更，值未变化时不触发通知
        /// <para>Writes the preference value and raises change notification; no-op notification when the value is unchanged</para>
        /// </summary>
        /// <typeparam name="T">偏好值类型，须可被 Newtonsoft 序列化<para>The value type, must be Newtonsoft-serializable</para></typeparam>
        /// <param name="key">偏好键名<para>The preference key</para></param>
        /// <param name="value">要写入的偏好值<para>The preference value to write</para></param>
        public void Set<T>(string key, T value)
        {
            // Quit 后 _types 为 null：忽略写入而非空引用（参照 EventManager Quit 后 Subscribe 的防御风格）
            if (_types == null)
            {
                Warning($"Quit 后写入 [ {key} ] 已被忽略",
                    $"Set [ {key} ] after Quit is ignored");
                return;
            }

            if (_storage == null)
                return;

            _types.TryGetValue(key, out var existing);
            if (existing != null && !IsCompatible(existing, typeof(T)))
            {
                Warning($"[ {key} ] 键已有 {FriendlyName(existing)} 类型数据，与本次 {FriendlyName(typeof(T))} 不符，已退出写入",
                    $"The key [ {key} ] already has {FriendlyName(existing)} typed data, mismatched with {FriendlyName(typeof(T))}, write aborted");
                return;
            }

            // 序列化失败则退出写入，不改动类型注册表
            string raw;
            try
            {
                raw = JsonConvert.SerializeObject(value);
            }
            catch (Exception e)
            {
                Error($"{FriendlyName(typeof(T))} 序列化失败，已退出写入：{e.Message}",
                    $"Failed to serialize {FriendlyName(typeof(T))}, write aborted: {e.Message}");
                return;
            }

            bool hadProperty = _properties.ContainsKey(key); // 本轮前是否已有绑定，避免回滚时误删既有订阅
            BindableProperty<string> property;
            try
            {
                _types[key] = typeof(T);
                property = GetProperty(key, raw);
                _storage.SetString(key, Encrypt(raw));
                if (AutoFlush) _storage.Flush();
            }
            catch (Exception e)
            {
                // 仅回滚落盘阶段的状态；恢复原类型登记、移除本轮新建的通知属性
                if (existing != null) _types[key] = existing;
                else _types.Remove(key);
                if (!hadProperty) _properties.Remove(key);
                Error($"写入 [ {key} ] 失败，已回滚类型登记：{e.Message}",
                    $"Failed to write [ {key} ]; type registration rolled back: {e.Message}");
                return;
            }

            property.Value = raw;
        }

        /// <summary>
        /// 删除偏好键并清除其变更通知缓存
        /// <para>Deletes the preference key and clears its change cache</para>
        /// </summary>
        /// <param name="key">偏好键名<para>The preference key</para></param>
        public void Delete(string key)
        {
            _storage?.DeleteKey(key);
            if (AutoFlush) _storage?.Flush();
            _types.Remove(key);

            // 不清 _properties：订阅句柄持有的是 BindableProperty 对象引用。
            // 原实现移除后，随后 Set 同键会 GetProperty 创建全新对象，旧订阅永远收不到通知。
            // 保留对象并把 Value 置空（顺带通知订阅者"值已删除"），Set 时复用同一对象即可。
            if (_properties != null && _properties.TryGetValue(key, out var property))
                property.Value = null;
        }

        /// <summary>
        /// 订阅偏好变更：立即回调一次当前值，之后每次变化回调，返回退订句柄
        /// <para>Subscribes to changes: invokes once with the current value, then on every change; returns an unsubscribe handle</para>
        /// </summary>
        /// <typeparam name="T">偏好值类型，须可被 Newtonsoft 序列化<para>The value type, must be Newtonsoft-serializable</para></typeparam>
        /// <param name="key">偏好键名<para>The preference key</para></param>
        /// <param name="onChanged">变更回调<para>The change callback</para></param>
        /// <returns>退订句柄<para>The unsubscribe handle</para></returns>
        public IDisposable Bind<T>(string key, Action<T> onChanged)
        {
            if (onChanged == null)
                throw new ArgumentNullException(nameof(onChanged));

            BindableProperty<string> property = GetProperty(key, null);
            property.OnValueChanged += Handler;
            onChanged(Deserialize<T>(property.Value, default));

            return new Subscription(() => property.OnValueChanged -= Handler);
            void Handler(string raw) => onChanged(Deserialize<T>(raw, default));
        }

        /// <summary>
        /// 立即持久化未落盘的变更
        /// <para>Persists pending changes immediately</para>
        /// </summary>
        public void Flush() => _storage?.Flush();

        #endregion
    }
}