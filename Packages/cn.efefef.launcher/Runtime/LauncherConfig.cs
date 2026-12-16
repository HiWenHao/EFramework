/*
 * ================================================
 * Describe:        This script is used to store the launcher settings.
 * Author:          Alvin8412
 * CreationTime:    2026-11-14 15:58:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 12:20:00
 * ScriptVersion:   0.5
 * ================================================
 */

using System;
using UnityEngine;
using YooAsset;

namespace EasyFramework.Launcher
{
    /// <summary>
    /// 一个热更程序集的来源
    /// <para>Source of a single hot update assembly.</para>
    /// </summary>
    [Serializable]
    public sealed class HotUpdateDllEntry
    {
        /// <summary>
        /// 程序集名称（建议与 dll 同名）
        /// <para>Assembly name (preferably matching the dll name)</para>
        /// </summary>
        [HeaderPro("名称（建议与 dll 同名）", "Name (match the dll name)", HeaderProType.Note)]
        public string Name = string.Empty;

        /// <summary>
        /// 定位地址（空则用兜底资源）
        /// <para>Load location (empty uses the fallback asset)</para>
        /// </summary>
        [HeaderPro("定位地址（空则用兜底资源）", "Location (empty uses fallback)", HeaderProType.Note)]
        public string Location = string.Empty;

        /// <summary>
        /// 随包兜底资源（编辑器模拟 / 离线包）
        /// <para>Bundled fallback asset (editor simulate / offline build)</para>
        /// </summary>
        [HeaderPro("随包兜底资源（编辑器模拟 / 离线包）", "Bundled fallback (simulate / offline)", HeaderProType.Note)]
        public TextAsset FallbackAsset;

        /// <summary>
        /// 是否启用该条目
        /// <para>Whether this entry is enabled</para>
        /// </summary>
        [HeaderPro("启用", "Enabled", HeaderProType.Note)] public bool Enabled = true;
    }

    /// <summary>
    /// 启动配置
    /// <para>Launcher configuration.</para>
    /// </summary>
    [CreateAssetMenu(fileName = "LauncherConfig", menuName = "EF/Launcher Config", order = 201)]
    public sealed class LauncherConfig : ScriptableObject
    {
        #region 资源包 / Package

        // 每个分组起点：横线 + 加粗暖黄标题；组内说明用 Note，关键约束用 BoldNote
        [HeaderPro("", "", HeaderProType.Separator)]
        [HeaderPro("资源包 · 运行模式（编辑器模拟 / 出包主机）", "Package · play mode (simulate / host)", HeaderProType.Title)]
        public EPlayMode PlayMode = EPlayMode.HostPlayMode;

        [HeaderPro("资源包名（与构建配置一致）", "Package name (match build config)", HeaderProType.Note)]
        public string PackageName = "DefaultPackage";

        [HeaderPro("请求超时（秒）", "Request timeout (s)", HeaderProType.Note)]
        public int TimeoutSeconds = 60;

        [HeaderPro("最大并发下载数", "Max concurrent downloads", HeaderProType.Note)]
        public int DownloadingMaxNumber = 10;

        [HeaderPro("单文件下载重试次数", "Per-file retry count", HeaderProType.Note)]
        public int FailedTryAgain = 3;

        #endregion

        #region 重试 / Retry

        [HeaderPro("", "", HeaderProType.Separator)]
        [HeaderPro("重试 · 最大次数（0 = 默认）", "Retry · max count (0 = default)", HeaderProType.Title)]
        public int MaxRetryCount = 0;

        [HeaderPro("重试间隔（秒，0 = 默认；首次不等待）", "Retry delay (s, 0 = default; no wait on first)", HeaderProType.Note)]
        public float RetryDelaySeconds = 0f;

        [HeaderPro("失败后自动退避重试（默认关，通常由界面触发）", "Auto retry with backoff (off by default, UI-triggered)", HeaderProType.BoldNote)]
        public bool AutoRetryOnFailure = false;

        #endregion

        #region 程序集 / Assemblies

        [HeaderPro("", "", HeaderProType.Separator)]
        [HeaderPro("AOT 元数据（与 HybridCLR patchAOTAssemblies 一致）", "AOT metadata (match HybridCLR patchAOTAssemblies)", HeaderProType.Title)]
        public TextAsset[] AotMetadataDlls = Array.Empty<TextAsset>();

        [HeaderPro("热更程序集（顺序 = 拓扑加载序，被依赖者在前）", "Hotfix assemblies (topological load order)", HeaderProType.BoldNote)]
        public HotUpdateDllEntry[] HotfixDlls = Array.Empty<HotUpdateDllEntry>();

        #endregion

        #region 完整性 / Integrity

        [HeaderPro("", "", HeaderProType.Separator)]
        [HeaderPro("热更 DLL 完整性（SHA-256 清单，必填）", "Hotfix DLL integrity (SHA-256 manifest, required)", HeaderProType.Title)]
        [HeaderPro("清单的 YooAsset 地址（随热更资源一同下发；为空则用随包兜底）",
            "Manifest YooAsset location (shipped with hot update resources; empty uses the bundled fallback)",
            HeaderProType.Note)]
        public string HotfixManifestLocation = string.Empty;

        [HeaderPro("清单随包兜底（离线 / 编辑器模拟；清单缺失或解析失败会中止启动）",
            "Bundled manifest fallback (offline / editor simulate; missing or malformed aborts boot)",
            HeaderProType.BoldNote)]
        public TextAsset HotfixManifestFallback;

        #endregion

        #region 入口 / Entry

        [HeaderPro("", "", HeaderProType.Separator)]
        [HeaderPro("热更入口 · 类型全名（如 EFExample.HotfixTest）", "Entry · type full name (e.g. EFExample.HotfixTest)", HeaderProType.Title)]
        public string EntryType = string.Empty;

        [HeaderPro("入口方法（public/private static 无参；返回 void 立即完成且不打告警，" +
                   "返回 IEnumerator / Task / UniTask / UniTask<T> 会被等待，其它返回类型只打告警）。入口必须可重入：失败后重试会再次调用它",
            "Entry method (public/private static, no args; void completes immediately with no warning, " +
            "IEnumerator / Task / UniTask / UniTask<T> are awaited, any other return type only logs a warning). The entry must be re-entrant: a retry invokes it again",
            HeaderProType.BoldNote)]
        public string EntryMethod = "Init";

        #endregion

        #region 配置自检

        // Inspector 里就把能查的查掉：这些错要到运行时才暴露，表现是"启动卡住"或"出包必崩"
        private void OnValidate()
        {
            if (HotfixDlls != null)
            {
                for (int i = 0; i < HotfixDlls.Length; i++)
                {
                    var entry = HotfixDlls[i];
                    if (entry is not { Enabled: true })
                        continue;

                    if (string.IsNullOrWhiteSpace(entry.Name))
                    {
                        D.Warning(
                            $"[ LauncherConfig ] {name}: HotfixDlls[{i}] 的 Name 为空，" +
                            "重试去重、拓扑排序、失效条目检测都会认错它。");
                    }

                    if (string.IsNullOrWhiteSpace(entry.Location) && entry.FallbackAsset == null)
                    {
                        D.Warning(
                            $"[ LauncherConfig ] {name}: HotfixDlls[{i}]（{entry.Name}）既没有 Location " +
                            "也没有 FallbackAsset，启动时必然加载不到。");
                    }
                }
            }

            // 热更 DLL 加载前必须比对清单；两项都为空会稳定走到运行时失败，提前在 Inspector 里点名
            bool hasEnabledHotfix = false;
            if (HotfixDlls != null)
            {
                for (int i = 0; i < HotfixDlls.Length; i++)
                {
                    if (HotfixDlls[i] is { Enabled: true })
                    {
                        hasEnabledHotfix = true;
                        break;
                    }
                }
            }

            if (hasEnabledHotfix
                && string.IsNullOrWhiteSpace(HotfixManifestLocation)
                && HotfixManifestFallback == null)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: 配置了启用的热更程序集，但没有绑定 SHA-256 清单" +
                    "（HotfixManifestLocation / HotfixManifestFallback），启动会在加载热更 DLL 时失败。" +
                    "请执行 EF.Launcher/🧾 Generate Hotfix Dll Manifest。");
            }

            // 数值范围：负超时会让 UnityWebRequest 走「不启用超时」；0 并发在 YooAsset 2.3.19 里被
            // Mathf.Clamp(…, 1, MAX_LOADER_COUNT) 兜成 1，不会崩，但配置本身无意义。两项都按「写错就早失败」拦下。
            // TimeoutSeconds == 0 保持既有语义（不启用超时），这里只点名风险，不判非法。
            if (TimeoutSeconds < 0)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: TimeoutSeconds 为负数（{TimeoutSeconds}），启动会被判为配置非法。");
            }
            else if (TimeoutSeconds == 0)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: TimeoutSeconds 为 0，版本请求与清单更新不会超时，" +
                    "连接挂起且不报错时会永久停在 CheckingVersion（连接被拒 / 断网仍会报 VersionRequestFailed）；" +
                    "需要兜底请填一个正数秒。");
            }

            if (DownloadingMaxNumber < 1)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: DownloadingMaxNumber 为 {DownloadingMaxNumber}，" +
                    "下载并发数至少为 1，启动会被判为配置非法。");
            }

            if (FailedTryAgain < 0)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: FailedTryAgain 为负数（{FailedTryAgain}），启动会被判为配置非法。");
            }

            // 空值由 ValidateConfig 在启动前判为配置非法；类型名 / 方法名填错要到第 7 步才暴露（EntryNotFound），
            // 所以这里把两种情况分开点名
            if (string.IsNullOrWhiteSpace(EntryType))
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: EntryType 为空，启动会被判为配置非法。");
            }
            else if (EntryType.IndexOfAny(new[] { '(', ')', '<', ' ', '\t' }) >= 0)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: EntryType「{EntryType}」看起来不是类型全名，" +
                    "不要带泛型参数、括号或空格。");
            }

            if (string.IsNullOrWhiteSpace(EntryMethod))
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: EntryMethod 为空，启动会被判为配置非法。");
            }
            else if (EntryMethod.IndexOfAny(new[] { '(', ')', '.', ' ', '\t' }) >= 0)
            {
                D.Warning(
                    $"[ LauncherConfig ] {name}: EntryMethod「{EntryMethod}」看起来不是方法名，" +
                    "只要方法名本身，不要带 ()、参数或命名空间前缀。");
            }

            if (AotMetadataDlls == null) return;

            for (int i = 0; i < AotMetadataDlls.Length; i++)
            {
                if (AotMetadataDlls[i] != null)
                    continue;

                D.Warning(
                    $"[ LauncherConfig ] {name}: AotMetadataDlls[{i}] 引用丢失（重新 Generate 后 .meta GUID 会变），" +
                    "跑一次 🔄 Sync Hotfix Dll Entries 重绑。");
            }
        }

        #endregion
    }
}
