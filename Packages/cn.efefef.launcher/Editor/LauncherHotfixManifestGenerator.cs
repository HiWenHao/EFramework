/*
 * ================================================
 * Describe:        Generate the SHA-256 manifest of hot update DLLs.
 * Author:          Alvin8412
 * CreationTime:    2026-12-02 00:00:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-15 11:05:00
 * ScriptVersion:   0.2
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using EasyFramework.Edit;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using YooAsset;
using YooAsset.Editor;
using BuildReport = UnityEditor.Build.Reporting.BuildReport;

namespace EasyFramework.Launcher.Editor
{
    /// <summary>
    /// 一次清单生成的结果。
    /// <para>Result of one manifest generation run.</para>
    /// </summary>
    internal sealed class HotfixManifestResult
    {
        /// <summary>清单资产路径（生成成功时）<para>Manifest asset path when generated.</para></summary>
        public string ManifestPath;

        /// <summary>清单的 YooAsset 地址<para>YooAsset location of the manifest.</para></summary>
        public string ManifestLocation;

        /// <summary>写入清单的条目数<para>Number of entries written to the manifest.</para></summary>
        public int EntryCount;

        /// <summary>地址无法解析、资产缺失等导致不能生成清单的问题<para>Problems that prevent generating a valid manifest.</para></summary>
        public readonly List<string> Problems = new List<string>();

        /// <summary>失败原因（空 = 成功）<para>Failure reason (empty = success).</para></summary>
        public string Error;
    }

    /// <summary>
    /// 构建期生成热更 DLL 的 SHA-256 清单，并随热更资源一同下发。
    /// <para>Generates the SHA-256 manifest of hot update DLLs at build time and ships it with hot update resources.</para>
    /// </summary>
    /// <remarks>
    /// 清单放在热更 .dll.bytes 所在目录，使用与它们相同的 YooAsset 收集规则即可随热更资源一起发布。
    /// 运行时 <see cref="Launcher"/> 只接受清单中登记且哈希一致的程序集。
    /// <para>The manifest lives next to the hotfix .dll.bytes so the same YooAsset collector can ship it.
    /// The runtime only accepts assemblies listed in the manifest with a matching hash.</para>
    /// 生成的是哈希清单，不是签名：见 <see cref="HotfixDllManifest"/> 的边界说明。
    /// <para>This produces a hash manifest, not a signature; see the trust-boundary note on <see cref="HotfixDllManifest"/>.</para>
    /// </remarks>
    internal static class LauncherHotfixManifestGenerator
    {
        private const string ManifestFileName = "HotfixDllManifest.json";

        private const string DialogTitle = "EF.Launcher";
        private const string MenuPath = MenuItemToolkit.Launcher + "🧾 Generate Hotfix Dll Manifest";

        [MenuItem(MenuPath, false, MenuItemToolkit.LauncherPriority + 54)]
        public static void GenerateFromMenu()
        {
            var config = LauncherHotfixDllSortTool.ResolveTargetConfig(createIfMissing: false);
            if (config == null)
            {
                EditorUtility.DisplayDialog(DialogTitle, LC.Combine("Launcher.SelectConfigToFill"),
                    LC.Combine("Launcher.OkConfirm"));
                return;
            }

            var result = Generate(config, apply: true);
            string message = BuildMenuMessage(result);

            if (!string.IsNullOrEmpty(result.Error))
                D.Error("[EF.Launcher] " + message.Replace("\n", "\n[EF.Launcher] "));
            else
                D.Log("[EF.Launcher] " + message.Replace("\n", "\n[EF.Launcher] "));

            EditorUtility.DisplayDialog(DialogTitle, message, LC.Combine("Launcher.Ok"));
        }

        /// <summary>
        /// 按 <see cref="LauncherConfig.HotfixDlls"/> 生成清单。
        /// <para>Generates the manifest for the enabled entries in <see cref="LauncherConfig.HotfixDlls"/>.</para>
        /// </summary>
        /// <remarks>
        /// 任一启用条目找不到本地 .dll.bytes 时整体失败、不写半份清单：运行时会拒绝加载缺失条目，
        /// 半份清单只会把问题推迟到启动阶段。
        /// <para>If any enabled entry has no local .dll.bytes the whole run fails and nothing is written:
        /// the runtime rejects missing entries, so a partial manifest only defers the failure to boot.</para>
        /// </remarks>
        internal static HotfixManifestResult Generate(LauncherConfig config, bool apply)
        {
            var result = new HotfixManifestResult();

            if (config == null)
            {
                result.Error = LC.Combine("Launcher.ConfigRequired");
                return result;
            }

            try
            {
                var entries = config.HotfixDlls;
                if (entries == null || entries.Length == 0)
                    return result;

                // YooAsset 收集结果就是运行时 LoadAssetAsync 的地址来源；地址解析不了直接失败，绝不猜
                if (!TryBuildAddressMap(config, out var locationMap, out string mapError))
                {
                    result.Error = mapError;
                    return result;
                }

                var hashes = new List<HotfixDllHashEntry>(entries.Length);
                var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenLocations = new HashSet<string>(StringComparer.Ordinal);
                string anchorDir = null;

                string manifestAssetPath = null;
                if (config.HotfixManifestFallback != null)
                {
                    manifestAssetPath = AssetDatabase.GetAssetPath(config.HotfixManifestFallback);
                    if (string.IsNullOrEmpty(manifestAssetPath))
                    {
                        result.Error = LC.Combine("Launcher.ManifestAssetNoPath");
                        return result;
                    }
                }

                for (int i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    if (entry is not { Enabled: true })
                        continue;

                    string name = LauncherHotfixDllSortTool.ResolveAssemblyName(entry);
                    if (string.IsNullOrEmpty(name))
                    {
                        result.Problems.Add(LC.Format("Launcher.ManifestEntryNoName", i + 1));
                        continue;
                    }

                    // 同名条目运行时只会加载第一个，清单也只登记第一个
                    if (!seenNames.Add(name))
                        continue;

                    string location = HotfixDllLocation.Resolve(entry);
                    string assetPath;

                    if (!string.IsNullOrEmpty(location))
                    {
                        if (!seenLocations.Add(location))
                        {
                            result.Problems.Add(LC.Format("Launcher.ManifestDuplicateLocation", location, name));
                            continue;
                        }

                        if (!locationMap.TryResolve(location, out assetPath, out string resolveError))
                        {
                            result.Problems.Add(LC.Format("Launcher.ManifestResolveLocationFailed", name, resolveError));
                            continue;
                        }
                    }
                    else
                    {
                        if (entry.FallbackAsset == null)
                        {
                            result.Problems.Add(LC.Format("Launcher.ManifestNoLocationNoFallback", name));
                            continue;
                        }

                        assetPath = AssetDatabase.GetAssetPath(entry.FallbackAsset);
                        if (string.IsNullOrEmpty(assetPath))
                        {
                            result.Problems.Add(LC.Format("Launcher.ManifestFallbackNoPath", name));
                            continue;
                        }
                    }

                    var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
                    if (asset == null)
                    {
                        result.Problems.Add(LC.Format("Launcher.ManifestNotTextAsset", name, location, assetPath));
                        continue;
                    }

                    byte[] bytes = asset.bytes;
                    if (bytes == null || bytes.Length == 0)
                    {
                        result.Problems.Add(LC.Format("Launcher.ManifestEmptyHashInput", name, assetPath));
                        continue;
                    }

                    if (anchorDir == null)
                        anchorDir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');

                    hashes.Add(new HotfixDllHashEntry
                    {
                        name = name,
                        location = location,
                        sha256 = ComputeSha256(bytes),
                    });
                }

                result.EntryCount = hashes.Count;

                if (result.Problems.Count > 0)
                {
                    result.Error = FormatProblems(result.Problems);
                    return result;
                }

                if (hashes.Count == 0)
                    return result;

                if (string.IsNullOrEmpty(manifestAssetPath))
                {
                    if (string.IsNullOrEmpty(anchorDir))
                    {
                        result.Error = LC.Combine("Launcher.ManifestNoAnchor");
                        return result;
                    }

                    manifestAssetPath = anchorDir + "/" + ResolveManifestFileName(config);
                }

                result.ManifestPath = manifestAssetPath;

                if (!apply)
                    return result;

                WriteManifestAsset(manifestAssetPath, hashes);
                var manifestAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(manifestAssetPath);
                if (manifestAsset == null)
                {
                    result.Error = LC.Format("Launcher.ManifestReimportFailed", manifestAssetPath);
                    return result;
                }

                // 清单写入后重新收集，用 collector 的真实地址推导 Location，不再用文件名猜
                if (!TryBuildAddressMap(config, out var refreshedMap, out string refreshError))
                {
                    result.Error = refreshError;
                    return result;
                }

                if (!TryResolveManifestLocation(config, refreshedMap, manifestAssetPath,
                        out string manifestLocation, out string locationError))
                {
                    result.Error = locationError;
                    return result;
                }

                result.ManifestLocation = manifestLocation;

                bool changed = config.HotfixManifestFallback != manifestAsset
                               || !string.Equals(config.HotfixManifestLocation, manifestLocation,
                                   StringComparison.Ordinal);

                config.HotfixManifestFallback = manifestAsset;
                config.HotfixManifestLocation = manifestLocation;

                if (changed)
                {
                    EditorUtility.SetDirty(config);
                    AssetDatabase.SaveAssets();
                }

                return result;
            }
            catch (Exception e)
            {
                result.Error = LC.Format("Launcher.ManifestGenerateFailed", e.Message);
                return result;
            }
        }

        // YooAsset 运行时的 Location 映射包含：资产路径、无后缀路径（SupportExtensionless）、Address。
        // 这里按同一口径登记全部别名；运行时不会接受的形态（例如未启用 Addressable 的 Address）不登记。
        private sealed class CollectedLocationMap
        {
            /// <summary>资产路径与 Address：运行时按精确键命中。</summary>
            public readonly Dictionary<string, string> Exact = new Dictionary<string, string>(StringComparer.Ordinal);

            /// <summary>无后缀路径：YooAsset 遇到重名会跳过后者，这里保留全部候选，解析时歧义直接失败。</summary>
            public readonly Dictionary<string, List<string>> Extensionless =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);

            /// <summary>资产路径 → collector 生成的 Address（用于推导清单自身的 Location）。</summary>
            public readonly Dictionary<string, List<string>> AddressesByPath =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);

            public bool TryResolve(string location, out string assetPath, out string reason)
            {
                if (Exact.TryGetValue(location, out assetPath))
                {
                    reason = null;
                    return true;
                }

                if (Extensionless.TryGetValue(location, out var candidates))
                {
                    if (candidates.Count == 1)
                    {
                        assetPath = candidates[0];
                        reason = null;
                        return true;
                    }

                    assetPath = null;
                    reason = LC.Format("Launcher.LocationMultipleAssets", location, string.Join(", ", candidates));
                    return false;
                }

                assetPath = null;
                reason = LC.Format("Launcher.LocationNotMapped", location);
                return false;
            }
        }

        // 用 YooAsset 自己的收集结果建立 “运行时 Location → 资产路径” 映射。
        private static bool TryBuildAddressMap(LauncherConfig config,
            out CollectedLocationMap map, out string error)
        {
            map = null;
            error = null;

            if (string.IsNullOrWhiteSpace(config.PackageName))
            {
                error = LC.Combine("Launcher.PackageNameEmpty");
                return false;
            }

            // 不要用 AssetBundleCollectorSettingData.Setting：它缺文件时会自动在 Assets 下创建资产。
            // 生成器只读现有配置，找不到就失败，绝不改工程里的其它文件。
            if (!TryLoadCollectorSetting(out var setting, out error))
                return false;

            try
            {
                var collect = setting.BeginCollect(config.PackageName, true, true);
                var result = new CollectedLocationMap();
                var collected = new List<(string Path, string Address)>(collect.CollectAssets.Count);

                foreach (var info in collect.CollectAssets)
                {
                    if (info == null || info.CollectorType != ECollectorType.MainAssetCollector)
                        continue;

                    string path = info.AssetInfo != null ? info.AssetInfo.AssetPath : null;
                    if (string.IsNullOrEmpty(path))
                        continue;

                    string address = collect.Command.EnableAddressable && !string.IsNullOrEmpty(info.Address)
                        ? info.Address
                        : string.Empty;

                    collected.Add((path, address));

                    // 1) 资产路径：YooAsset 运行时始终接受
                    if (!TryAddExact(result, path, path, out error))
                        return false;

                    // 2) Address：仅在启用 Addressable 时登记
                    if (!string.IsNullOrEmpty(address))
                    {
                        if (!TryAddExact(result, address, path, out error))
                            return false;

                        if (!result.AddressesByPath.TryGetValue(path, out var addresses))
                        {
                            addresses = new List<string>();
                            result.AddressesByPath.Add(path, addresses);
                        }

                        if (!addresses.Contains(address))
                            addresses.Add(address);
                    }
                }

                // 3) 无后缀路径：SupportExtensionless 时 YooAsset 才会注册；精确键已存在则运行时跳过
                if (collect.Command.SupportExtensionless)
                {
                    for (int i = 0; i < collected.Count; i++)
                    {
                        string path = collected[i].Path;
                        string extensionless = Path.ChangeExtension(path, null);
                        if (string.IsNullOrEmpty(extensionless)
                            || string.Equals(extensionless, path, StringComparison.Ordinal)
                            || result.Exact.ContainsKey(extensionless))
                        {
                            continue;
                        }

                        if (!result.Extensionless.TryGetValue(extensionless, out var paths))
                        {
                            paths = new List<string>();
                            result.Extensionless.Add(extensionless, paths);
                        }

                        if (!paths.Contains(path))
                            paths.Add(path);
                    }
                }

                map = result;
                return true;
            }
            catch (Exception e)
            {
                error = LC.Format("Launcher.CollectorReadFailed", config.PackageName, e.Message);
                return false;
            }
        }

        private static bool TryAddExact(CollectedLocationMap map, string location, string assetPath, out string error)
        {
            error = null;

            if (map.Exact.TryGetValue(location, out string existing))
            {
                if (string.Equals(existing, assetPath, StringComparison.Ordinal))
                    return true;

                error = LC.Format("Launcher.LocationConflict", location, existing, assetPath);
                return false;
            }

            map.Exact.Add(location, assetPath);
            return true;
        }

        private static bool TryLoadCollectorSetting(out AssetBundleCollectorSetting setting, out string error)
        {
            setting = null;
            error = null;

            string[] guids = AssetDatabase.FindAssets("t:AssetBundleCollectorSetting");
            if (guids.Length == 0)
            {
                error = LC.Combine("Launcher.CollectorSettingMissing");
                return false;
            }

            if (guids.Length > 1)
            {
                error = LC.Format("Launcher.CollectorSettingMultiple", guids.Length);
                return false;
            }

            string path = AssetDatabase.GUIDToAssetPath(guids[0]);
            setting = AssetDatabase.LoadAssetAtPath<AssetBundleCollectorSetting>(path);
            if (setting == null)
            {
                error = LC.Format("Launcher.CollectorSettingLoadFailed", path);
                return false;
            }

            return true;
        }

        // 清单自身也必须能被 collector 按某个地址解析到；否则运行时按 Location 取不到清单
        private static bool TryResolveManifestLocation(LauncherConfig config,
            CollectedLocationMap map, string manifestAssetPath,
            out string location, out string error)
        {
            location = null;
            error = null;

            string configured = config.HotfixManifestLocation;
            if (!string.IsNullOrWhiteSpace(configured)
                && map.TryResolve(configured, out string configuredPath, out _)
                && string.Equals(configuredPath, manifestAssetPath, StringComparison.Ordinal))
            {
                location = configured;
                return true;
            }

            // 优先 Address（可寻址包最稳定的加载方式）
            if (map.AddressesByPath.TryGetValue(manifestAssetPath, out var addresses))
            {
                if (addresses.Count > 1)
                {
                    error = LC.Format("Launcher.ManifestMultipleAddresses", manifestAssetPath,
                        FormatAddressList(addresses));
                    return false;
                }

                if (addresses.Count == 1)
                {
                    location = addresses[0];
                    WarnIfManifestLocationChanged(configured, location);
                    return true;
                }
            }

            // 其次资产路径：YooAsset 运行时始终接受
            if (map.Exact.TryGetValue(manifestAssetPath, out string mappedPath)
                && string.Equals(mappedPath, manifestAssetPath, StringComparison.Ordinal))
            {
                location = manifestAssetPath;
                WarnIfManifestLocationChanged(configured, location);
                return true;
            }

            // 最后无后缀路径：仅在唯一时使用
            var extensionless = new List<string>();
            foreach (var pair in map.Extensionless)
            {
                if (pair.Value.Count == 1
                    && string.Equals(pair.Value[0], manifestAssetPath, StringComparison.Ordinal))
                {
                    extensionless.Add(pair.Key);
                }
            }

            if (extensionless.Count == 1)
            {
                location = extensionless[0];
                WarnIfManifestLocationChanged(configured, location);
                return true;
            }

            error = extensionless.Count > 1
                ? LC.Format("Launcher.ManifestMultipleExtensionless", manifestAssetPath,
                    FormatAddressList(extensionless))
                : LC.Format("Launcher.ManifestNotCollected", manifestAssetPath);
            return false;
        }

        private static void WarnIfManifestLocationChanged(string configured, string location)
        {
            if (!string.IsNullOrWhiteSpace(configured)
                && !string.Equals(configured, location, StringComparison.Ordinal))
            {
                D.Warning(LC.Format("Launcher.ManifestLocationUpdated", configured, location));
            }
        }

        private static string FormatAddressList(List<string> addresses)
        {
            return addresses.Count == 0 ? LC.Combine("Launcher.None") : string.Join(", ", addresses);
        }

        private static string FormatProblems(List<string> problems)
        {
            var sb = new StringBuilder();
            sb.AppendLine(LC.Combine("Launcher.ManifestProblemsHeader"));
            for (int i = 0; i < problems.Count; i++)
                sb.AppendLine("  - " + problems[i]);
            return sb.ToString();
        }

        private static string BuildMenuMessage(HotfixManifestResult result)
        {
            if (!string.IsNullOrEmpty(result.Error))
                return result.Error;

            if (result.EntryCount == 0)
            {
                return LC.Combine("Launcher.ManifestNoEnabledAssembly");
            }

            return LC.Format("Launcher.ManifestGenerated",
                result.ManifestPath, result.EntryCount, result.ManifestLocation);
        }

        // 同一 .bytes 目录可能被多个 LauncherConfig 共用，清单按配置名落盘避免互相覆盖
        private static string ResolveManifestFileName(LauncherConfig config)
        {
            string name = config != null ? config.name : null;
            if (string.IsNullOrWhiteSpace(name))
                return ManifestFileName;

            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length + ManifestFileName.Length + 1);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }

            sb.Append('.');
            sb.Append(ManifestFileName);
            return sb.ToString();
        }

        private static void WriteManifestAsset(string assetPath, List<HotfixDllHashEntry> hashes)
        {
            assetPath = assetPath.Replace('\\', '/');
            EnsureFolder(assetPath);

            var manifest = new HotfixDllManifest
            {
                version = HotfixDllManifest.CurrentVersion,
                assemblies = hashes.ToArray(),
            };

            string json = JsonUtility.ToJson(manifest, true) + "\n";
            string fullPath = Path.GetFullPath(assetPath);

            File.WriteAllText(fullPath, json, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        // AssetDatabase.CreateFolder 要求父目录已在 AssetDatabase 中，逐级补齐
        private static void EnsureFolder(string assetPath)
        {
            string folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            EnsureFolderRecursive(folder);
        }

        private static void EnsureFolderRecursive(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
                return;

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolderRecursive(parent);

            if (!string.IsNullOrEmpty(parent) && AssetDatabase.IsValidFolder(parent))
                AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// 打包前生成清单：缺 .dll.bytes 直接中止出包，避免发布一个运行时必然启动失败的包。
    /// <para>Build-time gate that generates the manifest; missing .dll.bytes aborts the build instead of
    /// shipping a package that cannot boot.</para>
    /// </summary>
    /// <remarks>
    /// callbackOrder 小于 <see cref="LauncherBoundaryBuildGate"/>（-1000），确保清单在任何 YooAsset
    /// 收集/构建回调之前写入。只处理构建场景实际依赖到的 <see cref="LauncherConfig"/>。
    /// <para>Runs before LauncherBoundaryBuildGate (-1000) and before YooAsset collection callbacks;
    /// only configs referenced by enabled build scenes are processed.</para>
    /// </remarks>
    internal sealed class LauncherHotfixManifestBuildGate : IPreprocessBuildWithReport
    {
        public int callbackOrder => -2000;

        public void OnPreprocessBuild(BuildReport report)
        {
            var configs = CollectBuildConfigs();
            foreach (LauncherConfig config in configs)
            {
                // 模拟模式配置由 LauncherBoundaryBuildGate 单独硬拦，不需要生成可下发的清单
                if (config.PlayMode == EPlayMode.EditorSimulateMode)
                    continue;

                var result = LauncherHotfixManifestGenerator.Generate(config, apply: true);
                if (string.IsNullOrEmpty(result.Error))
                    continue;

                throw new BuildFailedException(LC.Format("Launcher.ManifestBuildFailed", config.name, result.Error));
            }
        }

        private static List<LauncherConfig> CollectBuildConfigs()
        {
            var configs = new List<LauncherConfig>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (!scene.enabled)
                    continue;

                string[] dependencies = AssetDatabase.GetDependencies(scene.path, true);
                foreach (string path in dependencies)
                {
                    if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || !visited.Add(path))
                        continue;

                    var config = AssetDatabase.LoadAssetAtPath<LauncherConfig>(path);
                    if (config != null)
                        configs.Add(config);
                }
            }

            return configs;
        }
    }
}