/*
 * ================================================
 * Describe:        This script is used to copy the file info.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-04-24 20:55:56
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-15 11:32:00
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NPinyin;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Edit.MenuToolkit
{
    /// <summary>
    /// Copy the file info
    /// </summary>
    internal static class FileInformationToolkit
    {
        #region Copy

        [MenuItem("Assets/EF/File/Copy GUID", false, 1)]
        private static void CopySelectedGuid()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("\n");
            foreach (var obj in Selection.objects)
            {
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long localId))
                    continue;

                sb.AppendLine(AssetDatabase.IsMainAsset(obj) ? $"{obj}" : $"{guid}-{localId}");
            }

            var te = new TextEditor()
            {
                text = sb.ToString()
            };
            te.SelectAll();
            te.Copy();
        }

        [MenuItem("Assets/EF/File/Copy Relative Path", false, 2)]
        private static void CopyFileAssetsPath()
        {
            var assetNames = Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath);

            var te = new TextEditor()
            {
                text = string.Join("\n", assetNames.Distinct())
            };
            te.SelectAll();
            te.Copy();
        }

        [MenuItem("Assets/EF/File/Copy Absolute Path", false, 3)]
        private static void CopyFileDiskPath()
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath);

            var assetNames = Selection.assetGUIDs
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Select(path => path.Replace('/', Path.DirectorySeparatorChar))
                    .Select(path => projectRoot + Path.DirectorySeparatorChar + path)
                ;

            var te = new TextEditor()
            {
                text = string.Join("\n", assetNames.Distinct())
            };
            te.SelectAll();
            te.Copy();
        }

        #endregion

        #region Rename

        /// <summary>
        /// Quickly change Chinese to Pinyin
        /// </summary>
        internal static class FileToolkit
        {
            [MenuItem("Assets/EF/File/Rename To Pinyin", false, 21)]
            private static void RenameAll()
            {
                Object[] selection = Selection.GetFiltered<Object>(SelectionMode.DeepAssets);

                // 子资产（贴图里的 Sprite、FBX 里的网格）拿到的是宿主文件路径，按子资产名改会把宿主文件改名，
                // 因此只取主资产，并按路径去重，避免同一文件在一次批次里被改名两次
                var targets = new List<(string Path, string Pinyin)>();
                var handledPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (Object obj in selection)
                {
                    if (!AssetDatabase.IsMainAsset(obj) || !obj.name.IsChinese())
                        continue;

                    string path = AssetDatabase.GetAssetPath(obj);
                    if (string.IsNullOrEmpty(path) || !handledPaths.Add(path))
                        continue;

                    targets.Add((path, Pinyin.GetPinyin(obj.name).Replace(" ", "")));
                }

                if (targets.Count == 0)
                    return;

                // 先改深层资产、最后才改文件夹：文件夹一旦改名，其下所有资产的旧路径立即失效，
                // 预先算好的路径会全部作废（弹窗承诺 N 个、实际只能改 M 个）
                targets.Sort((a, b) => GetDepth(b.Path).CompareTo(GetDepth(a.Path)));

                // RenameAsset 不支持 Undo，整批改名无法回退，执行前必须让用户确认数量
                if (!EditorUtility.DisplayDialog(
                        LC.Combine("Core.RenamePinyinTitle"),
                        LC.Format("Core.RenamePinyinConfirm", targets.Count),
                        LC.Combine("Core.Continue"),
                        LC.Combine("Cancel")))
                    return;

                foreach (var (path, pinyin) in targets)
                {
                    // RenameAsset 失败时返回错误信息而非抛异常，丢掉返回值等于静默失败
                    string error = AssetDatabase.RenameAsset(path, pinyin);
                    if (!string.IsNullOrEmpty(error))
                        D.Error(LC.Format("Core.RenamePinyinFailed", path, error));
                }

                AssetDatabase.Refresh();

                static int GetDepth(string path)
                {
                    int depth = 0;
                    foreach (char c in path)
                    {
                        if (c == '/') depth++;
                    }

                    return depth;
                }
            }
        }

        #endregion

        #region Assets

        /// <summary>
        /// Displays the memory occupied by file contents
        /// </summary>
        internal static class ShowFileSize
        {
            private const string RemoveStr = "Assets";
            private const string Filesize = "FileSize";

            private static readonly int RemoveCount = RemoveStr.Length;
            private static readonly Color ProfessionalColor = new Color(56f / 255, 56f / 255, 56f / 255, 1);
            private static readonly Color PersonalColor = new Color(194f / 255, 194f / 255, 194f / 255, 1);
            private static readonly Dictionary<string, long> DirSizeDictionary = new Dictionary<string, long>();
            private static bool _isShowSize = true;

            // 递归上限：深度防异常深的目录树，目录数防误扫到工程外的巨量目录；超限的子树直接不计
            private const int MaxScanDepth = 64;
            private const int MaxScanDirectories = 20000;
            private static bool _scanScheduled;

            // Project 窗口每个条目每帧都会回调 OnGUI：复用同一个 GUIContent，避免逐条目逐帧分配
            private static readonly GUIContent SizeContent = new GUIContent();
            private static readonly string[] SizeUnits = { "Byte", "KB", "MB", "GB", "TB", "PB" };

            [MenuItem(MenuItemToolkit.Tools + "💾 Project File Size", false, MenuItemToolkit.ToolsPriority + 10)]
            private static void OpenPlaySize()
            {
                _isShowSize = !_isShowSize;
                EditorPrefs.SetBool(Filesize, _isShowSize);
                GetProjectDirs();
                AssetDatabase.Refresh();
            }

            [InitializeOnLoadMethod]
            private static void InitializeOnLoadMethod()
            {
                // 禁用域重载时该方法可能被重复调用，先退订再订阅，避免事件回调累积重复执行
                EditorApplication.projectChanged -= GetProjectDirs;
                EditorApplication.projectChanged += GetProjectDirs;
                EditorApplication.projectWindowItemOnGUI -= OnGUI;
                EditorApplication.projectWindowItemOnGUI += OnGUI;
                GetProjectDirs();
            }

            private static void GetProjectDirs()
            {
                // projectChanged 在一次导入里会连着触发多次，合并到下一帧只扫一次
                if (_scanScheduled) return;
                _scanScheduled = true;
                EditorApplication.delayCall += ScanProjectDirs;
            }

            private static void ScanProjectDirs()
            {
                _scanScheduled = false;
                _isShowSize = EditorPrefs.GetBool(Filesize);
                if (!_isShowSize)
                {
                    DirSizeDictionary.Clear();
                    return;
                }

                // 先扫进临时字典、扫完再整体替换：中途失败不会让项目窗口显示成半空数据
                var sizes = new Dictionary<string, long>();
                int visited = 0;
                try
                {
                    Accumulate(new DirectoryInfo(Application.dataPath), sizes, 0, ref visited);
                }
                catch (Exception)
                {
                    return; // 根目录本身不可访问时保留旧数据
                }

                DirSizeDictionary.Clear();
                foreach (KeyValuePair<string, long> pair in sizes)
                    DirSizeDictionary[pair.Key] = pair.Value;
            }

            private static void OnGUI(string guid, Rect selectionRect)
            {
                if (!_isShowSize || selectionRect.height > 16) return;
                var dataPath = Application.dataPath;
                var startIndex = dataPath.LastIndexOf(RemoveStr, StringComparison.Ordinal);
                var dir = dataPath.Remove(startIndex, RemoveCount);
                var path = dir + AssetDatabase.GUIDToAssetPath(guid);
                string text;

                long fileSize;
                if (DirSizeDictionary.TryGetValue(path, out var value))
                    fileSize = value;
                else if (File.Exists(path))
                    fileSize = new FileInfo(path).Length;
                else return;

                text = GetFormatSizeString(fileSize);

                var label = EditorStyles.label;
                SizeContent.text = text;
                var width = label.CalcSize(SizeContent).x + 10;

                var pos = selectionRect;
                pos.x = pos.xMax - width;
                pos.width = width;

                // isProSkin 是公开 API：反射 skinIndex 并永久缓存会让切换 Personal/Professional 皮肤后颜色不更新
                EditorGUI.DrawRect(pos, EditorGUIUtility.isProSkin ? ProfessionalColor : PersonalColor);
                Color defaultC = GUI.color;

                GUI.color = fileSize switch
                {
                    > 1024 * 1024 * 10 => Color.red,
                    > 1024 * 1024 => Color.yellow,
                    _ => GUI.color
                };

                GUI.Label(pos, SizeContent);
                GUI.color = defaultC;
            }

            private static string GetFormatSizeString(long size)
            {
                if (size <= 0)
                    return $"{0:F2} {SizeUnits[0]}";

                const double baseNum = 1024;
                int pow = Math.Min((int)Math.Floor(Math.Log(size, baseNum)), SizeUnits.Length - 1);

                return $"{size / Math.Pow(baseNum, pow):F2} {SizeUnits[pow]}";
            }

            // 自底向上后序遍历一次：每个目录的累计值 = 自身文件 + 全部子目录，复杂度 O(目录数)
            private static long Accumulate(DirectoryInfo dir, Dictionary<string, long> sizes, int depth,
                ref int visited)
            {
                if (depth > MaxScanDepth || visited >= MaxScanDirectories)
                    return 0;

                bool exists;
                try
                {
                    exists = dir.Exists;
                }
                catch (Exception)
                {
                    return 0;
                }

                if (!exists) return 0;
                visited++;

                long size = 0;
                try
                {
                    foreach (FileInfo info in dir.GetFiles())
                    {
                        try
                        {
                            size += info.Length;
                        }
                        catch (Exception)
                        {
                            // 单个文件读不到（被占用/无权限）只跳过它，不影响其余统计
                        }
                    }
                }
                catch (Exception)
                {
                    // 目录不可访问时按 0 计，不再让整个扫描抛出去
                }

                DirectoryInfo[] children;
                try
                {
                    children = dir.GetDirectories();
                }
                catch (Exception)
                {
                    children = Array.Empty<DirectoryInfo>();
                }

                foreach (DirectoryInfo child in children)
                {
                    try
                    {
                        // junction / 符号链接会让递归绕回上级，轻则死循环、重则栈溢出（栈溢出不可捕获）
                        if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    size += Accumulate(child, sizes, depth + 1, ref visited);
                }

                sizes[dir.FullName.Replace("\\", "/")] = size;
                return size;
            }
        }

        #endregion
    }
}
