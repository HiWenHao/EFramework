/*
 * ================================================
 * Describe:        编辑器下按 key 预览译文的数据桥接（优先直读 Luban 导表产物，回落 Resources）
 * Author:          Alvin5100
 * CreationTime:    2026-10-14 17:35:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-10-19 18:15:00
 * ScriptVersion:   0.7
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using EasyFramework.Edit;
using EasyFramework.Dataable;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Localization.Edit
{
    /// <summary>
    /// 编辑器下预览译文的数据桥接
    /// <para>Editor-side preview bridge for translations.</para>
    /// <para>取数优先级：编辑态优先直读 <see cref="DatableConfig.LubanDataPath"/> 的导表产物
    /// （导表即所见，无需等待同步）；配置资产不在场或产物缺失时回落 Resources/L10n
    /// （<see cref="L10nTableStore"/>）。Play 模式透传 <see cref="I18NManager"/>
    /// （其语言表经 AssetsManager 按需加载），保证「预览里看到的」等于「游戏里显示的」。</para>
    /// </summary>
    public static class EditorL10nPreview
    {
        #region Fields

        // 未发现语言表时的兜底语言集合（与清单默认语言一致，保证全新工程下拉框也有可选项）
        private static readonly string[] FallbackLanguages = { LanguageCode.Zh, LanguageCode.En };

        // Luban 导表产物文件名前缀：直接引用运行时单一真源，避免两处约定漂移
        private const string TableFilePrefix = L10nTableStore.TableFilePrefix;

        // 缓存的配置资产（Unity fake-null：资产被删除时自动视为 null 并触发重探测）
        private static DatableConfig _config;

        // 下次允许重试查找配置资产的时间（EditorApplication.timeSinceStartup 秒）
        private static double _nextConfigProbe;

        // 配置资产重探测间隔（秒）：Inspector 高频重绘下避免每次都 FindAssets
        private const double ConfigProbeInterval = 2.0;

        // 主通道发现的语言列表缓存（目录时间戳变化才重扫）
        private static List<string> _diskLanguages;

        // 语言列表缓存对应的导出目录时间戳
        private static DateTime _diskLanguagesStamp;

        // 主通道语言表缓存：语言 → 表（key → 译文）；按 MaxCachedTables 做最近最少使用淘汰
        private static readonly Dictionary<string, Dictionary<string, string>> DiskTables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        // 语言表缓存对应的文件时间戳：语言 → LastWriteTimeUtc（导表重写后自动重读）
        private static readonly Dictionary<string, DateTime> DiskTableStamps =
            new Dictionary<string, DateTime>(StringComparer.Ordinal);

        // 语言表缓存上限：一次取值最多用到「当前预览语言 + en 兜底」两张表，
        // 超出的按最近最少使用淘汰，避免编辑器内存随预览过的语言数线性增长。
        // 上限必须 ≥ 一次取值触及的语言数（当前 Get 最多 2 张），新增取词入口时要一并调整
        private const int MaxCachedTables = 2;

        // 语言表缓存的最近使用顺序（队首最新；与 DiskTables / DiskTableStamps 同步增删）
        // DiskReadRetryAt 故意不在这个同步集合里：首次读盘就失败的语言从未进过本列表，
        // 它的冷却不能被淘汰逻辑清掉，否则会退化成每帧重读
        private static readonly List<string> DiskTableOrder = new List<string>();

        // 各格式产物的探测优先序：bytes 优先（当前导表格式），json 兜底（旧产物 / 未切格式工程）
        private static readonly string[] TableExtensions = { ".bytes", ".json" };

        // 主通道读取失败按路径去重：Inspector 每帧重绘，同一路径只报一次；Invalidate 时清空
        private static readonly HashSet<string> DiskReadFailuresReported =
            new HashSet<string>(StringComparer.Ordinal);

        // 目录扫描失败后的重试时间点（EditorApplication.timeSinceStartup 秒）
        private static double _diskScanRetryAt;

        // 单文件读取失败后的重试时间点：语言 → EditorApplication.timeSinceStartup 秒
        private static readonly Dictionary<string, double> DiskReadRetryAt =
            new Dictionary<string, double>(StringComparer.Ordinal);

        // 主通道读取失败后的冷却间隔（秒）：冷却期内不重试，异常不会每帧重抛；冷却过后自动重试
        private const double DiskRetryInterval = 2.0;

        #endregion

        #region Properties

        /// <summary>
        /// 编辑器预览当前使用的语言（仅编辑态；经 EditorPrefs 持久化，跨编译域重载保持上次选择）
        /// <para>Editor preview language; edit mode only, persisted via EditorPrefs.</para>
        /// <para>Play 模式下预览跟随运行时语言（见 <see cref="FollowsRuntimeLanguage"/>），本值不参与取词。</para>
        /// </summary>
        public static string PreviewLanguage
        {
            get => LocalizationData.PreviewLanguage;
            set => LocalizationData.PreviewLanguage = value;
        }

        /// <summary>
        /// 预览是否正跟随运行时语言
        /// <para>Whether the preview follows the runtime language.</para>
        /// <para>Play 模式且 I18NManager 已确定当前语言时为 true；编辑态恒为 false。
        /// 短路顺序保证编辑态绝不触碰 I18NManager（避免其单例在编辑态被创建）。</para>
        /// </summary>
        public static bool FollowsRuntimeLanguage
            => Application.isPlaying
               && I18NManager.Instance != null
               && !string.IsNullOrEmpty(I18NManager.Instance.CurrentLanguage);

        /// <summary>
        /// 预览数据是否可用（导表产物或 Resources 副本任一存在语言表；供 Inspector 区分「没有语言表」与「表里缺词」）
        /// <para>Whether preview data is available from either the export folder or Resources.</para>
        /// </summary>
        public static bool IsDataAvailable => UseDiskChannel() || L10nTableStore.HasTables;

        /// <summary>
        /// 可选的预览语言集合（优先导表产物发现；不可用时回落 Resources 与兜底集合）
        /// <para>Available preview languages; export folder first, Resources fallback.</para>
        /// </summary>
        public static IReadOnlyList<string> AvailableLanguages
        {
            get
            {
                var dir = GetExportDir();
                if (dir != null)
                {
                    var disk = GetDiskLanguages(dir);
                    if (disk.Count > 0) return disk;
                }

                return L10nTableStore.HasTables ? L10nTableStore.Languages : FallbackLanguages;
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// 切换运行时语言（Play 模式下由预览下拉调用；装载为异步过程，此处不等待，完成后自动广播刷新）
        /// <para>Switches the runtime language from the preview dropdown (play mode only).</para>
        /// </summary>
        public static void TrySwitchRuntimeLanguage(string language)
        {
            if (!Application.isPlaying || I18NManager.Instance == null) return;
            if (string.IsNullOrEmpty(language)) return;

            var manager = I18NManager.Instance;

            SwitchAndReport(manager, language).Forget();
        }

        // 观察切换结果：既不能丢掉返回值（false = 没切过去），也不能丢掉异常
        // （丢弃的 UniTask 异常会变成 UnobservedTaskException 污染日志，用户看不到是哪次切换出的问题）
        private static async UniTaskVoid SwitchAndReport(I18NManager manager, string language)
        {
            try
            {
                // false 有两种含义：装载失败，或被更新的切换请求抢占（最终生效的是别的语言），
                // 因此措辞不写死「失败」，同时用 CurrentLanguage 排除「已切到目标语言」的情况
                if (!await manager.SwitchLanguage(language) && manager.CurrentLanguage != language)
                    D.Warning(LC.Format("Localization.SwitchLanguageNotApplied", language));
            }
            catch (Exception e)
            {
                // 异常可能来自提交语言之后的广播 / 持久化，此时语言其实已经切过去了，不能报「未生效」
                // 退出 Play 模式时在途装载会因单例已销毁而抛异常，切换本就作废，不留红字
                if (Application.isPlaying)
                    D.Error(LC.Format("Localization.SwitchLanguageException", language,
                        e.GetType().Name + ": " + e.Message));
            }
            finally
            {
                // 切换是异步的：完成（成功或失败）后重绘一次，让下拉框立刻回到真实语言
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
        }

        /// <summary>
        /// 取译文预览
        /// <para>Looks up the preview translation.</para>
        /// </summary>
        /// <param name="key">本地化 key<para>Localization key.</para></param>
        /// <returns>译文；未命中或数据不可用时返回 null（由调用方决定显示占位还是提示）<para>The translation, or null on a miss.</para></returns>
        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;

            // 运行态：直接问运行时服务（与场景文本同源）；[Missing:xxx] 占位在预览中等同于缺词，返回 null 交调用方提示
            if (Application.isPlaying && I18NManager.Instance != null)
            {
                var runtime = I18NManager.Instance.Get(key);
                return runtime != null && !runtime.StartsWith(I18NManager.MissingPrefix, StringComparison.Ordinal)
                    ? runtime
                    : null;
            }

            // 编辑态主通道：直读导表产物（导表即所见），当前语言缺词回落 en；产物存在时独占数据源，
            // 不与 Resources 混读——主通道是最新事实，缺词就是真缺词，混读旧副本反而出错
            if (UseDiskChannel())
            {
                var value = TryGetFromDisk(key, PreviewLanguage);
                if (string.IsNullOrEmpty(value) && PreviewLanguage != LanguageCode.En)
                    value = TryGetFromDisk(key, LanguageCode.En);

                return string.IsNullOrEmpty(value) ? null : value;
            }

            // 编辑态回退通道：Resources（配置不在场 / 导出目录为空时），当前语言缺词回落 en
            var fallback = L10nTableStore.TryGet(key, PreviewLanguage);

            if (string.IsNullOrEmpty(fallback) && PreviewLanguage != LanguageCode.En)
                fallback = L10nTableStore.TryGet(key, LanguageCode.En);

            return string.IsNullOrEmpty(fallback) ? null : fallback;
        }

        /// <summary>
        /// 使数据缓存失效，下次取值重新探测配置、发现语言并重读表（导表产物被覆盖后可手动调用）
        /// <para>Invalidates all caches (config probe, language list, tables) and the Resources channel.</para>
        /// </summary>
        public static void Invalidate()
        {
            // 配置资产也可能刚创建（首次导表前不存在），一并触发重探测
            _config = null;
            // 清掉探测节流：否则刚点完刷新还要再等最多一个间隔才重新找配置资产
            _nextConfigProbe = 0;
            _diskLanguages = null;
            _diskScanRetryAt = 0;
            DiskReadRetryAt.Clear();
            DiskReadFailuresReported.Clear();
            DiskTables.Clear();
            DiskTableStamps.Clear();
            DiskTableOrder.Clear();
            L10nTableStore.Invalidate();
        }

        // 主通道是否可用：配置资产存在、导出目录存在且至少发现一张语言表
        private static bool UseDiskChannel()
        {
            var dir = GetExportDir();
            return dir != null && GetDiskLanguages(dir).Count > 0;
        }

        // 获取导表产物目录的绝对路径；配置资产不存在 / 路径为空 / 目录不存在时返回 null
        private static string GetExportDir()
        {
            // 节流重探测：找不到时不放弃，间隔后重试（首次创建配置资产后无需域重载即可生效）
            if (_config == null && EditorApplication.timeSinceStartup >= _nextConfigProbe)
            {
                _nextConfigProbe = EditorApplication.timeSinceStartup + ConfigProbeInterval;
                if (EditorUtils.CheckAssets<DatableConfig>(out var path))
                    _config = EditorUtils.LoadSettingAtPath<DatableConfig>(path);
            }

            // Unity fake-null：资产被删除时回到 null 分支
            if (_config == null) return null;
            if (string.IsNullOrWhiteSpace(_config.LubanDataPath)) return null;

            string dir = ResolveProjectPath(_config.LubanDataPath);
            return Directory.Exists(dir) ? dir : null;
        }

        // 归一化 LubanDataPath 为绝对路径（相对值按工程根拼接，绝对值直接使用）
        private static string ResolveProjectPath(string path)
        {
            string normalized = path.Replace('\\', '/').Trim();
            if (Path.IsPathRooted(normalized)) return normalized;

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            return Path.GetFullPath(Path.Combine(projectRoot, normalized));
        }

        // 扫描导出目录，从文件名发现语言（目录时间戳变化才重扫；en 优先排序；.json/.bytes 等格式均参与发现）
        private static List<string> GetDiskLanguages(string dir)
        {
            // 扫描失败后的冷却期内不重扫（否则每帧构造一次异常），沿用上一次成功的语言列表
            if (EditorApplication.timeSinceStartup < _diskScanRetryAt) return _diskLanguages ?? new List<string>();

            try
            {
                var stamp = Directory.GetLastWriteTimeUtc(dir);
                if (_diskLanguages != null && stamp == _diskLanguagesStamp) return _diskLanguages;

                var languages = new List<string>();
                foreach (string file in Directory.GetFiles(dir, TableFilePrefix + "*"))
                {
                    if (file.EndsWith(".meta", StringComparison.Ordinal)) continue;

                    var name = Path.GetFileNameWithoutExtension(file);
                    var language = name.StartsWith(TableFilePrefix, StringComparison.Ordinal)
                        ? name[TableFilePrefix.Length..]
                        : string.Empty;

                    if (string.IsNullOrEmpty(language) || languages.Contains(language)) continue;
                    languages.Add(language);
                }

                languages.Sort(CompareLanguages);
                _diskLanguages = languages;
                _diskLanguagesStamp = stamp;
                // 扫成功就把这条路径的告警摘掉：之后同一路径再出问题能重新报出来
                DiskReadFailuresReported.Remove(dir);
                return languages;
            }
            catch (Exception e)
            {
                // 目录在探测后被删 / 权限不足 / 导表正在写：异常绝不能冒泡进 OnGUI（每帧抛异常会刷屏并让预览整体不可用）。
                // 失败态只按时间预算冷却，不写 _diskLanguagesStamp：瞬时故障恢复后目录时间戳不会变，
                // 若把失败态按时间戳缓存，空列表会被永久钉死（Invalidate 全仓无调用者，没有手动逃生口）。
                // 回落上一次成功的列表（与 TryGetFromDisk 的旧缓存回落一致）：瞬时故障期间继续显示上一版语言集合，
                // 比把下拉框整体翻到 Resources 通道更接近事实
                ReportDiskReadFailure(dir, e);
                _diskScanRetryAt = EditorApplication.timeSinceStartup + DiskRetryInterval;
                return _diskLanguages ?? new List<string>();
            }
        }

        // 语言排序：兜底语言（en）最前，其余按字典序
        private static int CompareLanguages(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return 0;
            if (string.Equals(a, LanguageCode.En, StringComparison.Ordinal)) return -1;
            if (string.Equals(b, LanguageCode.En, StringComparison.Ordinal)) return 1;
            return string.CompareOrdinal(a, b);
        }

        // 维护语言表缓存的最近使用顺序并按上限淘汰（被淘汰的语言下次取词时按文件时间戳重读）
        private static void TouchTableOrder(string language)
        {
            DiskTableOrder.Remove(language);
            DiskTableOrder.Insert(0, language);

            while (DiskTableOrder.Count > MaxCachedTables)
            {
                var evicted = DiskTableOrder[DiskTableOrder.Count - 1];
                DiskTableOrder.RemoveAt(DiskTableOrder.Count - 1);
                DiskTables.Remove(evicted);
                DiskTableStamps.Remove(evicted);
                // 被淘汰的语言已无旧表可回落：保留冷却只会让它在冷却期内静默按缺词返回
                DiskReadRetryAt.Remove(evicted);
            }
        }

        // 主通道取词（文件时间戳缓存：导表重写后自动重读，未变直接用缓存）
        private static string TryGetFromDisk(string key, string language)
        {
            string dir = GetExportDir();
            if (dir == null) return null;

            // 按格式优先序定位产物文件（同语言多格式并存时取优先级最高者）
            string path = null;
            foreach (var ext in TableExtensions)
            {
                var candidate = Path.Combine(dir, TableFilePrefix + language + ext);
                if (!File.Exists(candidate)) continue;
                path = candidate;
                break;
            }

            if (path == null) return null;

            var stamp = File.GetLastWriteTimeUtc(path);
            if (DiskTables.TryGetValue(language, out var table) && DiskTableStamps[language] == stamp)
            {
                // 缓存命中同样说明这条路径现在读得到：把之前的告警摘掉
                DiskReadFailuresReported.Remove(path);
                TouchTableOrder(language);
                return table.GetValueOrDefault(key);
            }

            // 读取失败后的冷却期内不重试：文件被占用 / 导表写了一半时，异常不该每帧重抛
            if (DiskReadRetryAt.TryGetValue(language, out var retryAt) &&
                EditorApplication.timeSinceStartup < retryAt)
                return table != null ? table.GetValueOrDefault(key) : null;

            // 格式无关：json / Luban bytes 等由解析层按内容分发
            try
            {
                table = L10nTableParser.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                DiskTables[language] = table;
                DiskTableStamps[language] = stamp;
                TouchTableOrder(language);
                // 读成功就把这条路径的告警与冷却摘掉：之后同一路径再出问题能重新报出来
                DiskReadFailuresReported.Remove(path);
                DiskReadRetryAt.Remove(language);
            }
            catch (Exception e)
            {
                // 文件被占用 / 导表写了一半 / 目录消失：回落旧缓存（没有就当缺词），不让异常冒泡进 OnGUI
                ReportDiskReadFailure(path, e);
                DiskReadRetryAt[language] = EditorApplication.timeSinceStartup + DiskRetryInterval;
                return table != null ? table.GetValueOrDefault(key) : null;
            }

            return table.GetValueOrDefault(key);
        }

        // 主通道读取失败按路径去重：Inspector 每帧重绘，同一路径只报一次
        private static void ReportDiskReadFailure(string path, Exception e)
        {
            if (path == null || !DiskReadFailuresReported.Add(path)) return;

            D.Error(LC.Format("Localization.PreviewReadFailed", path, e.GetType().Name + ": " + e.Message));
        }

        #endregion
    }
}
