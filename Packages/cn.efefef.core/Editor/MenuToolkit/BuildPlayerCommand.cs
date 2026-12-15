/*
 * ================================================
 * Describe:      HybridCLR 打包命令：构建 Player 并同步 AOT / 热更 DLL 到产物目录。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 11:20:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:00:00
 * ScriptVersion: 0.2
 * ================================================
 */

using HybridCLR.Editor.Commands;
using HybridCLR.Editor.Installer;
using System.IO;
using HybridCLR.Editor;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.MenuToolkit
{
    public static class BuildPlayerCommand
    {
        public static void CopyAssets(string outputDir)
        {
            Directory.CreateDirectory(outputDir);

            if (!Directory.Exists(Application.streamingAssetsPath))
            {
                Debug.LogWarning(LC.Combine("Bpc_StreamingAssetsMissing"));
                return;
            }

            foreach (var srcFile in Directory.GetFiles(Application.streamingAssetsPath))
            {
                string dstFile = $"{outputDir}/{Path.GetFileName(srcFile)}";
                File.Copy(srcFile, dstFile, true);
            }
        }

        public static void InstallFromRepo()
        {
            var ic = new InstallerController();
            ic.InstallDefaultHybridCLR();
        }

        public static void InstallBuildWin64()
        {
            InstallFromRepo();
            Build_Win64(true);
        }

        [MenuItem("HybridCLR/Build/Win64")]
        public static void Build_Win64()
        {
            Build_Win64(false);
        }

        public static void Build_Win64(bool existWhenCompleted)
        {
            BuildTarget target = BuildTarget.StandaloneWindows64;
            BuildTarget activeTarget = EditorUserBuildSettings.activeBuildTarget;
            if (activeTarget != BuildTarget.StandaloneWindows64 && activeTarget != BuildTarget.StandaloneWindows)
            {
                Debug.LogError(LC.Combine("Bpc_NotWinPlatform"));
                return;
            }
            // Get filename.
            string outputPath = $"{SettingsUtil.ProjectDir}/Release-Win64";

            var buildOptions = BuildOptions.CompressWithLz4;

            string location = $"{outputPath}/HybridCLRTrial.exe";

            PrebuildCommand.GenerateAll();
            Debug.Log(LC.Combine("Bpc_BuildAppStart"));
            BuildPlayerOptions buildPlayerOptions = new BuildPlayerOptions()
            {
                scenes = new[] { "Assets/Scenes/main.unity" },
                locationPathName = location,
                options = buildOptions,
                target = target,
                targetGroup = BuildTargetGroup.Standalone,
            };

            var report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                Debug.LogError(LC.Combine("Bpc_BuildFailed"));
                if (existWhenCompleted)
                {
                    EditorApplication.Exit(1);
                }
                return;
            }

            Debug.Log(LC.Combine("Bpc_CopyHotUpdateStart"));
            BuildAssetsCommand.BuildAndCopyABAOTHotUpdateDlls();

            // F-219：拷贝口校验。BuildAssetsCommand 内部对缺失 DLL 是 LogError + continue，
            // 产物可能缺文件但流程显示成功；这里在最终拷贝前对账，任一缺失即终止打包。
            if (!VerifyStreamingAssetsDlls())
            {
                Debug.LogError(LC.Combine("Bpc_DllVerifyFailed"));
                if (existWhenCompleted)
                {
                    EditorApplication.Exit(1);
                }
                return;
            }

            BashUtil.CopyDir(Application.streamingAssetsPath, $"{outputPath}/HybridCLRTrial_Data/StreamingAssets", true);
        }

        /// <summary>
        /// 校验 StreamingAssets 中的 AOT 与热更 DLL 是否与 HybridCLR 设置的数量完全一致
        /// <para>Verify the AOT and hot-update DLLs in StreamingAssets match the HybridCLR settings</para>
        /// </summary>
        /// <returns>全部存在返回 true；任一缺失打印清单并返回 false
        /// <para>True when all present; otherwise prints the missing list and returns false</para></returns>
        private static bool VerifyStreamingAssetsDlls()
        {
            var aotNames = SettingsUtil.AOTAssemblyNames;
            var hotfixFiles = SettingsUtil.HotUpdateAssemblyFilesExcludePreserved;
            var missing = new System.Collections.Generic.List<string>();

            foreach (var dll in aotNames)
            {
                string dst = $"{Application.streamingAssetsPath}/{dll}.dll.bytes";
                if (!File.Exists(dst))
                    missing.Add(LC.Format("Bpc_MissingAotDll", $"{dll}.dll.bytes"));
            }

            foreach (var dll in hotfixFiles)
            {
                string dst = $"{Application.streamingAssetsPath}/{dll}.bytes";
                if (!File.Exists(dst))
                    missing.Add(LC.Format("Bpc_MissingHotfixDll", $"{dll}.bytes"));
            }

            if (missing.Count == 0)
                return true;

            foreach (var item in missing)
                Debug.LogError(LC.Format("Bpc_DllMissingItem", item));

            Debug.LogError(LC.Format("Bpc_DllMissingSummary",
                missing.Count, aotNames.Count, hotfixFiles.Count));
            return false;
        }
    }
}
