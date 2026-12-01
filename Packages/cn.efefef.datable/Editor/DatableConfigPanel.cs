/*
 * ================================================
 * Describe:        Excel表配置面板, 简化配表和生成数据等繁琐内容
 * Author:          Alvin8412
 * CreationTime:    2026-07-14 17:51:00
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-10-21 14:55:00
 * ScriptVersion:   0.3
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows;
using EasyFramework.Edit.Windows.ConfigPanel;
using UnityEngine;
using UnityEditor;

namespace EasyFramework.Dataable
{
    /// <summary>
    /// Excel表配置面板，方便用户设置内容
    /// </summary>
    [EFConfigPanel(Priority = 195)]
    public class DatableConfigPanel : EFAssetConfigPanelBase
    {
        internal static string ExcelFolderPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "EFTools", "Datable"));

        // 包内 Luban 工具根目录。
        // 约束：此处依赖 UPM 包目录名为 cn.efefef.datable；若包被重命名/嵌入为其它目录名，
        // 需同步修改此处（Embedded 包路径也需适配）。未来可用 PackageInfo.FindForAssembly 消除该假设。
        private static string ToolSourceDir =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Packages", "cn.efefef.datable", "LubanTools~"));

        // Luban 支持的表格扩展名（依据 Luban.Schema.Builtin.ExcelSchemaLoader / IsExcelFile）
        private static readonly string[] LubanTableExtensions = { ".xlsx", ".xls", ".xlsm", ".csv" };

        // 表格列表单行高度（略高于默认，保证文件名完整显示）
        private const float ExcelRowHeight = 24f;

        // Luban 相关文件名
        private const string TablesFileName = "__tables__.xlsx";
        private const string LubanConfFileName = "luban.conf";
        private const string LubanDllFileName = "Luban.dll";

        private static DatableConfig _config;

        private string _excelScanPath; // 表格缓存路径，不同时自动刷新
        private List<string> _excelFiles; // 正在显示的表格列表
        private Vector2 _excelScroll;

        public override string Name => LC.Combine("Datable.ExcelDataConfig");

        public override void OnEnable(string assetsPath)
        {
            LoadWindowData();
        }

        public override void OnDestroy()
        {
            _excelFiles?.Clear();
            _excelFiles = null;
            _config = null;
        }

        public override void LoadWindowData()
        {
            if (_config is not null)
            {
                _excelFiles ??= new List<string>();
                if (_excelFiles.Count == 0)
                    RefreshExcelList();
                return;
            }

            if (!EditorUtils.CheckAssets<DatableConfig>(out string path))
                return;

            _config = EditorUtils.LoadSettingAtPath<DatableConfig>(path);
            if (!_config) return;
            InitConfig();
        }

        protected override void OnPanelGUI()
        {
            if (!_config)
            {
                _config = DrawMissingConfigGuide<DatableConfig>(LC.Combine("Datable.ConfigNotExist"),
                    LC.Combine("CreateConfig"), persistent: false);
                if (_config)
                {
                    InitConfig();
                    RefreshExcelList();
                }

                return;
            }

            DrawPathSelect();
            EditorGUILayout.Space(24f);
            DrawConfigSelect();
            EditorGUILayout.Space(12f);
            DrawExcelList();
            EditorGUILayout.Space(12f);
        }

        // 绘制路径选择
        private void DrawPathSelect()
        {
            int checkCount = 0;
            float width = 111.5f;
            // 入库值是工程根相对路径；界面展示、复制与打开统一换算成本机绝对路径
            string sourceDir = _config.ResolveSourcePath();
            EditorGUILayout.LabelField(LC.Combine("Datable.ExcelPath"), GUIUtils.ColorText(textColor: Color.white));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(sourceDir);
            if (GUILayout.Button(LC.Combine("Copy"), GUILayout.Width(width)))
            {
                if (!string.IsNullOrEmpty(sourceDir))
                    EditorGUIUtility.systemCopyBuffer = sourceDir;
            }

            EditorGuiToolkit.OpenFolderButton(sourceDir, width);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            if (EditorGuiToolkit.SelectionFolderPathInAssets(LC.Combine("Datable.DataGeneratePath"),
                    ref _config.LubanDataPath))
                checkCount++;
            EditorGUILayout.Space();
            if (EditorGuiToolkit.SelectionFolderPathInAssets(LC.Combine("Datable.CodeGeneratePath"),
                    ref _config.LubanCodePath))
                checkCount++;

            if (checkCount == 0) return;
            EditorUtility.SetDirty(_config);
            EditorCommands.SaveAssets();
            EditorCommands.Refresh();
        }

        // 绘制配置选择
        private void DrawConfigSelect()
        {
            EditorGUILayout.BeginHorizontal();
            _config.LubanNamespace = EditorGUILayout.TextField(LC.Combine("Datable.GeneratedNamespace"),
                _config.LubanNamespace);
            _config.LubanManagerName = EditorGUILayout.TextField(
                LC.Combine("Datable.GeneratedManagerScriptName"),
                _config.LubanManagerName);
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button(LC.Combine("Datable.ResetConfigFile")))
                ResetUserConfig();

            EditorGUILayout.Space(12);
            EditorGUILayout.BeginHorizontal();

            EditorGUI.BeginChangeCheck();
            var newDataType =
                (DataType)EditorGUILayout.EnumPopup(LC.Combine("Datable.DataType"), _config.LubanDataType);
            if (EditorGUI.EndChangeCheck())
            {
                _config.LubanDataType = newDataType;
                EditorUtility.SetDirty(_config);
                AssetDatabase.SaveAssets();
            }

            EditorGUILayout.Space();

            EditorGUI.BeginChangeCheck();
            var newTargetType =
                (DataTargetType)EditorGUILayout.EnumPopup(LC.Combine("Datable.GeneratePlatform"),
                    _config.LubanDataTargetType);
            if (EditorGUI.EndChangeCheck())
            {
                _config.LubanDataTargetType = newTargetType;
                EditorUtility.SetDirty(_config);
                AssetDatabase.SaveAssets();
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            if (_excelFiles.Count != 0 && GUILayout.Button(LC.Combine("Datable.GenerateAllExcelData"),
                    GUIUtils.Button(color: Color.green)))
                StartDatable();
            if (GUILayout.Button(LC.Combine("Datable.RefreshExcelList")))
                RefreshExcelList();
            EditorGUILayout.EndHorizontal();
        }

        // 绘制电子表格列表
        private void DrawExcelList()
        {
            if (_config == null) return;
            string root = _config.ResolveSourcePath();
            if (string.IsNullOrWhiteSpace(_config.LubanSourcePath))
            {
                EditorGUILayout.HelpBox(LC.Combine("Datable.PleaseSetExcelPath"), MessageType.Info);
                return;
            }

            if (!Directory.Exists(root))
            {
                EditorGUILayout.HelpBox(LC.Combine("Datable.PathNotExist") + $"：{root}", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(LC.Combine("Datable.ExcelListCount") + $"（{_excelFiles.Count}）",
                EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            if (_excelFiles.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    LC.Combine("Datable.NoExcelInFolder"),
                    MessageType.Info);
                return;
            }

            _excelScroll = EditorGUILayout.BeginScrollView(_excelScroll, GUILayout.ExpandHeight(true));
            for (int i = 0; i < _excelFiles.Count; i++)
            {
                DrawSingleExcel(i, _excelFiles[i]);
                EditorGUILayout.Space(2);
            }

            EditorGUILayout.EndScrollView();
        }

        // 绘制单一表格
        private void DrawSingleExcel(int index, string path)
        {
            EditorGUILayout.BeginHorizontal(index % 2 == 0 ? EditorStyles.helpBox : GUI.skin.box,
                GUILayout.Height(ExcelRowHeight));
            EditorGUILayout.LabelField(Path.GetFileNameWithoutExtension(path),
                GUIUtils.ColorText(14, textColor: Color.white),
                GUILayout.ExpandWidth(true), GUILayout.Height(ExcelRowHeight));

            // 单表生成：只生成该 Excel 对应的表定义，不触碰其它表
            if (GUILayout.Button(LC.Combine("Datable.GenerateOne"),
                    GUILayout.Width(80), GUILayout.Height(ExcelRowHeight - 4)))
                GenerateSingleExcel(path);

            // 与「打开」拉开间距，避免误点
            GUILayout.Space(20f);

            if (GUILayout.Button(LC.Combine("Open"),
                    GUILayout.Width(80), GUILayout.Height(ExcelRowHeight - 4)))
            {
                if (File.Exists(path))
                    EditorUtility.OpenWithDefaultApp(path);
                else
                    D.Warning($"[ DatableConfigPanel ] 文件不存在，无法打开：{path}");
            }

            EditorGUILayout.EndHorizontal();
        }

        // 生成单个 Excel 对应的表：按 input 相对路径从 __tables__.xlsx 查表全名，再走 Luban -o 过滤
        private static void GenerateSingleExcel(string absolutePath)
        {
            string root = _config?.ResolveSourcePath();
            if (string.IsNullOrEmpty(root) || !File.Exists(absolutePath))
            {
                D.Warning($"[ DatableConfigPanel ] 无法生成：文件不存在或未配置源路径：{absolutePath}");
                return;
            }

            // 转成相对 Datas 的路径（与 __tables__.xlsx E列一致），Windows 分隔符统一为 /
            string relative = Path.GetRelativePath(root, absolutePath).Replace('\\', '/');
            var tableNames = EasyFramework.Edit.XlsxRowAppender.GetTableNamesByInput(relative);
            if (tableNames.Count == 0)
            {
                D.Warning($"[ DatableConfigPanel ] 未在 __tables__.xlsx 中找到「{relative}」对应的表定义，无法单表生成。请检查 E列 input 配置。");
                return;
            }

            D.Log($"[ DatableConfigPanel ] 单表生成：{relative} → {string.Join(", ", tableNames)}");
            GenerateTables(tableNames);
        }

        // 初始化配置
        private void InitConfig()
        {
            bool dirty = false;
            // Excel 源表目录规范为工程根相对值：历史上这里写入本机绝对路径，同一份 .asset
            // 在不同电脑上会被反复改写。但尊重用户自定义的源目录——只做相对化规范化，
            // 不再无条件重置为 DefaultSourceDir（否则 ResolveSourcePath() 支持的自定义路径形同虚设）。
            string fixedSource = NormalizeToAssetsRelative(_config.LubanSourcePath);
            if (string.IsNullOrWhiteSpace(fixedSource))
                fixedSource = DatableConfig.DefaultSourceDir;
            if (_config.LubanSourcePath != fixedSource)
            {
                _config.LubanSourcePath = fixedSource;
                dirty = true;
            }

            string fixedCode = NormalizeToAssetsRelative(_config.LubanCodePath);
            if (_config.LubanCodePath != fixedCode)
            {
                _config.LubanCodePath = fixedCode;
                dirty = true;
            }

            string fixedData = NormalizeToAssetsRelative(_config.LubanDataPath);
            if (_config.LubanDataPath != fixedData)
            {
                _config.LubanDataPath = fixedData;
                dirty = true;
            }

            if (dirty)
            {
                EditorUtility.SetDirty(_config);
                AssetDatabase.SaveAssets();
            }

            // 建目录、扫描表格一律使用换算后的绝对路径
            string sourceDir = _config.ResolveSourcePath();
            if (!Directory.Exists(sourceDir))
                Directory.CreateDirectory(sourceDir);

            EnsureUserConfig();

            _excelFiles = new List<string>();
            RefreshExcelList();
        }

        // 刷新Excel列表
        private void RefreshExcelList()
        {
            _excelFiles.Clear();
            string root = _config.ResolveSourcePath();
            if (!Directory.Exists(root))
                return;
            foreach (string path in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
            {
                if (!IsLubanTableFile(path)) continue;
                string name = Path.GetFileName(path);
                if (name.StartsWith("~") || name.StartsWith("__")) continue;
                _excelFiles.Add(path);
            }

            // 按文件名排序（Ordinal 保证跨平台一致、大小写确定），避免文件系统返回顺序不稳定
            _excelFiles.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b),
                System.StringComparison.OrdinalIgnoreCase));
        }

        // 是否为 Luban 可接受的表格文件（扩展名匹配，忽略大小写）
        private static bool IsLubanTableFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            foreach (var ext in LubanTableExtensions)
            {
                if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        // 确保用户可编辑配置副本存在：luban.conf 直接创建；Datas/Defines 缺失时才从包内补齐
        private static void EnsureUserConfig()
        {
            RestoreDefaultDataFolders(false);
            string confPath = Path.Combine(ExcelFolderPath, "luban.conf");
            if (!File.Exists(confPath))
                CreateConfig();
        }

        // 包内默认表所在的子目录名
        private static readonly string[] DefaultDataFolders = { "Datas", "Defines" };

        // 从包内恢复默认表。
        // <para><b>绝不整目录删除</b>：Datas 下不只有包内默认表，还有用户自建文件——
        // 自定义 .xlsx 配表、以及多语言 value 表（L10n_{语言}.csv，已填译文）。
        // 整目录删掉再复制回来 = 把用户数据清空，那是数据丢失而不是「重置」。</para>
        // <para>Never wipe the whole folder: only restore the package-owned files into it.</para>
        // <param name="overwriteExisting">
        // true：包内默认文件强制覆盖本地同名文件（重置语义）；
        // false：仅补齐本地缺失的默认文件（首次初始化语义）。
        // 两种情况都<b>保留</b>本地多出来的用户文件。
        // </param>
        private static void RestoreDefaultDataFolders(bool overwriteExisting)
        {
            string src = Path.Combine(ToolSourceDir, "DataTables");
            if (!Directory.Exists(src))
            {
                D.Warning($"[ DatableConfigPanel ] 包内默认配置缺失：{src}");
                return;
            }

            foreach (string name in DefaultDataFolders)
            {
                string srcEntry = Path.Combine(src, name);
                string dstEntry = Path.Combine(ExcelFolderPath, name);

                if (!Directory.Exists(srcEntry)) continue;

                // 目标目录不存在：整体复制（首次初始化的常规路径）
                if (!Directory.Exists(dstEntry))
                {
                    FileUtil.CopyFileOrDirectory(srcEntry, dstEntry);
                    continue;
                }

                // 目标目录已存在：只把包内默认文件覆盖/补齐过去，其余文件一律不动
                foreach (string srcFile in Directory.GetFiles(srcEntry, "*", SearchOption.AllDirectories))
                {
                    string dstFile = Path.Combine(dstEntry, Path.GetRelativePath(srcEntry, srcFile));

                    if (File.Exists(dstFile) && !overwriteExisting) continue;

                    var dir = Path.GetDirectoryName(dstFile);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    FileUtil.CopyFileOrDirectory(srcFile, dstFile);
                }
            }
        }

        // 直接在 EFTools/Datable 下创建 luban.conf
        private static void CreateConfig()
        {
            string dstDir = ExcelFolderPath;
            Directory.CreateDirectory(dstDir);

            string sourceRoot = "Datas/";
            if (_config != null)
            {
                // luban.conf 里的路径相对 EFTools/Datable，必须用换算后的绝对路径求相对值
                string sourceDir = _config.ResolveSourcePath();
                if (Directory.Exists(sourceDir))
                    sourceRoot = Path.GetRelativePath(dstDir, sourceDir).Replace('\\', '/').TrimEnd('/') + "/";
            }

            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("\t\"groups\":");
            sb.AppendLine("\t[");
            sb.AppendLine("\t\t{\"names\":[\"c\"], \"default\":true},");
            sb.AppendLine("\t\t{\"names\":[\"s\"], \"default\":true},");
            sb.AppendLine("\t\t{\"names\":[\"e\"], \"default\":true}");
            sb.AppendLine("\t],");
            sb.AppendLine("\t\"schemaFiles\":");
            sb.AppendLine("\t[");
            sb.AppendLine("\t\t{\"fileName\":\"Defines\", \"type\":\"\"},");
            sb.AppendLine($"\t\t{{\"fileName\":\"{sourceRoot}__tables__.xlsx\", \"type\":\"table\"}},");
            sb.AppendLine($"\t\t{{\"fileName\":\"{sourceRoot}__beans__.xlsx\", \"type\":\"bean\"}},");
            sb.AppendLine($"\t\t{{\"fileName\":\"{sourceRoot}__enums__.xlsx\", \"type\":\"enum\"}}");
            sb.AppendLine("\t],");
            sb.AppendLine("\t\"dataDir\": \"Datas\",");
            sb.AppendLine("\t\"targets\":");
            sb.AppendLine("\t[");
            sb.AppendLine(
                $"\t\t{{\"name\":\"server\", \"manager\":\"{_config.LubanManagerName}\", \"groups\":[\"s\"], \"topModule\":\"{_config.LubanNamespace}\"}},");
            sb.AppendLine(
                $"\t\t{{\"name\":\"client\", \"manager\":\"{_config.LubanManagerName}\", \"groups\":[\"c\"], \"topModule\":\"{_config.LubanNamespace}\"}},");
            sb.AppendLine(
                $"\t\t{{\"name\":\"all\", \"manager\":\"{_config.LubanManagerName}\", \"groups\":[\"c\",\"s\",\"e\"], \"topModule\":\"{_config.LubanNamespace}\"}}");
            sb.AppendLine("\t],");
            sb.AppendLine("\t\"xargs\":");
            sb.AppendLine("\t[");
            sb.AppendLine("\t]");
            sb.AppendLine("}");

            File.WriteAllText(Path.Combine(dstDir, "luban.conf"), sb.ToString());
            EditorCommands.Refresh();
        }

        // 重置为默认配置：重建 luban.conf，并把包内默认表覆盖回本地。
        // <para><b>注意</b>：这里只覆盖包内自带的默认表文件（__tables__.xlsx 等），
        // 不会删除 Datas 目录本身，也不会动你的自定义配表与多语言 value 表（L10n_*.csv）。
        // 若确实要推倒重来，手动删除 EFTools/Datable/Datas 整个目录即可。</para>
        // <para>Reset restores framework defaults without deleting user tables or value CSVs.</para>
        private void ResetUserConfig()
        {
            if (!EditorUtility.DisplayDialog(LC.Combine("Datable.ResetConfig"),
                    "将重建 luban.conf 并覆盖包内默认表（__tables__ 等）。\n" +
                    "你的自定义配表与多语言 value 表（L10n_*.csv）会保留。\n\n" +
                    "luban.conf will be rebuilt and package default tables overwritten.\n" +
                    "Your custom tables and value CSVs (L10n_*.csv) are kept.",
                    LC.Combine("Confirm"), LC.Combine("Cancel")))
                return;

            // 只删 luban.conf（纯生成物，可安全重建），Datas/Defines 保留
            string conf = Path.Combine(ExcelFolderPath, "luban.conf");
            if (File.Exists(conf))
                FileUtil.DeleteFileOrDirectory(conf);

            RestoreDefaultDataFolders(true);
            CreateConfig();
        }

        // 获取目标生成端
        private static string ToTarget(DataTargetType type) => type switch
        {
            DataTargetType.Client => "client",
            DataTargetType.Server => "server",
            DataTargetType.Both => "all",
            _ => "all"
        };

        // 获取目标数据类型
        private static string ToDataType(DataType type) => type switch
        {
            DataType.Json => "json",
            DataType.Bytes => "bin",
            _ => "bin"
        };

        // 清空 Luban 数据输出目录
        private static void ClearOutputDirectory(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".meta")) continue;
                File.Delete(file);
            }

            foreach (string meta in Directory.GetFiles(dir, "*.meta", SearchOption.AllDirectories))
            {
                string sibling = meta.Substring(0, meta.Length - 5);
                if (!File.Exists(sibling) && !Directory.Exists(sibling))
                    File.Delete(meta);
            }
        }

        // 解析输出目录绝对路径直接使用，相对路径与项目根目录组合，避免重复拼接导致路径错误。
        private static string ResolveOutputDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (Path.IsPathRooted(path)) return path;
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            return Path.Combine(projectRoot, path);
        }

        // 将输出目录归一化为 Assets/... 相对形式，保证工程可移植：
        private static string NormalizeToAssetsRelative(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            string normalized = path.Replace('\\', '/').Trim();
            if (normalized.Equals("Assets", System.StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase))
                return normalized.EndsWith("/") ? normalized : normalized + "/";

            string dataPath = Application.dataPath.Replace('\\', '/').TrimEnd('/');
            if (normalized.StartsWith(dataPath, System.StringComparison.OrdinalIgnoreCase))
            {
                string rel = "Assets" + normalized[dataPath.Length..].TrimStart('/');
                return rel.EndsWith("/") ? rel : rel + "/";
            }

            return normalized.EndsWith("/") ? normalized : normalized + "/";
        }

        [MenuItem(MenuItemToolkit.Utility + "📊 Start Datable (Luban)", false, MenuItemToolkit.UtilityPriority + 2)]
        private static void StartDatable()
        {
            GenerateTables(null);
        }

        // 通用生成入口：传表全名列表执行导表；null/空 = 全量生成。返回是否成功。
        // 任何模块都可调用；单表生成走临时精简表定义 + 临时 conf，原 __tables__.xlsx 不被修改。
        public static bool GenerateTables(IReadOnlyList<string> tableFullNames)
        {
            if (!DotNetToolkit.EnsureDotNetVersion(8, ToolSourceDir))
                return false;

            if (_config is null)
            {
                if (EditorUtils.CheckAssets<DatableConfig>(out string path))
                    _config = EditorUtils.LoadSettingAtPath<DatableConfig>(path);
                else
                {
                    D.Warning(LC.Tr(
                        "[ DatableConfig ] 配置未生成, 请先生成相关配置。",
                        "[ DatableConfig ] Configuration not generated. Please generate the relevant configuration first."));
                    return false;
                }
            }

            string sourcePath = _config.ResolveSourcePath();
            if (!Directory.Exists(sourcePath))
            {
                D.Warning($"[ DatableConfigPanel ] Excel 源路径无效或未设置：{sourcePath}");
                return false;
            }

            string toolDir = ToolSourceDir;
            string userConf = Path.Combine(ExcelFolderPath, LubanConfFileName);
            if (!File.Exists(userConf))
            {
                D.Warning($"[ DatableConfigPanel ] 未找到用户配置副本：{userConf}，请重新打开面板以自动创建默认配置。");
                return false;
            }

            string lubanDll = Path.Combine(toolDir, "Luban", LubanDllFileName);
            string dataDir = ResolveOutputDir(_config.LubanDataPath);
            string codeDir = ResolveOutputDir(_config.LubanCodePath);

            bool isFull = tableFullNames == null || tableFullNames.Count == 0;

            // 单表生成：Luban 会清空 outputDataDir，且 schema 阶段会读 __tables__ 全部定义。
            // 方案：精简表定义写到临时目录 + 生成指向它的临时 conf（绝对路径），原 __tables__.xlsx 全程不碰。
            string tempRoot =
                isFull ? null : Path.Combine(Path.GetTempPath(), "EF_Datable_" + Guid.NewGuid().ToString("N"));
            string outDataDir = isFull ? dataDir : Path.Combine(tempRoot, "data");
            string outCodeDir = isFull ? codeDir : Path.Combine(tempRoot, "code");
            string confForRun = userConf;

            var args = new List<string>
            {
                lubanDll,
                "-t", ToTarget(_config.LubanDataTargetType),
                "-c", "cs-bin",
                "-d", ToDataType(_config.LubanDataType),
                "--conf", confForRun,
                "-x", $"outputCodeDir={outCodeDir}",
                "-x", $"outputDataDir={outDataDir}",
                "-x", "lineEnding=CRLF"
            };

            try
            {
                string tablesPath = Path.Combine(sourcePath, TablesFileName);
                if (!isFull)
                {
                    if (!File.Exists(tablesPath))
                    {
                        D.Warning($"[ DatableConfigPanel ] 未找到表定义文件：{tablesPath}");
                        return false;
                    }

                    // -o 参数照常带上（过滤输出）
                    foreach (var table in tableFullNames)
                    {
                        args.Add("-o");
                        args.Add(table);
                    }

                    // 精简表定义 → 临时文件（原文件不动）
                    string tempTables = Path.Combine(tempRoot, TablesFileName);
                    if (!EasyFramework.Edit.XlsxRowAppender.CreateFilteredTablesWorkbook(tableFullNames, tempTables))
                    {
                        D.Warning("[ DatableConfigPanel ] 精简表定义失败，本次不生成。");
                        return false;
                    }

                    // 临时 conf：所有路径转绝对路径，table 指向精简表
                    confForRun = Path.Combine(tempRoot, LubanConfFileName);
                    CreateTempConfig(userConf, sourcePath, tempTables, confForRun);
                    int confIndex = args.IndexOf("--conf");
                    if (confIndex >= 0 && confIndex + 1 < args.Count)
                        args[confIndex + 1] = confForRun;
                }
                else
                {
                    // 全量生成：直接输出到正式目录，先清空
                    ClearOutputDirectory(dataDir);
                }

                var result = ProcessToolkit.RunCaptured("dotnet", toolDir, args.ToArray());
                if (result.ExitCode != 0)
                {
                    D.Error(
                        $"[ DatableConfigPanel ] Luban 执行失败，退出码 {result.ExitCode}。\n{result.Error}\n{result.Output}");
                    return false;
                }

                // 单表生成成功：只把临时数据目录的产物合并回正式目录（覆盖同名，不删除其它表）
                // 代码目录【不合并】：-o 生成的代码只含单表（DatableMgr 也只注册单表），
                // 合并回去会破坏全量生成的代码注册表。单表改的是数据内容，表结构没变，代码保持全量时的版本即可。
                if (!isFull)
                    MergeOutput(outDataDir, dataDir);

                EditorCommands.SaveAssets();
                EditorCommands.Refresh();
                return true;
            }
            finally
            {
                // 清理临时输出目录（含精简表定义与临时 conf）；原始 __tables__.xlsx 全程未被修改
                if (!string.IsNullOrEmpty(tempRoot) && Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }

        // 把源目录的文件合并到目标目录：覆盖同名、保留目标中已有的其它文件；跳过 .meta
        private static void MergeOutput(string sourceDir, string targetDir)
        {
            if (!Directory.Exists(sourceDir)) return;
            Directory.CreateDirectory(targetDir);
            foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".meta")) continue;
                string relative = Path.GetRelativePath(sourceDir, file);
                string dest = Path.Combine(targetDir, relative);
                var destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                File.Copy(file, dest, true);
            }
        }

        // 生成临时 luban.conf：基于用户配置，把所有 schema/data 路径改成绝对路径，table 指向精简表定义。
        // 这样临时 conf 放任意目录都能正确定位，且原配置文件不动。
        private static void CreateTempConfig(string sourceConf, string sourceRoot, string tempTables, string targetConf)
        {
            string text = File.ReadAllText(sourceConf);

            // 原实现用字面量 "Datas/__tables__.xlsx" 等做精确替换，只在默认源路径下成立；
            // 用户自定义 LubanSourcePath 时 conf 里的 fileName 前缀不同，替换静默失效，
            // 单表生成仍指向原始全量表。改为按 schema 文件名匹配任意前缀。
            //
            // 路径基准：sourceRoot 是数据根（默认 EFTools/Datable/Datas/），
            // 而 luban.conf 里的 "Defines" 与 dataDir:"Datas" 都相对其父目录 EFTools/Datable/。
            // 原实现误用 Path.Combine(sourceRoot, "Defines")/("Datas") 多拼了一层 Datas，
            // 导致单表生成的临时 conf 指向不存在的 Datas/Defines 与 Datas/Datas。
            string dataRoot = sourceRoot.TrimEnd('/', '\\');
            // Defines 与 luban.conf 同级（EFTools/Datable），以 conf 实际所在目录为基准，
            // 不依赖数据源路径的层级关系（自定义 LubanSourcePath 到工程外时仍正确）。
            string datableRoot = Path.GetDirectoryName(sourceConf) ?? dataRoot;

            text = ReplaceJsonFileName(text, "Defines", Path.Combine(datableRoot, "Defines"));
            text = ReplaceJsonFileName(text, "__tables__.xlsx", tempTables);
            text = ReplaceJsonFileName(text, "__beans__.xlsx", Path.Combine(dataRoot, "__beans__.xlsx"));
            text = ReplaceJsonFileName(text, "__enums__.xlsx", Path.Combine(dataRoot, "__enums__.xlsx"));
            text = text.Replace("\"dataDir\": \"Datas\"",
                $"\"dataDir\": \"{dataRoot.Replace('\\', '/')}\"");

            File.WriteAllText(targetConf, text);
        }

        // 把 JSON 中 fileName 字段里以 fileNameSuffix 结尾的路径整体替换为 newValue。
        // 仅匹配 "fileName":"..." 形式（CreateConfig 的固定输出格式），不改动其它字段。
        private static string ReplaceJsonFileName(string json, string fileNameSuffix, string newValue)
        {
            string marker = "\"fileName\":\"";
            int searchFrom = 0;
            while (true)
            {
                int valueStart = json.IndexOf(marker, searchFrom, StringComparison.Ordinal);
                if (valueStart < 0) break;
                valueStart += marker.Length;
                int valueEnd = json.IndexOf('"', valueStart);
                if (valueEnd < 0) break;

                string current = json.Substring(valueStart, valueEnd - valueStart);
                string normalized = current.Replace('\\', '/');
                if (normalized == fileNameSuffix || normalized.EndsWith("/" + fileNameSuffix, StringComparison.Ordinal))
                {
                    string replacement = newValue.Replace('\\', '/');
                    json = json.Substring(0, valueStart) + replacement + json.Substring(valueEnd);
                    searchFrom = valueStart + replacement.Length;
                }
                else
                {
                    searchFrom = valueEnd + 1;
                }
            }

            return json;
        }
    }
}