/*
 * ================================================
 * Describe:        The class to used clip animations.
 * Author:          Faquan.Xue
 * CreationTime:    2023-04-19-17:34:01
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-15 11:25:00
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Edit.MenuToolkit
{
    internal static class AnimationsToolkit
    {
        [MenuItem("Assets/EF/Animation/Compress One Clip", false, 50)]
        private static void CompressAnimation()
        {
            var clips = new List<AnimationClip>();
            foreach (Object obj in Selection.GetFiltered(typeof(Object), SelectionMode.Assets))
            {
                if (obj is DefaultAsset)
                    continue;
                AnimationClip clip = obj as AnimationClip;
                if (clip == null)
                {
                    D.Error($"The object: << {obj.name} >> is not a animation clip");
                    continue;
                }

                clips.Add(clip);
            }

            if (!ConfirmCompress(clips)) return;
            CompressBatch(clips);
        }

        [MenuItem("Assets/EF/Animation/Compress All Clips", false, 51)]
        private static void CompressAnimations()
        {
            var clips = new List<AnimationClip>();
            foreach (var obj in Selection.GetFiltered<Object>(SelectionMode.Assets))
            {
                var path = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(path))
                    continue;

                // AssetDatabase 给的是资源相对路径，磁盘判存必须先解析成绝对路径（batchmode 下 CWD 不一定是工程根）
                string fullPath = ToFullPath(path);
                if (!Directory.Exists(fullPath))
                {
                    D.Error($"The << {obj.name} >> is not a folder, please reselection.");
                    continue;
                }

                DirectoryInfo directoryInfo = new DirectoryInfo(fullPath);
                FileInfo[] files = directoryInfo.GetFiles("*.anim");
                foreach (FileInfo file in files)
                {
                    string relativePath = ToAssetPath(file.FullName);
                    if (string.IsNullOrEmpty(relativePath)) continue;
                    AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(relativePath);
                    if (clip != null) clips.Add(clip);
                }
            }

            if (!ConfirmCompress(clips)) return;
            CompressBatch(clips);
        }

        /// <summary>
        /// 批量压缩前的过滤与确认：剔除 FBX 导入的 clip（改写会在下次导入时被覆盖），再让用户确认数量。
        /// <para>Filters out FBX-imported clips and asks for confirmation before the batch rewrite.</para>
        /// </summary>
        private static bool ConfirmCompress(List<AnimationClip> clips)
        {
            for (int i = clips.Count - 1; i >= 0; i--)
            {
                if (!IsImportedClip(clips[i])) continue;

                D.Warning(LC.Format("Core.AnimCompressImportedSkipped", AssetDatabase.GetAssetPath(clips[i])));
                clips.RemoveAt(i);
            }

            if (clips.Count == 0) return false;

            return EditorUtility.DisplayDialog(
                LC.Combine("Core.AnimCompressTitle"),
                LC.Format("Core.AnimCompressConfirm", clips.Count),
                LC.Combine("Core.Continue"),
                LC.Combine("Cancel"));
        }

        /// <summary>
        /// clip 是否来自导入器（FBX 子资产）：这类资产的改动无法保存到工程。
        /// </summary>
        private static bool IsImportedClip(AnimationClip clip)
        {
            string path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path)) return false;

            return AssetImporter.GetAtPath(path) is ModelImporter;
        }

        /// <summary>
        /// 批量压缩：整批包在一次资产编辑事务里，结束后统一落盘。
        /// </summary>
        private static void CompressBatch(List<AnimationClip> clips)
        {
            try
            {
                // 批量包裹：避免每个 clip 各自触发一次完整导入流程
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < clips.Count; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar(LC.Combine("Holdon"), LC.Combine("BeingProcessed"),
                            i / (float)clips.Count))
                        break;

                    CullCurves(clips[i]);
                }
            }
            finally
            {
                // 异常路径也必须成对收尾，否则 AssetDatabase 会一直处于锁定编辑状态
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
        }

        [MenuItem("Assets/EF/Animation/Extract Clips Compress", false, 52)]
        private static void GetAnimationClipAndCompress()
        {
            foreach (Object obj in Selection.GetFiltered<Object>(SelectionMode.Assets))
            {
                var path = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(path))
                    continue;

                // 同上：磁盘操作一律用绝对路径，DirectoryInfo.FullName 才不会跟着 CWD 漂
                string fullPath = ToFullPath(path);
                if (Directory.Exists(fullPath))
                {
                    DirectoryInfo directoryInfo = new DirectoryInfo(fullPath);
                    if (string.IsNullOrEmpty(ToAssetPath(directoryInfo.FullName))) continue;
                    // 以资源相对路径为基准解析为磁盘绝对路径，兼容配置值有/无尾斜杠
                    string pt = Path.Combine(ToFullPath(ConfigManager.Path.ExtractPath), directoryInfo.Name);

                    // 删除目标必须位于工程 Assets 内，防止配置错误时递归删除工程外目录；
                    // 且不能等于源目录或是源目录的父级（默认 ExtractPath=Assets/ 下选中
                    // Assets/Anim 时会得到与源相同的目标，绝不能 Directory.Delete 源目录）
                    if (!IsStrictlyInside(pt, Application.dataPath) || IsSameOrAncestor(pt, directoryInfo.FullName))
                    {
                        // 配置层硬错误：所有选中项都会命中，弹一次即中止，避免逐项弹窗
                        EditorUtility.DisplayDialog(LC.Combine("Core.AnimCompressBlocked"),
                            LC.Format("Core.AnimCompressBlockedMsg", pt),
                            LC.Combine("Ok"));
                        return;
                    }

                    // 目标已存在且非空时才二次确认：三态决策避免批量场景逐项弹窗
                    if (Directory.Exists(pt) && Directory.GetFileSystemEntries(pt).Length > 0)
                    {
                        int choice = EditorUtility.DisplayDialogComplex(
                            LC.Combine("Core.AnimCompressWarning"),
                            LC.Format("Core.AnimCompressWarningMsg", pt),
                            LC.Combine("Core.DeleteAndContinue"), // 0：删除并继续
                            LC.Combine("Core.SkipThis"), // 1：跳过此项
                            LC.Combine("Core.CancelAll")); // 2：取消全部
                        switch (choice)
                        {
                            case 1:
                                continue; // 跳过此项
                            case 2:
                                return; // 取消全部：中止整个批次
                        }
                    }

                    if (Directory.Exists(pt))
                        Directory.Delete(pt, true);
                    Directory.CreateDirectory(pt);

                    FileInfo[] files = directoryInfo.GetFiles("*.FBX");
                    foreach (FileInfo file in files)
                    {
                        if (!file.Extension.Equals(".fbx", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string relativePath = ToAssetPath(file.FullName);
                        if (string.IsNullOrEmpty(relativePath)) continue;
                        AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(relativePath);
                        if (clip != null) ExtractClips(clip, directoryInfo.Name);
                    }
                }
                else
                {
                    string relativePath = ToAssetPath(path);
                    if (string.IsNullOrEmpty(relativePath)) continue;
                    AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(relativePath);
                    if (!clip)
                    {
                        D.Error($"The << {obj.name} >> is not a FBX/fbx file or folder, please reselection.");
                        continue;
                    }

                    string extractDir = Path.Combine(ToFullPath(ConfigManager.Path.ExtractPath), "Extract");
                    if (!Directory.Exists(extractDir))
                        Directory.CreateDirectory(extractDir);
                    ExtractClips(clip, "Extract");
                }
            }
        }

        /// <summary>
        /// 提取动画剪辑并压缩
        /// <para>Extract and compress animation clips from a FBX source</para>
        /// </summary>
        private static void ExtractClips(AnimationClip clip, string directoryName)
        {
            if (clip == null) return;

            AnimationClip tempClip = new AnimationClip();
            EditorUtility.CopySerialized(clip, tempClip);
            CullCurves(tempClip);

            // CreateAsset 需要正斜杠的资源相对路径，Path.Combine 在 Windows 上产生反斜杠需归一化
            string path = Path.Combine(
                    ConfigManager.Path.ExtractPath ?? string.Empty,
                    directoryName,
                    EditorUtils.RemovePunctuation(tempClip.name))
                .Replace('\\', '/');

            int clipIndex = 0;
            const int maxIndex = 10000;
            // 判存必须用磁盘绝对路径：path 是资源相对路径，File.Exists 依赖进程 CWD
            string fullPath = ToFullPath(path);
            while (File.Exists($"{fullPath}_{clipIndex}.anim") && clipIndex < maxIndex)
            {
                clipIndex++;
            }

            if (clipIndex >= maxIndex)
            {
                // 撞上限还继续写会覆盖已有 .anim；临时 clip 未落盘，直接销毁避免泄漏
                D.Error(LC.Format("Core.AnimExtractIndexOverflow", path));
                Object.DestroyImmediate(tempClip);
                return;
            }

            AssetDatabase.CreateAsset(tempClip, $"{path}_{clipIndex}.anim");
            EditorUtility.SetDirty(tempClip);
        }

        /// <summary>
        /// 压缩动画曲线：移除 Scale 曲线 + 浮点精度截断到 f3
        /// <para>Compress animation curves: remove Scale curves + truncate float precision to f3</para>
        /// </summary>
        private static void CullCurves(AnimationClip clip)
        {
            if (clip == null) return;

            // 改的是已有资产：登记 Undo，用户可 Ctrl+Z 回退（内存中的临时 clip 无需登记）
            if (EditorUtility.IsPersistent(clip))
                Undo.RecordObject(clip, "Compress Animation");

            EditorCurveBinding[] binds = AnimationUtility.GetCurveBindings(clip);

            foreach (var bind in binds)
            {
                // 只删 Transform 的 m_LocalScale.*：Contains("Scale") 会误伤 material._MainTex_Scale / UVScale 等无关曲线
                if (bind.type == typeof(Transform) &&
                    bind.propertyName.StartsWith("m_LocalScale", StringComparison.Ordinal))
                {
                    AnimationUtility.SetEditorCurve(clip, bind, null);
                    continue;
                }

                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, bind);
                if (curve == null) continue;
                var keys = curve.keys;
                for (int i = 0; i < keys.Length; i++)
                {
                    Keyframe keyframe = keys[i];
                    keyframe.time = RoundTo3(keyframe.time);
                    keyframe.value = RoundTo3(keyframe.value);
                    keyframe.inTangent = RoundTo3(keyframe.inTangent);
                    keyframe.outTangent = RoundTo3(keyframe.outTangent);
                    keyframe.inWeight = RoundTo3(keyframe.inWeight);
                    keyframe.outWeight = RoundTo3(keyframe.outWeight);
                    keys[i] = keyframe;
                }

                curve.keys = keys;
                AnimationUtility.SetEditorCurve(clip, bind, curve);
            }

            SerializedObject so = new SerializedObject(clip);
            ClearCurveArray(so, "m_EditorCurves", clip);
            ClearCurveArray(so, "m_EulerEditorCurves", clip);
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(clip);
        }

        private static void ClearCurveArray(SerializedObject so, string propertyName, AnimationClip clip)
        {
            SerializedProperty property = so.FindProperty(propertyName);
            if (property == null)
            {
                D.Warning(LC.Format("Core.AnimCompressCurvePropMissing", clip.name, propertyName));
                return;
            }

            property.arraySize = 0;
        }

        #region Helpers

        /// <summary>
        /// 将磁盘绝对路径或资源相对路径统一为 AssetDatabase 可用的正斜杠资源路径
        /// <para>Convert a disk path or asset-relative path to a forward-slash path usable by AssetDatabase.</para>
        /// </summary>
        private static string ToAssetPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            string normalized = path.Replace('\\', '/');
            string dataPath = Application.dataPath.Replace('\\', '/');

            // 以 Application.dataPath 定位 Assets 根，避免工程绝对路径中间出现同名 Assets 目录时误截断
            int idx = normalized.IndexOf(dataPath, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string rel = normalized[(idx + dataPath.Length)..].TrimStart('/');
                return string.IsNullOrEmpty(rel) ? null : "Assets/" + rel;
            }

            // 传入本身已是资源相对路径
            return normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                   || normalized.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)
                ? normalized
                : null;
        }

        /// <summary>
        /// 将资源相对路径解析为磁盘绝对路径，兼容配置值有/无尾斜杠与 Windows 分隔符
        /// <para>Resolve an asset-relative path to a disk path, tolerating optional trailing slashes and Windows separators.</para>
        /// </summary>
        private static string ToFullPath(string assetRelativePath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            if (string.IsNullOrEmpty(assetRelativePath)) return projectRoot;

            string normalized = assetRelativePath.Replace('\\', '/');
            return Path.GetFullPath(Path.IsPathRooted(normalized)
                ? normalized
                : Path.Combine(projectRoot, normalized));
        }

        /// <summary>
        /// 当前平台的路径大小写比较规则：Windows 与 macOS 默认不区分大小写，避免大小写差异绕过硬拦截
        /// <para>Path comparison rule per platform; Windows and macOS are case-insensitive by default.</para>
        /// </summary>
        private static StringComparison PathComparison =>
            Path.DirectorySeparatorChar == '\\' || Application.platform == RuntimePlatform.OSXEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        /// <summary>
        /// 判断 ancestor 是否与 path 相同、或是 path 的父级
        /// <para>Whether ancestor equals path or is one of its parent directories.</para>
        /// </summary>
        private static bool IsSameOrAncestor(string ancestor, string path)
        {
            string a = NormalizePath(ancestor);
            string p = NormalizePath(path);

            return string.Equals(a, p, PathComparison) || p.StartsWith(a + Path.DirectorySeparatorChar, PathComparison);
        }

        /// <summary>
        /// 判断 path 是否严格位于 directory 内部（不包含 directory 自身）
        /// <para>Whether path is strictly inside directory, excluding the directory itself.</para>
        /// </summary>
        private static bool IsStrictlyInside(string path, string directory)
        {
            string d = NormalizePath(directory);
            string p = NormalizePath(path);
            return p.StartsWith(d + Path.DirectorySeparatorChar, PathComparison);
        }

        /// <summary>
        /// 归一化为绝对路径并去掉尾部分隔符，便于路径比较
        /// <para>Normalize to an absolute path without trailing separators for comparison.</para>
        /// </summary>
        private static string NormalizePath(string path)
        {
            return Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>
        /// 四舍五入到 3 位小数（不做字符串往返，万级关键帧下省掉大量临时字符串）
        /// <para>Round to 3 decimals without a string round-trip, avoiding per-keyframe allocations.</para>
        /// </summary>
        private static float RoundTo3(float value)
        {
            return Mathf.Round(value * 1000f) / 1000f;
        }

        #endregion
    }
}
