/*
 * ================================================
 * Describe:        This script is used to create template script.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2022-06-07 18:18:36
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-09 15:42:44
 * ScriptVersion:   0.1
 * ================================================
 */

using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.ProjectWindowCallback;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Edit.Create
{
    internal static class CreateTemplateScript
    {
        //菜单项
        [MenuItem("Assets/Create/EF/C# Scripts/TemplateScript", false, 1)]
        public static void CreateScript() => Create("TemplateScript");

        [MenuItem("Assets/Create/EF/C# Scripts/SingleScript", false, 2)]
        public static void CreateSingleScript() => Create("SingleScript");

        [MenuItem("Assets/Create/EF/C# Scripts/MonoSingleScript", false, 3)]
        public static void CreateMonoSingleScript() => Create("MonoSingleScript");

        [MenuItem("Assets/Create/EF/C# Scripts/GameLauncherScript", false, 20)]
        public static void CreateGameLauncherScript() => Create("GameLauncher");

        [MenuItem("Assets/Create/EF/C# Scripts/EF", false, 21)]
        // ReSharper disable once InconsistentNaming
        public static void CreateEFLauncherScript() => Create("EF", "EF_Icon");

        /// <summary>
        /// 创建模板脚本 — 使用实例字段传递上下文，避免静态字段重入竞态
        /// <para>Create template script — uses instance fields for context, avoiding static-field re-entrancy race</para>
        /// </summary>
        private static void Create(string scriptName, string scriptIconName = "")
        {
            var instance = ScriptableObject.CreateInstance<CreateScriptAsset>();
            instance.ScriptName = scriptName;
            instance.ScriptIconName = scriptIconName;
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(0,
                instance,
                GetSelectedPathOrFallback() + "/" + scriptName + ".cs",
                null, Path.Combine(Utility.Path.GetEfAssetsPath(), $"ScriptTemplate/{scriptName}.cs.txt"));
        }

        private static string GetSelectedPathOrFallback()
        {
            string path = "Assets";
            foreach (Object obj in Selection.GetFiltered(typeof(Object), SelectionMode.Assets))
            {
                string assetPath = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(assetPath))
                    continue;

                // 选中文件夹时 File.Exists 对相对资源路径恒为 false，必须用 IsValidFolder 判定
                if (AssetDatabase.IsValidFolder(assetPath))
                {
                    path = assetPath;
                    break;
                }

                // 选中文件时按工程根解析绝对路径（相对资源路径依赖编辑器 cwd 不可靠）
                string fullPath = Path.IsPathRooted(assetPath)
                    ? assetPath
                    : Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? string.Empty, assetPath);
                if (!File.Exists(fullPath)) continue;
                path = Path.GetDirectoryName(assetPath) ?? path;
                break;
            }

            return path;
        }

        /// <summary>
        /// 脚本创建回调（实例级字段，避免多次创建时的静态状态污染）
        /// <para>Script creation callback — instance-level fields to avoid static state pollution between concurrent creations</para>
        /// </summary>
        private class CreateScriptAsset : EndNameEditAction
        {
            public string ScriptName = "";
            public string ScriptIconName = "";

            public override void Action(int instanceId, string newScriptPath, string templatePath)
            {
                Object obj = CreateTemplateScriptAsset(newScriptPath, templatePath);
                if (obj != null) ProjectWindowUtil.ShowCreatedAsset(obj);
            }

            private Object CreateTemplateScriptAsset(string newScriptPath, string templatePath)
            {
                try
                {
                    string fullPath = Path.GetFullPath(newScriptPath);

                    // 读取模板内容
                    string text;
                    using (var reader = new StreamReader(templatePath))
                    {
                        text = reader.ReadToEnd();
                    }

                    string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(newScriptPath);

                    // 文件名会直接成为类名：含空格、连字符、数字开头或命中 C# 关键字时生成的文件必然编译失败，
                    // 此时中止而不是留下坏文件
                    if (!CodeGenGuard.IsValidIdentifier(fileNameWithoutExtension))
                    {
                        D.Error(LC.Tr(
                            "[ CreateTemplateScript ] 文件名 '{0}' 不是合法的 C# 标识符，已放弃生成。",
                            "[ CreateTemplateScript ] File name '{0}' is not a valid C# identifier; generation aborted.",
                            fileNameWithoutExtension));
                        return null;
                    }

                    // 用 MatchEvaluator 返回替换文本：直接作为替换串时文件名中的 $ / ${} 会被当作捕获组解析。
                    // 只替换完整标识符：按纯子串替换会把 EF 模板里的 EFC.QuitGames() 变成 <NewName>C.QuitGames()，直接编译失败
                    text = Regex.Replace(text, $@"\b{Regex.Escape(ScriptName)}\b", _ => fileNameWithoutExtension);

                    var encoding = new UTF8Encoding(true, false);
                    using (var writer = new StreamWriter(fullPath, false, encoding))
                    {
                        writer.WriteLine(EditorInfoToolkit.GetFileHead("This script is used to ."));
                        writer.WriteLine();
                        text = text.Replace("PleaseChangeTheNamespace",
                            ConfigManager.Project?.ScriptNamespace ?? "PleaseChangeTheNamespace");
                        writer.Write(text);
                    }

                    AssetDatabase.ImportAsset(newScriptPath);
                    Object obj = AssetDatabase.LoadAssetAtPath(newScriptPath, typeof(Object));

                    if (string.IsNullOrEmpty(ScriptIconName)) return obj;

                    string iconAssetPath = Utility.Path.GetEfAssetsPath() + $"/Gizmos/{ScriptIconName}.png";
                    string iconGuid = AssetDatabase.AssetPathToGUID(iconAssetPath);
                    if (string.IsNullOrEmpty(iconGuid)) return obj;

                    string metaFullPath = fullPath + ".meta";
                    string metaContent = File.ReadAllText(metaFullPath);
                    string iconLine = $"  icon: {{fileID: 2800000, guid: {iconGuid}, type: 3}}";

                    metaContent = metaContent.Contains("icon:")
                        ? Regex.Replace(metaContent, @"  icon:.*", iconLine)
                        // ${1} 而非 $1：$1 紧跟数字时会被解析成第 10 个捕获组，是无声音损坏的经典陷阱
                        : Regex.Replace(metaContent, @"(MonoImporter:\s*\n)", "${1}" + iconLine + "\n");

                    File.WriteAllText(metaFullPath, metaContent);
                    AssetDatabase.ImportAsset(newScriptPath);
                    obj = AssetDatabase.LoadAssetAtPath(newScriptPath, typeof(Object));

                    return obj;
                }
                catch (System.Exception ex)
                {
                    D.Error(LC.Tr(
                        "[ CreateTemplateScript ] 从模板 '{0}' 创建脚本失败：{1}",
                        "[ CreateTemplateScript ] Failed to create script from template '{0}': {1}",
                        templatePath, ex.Message));
                    return null;
                }
            }
        }
    }
}