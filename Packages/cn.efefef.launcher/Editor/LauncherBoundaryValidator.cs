/*
 * ================================================
 * Describe:        This script is used to validate the AOT boundary of EF.Launcher.
 * Author:          Alvin8412
 * CreationTime:    2026-11-14 16:38:00
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-03 12:00:00
 * ScriptVersion:   0.5
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EasyFramework.Edit;
using HybridCLR.Editor.Settings;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using YooAsset;

namespace EasyFramework.Launcher.Editor
{
    /// <summary>
    /// AOT 边界校验：保证 <c>EF.Launcher</c> 永远不会（直接或传递）引用任何热更程序集。
    /// <para>Boundary guard: the launcher runtime must never reference any hot update assembly, directly or transitively.</para>
    /// <para>唯一例外：<c>EF.Core</c> 常驻 AOT，作为框架底座由精确白名单放行。</para>
    /// <para>Exception: EF.Core stays in AOT and is allowed via an exact allowlist.</para>
    /// </summary>
    /// <remarks>
    /// 判定真源是 <c>HybridCLRSettings.asset</c> 的热更列表（会被 il2cpp 从包体剔除的程序集），
    /// 不是 <c>Packages/cn.efefef.*</c> 路径：EF 包把 UniTask / YooAsset 等第三方 vendor 在自己的
    /// Plugins 目录下，按路径一刀切会把这些常驻 AOT 的程序集误判成热更代码。
    /// <para>The authoritative source is the HybridCLR hot update list, not package paths: EF packages vendor
    /// third-party assemblies (UniTask / YooAsset) under their own Plugins folders.</para>
    /// 为什么不用 Roslyn 分析器当主闸门：分析器只能看到 <c>Compilation.References</c>，这和 asmdef 是同一份信息，
    /// 没有额外准确度；而且分析器可以被关闭、也可能没随包安装。asmdef 才是 Unity 里程序集引用的唯一真源。
    /// </remarks>
    public static class LauncherBoundaryValidator
    {
        private const string LauncherPackageRoot = "Packages/cn.efefef.launcher";
        private const string RuntimeAsmdefPath = LauncherPackageRoot + "/Runtime/EF.Launcher.asmdef";
        private const string EditorAsmdefPath = LauncherPackageRoot + "/Editor/EF.Launcher.Editor.asmdef";
        private const string HybridClrSettingsPath = "ProjectSettings/HybridCLRSettings.asset";
        private const string MenuPath = MenuItemToolkit.Launcher + "🔍 Validate AOT Boundary";

        // 唯一允许 launcher 直接引用的 EF 自有程序集：EF.Core 常驻 AOT，是框架底座
        private const string AllowedAotBaseName = "EF.Core";
        private const string AllowedAotBasePath = "Packages/cn.efefef.core/Runtime/EF.Core.asmdef";
        private const string AllowedAotBaseGuid = "396fd9bc7a7442941a71f32479ef054d";
        private const string RuntimeSourceDir = LauncherPackageRoot + "/Runtime";

        private const string DefinitionsSection = "hotUpdateAssemblyDefinitions";
        private const string AssembliesSection = "hotUpdateAssemblies";
        private const string PreserveSection = "preserveHotUpdateAssemblies";

        /// <summary>
        /// 名字像 EF、但已核实「只依赖 BCL + UnityEngine」的插件 DLL，允许 launcher 直接引用。
        /// <para>EasyFrameworkTools 里是 D（日志门面）与 TStatic（字符串校验工具），不引用任何 cn.efefef.*。</para>
        /// </summary>
        private static readonly string[] AllowedPluginDlls = { "EasyFrameworkTools" };

        #region 热更列表索引

        /// <summary>
        /// HybridCLR 热更列表快照，AOT 边界判定的唯一真源。
        /// <para>Snapshot of the HybridCLR hot update list, the authoritative source for AOT boundary checks.</para>
        /// </summary>
        private sealed class HotUpdateIndex
        {
            public readonly HashSet<string> Guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            /// <summary>
            /// 目标程序集是否属于热更列表（按路径 / 名字 / GUID 三重匹配）。
            /// <para>Whether the given assembly belongs to the hot update list.</para>
            /// </summary>
            public bool Contains(AsmdefInfo info)
            {
                if (Paths.Contains(info.Path) || Names.Contains(info.Name))
                    return true;

                string guid = AssetDatabase.AssetPathToGUID(info.Path);
                return !string.IsNullOrEmpty(guid) && Guids.Contains(guid);
            }

            /// <summary>
            /// 用 Unity 的序列化系统读取热更三段，失败时返回原因而不是空列表。
            /// <para>Reads the three hot update sections through Unity serialization; a failure returns
            /// the reason instead of silently producing an empty index.</para>
            /// </summary>
            /// <remarks>
            /// 不能逐行解析 YAML：流式列表（<c>[a, b]</c>）、引号、缩进或字段顺序变化都会让手写解析器
            /// 得到空/残缺列表，而门禁拿到空列表就等于放行。<c>SerializedObject</c> 和 Inspector 是同一份数据源。
            /// <para>Hand-parsing YAML silently breaks on flow lists, quoting, indentation, or field reordering;
            /// an empty list makes the boundary guard pass everything. SerializedObject is the same source as the Inspector.</para>
            /// </remarks>
            public static bool TryBuild(out HotUpdateIndex index, out string error)
            {
                index = null;
                error = null;

                if (!File.Exists(HybridClrSettingsPath))
                {
                    error = LC.Tr(
                        $"找不到 {HybridClrSettingsPath}，无法确认热更程序集列表。",
                        $"{HybridClrSettingsPath} was not found, so the hot update assembly list cannot be verified.");
                    return false;
                }

                var settings = HybridCLRSettings.Instance;
                if (settings == null)
                {
                    error = LC.Combine("Launcher.NoHybridClrSettings");
                    return false;
                }

                try
                {
                    var serialized = new SerializedObject(settings);
                    serialized.Update();

                    var result = new HotUpdateIndex();
                    if (!TryReadDefinitionItems(serialized, result, out error))
                        return false;
                    if (!TryReadNameList(serialized, AssembliesSection, result, out error))
                        return false;
                    if (!TryReadNameList(serialized, PreserveSection, result, out error))
                        return false;

                    index = result;
                    return true;
                }
                catch (Exception e)
                {
                    error = LC.Tr($"解析 HybridCLRSettings 失败：{e.Message}",
                        $"Failed to parse HybridCLRSettings: {e.Message}");
                    return false;
                }
            }

            private static bool TryReadDefinitionItems(SerializedObject serialized, HotUpdateIndex index,
                out string error)
            {
                var list = serialized.FindProperty(DefinitionsSection);
                if (list == null || !list.isArray)
                {
                    error = LC.Tr(
                        $"HybridCLRSettings 中找不到数组字段 {DefinitionsSection}，HybridCLR 版本可能不兼容。",
                        $"Array field {DefinitionsSection} was not found in HybridCLRSettings; the HybridCLR version may be incompatible.");
                    return false;
                }

                for (int i = 0; i < list.arraySize; i++)
                {
                    var asset = list.GetArrayElementAtIndex(i).objectReferenceValue;
                    if (asset == null)
                    {
                        error = LC.Tr(
                            $"{DefinitionsSection}[{i}] 的程序集引用丢失，热更列表不完整。",
                            $"{DefinitionsSection}[{i}] has a missing assembly reference; the hot update list is incomplete.");
                        return false;
                    }

                    string path = AssetDatabase.GetAssetPath(asset);
                    if (string.IsNullOrEmpty(path))
                    {
                        error = LC.Tr(
                            $"{DefinitionsSection}[{i}] 解析不到资产路径，热更列表不完整。",
                            $"{DefinitionsSection}[{i}] has no asset path; the hot update list is incomplete.");
                        return false;
                    }

                    string guid = AssetDatabase.AssetPathToGUID(path);
                    if (string.IsNullOrEmpty(guid))
                    {
                        error = LC.Tr(
                            $"{DefinitionsSection}[{i}]（{path}）解析不到 GUID，热更列表不完整。",
                            $"{DefinitionsSection}[{i}] ({path}) has no GUID; the hot update list is incomplete.");
                        return false;
                    }

                    index.Guids.Add(guid);
                    index.Paths.Add(path);
                }

                error = null;
                return true;
            }

            private static bool TryReadNameList(SerializedObject serialized, string propertyName,
                HotUpdateIndex index, out string error)
            {
                var list = serialized.FindProperty(propertyName);
                if (list == null || !list.isArray)
                {
                    error = LC.Tr(
                        $"HybridCLRSettings 中找不到数组字段 {propertyName}，HybridCLR 版本可能不兼容。",
                        $"Array field {propertyName} was not found in HybridCLRSettings; the HybridCLR version may be incompatible.");
                    return false;
                }

                for (int i = 0; i < list.arraySize; i++)
                {
                    string name = list.GetArrayElementAtIndex(i).stringValue;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        error = LC.Tr(
                            $"{propertyName}[{i}] 为空，热更列表不完整。",
                            $"{propertyName}[{i}] is empty; the hot update list is incomplete.");
                        return false;
                    }

                    index.Names.Add(NormalizeAssemblyName(name));
                }

                error = null;
                return true;
            }
        }

        #endregion

        #region 入口

        [InitializeOnLoadMethod]
        private static void OnEditorLoad()
        {
            // 延迟一帧：首次导入时 AssetDatabase 可能还没就绪
            EditorApplication.delayCall += () =>
            {
                try
                {
                    Validate(logWhenClean: false);
                }
                catch (Exception e)
                {
                    D.Warning(LC.Format("Launcher.BoundaryException", e.Message));
                }
            };
        }

        [MenuItem(MenuPath, false, MenuItemToolkit.LauncherPriority + 50)]
        private static void ValidateFromMenu()
        {
            Validate(logWhenClean: true);
        }

        /// <summary>
        /// 命令行入口：<c>Unity -batchmode -quit -projectPath &lt;proj&gt; -executeMethod EasyFramework.Launcher.Editor.LauncherBoundaryValidator.ValidateFromCommandLine</c>
        /// <para>CI entry point. Exits with code 1 when the boundary is broken.</para>
        /// </summary>
        public static void ValidateFromCommandLine()
        {
            bool ok = Validate(logWhenClean: true);
            if (!ok)
                EditorApplication.Exit(1);
        }

        #endregion

        #region 校验主体

        internal static bool Validate(bool logWhenClean)
        {
            var violations = new List<string>();
            var index = AsmdefDatabase.Build();

            // 解析失败必须硬失败：空的热更列表会让所有引用都被判为合法，门禁等于失效
            if (!HotUpdateIndex.TryBuild(out var hot, out string hotError))
            {
                D.Error(LC.Tr(
                    $"[ Launcher ] 读取 HybridCLR 热更列表失败：{hotError} AOT 边界校验已阻断。",
                    $"[ Launcher ] Failed to read the HybridCLR hot update list: {hotError} " +
                    "AOT boundary validation aborted."));
                return false;
            }

            if (!index.TryGetByPath(RuntimeAsmdefPath, out var runtime))
            {
                D.Error(LC.Tr(
                    $"[ Launcher ] 找不到 {RuntimeAsmdefPath}，AOT 边界校验已阻断出包；请检查包是否被重命名/嵌入/移动。",
                    $"[ Launcher ] {RuntimeAsmdefPath} not found; AOT boundary validation aborted the build. " +
                    "Check whether the package was renamed, embedded, or moved."));
                return false;
            }

            CheckDirectReferences(runtime, index, hot, violations);
            CheckTransitiveReferences(runtime, index, hot, violations);
            CheckNotInHotUpdateList(hot, violations);
            CheckAllowedBaseIsAot(hot, violations);
            CheckRuntimeSourceBoundary(violations);
            CheckHotUpdateNoRuntimeInitialize(index, hot, violations);

            if (violations.Count == 0)
            {
                if (logWhenClean)
                {
                    D.Log(LC.Combine("Launcher.BoundaryOk"));
                }

                return true;
            }

            var sb = new StringBuilder();
            sb.AppendLine(LC.Combine("Launcher.BoundaryBroken"));
            for (int i = 0; i < violations.Count; i++)
                sb.AppendLine($"  {i + 1}. {violations[i]}");
            sb.AppendLine(LC.Combine("Launcher.BoundaryRule"));

            D.Error(sb.ToString());
            return false;
        }

        private static void CheckDirectReferences(AsmdefInfo runtime, AsmdefDatabase index, HotUpdateIndex hot, List<string> violations)
        {
            foreach (string reference in runtime.References)
            {
                if (string.IsNullOrEmpty(reference))
                    continue;

                var target = index.Resolve(reference);

                if (target != null)
                {
                    if (IsForbiddenReference(target, hot))
                    {
                        violations.Add(LC.Format("Launcher.DirectRef", target.Name, target.Path));
                    }

                    continue;
                }

                // 解析不到 asmdef 的（引用了不存在的程序集 / 外部包），按名字或 GUID 兜底
                if (IsForbiddenUnresolvedReference(reference, hot))
                {
                    violations.Add(LC.Format("Launcher.DirectRefByName", reference));
                }
            }

            foreach (string precompiled in runtime.PrecompiledReferences)
            {
                if (IsForbiddenUnresolvedReference(precompiled, hot))
                {
                    violations.Add(LC.Format("Launcher.PrecompiledRef", precompiled));
                }
            }
        }

        private static void CheckTransitiveReferences(AsmdefInfo runtime, AsmdefDatabase index, HotUpdateIndex hot, List<string> violations)
        {
            // BFS：Launcher → A → 热更程序集 这种间接依赖，Unity 会把闭包一起塞进编译引用，同样要检查
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { runtime.Path };
            var queue = new Queue<(AsmdefInfo node, string chain)>();
            queue.Enqueue((runtime, runtime.Name));

            while (queue.Count > 0)
            {
                var (node, chain) = queue.Dequeue();

                foreach (string reference in node.References)
                {
                    var target = index.Resolve(reference);
                    if (target == null || !visited.Add(target.Path))
                        continue;

                    if (IsForbiddenReference(target, hot))
                    {
                        violations.Add(LC.Format("Launcher.TransitiveRef", chain, target.Name, target.Path));
                        continue;
                    }

                    queue.Enqueue((target, chain + " -> " + target.Name));
                }
            }
        }

        private static void CheckNotInHotUpdateList(HotUpdateIndex hot, List<string> violations)
        {
            foreach (string asmdefPath in new[] { RuntimeAsmdefPath, EditorAsmdefPath })
            {
                string guid = AssetDatabase.AssetPathToGUID(asmdefPath);
                if (!string.IsNullOrEmpty(guid) && hot.Guids.Contains(guid))
                {
                    violations.Add(LC.Format("Launcher.SelfBootstrapPath", asmdefPath));
                }
            }

            foreach (string name in hot.Names)
            {
                if (name.StartsWith("EF.Launcher", StringComparison.Ordinal))
                {
                    violations.Add(LC.Format("Launcher.SelfBootstrapName", "- " + name));
                }
            }
        }

        // 白名单的前提：EF.Core 必须真的常驻 AOT。有人手滑把它加进热更列表时，放行就变成断链
        private static void CheckAllowedBaseIsAot(HotUpdateIndex hot, List<string> violations)
        {
            if (hot.Guids.Contains(AllowedAotBaseGuid)
                || hot.Paths.Contains(AllowedAotBasePath)
                || hot.Names.Contains(AllowedAotBaseName))
            {
                violations.Add(LC.Tr(
                    "白名单程序集 EF.Core 出现在 HybridCLR 热更列表，Launcher 引用它会在 il2cpp 阶段断链。",
                    "Allowed AOT base EF.Core is in the HybridCLR hot update list; the launcher reference will break the IL2CPP build."));
            }
        }

        // 启动段源码静态检查：对 Core 的访问只准收口在桥接文件里，且全段禁止碰框架管理器单例
        private static void CheckRuntimeSourceBoundary(List<string> violations)
        {
            if (!Directory.Exists(RuntimeSourceDir))
                return;

            // 递归：按 SRP 拆到 Runtime/Steps/ 之类的子目录后，只扫顶层会让门禁静默失效
            string[] files = Directory.GetFiles(RuntimeSourceDir, "*.cs", SearchOption.AllDirectories);
            foreach (var str in files)
            {
                string name = Path.GetFileName(str);
                // 先剥注释：文档里必然会写 "不要用 EFC. / Singleton<"，不剥就是自伤
                string source = StripComments(File.ReadAllText(str));

                if (source.IndexOf("EasyFramework.Managers", StringComparison.Ordinal) >= 0
                    || source.IndexOf("Singleton<", StringComparison.Ordinal) >= 0)
                {
                    violations.Add(LC.Format("Launcher.BootManagerSingleton", name));
                }

                string withoutStaticConfig = source.Replace("EFC.Projects", string.Empty);
                if (withoutStaticConfig.IndexOf("EFC.", StringComparison.Ordinal) >= 0)
                {
                    violations.Add(LC.Format("Launcher.BootEfcAccess", name));
                }
            }
        }

        // 热更程序集禁止 RuntimeInitializeOnLoadMethod：Unity 只收集打进包体程序集的该特性，
        // Assembly.Load 加载的热更 DLL 永远不会触发。编辑器里正常、真机上静默失效，
        // 依赖它的初始化必须由使用方在合适的时机显式调用（框架不做隐式自动注册）。
        private static void CheckHotUpdateNoRuntimeInitialize(AsmdefDatabase index, HotUpdateIndex hot, List<string> violations)
        {
            foreach (AsmdefInfo info in index.All)
            {
                if (info.IsEditorOnly || !hot.Contains(info))
                    continue;

                string sourceDir = Path.GetDirectoryName(info.Path);
                if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
                    continue;

                string[] files = Directory.GetFiles(sourceDir, "*.cs", SearchOption.AllDirectories);
                foreach (string file in files)
                {
                    // 与 CheckRuntimeSourceBoundary 同策略：先剥注释再匹配，文档注释里提到该特性不算违规
                    string source = StripComments(File.ReadAllText(file));
                    if (source.IndexOf("RuntimeInitializeOnLoadMethod", StringComparison.Ordinal) < 0)
                        continue;

                    violations.Add(LC.Format("Launcher.HotUpdateRuntimeInit",
                        info.Name, Path.GetFileName(file)));
                    break; // 每个程序集只报一次
                }
            }
        }

        // 去掉 // 与 /* */ 注释，保留字符串字面量内容（字符串里出现关键字同样算真引用）
        private static string StripComments(string source)
        {
            var sb = new StringBuilder(source.Length);
            bool inLine = false;
            bool inBlock = false;
            bool inString = false;
            bool inChar = false;

            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                char next = i + 1 < source.Length ? source[i + 1] : '\0';

                if (inLine)
                {
                    if (c == '\n')
                    {
                        inLine = false;
                        sb.Append(c);
                    }

                    continue;
                }

                if (inBlock)
                {
                    if (c == '*' && next == '/')
                    {
                        inBlock = false;
                        i++;
                    }

                    continue;
                }

                if (inString || inChar)
                {
                    sb.Append(c);
                    char quote = inString ? '"' : '\'';

                    if (c == '\\' && next != '\0')
                    {
                        sb.Append(next);
                        i++;
                    }
                    else if (c == quote)
                    {
                        if (inString)
                            inString = false;
                        else
                            inChar = false;
                    }

                    continue;
                }

                switch (c)
                {
                    case '/' when next == '/':
                        inLine = true;
                        i++;
                        continue;
                    case '/' when next == '*':
                        inBlock = true;
                        i++;
                        continue;
                    case '"':
                        inString = true;
                        break;
                    case '\'':
                        inChar = true;
                        break;
                }

                sb.Append(c);
            }

            return sb.ToString();
        }

        #endregion

        #region 判定规则

        /// <summary>
        /// 一条 asmdef 引用是否违规：热更列表命中，或属于未白名单的 EF 自有程序集。
        /// <para>Whether an asmdef reference is forbidden: listed as hot update, or an EF-owned assembly outside the allowlist.</para>
        /// </summary>
        /// <remarks>
        /// 这里刻意<b>不按包路径判定</b>：EF 包把 UniTask / YooAsset vendor 在 <c>cn.efefef.*/Plugins/</c> 下，
        /// 它们的路径属于 EF 包，程序集却是常驻 AOT 的第三方；<c>EF.Core</c> 作为 AOT 底座必然引用它们。
        /// </remarks>
        private static bool IsForbiddenReference(AsmdefInfo info, HotUpdateIndex hot)
        {
            // Launcher 自身（Runtime / Editor / Sample）永远合法
            if (info.Path.StartsWith(LauncherPackageRoot, StringComparison.OrdinalIgnoreCase))
                return false;

            // 唯一放行的 EF 自有程序集，路径 + 名字双重匹配，避免同名程序集蒙混过关
            if (IsAllowedAotBase(info.Path, info.Name))
                return false;

            // 真约束：引用闭包里出现会被 il2cpp 从包体剔除的程序集
            if (hot.Contains(info))
                return true;

            // 架构约束：其余 EF 自有程序集一律不许 Launcher 直接依赖。
            // 按【程序集名】识别，不再按 Packages/cn.efefef.* 路径。
            return LooksLikeEfAssemblyName(info.Name);
        }

        // 引用解析不到时的保守兜底：只认热更 GUID 与「名字像 EF 自有程序集」
        private static bool IsForbiddenUnresolvedReference(string reference, HotUpdateIndex hot)
        {
            if (string.IsNullOrEmpty(reference))
                return false;

            if (reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase))
                return hot.Guids.Contains(reference.Substring(5));

            return LooksLikeEfAssemblyName(reference);
        }

        // 精确白名单：路径 + 名字双重匹配
        private static bool IsAllowedAotBase(string path, string name)
        {
            return string.Equals(path, AllowedAotBasePath, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(name, AllowedAotBaseName, StringComparison.Ordinal);
        }

        private static string NormalizeAssemblyName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return string.Empty;

            string normalized = name.Trim();
            return normalized.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? normalized.Substring(0, normalized.Length - 4)
                : normalized;
        }

        private static bool LooksLikeEfAssemblyName(string name)
        {
            string normalized = NormalizeAssemblyName(name);
            if (normalized.Length == 0)
                return false;

            // 白名单：名字像 EF，但已核实不依赖任何 cn.efefef.* 的插件 DLL
            for (int i = 0; i < AllowedPluginDlls.Length; i++)
            {
                if (string.Equals(normalized, AllowedPluginDlls[i], StringComparison.Ordinal))
                    return false;
            }

            // 常驻 AOT 的框架底座，按名字引用时同样放行
            if (string.Equals(normalized, AllowedAotBaseName, StringComparison.Ordinal))
                return false;

            if (normalized.StartsWith("EF.Launcher", StringComparison.Ordinal))
                return false;

            return normalized.StartsWith("EF.", StringComparison.Ordinal)
                   || normalized.StartsWith("EasyFramework", StringComparison.Ordinal)
                   || normalized.StartsWith("cn.efefef.", StringComparison.Ordinal);
        }

        #endregion
    }

    /// <summary>
    /// 打包前硬门禁：边界破了、或配置还停在编辑器模拟模式，就别出包
    /// <para>Build-time gate: abort when the AOT boundary is broken or a config still uses EditorSimulateMode.</para>
    /// </summary>
    internal sealed class LauncherBoundaryBuildGate : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (!LauncherBoundaryValidator.Validate(logWhenClean: false))
            {
                throw new BuildFailedException(LC.Combine("Launcher.BuildAborted"));
            }

            EnsureNoSimulateConfig();
        }

        // 模拟模式只在编辑器有意义：包体内该分支被 #if UNITY_EDITOR 剔掉，
        // CreateInitializeParameters 会掉进 default 直接抛 NotSupportedException，等于出包即崩。
        // 只看「构建场景真正依赖到的」配置：工程里留一份没被引用的调试配置不该拦住出包。
        private static void EnsureNoSimulateConfig()
        {
            var scenes = EditorBuildSettings.scenes;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var offenders = new List<string>();

            foreach (var editorBuildSettings in scenes)
            {
                if (!editorBuildSettings.enabled)
                    continue;

                string[] dependencies = AssetDatabase.GetDependencies(editorBuildSettings.path, true);
                foreach (var path in dependencies)
                {
                    if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || !visited.Add(path))
                        continue;

                    var config = AssetDatabase.LoadAssetAtPath<LauncherConfig>(path);
                    if (config != null && config.PlayMode == EPlayMode.EditorSimulateMode)
                        offenders.Add(path);
                }
            }

            if (offenders.Count == 0)
                return;

            var sb = new StringBuilder();
            sb.AppendLine(LC.Combine("Launcher.SimulateBuildBlocked"));
            foreach (var t in offenders)
                sb.AppendLine("  - " + t);

            throw new BuildFailedException(sb.ToString());
        }
    }
}