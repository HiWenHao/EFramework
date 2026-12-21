/*
 * ================================================
 * Describe:        运行时多语言服务：管理当前语言，经 AssetsManager 按需加载语言表
 * Author:          Alvin5100
 * CreationTime:    2026-10-14 16:40:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-05 18:44:10
 * ScriptVersion:   0.7
 * ================================================
 */

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using EasyFramework.Managers.Assets;
using EasyFramework.Preference;
using UnityEngine;

namespace EasyFramework.Localization
{
    /// <summary>
    /// 语言代码常量（实际可用语言由语言表资源决定，本类只登记兜底语言与工程既定代码）
    /// <para>Language code constants; available languages are decided by the table assets.</para>
    /// </summary>
    public static class LanguageCode
    {
        #region Fields

        /// <summary>
        /// 英语（兜底语言）
        /// <para>English (fallback language).</para>
        /// </summary>
        public const string En = "en";

        /// <summary>
        /// 中文（与语言表资源 l10n_tbtext_zh.json 一一对应）
        /// <para>Chinese; matches the table asset l10n_tbtext_zh.json.</para>
        /// </summary>
        public const string Zh = "zh";

        #endregion
    }

    /// <summary>
    /// 语言切换事件（只在语言真正发生变化时发布，避免重复设置引发无谓刷新）
    /// <para>Language changed event; published only when the language actually changes.</para>
    /// </summary>
    public readonly struct LanguageChangedEvent
    {
        #region Properties

        /// <summary>
        /// 切换后的语言代码
        /// <para>Language code after the switch.</para>
        /// </summary>
        public string Language { get; }

        #endregion

        #region Methods

        /// <summary>
        /// 构造语言切换事件
        /// <para>Constructs a language changed event.</para>
        /// </summary>
        /// <param name="language">切换后的语言代码<para>Language code after the switch.</para></param>
        public LanguageChangedEvent(string language)
        {
            Language = language;
        }

        #endregion
    }

    /// <summary>
    /// 多语言服务：语言表经 AssetsManager 按需加载，内存中任何时刻只有当前语言一张表
    /// <para>Runtime i18n service. Language tables are loaded on demand via AssetsManager
    /// (one table per switch, YooAsset hot-update friendly).</para>
    /// </summary>
    [Manager(Order = 99700)]
    [Dependency(typeof(EventManager))]
    [Dependency(typeof(AssetsManager))]
    [Dependency(typeof(PreferenceManager))]
    public sealed class I18NManager : MonoSingleton<I18NManager>, ISingleton
    {
        #region Fields

        // 兜底语言代码：目标语言加载失败时回落这里 / Fallback language code used when loading the target language fails
        private const string FallbackLanguage = LanguageCode.En;

        // 偏好存储中保存玩家语言选择的键 / Preference key storing the player's language choice
        private const string PrefsLanguageKey = "Localization_Language";

        // 当前语言代码，未初始化时为空串（装载成功时由 TryApplyAsync 提交，失败保持空串）
        // Current language code; empty before initialization (committed by TryApplyAsync on success, kept empty on failure)
        private string _currentLanguage = string.Empty;

        // 是否已发起过 Init 的默认装载（与 _currentLanguage 解耦：装载失败时后者仍为空，
        // 但不应重复发起默认装载；Quit 时重置以允许下次 Init 重新装载）
        // Whether the Init default load has started (decoupled from _currentLanguage: on failure the latter
        // stays empty but the default load must not re-trigger; reset on Quit so the next Init reloads)
        private bool _initStarted;

        // 当前语言的译文表（仅当前语言驻留内存；切换时整体替换，旧表交给 GC）
        // Translation table of the current language (only one language resident; swapped on switch, old one goes to GC)
        private Dictionary<string, string> _table;

        // 当前语言表对应的资源句柄（切换/退出时释放）/ Asset handle of the current table (released on switch/quit)
        private IDisposable _tableHandle;

        // 装载请求代数（每次发起装载递增；异步完成后比对，不一致说明结果已过期）
        // Load request generation (incremented per request; mismatch after await means the result is stale)
        private int _loadGeneration;

        // 系统切换检测的"未观测"哨兵值（AssetsSystemType 无负值成员，-1 安全可用作未观测标记）
        // Unobserved sentinel for system-switch detection (AssetsSystemType has no negative members, so -1 is safe)
        private const AssetsSystemType UnsetSystemType = (AssetsSystemType)(-1);

        // 最近观测到的资源系统类型（Update 轮询 AssetsManager.CurrentSystemType，变化即重载语言表）
        // Last observed asset system type (Update polls AssetsManager.CurrentSystemType; a change reloads the table)
        private AssetsSystemType _observedSystemType = UnsetSystemType;

        /// <summary>
        /// 查询失败时返回的占位文本前缀（界面出现 [Missing:xxx] 一眼定位缺词）
        /// <para>Prefix of the placeholder returned on lookup failure.</para>
        /// </summary>
        public const string MissingPrefix = "[Missing:";

        /// <summary>
        /// 语言表资源路径模板（{0} = 语言代码）；须与 AssetsManager 的收集配置一致，项目不同时在启动引导中覆写
        /// <para>Asset path template of language tables ({0} = language code).
        /// Override in bootstrapping when the project uses a different path.</para>
        /// </summary>
        public static string TableAssetPathFormat = L10nTableStore.TableFilePrefix + "{0}";

        #endregion

        #region Properties

        // 是否把玩家选择持久化（内部开关，始终为 true；按场景强制语言请直接调用 SwitchLanguage）
        // Whether to persist the player's choice (internal switch, always true; use SwitchLanguage directly for per-scene forced languages)
        private bool AutoPersist { get; set; } = true;

        /// <summary>
        /// 是否开启调试日志（装载/格式化失败等提示）
        /// <para>Whether to enable debug logs (load/format failure notices)</para>
        /// </summary>
        public bool OpenDebug { get; set; } = true;

        /// <summary>
        /// 当前语言的译文表是否已在内存（未装载时界面组件保持美术填写的原文）
        /// <para>Whether the current language table is in memory.</para>
        /// </summary>
        public bool IsLoaded => _table != null;

        /// <summary>
        /// 当前语言代码，未初始化时为空串
        /// <para>Current language code; empty when not initialized.</para>
        /// </summary>
        public string CurrentLanguage => _currentLanguage;

        #endregion

        #region Methods

        // 静默装载（Init 自动路径专用）：失败不打任何日志，未接入多语言的工程零噪音。
        // 复用统一的"装载→失败回落兜底"管线。
        // 无需在此清空状态：Init 不再抢先写 _currentLanguage，而 _table/_currentLanguage
        // 只在 TryApplyAsync 成功时提交；装载失败时二者天然保持空（未初始化态），
        // LocalizedText 因此走"保持美术原文"分支，不会显示 [Missing:key]。
        private async UniTaskVoid TryLoadSilently(string language)
        {
            // 抢占代数：与手动装载互斥，慢速的旧请求不覆盖新状态
            _loadGeneration++;
            var generation = _loadGeneration;

            await LoadWithFallbackAsync(generation, language, silent: true);
        }

        // 统一的装载管线：先装载目标语言，失败（且未被新请求抢占）时回落兜底语言。
        // silent=true 时全程不输出日志（Init 静默语义）；false 时按严重程度输出 Warning/Error。
        // <para>Unified load pipeline: try the target language, fall back to the fallback language
        // on failure unless superseded by a newer request.</para>
        private async UniTask<bool> LoadWithFallbackAsync(int generation, string language, bool silent)
        {
            if (await TryApplyAsync(generation, language))
                return true;

            // 被更新的装载请求抢占：不再回落，让新请求的结果生效
            if (generation != _loadGeneration)
                return false;

            if (language == FallbackLanguage)
            {
                if (!silent)
                    D.Error($"[ Localization ] 兜底语言 {FallbackLanguage} 的语言表缺失，本地化不可用。");
                return false;
            }

            if (!silent && OpenDebug)
                D.Warning($"[ Localization ] 语言 {language} 加载失败，已回落 {FallbackLanguage}。");
            // 回落本身是一次新的装载，重新抢占代数
            generation = ++_loadGeneration;
            return await TryApplyAsync(generation, FallbackLanguage);
        }

        // 应用指定语言的表（装载管线的终点：成功则替换内存表并广播事件，失败不动任何状态）
        private async UniTask<bool> TryApplyAsync(int generation, string language)
        {
            var handle = await AssetsManager.Instance.LoadAsync<TextAsset>(
                ResolveTableAssetPath(language));

            Dictionary<string, string> table;
            try
            {
                table = handle != null && handle.IsValid
                    ? L10nTableParser.Parse(handle.Asset.bytes, handle.Asset.name)
                    : null;
            }
            catch
            {
                // U12-06：句柄到手之后抛异常（句柄访问 / 解析门面）时必须释放，否则引用计数泄漏；
                // 此时代数可能已被新请求抢占，后续流程不会替这里兜底
                handle?.Dispose();
                throw;
            }

            if (generation != _loadGeneration || table == null || table.Count == 0)
            {
                // 请求已被抢占或加载失败：句柄不再需要，立即释放
                handle?.Dispose();
                return false;
            }

            // 替换当前表与句柄：释放旧句柄，保留新句柄直到下次切换/退出
            _tableHandle?.Dispose();
            _tableHandle = handle;
            _table = table;
            _currentLanguage = language;
            if (OpenDebug) D.Log($"[ Localization ] 语言表装载完成：{language}（{table.Count} 条）");
            NotifyLanguageChanged(language);
            return true;
        }

        // 确定初始语言：玩家偏好优先；为空（首次启动）跟随系统语言（是否真的可用由装载阶段校验并回落）
        // Resolves the initial language: saved preference first, then system language for first launch
        private string ResolveInitialLanguage()
        {
            if (!AutoPersist) return FallbackLanguage;

            var saved = PreferenceManager.Instance.Get(PrefsLanguageKey, string.Empty);
            if (!string.IsNullOrEmpty(saved)) return saved;

            return ResolveSystemLanguage();
        }

        // 系统语言 → 语言代码：中文系（简/繁）→ zh，其余一律 → en。
        // 语义即"中文系→zh、其他→en"，不做全枚举穷举；映射结果失败时由装载管线自动回落 en
        // System language → language code: Chinese (simplified/traditional) → zh, everything else → en.
        // Deliberately not exhaustive; load failures fall back to en automatically
        private static string ResolveSystemLanguage()
        {
            var system = Application.systemLanguage;
            if (system == SystemLanguage.Chinese
                || system == SystemLanguage.ChineseSimplified
                || system == SystemLanguage.ChineseTraditional)
                return LanguageCode.Zh;
            return LanguageCode.En;
        }

        // 保存玩家选择的语言（立刻落盘：进程被系统杀掉时这次设置不丢）
        // Persists the chosen language immediately (survives the process being killed)
        private static void SavePersistedLanguage(string language)
        {
            if (string.IsNullOrEmpty(language)) return;
            PreferenceManager.Instance.Set(PrefsLanguageKey, language);
            PreferenceManager.Instance.Flush();
        }

        // 构造缺词占位文本 / Builds the missing-key placeholder text
        private static string BuildMissing(string key) => $"{MissingPrefix}{key}]";

        // 解析语言表资源路径：
        // Default（Resources）系统按 Resources 根相对路径加载，须带 L10n/ 目录前缀
        // （与 L10nTableStore.ResourcesFolder 的编辑器约定一致）；YooAsset 系统用
        // 收集配置的地址（无目录层级），沿用 TableAssetPathFormat 原值。
        // 两个系统都允许项目通过覆写 TableAssetPathFormat / TableAssetPathFormatDefault 定制。
        // Resolves the table asset path: the Default (Resources) system needs the L10n/ folder prefix,
        // while YooAsset uses collection addresses without directory hierarchy.
        private static string ResolveTableAssetPath(string language)
        {
            string path = string.Format(TableAssetPathFormat, language);
            if (AssetsManager.Instance.CurrentSystemType != AssetsSystemType.Default)
                return path;

            // Default 模式补上 Resources 子目录；用户覆写值已含目录时（以 L10n/ 开头或含 /）不重复拼接
            if (path.StartsWith(L10nTableStore.ResourcesFolder + "/", StringComparison.Ordinal) || path.Contains('/'))
                return path;
            return $"{L10nTableStore.ResourcesFolder}/{path}";
        }

        // 广播语言切换事件 / Broadcasts the language changed event
        private static void NotifyLanguageChanged(string language)
        {
            if (EventManager.Instance != null)
                EventManager.Instance.Publish(new LanguageChangedEvent(language));
        }

        // 资源系统切换检测：AssetsManager 无切换事件，这里每帧做一次枚举比较（成本可忽略）。
        // 检测到 CurrentSystemType 变化即重载语言表——同一语言在不同系统下资源路径不同
        // （Default 带 L10n/ 前缀，YooAsset 用收集地址），不重载会导致多语言静默不生效。
        // 已有当前语言则静默重载当前语言；此前装载失败（未初始化态）则静默重走初始装载。
        // 均复用既有 TryLoadSilently / _loadGeneration 代数防重入管线。
        // 取舍：SwitchLanguage 在途时恰逢系统切换，代数抢占使该次切换结果作废、按切换前
        // 旧语言重载（偏好已落盘，下次会话自愈）——窗口极窄，按"最后发起者胜出"语义接受
        private void Update()
        {
            // Init 尚未发起（或已 Quit）时不轮询：避免误触 AssetsManager 单例与无谓装载
            if (!_initStarted) return;

            var systemType = AssetsManager.Instance.CurrentSystemType;
            if (_observedSystemType == UnsetSystemType)
            {
                // 首次观测：仅记录基线，不触发装载（初始装载由 Init 负责）
                _observedSystemType = systemType;
                return;
            }

            if (systemType == _observedSystemType) return;
            _observedSystemType = systemType;

            if (OpenDebug)
                D.Log($"[ Localization ] 检测到资源系统切换（{systemType}），重新装载语言表。");
            var language = string.IsNullOrEmpty(_currentLanguage) ? ResolveInitialLanguage() : _currentLanguage;
            TryLoadSilently(language).Forget();
        }

        // ISingleton.Init：确定初始语言（玩家偏好优先，首次启动跟随系统语言）后静默异步装载，
        // 失败零噪音；静默语义细节见 TryLoadSilently 的注释与 ISingleton 接口约定
        public void Init()
        {
            if (_initStarted || !string.IsNullOrEmpty(_currentLanguage)) return;
            _initStarted = true;

            // 在此记录系统切换检测基线：默认系统下 Init 时 AssetsManager 即已就绪，
            // 避免把基线留到首个 Update 帧与「Init→切换→首帧」窄窗口竞态
            _observedSystemType = AssetsManager.Instance.CurrentSystemType;

            TryLoadSilently(ResolveInitialLanguage()).Forget();
        }

        // ISingleton.Quit：复位当前语言与译文表（含系统切换检测基线，见方法体注释）
        public void Quit()
        {
            _loadGeneration++;
            _table = null;
            _tableHandle?.Dispose();
            _tableHandle = null;
            _currentLanguage = string.Empty;
            _initStarted = false;
            // 复位系统切换检测基线：Quit 阶段资源系统可能仍在变化；下次会话重新观测基线，不误触发重载
            _observedSystemType = UnsetSystemType;
        }

        /// <summary>
        /// 按 key 取译文（未命中返回 [Missing:key] 便于定位；未装载时同样返回占位符，可先判 <see cref="IsLoaded"/>）
        /// <para>Looks up a translation by key; missing entries become a visible placeholder.</para>
        /// </summary>
        /// <param name="key">本地化 key<para>Localization key.</para></param>
        /// <returns>译文；未命中时返回 [Missing:{key}]<para>The translation, or [Missing:{key}] on a miss.</para></returns>
        public string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            if (_table == null) return BuildMissing(key);

            return _table.TryGetValue(key, out var value) ? value : BuildMissing(key);
        }

        /// <summary>
        /// 按 key 取译文并格式化占位符（Dynamic 文案专用入口；占位符与参数不匹配时返回原文并告警，不抛异常）
        /// <para>Fetches a translation and formats its placeholders. Static texts
        /// tolerate extra args; format failures return the raw value with a warning.</para>
        /// </summary>
        /// <param name="key">本地化 key<para>Localization key.</para></param>
        /// <param name="args">占位符参数，按序对应 {0} {1}…<para>Placeholder args, matched in order.</para></param>
        /// <returns>格式化后的译文；格式化失败时返回未格式化原文<para>Formatted text; the raw value when formatting fails.</para></returns>
        public string GetFormat(string key, params object[] args)
        {
            var raw = Get(key);

            // 无参调用（或 Static 误传空参）：直接返回原文，避免 string.Format 空转
            if (args == null || args.Length == 0) return raw;

            try
            {
                return string.Format(raw, args);
            }
            catch (FormatException e)
            {
                if (OpenDebug) D.Warning($"[ Localization ] 文案格式化失败（key：{key}，参数数：{args.Length}），已返回原文。\n{e.Message}");
                return raw;
            }
        }

        /// <summary>
        /// 切换语言：按需加载目标语言的表，成功则整体替换旧表、广播事件并持久化；失败保持原语言
        /// <para>Switches language on demand; keeps the old language on failure.</para>
        /// </summary>
        /// <param name="language">目标语言代码（须存在对应语言表资源）<para>Target language code.</para></param>
        /// <returns>切换是否成功（语言为空 / 与当前相同且已装载 / 加载失败时为 false）<para>Whether the switch succeeded.</para></returns>
        public async UniTask<bool> SwitchLanguage(string language)
        {
            if (string.IsNullOrEmpty(language)) return false;
            if (language == _currentLanguage && _table != null) return false;

            // 抢占代数：使在途的旧装载请求结果作废
            _loadGeneration++;
            var generation = _loadGeneration;

            // 不在装载前抢先改 _currentLanguage：成功时由 TryApplyAsync 统一提交，
            // 失败则状态从未改动，天然保持"上次成功应用的语言"。并发多请求交错时也不会出现语言标记与表不一致。

            // 旧语言表的资源句柄由 TryApplyAsync 在成功替换时释放；加载失败时旧表继续生效。
            if (!await TryApplyAsync(generation, language))
                return false;

            if (AutoPersist) SavePersistedLanguage(language);
            return true;
        }

        /// <summary>
        /// 装载指定语言的表并应用（供启动引导与重试使用；目标语言失败时自动回落兜底 en）
        /// <para>Loads and applies a language table; falls back to en on failure.</para>
        /// </summary>
        /// <param name="language">语言代码<para>Language code.</para></param>
        /// <returns>是否成功装载并应用了某个语言的表<para>Whether a language table was loaded and applied.</para></returns>
        public async UniTask<bool> LoadLanguageAsync(string language)
        {
            if (string.IsNullOrEmpty(language)) return false;

            // 抢占代数，复用统一装载管线（失败回落兜底；与 Init 静默路径共用同一实现）
            _loadGeneration++;
            return await LoadWithFallbackAsync(_loadGeneration, language, silent: false);
        }

        #endregion
    }
}