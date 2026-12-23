using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HybridCLR.Editor;
using HybridCLR.Editor.Commands;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.MenuToolkit
{
    public static class BuildAssetsCommand
    {
        /// <summary>
        /// 预制体 AssetBundle 名（构建与拷贝两侧共用，避免双写不一致）
        /// </summary>
        private const string PrefabBundleName = "prefabs";

        public static string HybridCLRBuildCacheDir => Application.dataPath + "/HybridCLRBuildCache";

        public static string AssetBundleOutputDir => $"{HybridCLRBuildCacheDir}/AssetBundleOutput";

        public static string AssetBundleSourceDataTempDir => $"{HybridCLRBuildCacheDir}/AssetBundleSourceData";


        public static string GetAssetBundleOutputDirByTarget(BuildTarget target)
        {
            return $"{AssetBundleOutputDir}/{target}";
        }

        public static string GetAssetBundleTempDirByTarget(BuildTarget target)
        {
            return $"{AssetBundleSourceDataTempDir}/{target}";
        }

        public static string ToRelativeAssetPath(string s)
        {
            // 不能用 IndexOf("Assets/")：工程绝对路径里任意同名目录（如 D:\Assets\proj\...）都会被误命中，
            // 必须以 Application.dataPath 为锚
            string normalized = s.Replace('\\', '/');
            string dataPath = Application.dataPath.Replace('\\', '/');
            if (normalized.StartsWith(dataPath + "/", StringComparison.OrdinalIgnoreCase))
                return "Assets/" + normalized[(dataPath.Length + 1)..];
            if (normalized.Equals(dataPath, StringComparison.OrdinalIgnoreCase))
                return "Assets";
            return normalized.StartsWith("Assets/", StringComparison.Ordinal) ? normalized : s;
        }

        /// <summary>
        /// 将HotFix.dll和预制体打入 AssetBundle
        /// <para>Pack HotFix.dll and prefabs into AssetBundles</para>
        /// </summary>
        /// <param name="tempDir"></param>
        /// <param name="outputDir"></param>
        /// <param name="target"></param>
        private static void BuildAssetBundles(string tempDir, string outputDir, BuildTarget target)
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(outputDir);

            List<AssetBundleBuild> abs = new List<AssetBundleBuild>();

            // 收集项目中的 Prefab（如需自定义，请修改此处的收集规则）
            {
                var prefabAssets = new List<string>();
                string prefabsDir = $"{Application.dataPath}/Prefabs";
                if (Directory.Exists(prefabsDir))
                {
                    var prefabFiles = Directory.GetFiles(prefabsDir, "*.prefab", SearchOption.AllDirectories);
                    prefabAssets.AddRange(prefabFiles);
                }

                if (prefabAssets.Count > 0)
                {
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    abs.Add(new AssetBundleBuild
                    {
                        assetBundleName = PrefabBundleName,
                        assetNames = prefabAssets.Select(s => ToRelativeAssetPath(s)).ToArray(),
                    });
                }
                else
                {
                    // 目录不存在或没有预制体都属配置错误，静默跳过会产出一个不含预制体的包
                    D.Error(LC.Format("Bac_NoPrefabAssets", ToRelativeAssetPath(prefabsDir)));
                    return;
                }
            }

            AssetBundleManifest manifest =
                BuildPipeline.BuildAssetBundles(outputDir, abs.ToArray(), BuildAssetBundleOptions.None, target);
            if (manifest == null)
            {
                string message = LC.Combine("Bac_BuildAssetBundlesFailed");
                D.Error(message);
                throw new Exception(message);
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        }

        public static void BuildAssetBundleByTarget(BuildTarget target)
        {
            BuildAssetBundles(GetAssetBundleTempDirByTarget(target), GetAssetBundleOutputDirByTarget(target), target);
        }

        [MenuItem("HybridCLR/Build/BuildAssetsAndCopyToStreamingAssets")]
        public static void BuildAndCopyABAOTHotUpdateDlls()
        {
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            BuildAssetBundleByTarget(target);
            CompileDllCommand.CompileDll(target);
            CopyABAOTHotUpdateDlls(target);
        }

        public static void CopyABAOTHotUpdateDlls(BuildTarget target)
        {
            CopyAssetBundlesToStreamingAssets(target);
            CopyAOTAssembliesToStreamingAssets();
            CopyHotUpdateAssembliesToStreamingAssets();
        }

        public static void CopyAOTAssembliesToStreamingAssets()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            string aotAssembliesSrcDir = SettingsUtil.GetAssembliesPostIl2CppStripDir(target);
            string aotAssembliesDstDir = Application.streamingAssetsPath;

            foreach (var dll in SettingsUtil.AOTAssemblyNames)
            {
                string srcDllPath = $"{aotAssembliesSrcDir}/{dll}.dll";
                if (!File.Exists(srcDllPath))
                {
                    Debug.LogError($"ab中添加AOT补充元数据dll:{srcDllPath} 时发生错误,文件不存在。裁剪后的AOT dll在BuildPlayer时才能生成，因此需要你先构建一次游戏App后再打包。");
                    continue;
                }
                string dllBytesPath = $"{aotAssembliesDstDir}/{dll}.dll.bytes";
                File.Copy(srcDllPath, dllBytesPath, true);
                Debug.Log($"[CopyAOTAssembliesToStreamingAssets] copy AOT dll {srcDllPath} -> {dllBytesPath}");
            }
        }

        public static void CopyHotUpdateAssembliesToStreamingAssets()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;

            string hotfixDllSrcDir = SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
            string hotfixAssembliesDstDir = Application.streamingAssetsPath;
            foreach (var dll in SettingsUtil.HotUpdateAssemblyFilesExcludePreserved)
            {
                string dllPath = $"{hotfixDllSrcDir}/{dll}";
                // 与 AOT 分支保持一致：缺失时提示并跳过，避免 File.Copy 抛异常中断整批复制
                if (!File.Exists(dllPath))
                {
                    Debug.LogError($"[CopyHotUpdateAssembliesToStreamingAssets] 热更 dll 不存在：{dllPath}，请先编译热更新程序集。");
                    continue;
                }
                string dllBytesPath = $"{hotfixAssembliesDstDir}/{dll}.bytes";
                File.Copy(dllPath, dllBytesPath, true);
                Debug.Log($"[CopyHotUpdateAssembliesToStreamingAssets] copy hotfix dll {dllPath} -> {dllBytesPath}");
            }
        }

        public static void CopyAssetBundlesToStreamingAssets(BuildTarget target)
        {
            string streamingAssetPathDst = Application.streamingAssetsPath;
            Directory.CreateDirectory(streamingAssetPathDst);
            string outputDir = GetAssetBundleOutputDirByTarget(target);
            var abs = new[] { PrefabBundleName };
            foreach (var ab in abs)
            {
                string srcAb = ToRelativeAssetPath($"{outputDir}/{ab}");
                string dstAb = ToRelativeAssetPath($"{streamingAssetPathDst}/{ab}");
                Debug.Log($"[CopyAssetBundlesToStreamingAssets] copy assetbundle {srcAb} -> {dstAb}");
                if (!AssetDatabase.CopyAsset(srcAb, dstAb))
                {
                    D.Error(LC.Format("Bac_CopyAssetBundleFailed", srcAb, dstAb));
                }
            }
        }
    }
}
