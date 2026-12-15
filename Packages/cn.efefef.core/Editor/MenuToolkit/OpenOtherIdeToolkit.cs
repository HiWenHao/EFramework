/*
 * ================================================
 * Describe:      This script is used to open file with other ide.
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2023-04-24 20:26:01
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:49:00
 * ScriptVersion: 0.2
 * ===============================================
 */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.MenuToolkit
{
    /// <summary>
    /// Open file with other ide.
    /// <para>用外部IDE打开选中文件</para>
    /// </summary>
    internal static class OpenOtherIdeToolkit
    {
        [MenuItem("Assets/EF/Open With IDE/Sublime", false, 1)]
        private static void OpenSublime()
        {
            OpenIdeWithPath(ConfigManager.Path?.SublimePath, GetPathsOfAssets(Selection.objects, false), SublimePaths);
        }

        [MenuItem("Assets/EF/Open With IDE/Sublime *meta", false, 2)]
        private static void OpenSublimeMeta()
        {
            OpenIdeWithPath(ConfigManager.Path?.SublimePath, GetPathsOfAssets(Selection.objects, true), SublimePaths);
        }

        [MenuItem("Assets/EF/Open With IDE/Notepad++", false, 3)]
        private static void OpenNotepad()
        {
            OpenIdeWithPath(ConfigManager.Path?.NotepadPath, GetPathsOfAssets(Selection.objects, false), NotepadPaths);
        }

        [MenuItem("Assets/EF/Open With IDE/Notepad++ *meta", false, 4)]
        private static void OpenNotepadMeta()
        {
            OpenIdeWithPath(ConfigManager.Path?.NotepadPath, GetPathsOfAssets(Selection.objects, true), NotepadPaths);
        }

        private static readonly string[] NotepadPaths =
        {
            @"C:\Program Files\Notepad++\notepad++.exe",
            @"C:\Program Files (x86)\Notepad++\notepad++.exe",
            @"C:\Programs\Notepad++\notepad++.exe",
            @"D:\Program Files\Notepad++\notepad++.exe",
            @"D:\Program Files (x86)\Notepad++\notepad++.exe",
            @"D:\Programs\Notepad++\notepad++.exe",
            // 包管理器安装路径
            $@"{System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)}\scoop\apps\notepadplusplus\current\notepad++.exe",
        };

        private static readonly string[] SublimePaths =
        {
            @"C:\Program Files\Sublime Text\subl.exe",
            @"C:\Program Files\Sublime Text\sublime_text.exe",
            @"C:\Program Files\Sublime Text 3\subl.exe",
            @"C:\Program Files\Sublime Text 3\sublime_text.exe",
            @"C:\Program Files\Sublime Text 2\sublime_text.exe",
            @"C:\Program Files (x86)\Sublime Text\subl.exe",
            @"C:\Program Files (x86)\Sublime Text\sublime_text.exe",
            @"C:\Program Files (x86)\Sublime Text 3\subl.exe",
            @"C:\Program Files (x86)\Sublime Text 3\sublime_text.exe",
            @"C:\Programs\Sublime Text\subl.exe",
            @"C:\Programs\Sublime Text\sublime_text.exe",
            @"C:\Programs\Sublime Text 3\subl.exe",
            @"C:\Programs\Sublime Text 3\sublime_text.exe",
            @"D:\Program Files\Sublime Text\subl.exe",
            @"D:\Program Files\Sublime Text\sublime_text.exe",
            @"D:\Program Files\Sublime Text 3\subl.exe",
            @"D:\Program Files\Sublime Text 3\sublime_text.exe",
            @"D:\Programs\Sublime Text\subl.exe",
            @"D:\Programs\Sublime Text\sublime_text.exe",
            @"D:\Programs\Sublime Text 3\subl.exe",
            @"D:\Programs\Sublime Text 3\sublime_text.exe",
            @"/Applications/Sublime Text.app/Contents/MacOS/sublime_text",
        };

        /// <summary>
        /// 用指定 IDE 打开文件
        /// <para>Open files with the specified IDE</para>
        /// </summary>
        /// <param name="appPath">用户配置的 IDE 路径（优先）<para>User-configured IDE path (preferred)</para></param>
        /// <param name="filePaths">要打开的文件路径<para>File paths to open</para></param>
        /// <param name="defaultPaths">默认搜索路径列表<para>Default search path list</para></param>
        private static void OpenIdeWithPath(string appPath, IEnumerable<string> filePaths, string[] defaultPaths)
        {
            // Selection.objects 非空但选中的不是资产（层级里的 GameObject）时 GetAssetPath 返回空，
            // 参数为空直接启动 IDE 只会开一个空窗口；菜单项没有 validate 函数，这里统一拦下
            var paths = filePaths?.ToList() ?? new List<string>();
            if (paths.Count == 0)
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    LC.Combine("Core.OpenIdeNoSelection"),
                    LC.Combine("Ok"));
                return;
            }

            string path = appPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                path = defaultPaths?.FirstOrDefault(File.Exists);

            if (string.IsNullOrEmpty(path))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    LC.Combine("Core.OpenIdeNotFound"),
                    LC.Combine("Ok"));
                return;
            }

            // PathConfig 是可随仓库提交的工程资产：UseShellExecute=true 时参数串会经 cmd.exe 解析，
            // & | ; ^ 全部生效，配置成 .bat/.cmd/.lnk 即可被利用。关闭 shell 并改用 ArgumentList 逐个传参。
            string extension = Path.GetExtension(path);
            if (IsShellScriptExtension(extension))
            {
                D.Error(LC.Format("Core.OpenIdeScriptRejected", path));
                return;
            }

            var info = new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = false };
            foreach (string filePath in paths)
                info.ArgumentList.Add(filePath);

            using var process = System.Diagnostics.Process.Start(info);
        }

        private static bool IsShellScriptExtension(string extension)
        {
            return extension?.ToLowerInvariant() switch
            {
                ".bat" or ".cmd" or ".lnk" or ".url" or ".ps1" or ".vbs" or ".js" or ".sh" => true,
                _ => false
            };
        }

        /// <summary>
        /// 获取选中资源的磁盘绝对路径（不加引号，由 ProcessStartInfo.ArgumentList 负责转义）
        /// <para>Get absolute disk paths of selected assets (unquoted; ArgumentList handles escaping).</para>
        /// </summary>
        private static IEnumerable<string> GetPathsOfAssets(Object[] objects, bool metas)
        {
            // AssetDatabase 返回的是相对工程根目录的资源路径，进程不会自动按编辑器 cwd 解析，
            // 因此必须显式拼接为磁盘绝对路径。
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            return objects
                .Select(AssetDatabase.GetAssetPath)
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => metas ? AssetDatabase.GetTextMetaFilePathFromAssetPath(p) : p)
                .Select(p => Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(projectRoot, p)));
        }
    }
}