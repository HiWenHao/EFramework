/*
 * ================================================
 * Describe:        多语言设置面板（Key 列表 / 分组与种类 / value 表导出 三个子页）
 * Author:          Alvin5100
 * CreationTime:    2026-10-10 15:26:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 12:35:00
 * ScriptVersion:   1.0
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows;
using EasyFramework.Edit.Windows.ConfigPanel;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Localization.Edit
{
    // 多语言 Key 设置面板（挂在 EFTools / Settings 总面板下，三个互斥子页：Key 列表、分组与种类、value 表导出。
    // 双向同步：外部改 JSON 后点「重新读取」读入；面板内改动点「保存」覆写）
    [EFConfigPanel(Priority = 190)]
    internal class LocalizationKeyPanel : EFConfigPanelBase
    {
        // 子页：Key 列表 / 分组与种类 / value 表导出
        private enum SubTab
        {
            [InspectorName("KeyList")] Keys = 0,

            [InspectorName("GroupType")] Groups = 1,

            [InspectorName("ValueTable")] Values = 2,
        }

        #region Fields

        // 外部工具写盘标志：KeySearchWindow 新建 key 后置位，OnGUI 在无未保存修改时自动重载清单（防面板保存覆盖新 key）
        internal static bool ExternalManifestChanged;

        // 默认分组名
        private const string DefaultGroup = "Default";

        // Key 清单文件名（保存失败弹窗与菜单校验文案共用）
        private const string KeysJsonFileName = "LocalizationKeys.json";

        // 多语言表名前缀：只有带此前缀的行才归本面板管辖，删除时也只删此前缀的行
        private const string L10NTablePrefix = "L10n.TbText_";

        // Luban bean 全名（__beans__.xlsx 登记与表定义 ColBeanType 共用）
        private const string L10NBeanName = "L10n.Text";

        // name 列权重
        private const float WeightName = 3f;

        // des 列权重
        private const float WeightDes = 2f;

        // group 列权重
        private const float WeightGroup = 2f;

        // note 列权重
        private const float WeightNote = 3f;

        // 分组页 name 列权重
        private const float WeightGroupName = 4f;

        // 分组页 count 列权重
        private const float WeightGroupCount = 1.5f;

        // 窄列固定宽度（不参与比例分配）
        private const float COL_KIND = 90f;

        private const float COL_BTN = 26f;

        // 行尾留白列宽：避免删除按钮紧贴右边界
        private const float COL_TAIL_PAD = 12f;

        private const float COL_GROUP_ACTIONS = 126f;

        // 窄列收缩阈值：固定列合计超过可用宽度的该比例时开始收缩
        private const float NarrowColRatio = 0.45f;

        // 窄列收缩后的最小宽度（低于此值文字完全不可见）
        private const float MinNarrowColWidth = 24f;

        // 总面板左侧菜单 + 分隔条占用的宽度（EFConfigsPanel 左侧列表 140px + hostview 分隔 10px + 边框余量）
        private const float LEFT_MENU_RESERVED = 165f;

        // 表格最小宽度：低于此值时各列按权重均分，不再无限压缩
        private const float MIN_TABLE_WIDTH = 320f;

        // 常规按钮高度（子页 Tab / 折叠 / 添加）
        private const float BtnHeight = 20f;

        // 底部主操作按钮高度（刷新 / 保存）
        private const float MainBtnHeight = 25f;

        // 导出页按钮高度
        private const float ExportBtnHeight = 22f;

        // 行内 miniButton 宽度（确认 / 取消 / 重命名 / 删除）
        private const float MiniBtnWidth = 60f;

        // 间距：字段行间小间距
        private const float SpaceRow = 6f;

        // 间距：组块间距
        private const float SpaceGroup = 8f;

        // 间距：区块间距
        private const float SpaceSection = 12f;

        // 间距：大块收尾间距
        private const float SpaceBlock = 18f;

        // 行着色：重名 / 非法字符
        private static readonly Color ColorInvalid = new(1f, 0.62f, 0.62f);

        // 行着色：必填缺失 / 内容缺失（des 为空、空分组、语言表缺失）
        private static readonly Color ColorMissing = new(1f, 0.95f, 0.7f);

        // 文字色：警告汇总
        private static readonly Color ColorWarn = new(1f, 0.78f, 0.4f);

        // 当前数据
        private LocalizationKeyFile _file;

        // 磁盘指纹：读盘 / 落盘后记录，写盘前比对，用来发现外部改动（搜索窗新建 key、VCS 拉取、手改 JSON）
        private string _diskFingerprint;

        // 磁盘被外部改过、等待用户在面板里显式选择「重新读取 / 覆盖」
        private bool _conflictPending;

        // 清单文件存在却读不出来（JSON 损坏 / 被占用 / 手改写错）：此时绝不能当「未创建」处理
        private bool _loadFailed;

        // 待确认的导出计划：剔除清单里已删除的 key 属于破坏性写盘，先在面板里摆出来，显式点按钮才落盘
        private List<LocalizationExportReport> _pendingExport;

        // 当前子页
        private SubTab _tab = SubTab.Keys;

        // 展开的分组集合
        private readonly HashSet<string> _collapsedGroups = new HashSet<string>();

        // 有未保存改动
        private bool _dirty;

        // 搜索过滤
        private string _filter = string.Empty;

        // 只看 Dynamic 的过滤开关
        private bool _onlyDynamic;

        // Key 列表滚动位置（子页 1）
        private Vector2 _scrollPos;

        // 分组列表滚动位置（子页 2）
        private Vector2 _groupScrollPos;

        // 新增分组输入框
        private string _newGroupName = string.Empty;

        // 窄列实际宽度（空间不足时收缩），由 GetKeyColWidths 每帧更新
        private float _kindWidth = COL_KIND;

        // 删除按钮实际宽度：面板过窄时随窄列一起收缩
        private float _btnWidth = COL_BTN;

        // group 下拉选项（每帧构造一次，供所有行共享）
        private readonly List<string> _groupOptions = new List<string>();

        // 正在编辑的分组名（非空表示该项处于重命名态，此时显示确定 / 取消）
        private string _renamingGroup;

        // 重命名中的临时输入（仅重命名态使用）
        private string _renamingInput = string.Empty;

        // 正在删除的分组（用于延迟到本次绘制结束后执行，避免遍历中改集合）
        private string _pendingDeleteGroup;

        // 新增语言输入框
        private string _newLanguage = string.Empty;

        #endregion

        #region Properties

        // 当前面板可用于表格的宽度
        private float AvailableWidth
        {
            get
            {
                // currentViewWidth 是整个 EditorWindow 宽度，含总面板左侧菜单(140) + 分隔(10) + 边框余量
                float w = EditorGUIUtility.currentViewWidth - LEFT_MENU_RESERVED;
                if (w <= MIN_TABLE_WIDTH) w = MIN_TABLE_WIDTH;
                return w;
            }
        }

        // 面板名称
        public override string Name => LC.Combine("Localization.MultilingualConfig");

        #endregion

        #region Methods

        // 按权重把可用宽度分配给各列
        private static float[] DistributeWidth(float available, float fixedWidth, params float[] weights)
        {
            var result = new float[weights.Length];

            float total = 0f;
            foreach (var w in weights) total += w;
            if (total <= 0f) return result;

            // 空间不足时按比例压缩固定列，保证所有列合计不超过可用宽度
            float usable = available;
            if (fixedWidth > usable)
            {
                float shrink = usable / fixedWidth;
                fixedWidth *= shrink;
            }

            float flexible = Mathf.Max(1f, usable - fixedWidth);

            float used = 0f;
            for (var i = 0; i < weights.Length; i++)
            {
                // 最后一项吃掉舍入误差，避免总宽超出
                result[i] = i == weights.Length - 1
                    ? flexible - used
                    : Mathf.Floor(flexible * weights[i] / total);

                used += result[i];
            }

            return result;
        }

        // 加载清单；不存在时保持空状态，等待用户点击创建
        private void LoadOrCreate()
        {
            var state = LocalizationKeyFile.Load(LocalizationData.JsonPath, out _file);
            _dirty = false;

            // 清单损坏必须与「尚未创建」区分，否则创建按钮会用模板整份覆写真实清单
            _loadFailed = state == LocalizationKeyLoadState.Failed;

            // 记录磁盘指纹供保存前的冲突检测比对；外部写盘标志与冲突提示也在这里一并清掉
            _diskFingerprint = ReadDiskFingerprint();
            ExternalManifestChanged = false;
            _conflictPending = false;

            // 清单换了，之前算好的导出计划就作废（计划里的剔除项来自旧清单）
            _pendingExport = null;

            // 清单整份换掉后，折叠 / 重命名 / 待删除指向的都是旧清单里的分组名：
            // 留着会让「展开全部 / 折叠全部」与实际显示不符，重命名输入框指向已不存在的分组时永远不再出现
            _collapsedGroups.Clear();
            _renamingGroup = null;
            _renamingInput = string.Empty;
            _pendingDeleteGroup = null;

            // 重新读盘后同步失效 Inspector 缓存，保证下拉/搜索窗与清单一致
            LocalizedTextEditor.InvalidateCache();
        }

        // 磁盘上清单内容的指纹；文件不存在或读不到时返回 null（读不到一律按「已变化」处理，绝不盲目覆写）
        internal static string ReadDiskFingerprint()
        {
            string path = LocalizationData.JsonPath;
            if (!File.Exists(path)) return null;

            try
            {
                using var stream = File.OpenRead(path);
                using var sha = SHA256.Create();
                return Convert.ToBase64String(sha.ComputeHash(stream));
            }
            catch (Exception e)
            {
                D.Warning(LC.Format("Localization.KeyManifestFingerprintFailed", path, e.Message));
                return null;
            }
        }

        // 磁盘内容是否与面板上次读盘 / 落盘时不一致
        private bool DiskChanged() => DiskChangedSince(_diskFingerprint);

        // 磁盘内容是否与调用方读盘时记下的指纹不一致（搜索窗新建 key 这类外部「读-改-写」路径复用同一闸门）
        internal static bool DiskChangedSince(string fingerprint)
        {
            // 文件被外部删掉：之前读到过内容就算变化
            if (!File.Exists(LocalizationData.JsonPath)) return fingerprint != null;

            string current = ReadDiskFingerprint();

            // 读不到磁盘内容一律按「已变化」处理：宁可多一次冲突确认，也不能盲目覆写
            if (current == null) return true;

            return !string.Equals(current, fingerprint, StringComparison.Ordinal);
        }

        // 写盘前的冲突闸门：磁盘被外部改过时不允许直接覆写，返回 true 才允许继续写盘。
        // 交互路径只亮出面板内的冲突提示，由用户点按钮显式选择（模态框会把「重新读取 / 覆盖」绑到回车 / ESC 上，
        // 误触一次就毁数据）；静默路径（离开面板、导出前自动落盘）直接拒绝，避免无声抹掉外部新增的 key
        private bool ResolveDiskConflict(bool silent)
        {
            if (!DiskChanged()) return true;

            _conflictPending = true;

            if (silent)
                D.Error(LC.Format("Localization.DiskConflictNotWritten", LocalizationData.JsonPath));

            return false;
        }

        // 重新读取磁盘：会整份替换内存清单，所以有未保存改动时必须先让用户确认
        private void RefreshWithConfirm()
        {
            if (!_dirty ||
                EditorUtility.DisplayDialog(LC.Combine("Tips"), LC.Combine("Localization.RefreshText"),
                    LC.Combine("Confirm"), LC.Combine("Cancel")))
                LoadOrCreate();
        }

        // 创建清单文件并写入模板内容
        private void CreateFile()
        {
            if (_file != null) return;

            // 磁盘上已有清单却没读进内存（损坏 / 被占用 / 刚被外部写入）：拒绝用模板覆写，交给空状态提示用户先修复
            if (File.Exists(LocalizationData.JsonPath))
            {
                _loadFailed = true;
                D.Error(LC.Format("Localization.KeyManifestCorrupted", LocalizationData.JsonPath));
                return;
            }

            var template = LocalizationKeyFile.CreateTemplate();
            template.EnsureDefaults();

            if (!template.Save(LocalizationData.JsonPath))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    $"{KeysJsonFileName}\n{LC.Combine("Localization.SaveFailed")}", LC.Combine("Confirm"));
                return;
            }

            AssetDatabase.Refresh();
            LoadOrCreate();
        }

        // 覆写 JSON（refresh：编译前兜底落盘时传 false，避免在 beforeAssemblyReload 里触发资源刷新）
        private bool Save(bool silent = false, bool force = false, bool refresh = true)
        {
            if (_file == null) return false;

            // 面板手里是内存快照，整份覆写会无声抹掉外部新增的 key，写盘前必须先过冲突闸门
            // （force 只由面板里的「覆盖磁盘」按钮传入，表示用户已显式接受丢掉外部改动）
            if (!force && !_dirty && DiskChanged())
            {
                // 没有未保存改动时不存在「丢改动」的问题，磁盘被外部改过就直接重新读取，不必让用户选
                LoadOrCreate();
                return false;
            }

            if (!force && !ResolveDiskConflict(silent)) return false;

            SyncGroupsFromKeys();

            // 兜底语言写入登记表：确保落盘的清单与面板显示一致（面板恒显 en，且不可删）
            _file.EnsureFallbackLanguage();

            if (!_file.Save(LocalizationData.JsonPath))
            {
                if (!silent)
                    EditorUtility.DisplayDialog(
                        LC.Combine("Localization.SaveFailed"),
                        LC.Combine("Localization.KeyManifestWriteFailedDialog"),
                        LC.Combine("Confirm"));
                return false;
            }

            _dirty = false;
            _diskFingerprint = ReadDiskFingerprint();
            ExternalManifestChanged = false;
            _conflictPending = false;

            // 清单内容变了，之前算好的导出计划就作废（计划里的剔除项来自旧清单），不能再让它被确认提交
            _pendingExport = null;

            if (refresh) AssetDatabase.Refresh();

            // 让 Inspector 的 key 下拉 / 搜索窗立刻反映最新清单
            LocalizedTextEditor.InvalidateCache();

            return true;
        }

        // 把 key 实际用到的分组并入登记表（只补不删：登记表里可以有暂时没有 key 的空分组（预设分组））
        private void SyncGroupsFromKeys()
        {
            if (_file?.meta == null) return;
            _file.meta.groups ??= new List<string>();

            foreach (var entry in _file.keys)
            {
                if (string.IsNullOrEmpty(entry.group)) continue;
                if (!_file.meta.groups.Contains(entry.group))
                    _file.meta.groups.Add(entry.group);
            }
        }

        protected override void OnPanelGUI()
        {
            // 搜索窗等外部工具写盘后，未保存修改时自动重载清单（有未保存修改则保留内存态，标志留待下次）
            if (ExternalManifestChanged && !_dirty)
            {
                ExternalManifestChanged = false;
                LoadOrCreate();
            }

            // 清单损坏时不再每帧重试：Load 失败会写 Console，帧帧重试会刷屏；改由空状态里的「重新读取磁盘」显式触发
            if (_file == null && !_loadFailed) LoadOrCreate();

            // 首次进入：只显示引导页，点创建后才出现表格内容
            if (_file == null)
            {
                DrawEmptyState();
                return;
            }

            DrawSubTabs();

            EditorGUILayout.Space(SpaceSection);

            switch (_tab)
            {
                case SubTab.Keys:
                    DrawKeysTab();
                    break;

                case SubTab.Groups:
                    DrawGroupsTab();
                    break;

                case SubTab.Values:
                    DrawValuesTab();
                    break;
            }

            DrawCommonFooter();
        }

        // 空状态引导页：尚未创建 Key 清单时显示
        private void DrawEmptyState()
        {
            EditorGUILayout.Space(SpaceSection);

            // 文件存在却读不出来：只给重试入口，绝不提供「创建」——那会用 4 条模板 key 整份覆写真实清单
            if (_loadFailed)
            {
                EditorGUILayout.HelpBox(LC.Format("Localization.KeyManifestCorrupted", LocalizationData.JsonPath),
                    MessageType.Error);
                EditorGUILayout.Space(SpaceSection);

                if (GUILayout.Button(LC.Combine("Localization.ReloadFromDisk"), GUILayout.Width(AvailableWidth)))
                    LoadOrCreate();

                return;
            }

            EditorGUILayout.HelpBox(LC.Combine("Localization.MultilingualConfigNotExist"), MessageType.Warning);
            EditorGUILayout.Space(SpaceSection);

            if (!GUILayout.Button(LC.Combine("CreateConfig"), GUILayout.Width(AvailableWidth))) return;
            CreateFile();
        }

        // 子页切换（原生 Tab 组外观，宽度按内容分配：两段文案等长时视觉上等宽。
        // 自己画背景 + Box 而非用 GUI.backgroundColor：后者是乘性着色，会与按钮贴图相乘导致发灰偏暗，且随编辑器主题漂移）
        private void DrawSubTabs()
        {
            var contents = new[]
            {
                new GUIContent(TabText(SubTab.Keys)),
                new GUIContent(TabText(SubTab.Groups)),
                new GUIContent(TabText(SubTab.Values)),
            };
            _tab = (SubTab)GUILayout.Toolbar((int)_tab, contents, GUILayout.Height(BtnHeight),
                GUILayout.Width(AvailableWidth));
        }

        // 子页标题文案
        private static string TabText(SubTab tab) => tab switch
        {
            SubTab.Keys => LC.Combine("Localization.KeyNameList"),
            SubTab.Groups => LC.Combine("Localization.MultilingualConfigSettings"),
            SubTab.Values => LC.Combine("Localization.ValueDataExcel"),
            _ => string.Empty,
        };

        // 子页 1：Key 列表
        private void DrawKeysTab()
        {
            // 过滤区
            EditorGUILayout.BeginHorizontal();

            GUILayout.Label(LC.Combine("Find"), GUILayout.Width(40f));
            _filter = EditorGUILayout.TextField(_filter, GUILayout.Width(200f));

            _onlyDynamic = GUILayout.Toggle(_onlyDynamic, $"{LC.Combine("Localization.OnlyDisplay")} Dynamic",
                GUILayout.Width(180f));

            GUILayout.FlexibleSpace();

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(SpaceRow);

            DrawKeysTable();
            EditorGUILayout.Space(SpaceRow);
            DrawKeysFooter();
        }

        // Key 表格（先按分组聚合再渲染，保证同名分组并到一处；否则末尾新增同组 key 会插出第二个组头）
        private void DrawKeysTable()
        {
            DrawKeysHeader();

            // ExpandHeight：滚动区撑满剩余高度（随窗口伸缩），底栏始终贴面板底部
            _scrollPos =
                EditorGUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            // 聚合：order 保持分组首次出现顺序，ungrouped 收纳无分组条目
            var order = new List<string>();
            var buckets = new Dictionary<string, List<LocalizationKeyEntry>>(StringComparer.Ordinal);
            List<LocalizationKeyEntry> ungrouped = null;

            foreach (var entry in _file.keys)
            {
                if (!PassFilter(entry)) continue;

                var g = entry.group ?? string.Empty;
                if (string.IsNullOrEmpty(g))
                {
                    ungrouped ??= new List<LocalizationKeyEntry>();
                    ungrouped.Add(entry);
                    continue;
                }

                if (!buckets.TryGetValue(g, out var list))
                {
                    list = new List<LocalizationKeyEntry>();
                    buckets[g] = list;
                    order.Add(g);
                }

                list.Add(entry);
            }

            foreach (var group in order)
            {
                DrawGroupHeader(group);
                if (_collapsedGroups.Contains(group)) continue;

                foreach (var entry in buckets[group])
                {
                    DrawKeyRow(entry);
                }

                // 快速添加：新元素直接归入本组，按钮靠右与删除列 x 错开一列
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(LC.Combine("Add"), GUILayout.Width(COL_KIND)))
                {
                    _file.keys.Add(new LocalizationKeyEntry { group = group });
                    _dirty = true;
                }

                GUILayout.Space(COL_TAIL_PAD);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(SpaceSection);
            }

            if (ungrouped != null)
            {
                foreach (var entry in ungrouped) DrawKeyRow(entry);
            }

            EditorGUILayout.EndScrollView();
        }

        // 计算 Key 表格各列宽度（表头与数据行共用，避免列宽不一致导致错位）
        private float[] GetKeyColWidths()
        {
            float avail = AvailableWidth;

            // 窄列按可用空间收缩，最小 MinNarrowColWidth（否则文字完全不可见）
            float fixedTotal = COL_KIND + COL_BTN;
            if (fixedTotal > avail * NarrowColRatio)
            {
                float shrink = avail * NarrowColRatio / fixedTotal;
                _kindWidth = Mathf.Max(MinNarrowColWidth, COL_KIND * shrink);
                _btnWidth = Mathf.Max(MinNarrowColWidth, COL_BTN * shrink);
            }
            else
            {
                _kindWidth = COL_KIND;
                _btnWidth = COL_BTN;
            }

            // 扣除窄列与行尾留白，剩余空间按权重分给弹性列
            return DistributeWidth(avail, _kindWidth + _btnWidth + COL_TAIL_PAD,
                WeightName, WeightDes, WeightGroup, WeightNote);
        }

        // 计算分组页各列宽度
        private float[] GetGroupColWidths()
            => DistributeWidth(AvailableWidth, COL_GROUP_ACTIONS + COL_TAIL_PAD,
                WeightGroupName, WeightGroupCount);

        // Key 表格表头
        private void DrawKeysHeader()
        {
            var w = GetKeyColWidths();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField(LC.Combine("Localization.KeyName"), GUILayout.Width(w[0]));
            EditorGUILayout.LabelField(LC.Combine("Description"), GUILayout.Width(w[1]));
            EditorGUILayout.LabelField(LC.Combine("Localization.GroupName"), GUILayout.Width(w[2]));
            EditorGUILayout.LabelField(LC.Combine("Localization.DisplayType"), GUILayout.Width(_kindWidth));
            EditorGUILayout.LabelField(LC.Combine("Remark"), GUILayout.Width(w[3]));
            EditorGUILayout.LabelField(LC.Combine("Delete"), GUILayout.Width(_btnWidth));
            EditorGUILayout.LabelField("", GUILayout.Width(COL_TAIL_PAD));
            EditorGUILayout.EndHorizontal();
        }

        // 构造 group 下拉选项：首项为空分组占位，其后为登记分组
        private List<string> GetGroupOptions()
        {
            _groupOptions.Clear();
            _groupOptions.Add(string.Empty); // 无分组

            if (_file != null)
                _groupOptions.AddRange(_file.GetGroupsOrInfer());

            return _groupOptions;
        }

        // Key 单行
        private void DrawKeyRow(LocalizationKeyEntry entry)
        {
            var w = GetKeyColWidths();

            EditorGUILayout.BeginHorizontal();

            // name：重名或非法字符标红
            var dup = IsDuplicated(entry);
            var prevColor = GUI.color;
            if (dup || !entry.IsValidName()) GUI.color = ColorInvalid;

            var newName = EditorGUILayout.TextField(entry.name, EditorStyles.miniTextField, GUILayout.Width(w[0]));
            if (newName != entry.name)
            {
                entry.name = newName;
                _dirty = true;
            }

            GUI.color = prevColor;

            // des：为空标黄（必填项缺失）
            if (string.IsNullOrEmpty(entry.des)) GUI.color = ColorMissing;
            var newDes = EditorGUILayout.TextField(entry.des, EditorStyles.miniTextField, GUILayout.Width(w[1]));
            if (newDes != entry.des)
            {
                entry.des = newDes;
                _dirty = true;
            }

            GUI.color = prevColor;

            // group：下拉，选项来自登记表 + 实际用到的分组（选项表每帧只构造一次）
            var options = GetGroupOptions();

            int currentGroupIndex = options.IndexOf(entry.group ?? string.Empty);
            if (currentGroupIndex < 0)
            {
                // key 的分组不在登记表中（可能手改过 JSON）：在临时副本里**插到首位**，
                // 与下面 currentGroupIndex = 0 对应；原来的 Add 追加到末尾却把索引设 0，
                // 会让面板显示别的分组，点一下就把 key 写错组（U14-08）
                options = new List<string>(options);
                options.Insert(0, entry.group);
                currentGroupIndex = 0;
            }

            EditorGUI.BeginChangeCheck();
            var newGroup = EditorGUILayout.Popup(currentGroupIndex, options.ToArray(),
                EditorStyles.miniPullDown, GUILayout.Width(w[2]));
            if (EditorGUI.EndChangeCheck())
            {
                entry.group = options[newGroup];
                _dirty = true;
            }

            // kind：枚举下拉
            EditorGUI.BeginChangeCheck();
            var newKind = (LocalizationKeyKind)EditorGUILayout.EnumPopup(
                entry.kind, EditorStyles.miniPullDown, GUILayout.Width(_kindWidth));
            if (EditorGUI.EndChangeCheck())
            {
                entry.kind = newKind;
                _dirty = true;
            }

            // note
            var newNote = EditorGUILayout.TextField(entry.note, EditorStyles.miniTextField, GUILayout.Width(w[3]));
            if (newNote != entry.note)
            {
                entry.note = newNote;
                _dirty = true;
            }

            // 删除
            if (GUILayout.Button("x", GUILayout.Width(_btnWidth)))
            {
                _file.keys.Remove(entry);
                _dirty = true;
            }

            // 行尾留白，避免删除按钮紧贴右边界
            GUILayout.Space(COL_TAIL_PAD);

            EditorGUILayout.EndHorizontal();
        }

        // Key 列表底部：删除全部 | 空 | 空 | 折叠/展开 | 添加 五等分一行 + 问题汇总
        private void DrawKeysFooter()
        {
            EditorGUILayout.BeginHorizontal();
            float slot = Mathf.Floor(AvailableWidth / 5f);

            var prevColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightRed;
            if (GUILayout.Button(LC.Combine("DeleteAll"),
                    GUILayout.Width(slot)))
                DeleteAllKeys();
            GUI.contentColor = prevColor;

            GUILayout.FlexibleSpace();

            // 槽 4：一键折叠/展开所有分组，文案随当前状态切换；折叠目标取 keys 的非空组名，与渲染分组同源
            GUI.enabled = _file.keys.Exists(k => !string.IsNullOrEmpty(k.group));
            if (GUILayout.Button(_collapsedGroups.Count > 0
                    ? LC.Combine("ExpandAll")
                    : LC.Combine("CollapseAll"), GUILayout.Width(slot), GUILayout.Height(BtnHeight)))
            {
                if (_collapsedGroups.Count > 0)
                    _collapsedGroups.Clear();
                else
                    foreach (var k in _file.keys)
                    {
                        if (string.IsNullOrEmpty(k.group)) continue;
                        _collapsedGroups.Add(k.group);
                    }
            }

            GUI.enabled = true;

            // 槽 5：增加一个新的（末槽吸收取整余数）
            if (GUILayout.Button($"+ {LC.Combine("Localization.AddOneElement")}",
                    GUILayout.Width(AvailableWidth - slot * 4f), GUILayout.Height(BtnHeight)))
            {
                _file.keys.Add(new LocalizationKeyEntry { name = "", des = "", group = DefaultGroup });
                _dirty = true;
            }

            GUILayout.Space(COL_TAIL_PAD + 5);
            EditorGUILayout.EndHorizontal();

            // 问题汇总：有非法元素时提示
            var issues = Validate();
            if (issues.Count > 0)
            {
                var warnColor = GUI.contentColor;
                GUI.contentColor = ColorWarn;
                GUILayout.Label($"⚠ {LC.Combine("Localization.IllegalElementCount")}: {issues.Count} ");
                GUI.contentColor = warnColor;
            }
            else GUILayout.Label("");

            EditorGUILayout.Space(SpaceBlock);
        }

        // 通用底栏：刷新 | 保存 并排一行 + 未保存提示（挂在子页 switch 之后，所有子页共用，切换不消失）
        private void DrawCommonFooter()
        {
            EditorGUILayout.BeginHorizontal();
            float half = Mathf.Floor(AvailableWidth * 0.5f);

            // （显式宽度：裸 Button 会按整行宽撑开，比表格列宽多出左侧菜单那部分，导致右侧被裁）
            if (GUILayout.Button(LC.Combine("Localization.RefreshAllContent"),
                    GUILayout.Width(half), GUILayout.Height(MainBtnHeight)))
                RefreshWithConfirm();

            var prevColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightGreen;
            if (GUILayout.Button(LC.Combine("Localization.SaveContent"),
                    GUILayout.Width(AvailableWidth - half), GUILayout.Height(MainBtnHeight)))
                Save();
            GUI.contentColor = prevColor;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            GUILayout.Label(_dirty ? LC.Combine("Localization.NeedSaveText") : "",
                GUIUtils.ColorText(textColor: Color.yellow));
            GUILayout.Space(COL_BTN);
            EditorGUILayout.EndHorizontal();

            DrawConflictNotice();
        }

        // 冲突提示：磁盘被外部改过时亮出。两个按钮都只能显式点击，不给破坏性操作绑默认按键
        private void DrawConflictNotice()
        {
            if (!_conflictPending) return;

            EditorGUILayout.Space(SpaceRow);
            EditorGUILayout.HelpBox(LC.Combine("Localization.DiskConflictNotice"),
                MessageType.Warning);

            EditorGUILayout.BeginHorizontal();
            float half = Mathf.Floor(AvailableWidth * 0.5f);

            if (GUILayout.Button(LC.Combine("Localization.ReloadFromDisk"),
                    GUILayout.Width(half), GUILayout.Height(MainBtnHeight)))
                LoadOrCreate();

            var prevColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightRed;
            if (GUILayout.Button(LC.Combine("Localization.OverwriteDisk"),
                    GUILayout.Width(AvailableWidth - half), GUILayout.Height(MainBtnHeight)))
                Save(force: true);
            GUI.contentColor = prevColor;

            EditorGUILayout.EndHorizontal();
        }

        // 删除全部 key：二次确认后才执行（危险操作，必须走确认弹窗，避免误点丢失全部数据）
        private void DeleteAllKeys()
        {
            int count = _file?.keys.Count ?? 0;
            if (count == 0) return;

            if (!EditorUtility.DisplayDialog(
                    LC.Combine("DeleteAll"),
                    $"{LC.Combine("Localization.ConfirmDeleteAllKeys")} ? " +
                    $"\n{LC.Combine("Localization.CurrentCountIs")}:  {count} ",
                    LC.Combine("Confirm"),
                    LC.Combine("Cancel")))
                return;

            _file?.keys.Clear();
            _dirty = true;
        }

        // 过滤判定
        private bool PassFilter(LocalizationKeyEntry entry)
        {
            if (_onlyDynamic && entry.kind != LocalizationKeyKind.Dynamic)
                return false;

            if (string.IsNullOrEmpty(_filter)) return true;

            return Contains(entry.name, _filter) || Contains(entry.des, _filter)
                                                 || Contains(entry.group, _filter) || Contains(entry.note, _filter);
        }

        // 关键词包含判断（忽略大小写）
        private static bool Contains(string source, string keyword)
            => !string.IsNullOrEmpty(source) &&
               source.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;

        // 分组折叠头
        private void DrawGroupHeader(string group)
        {
            bool collapsed = _collapsedGroups.Contains(group);

            EditorGUILayout.BeginHorizontal();
            bool nowCollapsed = EditorGUILayout.Foldout(collapsed, $" {LC.Combine("Group")}: [ {group} ]", true);
            EditorGUILayout.EndHorizontal();

            _collapsedGroups.Remove(group);
            if (nowCollapsed) _collapsedGroups.Add(group);
        }

        // 该条目的 name 是否与其它条目重复
        private bool IsDuplicated(LocalizationKeyEntry entry)
        {
            if (string.IsNullOrEmpty(entry.name)) return false;

            int count = 0;
            foreach (var e in _file.keys)
            {
                if (string.Equals(e.name, entry.name, StringComparison.Ordinal))
                    count++;

                if (count > 1) return true;
            }

            return false;
        }

        // 子页 2：分组列表
        private void DrawGroupsTab()
        {
            var autoApply = LocalizationData.AutoApplyOnKeySelected;
            var updated = EditorGUILayout.ToggleLeft(new GUIContent(
                    LC.Combine("Localization.AutoApply"),
                    LC.Combine("Localization.AutoApplyTooltip")),
                autoApply);

            // 仅在值变化时写回：避免每帧重绘都落盘 EditorPrefs
            if (updated != autoApply)
                LocalizationData.AutoApplyOnKeySelected = updated;

            EditorGUILayout.Space(4f);

            DrawGroupsHeader();

            _groupScrollPos = EditorGUILayout.BeginScrollView(_groupScrollPos, GUILayout.ExpandWidth(true),
                GUILayout.ExpandHeight(true));

            var groups = _file.GetGroupsOrInfer();

            if (groups.Count == 0)
                EditorGUILayout.HelpBox($"[ Localization ] {LC.Combine("Localization.ClassIsEmpty")}", MessageType.Info);

            foreach (var group in groups)
            {
                // groups 是 GetGroupsOrInfer 返回的新 List（值拷贝），删除操作不影响本次遍历
                DrawGroupItem(group);
            }

            EditorGUILayout.EndScrollView();

            // 本帧绘制结束后再执行删除，避免在遍历中改动登记表
            if (!string.IsNullOrEmpty(_pendingDeleteGroup))
            {
                var target = _pendingDeleteGroup;
                _pendingDeleteGroup = null;
                DeleteGroup(target);
            }

            DrawGroupsFooter();
        }

        // 分组列表单行（name 列可直接编辑（回车/失焦提交），无需进入重命名态；空分组标黄提示未被使用）
        private void DrawGroupItem(string group)
        {
            var w = GetGroupColWidths();

            EditorGUILayout.BeginHorizontal();

            int keyCount = _file.GetGroupKeyCount(group);
            bool renaming = _renamingGroup == group;

            // ---------- name 列 ----------
            if (renaming)
            {
                var newName = EditorGUILayout.TextField(_renamingInput, EditorStyles.miniTextField,
                    GUILayout.Width(w[0]));

                // 回车提交 / ESC 取消
                if (Event.current.type == EventType.KeyDown)
                {
                    if (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                    {
                        CommitRename(group, newName);
                    }
                    else if (Event.current.keyCode == KeyCode.Escape)
                    {
                        _renamingGroup = null;
                        _renamingInput = string.Empty;
                    }
                }

                // 占位，保持与 count 列对齐
                EditorGUILayout.LabelField("", EditorStyles.miniLabel, GUILayout.Width(w[1]));

                if (GUILayout.Button(LC.Combine("Confirm"), EditorStyles.miniButton, GUILayout.Width(MiniBtnWidth)))
                    CommitRename(group, newName);

                if (GUILayout.Button(LC.Combine("Cancel"), EditorStyles.miniButton, GUILayout.Width(MiniBtnWidth)))
                {
                    _renamingGroup = null;
                    _renamingInput = string.Empty;
                }

                EditorGUILayout.LabelField("", GUILayout.Width(COL_TAIL_PAD));
                EditorGUILayout.EndHorizontal();
                return;
            }

            var prevColor = GUI.color;
            if (keyCount == 0) GUI.color = ColorMissing;

            // 非重命名态：只读展示（改名请点重命名按钮）
            EditorGUILayout.LabelField(group, EditorStyles.miniTextField, GUILayout.Width(w[0]));

            // ---------- count 列 ----------
            GUI.color = prevColor;
            if (keyCount == 0) GUI.color = ColorMissing;
            EditorGUILayout.LabelField($"{keyCount} {LC.Combine("Row")}",
                EditorStyles.miniLabel, GUILayout.Width(w[1]));
            GUI.color = prevColor;

            // ---------- 操作列 ----------
            if (GUILayout.Button(LC.Combine("Rename"), EditorStyles.miniButton, GUILayout.Width(MiniBtnWidth)))
            {
                _renamingGroup = group;
                _renamingInput = group;
            }

            if (GUILayout.Button(LC.Combine("Delete"), EditorStyles.miniButton, GUILayout.Width(MiniBtnWidth)))
                _pendingDeleteGroup = group;

            EditorGUILayout.LabelField("", GUILayout.Width(COL_TAIL_PAD));

            EditorGUILayout.EndHorizontal();
        }

        // 提交重命名，同步修改所有 key 的归属
        private void CommitRename(string oldName, string newName)
        {
            newName = (newName ?? string.Empty).Trim();

            _renamingGroup = null;
            _renamingInput = string.Empty;

            if (string.IsNullOrEmpty(newName) || newName == oldName) return;

            if (_file.GetGroupsOrInfer().Contains(newName))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"), $"{newName} {LC.Combine("Exist")}",
                    LC.Combine("Confirm"));
                return;
            }

            _file.meta ??= new LocalizationKeyMeta();
            _file.meta.groups ??= new List<string>();

            var index = _file.meta.groups.IndexOf(oldName);
            if (index >= 0) _file.meta.groups[index] = newName;

            foreach (var entry in _file.keys)
            {
                if (!string.Equals(entry.group, oldName, StringComparison.Ordinal)) continue;
                entry.group = newName;
            }

            _collapsedGroups.Remove(oldName);
            _dirty = true;
        }

        // 删除分组（分组下的 key 退回「无分组」（而不是删不掉），避免删除按钮形同虚设）
        private void DeleteGroup(string group)
        {
            _file.meta ??= new LocalizationKeyMeta();
            _file.meta.groups ??= new List<string>();

            int keyCount = _file.GetGroupKeyCount(group);

            // 有key 归属时先说明后果，避免误删
            string message = keyCount > 0
                ? $"{LC.Combine("Warning")}: {keyCount} {LC.Combine("Row")} → {LC.Combine("Localization.ClassIsEmpty")}"
                : $"{LC.Combine("Class")}: {group}";

            if (!EditorUtility.DisplayDialog(LC.Combine("Localization.DeleteClass"), message,
                    LC.Combine("Confirm"), LC.Combine("Cancel")))
                return;

            foreach (var entry in _file.keys)
            {
                if (!string.Equals(entry.group, group, StringComparison.Ordinal)) continue;
                entry.group = string.Empty;
            }

            _file.meta.groups.Remove(group);
            _collapsedGroups.Remove(group);
            _dirty = true;
        }

        // 分组列表表头
        private void DrawGroupsHeader()
        {
            var w = GetGroupColWidths();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField(LC.Combine("Localization.KeyGroupName"),
                GUILayout.Width(w[0]));
            EditorGUILayout.LabelField(LC.Combine("Localization.UseCount"),
                GUILayout.Width(w[1]));
            EditorGUILayout.LabelField("", GUILayout.Width(COL_GROUP_ACTIONS + COL_TAIL_PAD));
            EditorGUILayout.EndHorizontal();
        }

        // 分组列表底部：新增分组 + 种类与文件信息
        private void DrawGroupsFooter()
        {
            var w = GetGroupColWidths();

            EditorGUILayout.BeginHorizontal();

            _newGroupName = EditorGUILayout.TextField(_newGroupName, GUILayout.Width(w[0]));

            var prevColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightGreen;
            if (GUILayout.Button($"+ {LC.Combine("Localization.AddNewGroup")}"))
                AddGroup(_newGroupName);
            GUI.contentColor = prevColor;

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(SpaceGroup);

            // 种类：枚举代码级，不在此处增删
            EditorGUILayout.LabelField(LC.Combine("Type"), EditorStyles.boldLabel);
            int dynamicCount = 0;
            foreach (var entry in _file.keys)
            {
                if (entry.kind == LocalizationKeyKind.Dynamic) dynamicCount++;
            }

            EditorGUILayout.LabelField(
                $"Static {_file.keys.Count - dynamicCount} / Dynamic {dynamicCount}  " +
                $"(total {_file.keys.Count})", EditorStyles.miniLabel);

            EditorGUILayout.Space(SpaceRow);

            // 其他设置
            EditorGUILayout.LabelField(LC.Combine("Config"), EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"{LC.Combine("Localization.TextFile")}: {Path.GetFileName(LocalizationData.JsonPath)}",
                EditorStyles.miniLabel);
            EditorGUILayout.Space(SpaceBlock);
        }

        // 新增分组
        private void AddGroup(string name)
        {
            name = (name ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(name)) return;

            _file.meta ??= new LocalizationKeyMeta();
            _file.meta.groups ??= new List<string>();

            if (_file.meta.groups.Contains(name))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"), $"{name} {LC.Combine("Exist")}",
                    LC.Combine("Confirm"));
                return;
            }

            _file.meta.groups.Add(name);
            _newGroupName = string.Empty;
            _dirty = true;
        }

        // 子页 3：value 表导出（value 表是 Key 清单按语言投影出来的翻译源文件，供人手填后交 Luban 导表。
        // 面板只负责「按清单重建 CSV」，不提供表格内联编辑——翻译在 Excel 里改更顺手。
        // 导出格式已对齐 Luban（## 标记行 + ##type 类型行 + 首列占位），填完可直接导表）
        private void DrawValuesTab()
        {
            EditorGUILayout.Space(SpaceGroup);
            DrawLanguagesSection();

            EditorGUILayout.Space(SpaceSection);
            DrawExportSection();
            GUILayout.FlexibleSpace();
        }

        // 语言登记表编辑
        private void DrawLanguagesSection()
        {
            EditorGUILayout.LabelField(LC.Combine("Localization.LanguageSettings"), EditorStyles.boldLabel);

            _file.meta ??= new LocalizationKeyMeta();
            _file.meta.languages ??= new List<string>();

            // 兜底语言恒定在列表首位且不可删（运行时找不到目标语言表时会回落到它）
            var languages = _file.GetLanguagesOrDefault();
            bool isDefault = _file.meta.languages.Count == 0;

            foreach (var language in languages)
            {
                bool isFallback = language == LocalizationKeyFile.FallbackLanguage;

                EditorGUILayout.BeginHorizontal();

                // 兜底语言用加粗 + 标注区分（用户一眼能看出哪个不能删）
                if (isFallback)
                {
                    EditorGUILayout.LabelField(language, EditorStyles.boldLabel);
                }
                else
                {
                    EditorGUILayout.LabelField(language, EditorStyles.miniLabel);
                }

                var path = LocalizationData.GetValuesPath(language);
                bool exists = File.Exists(path);

                var prevColor = GUI.contentColor;
                if (!exists) GUI.contentColor = ColorMissing;
                EditorGUILayout.LabelField(
                    exists ? Path.GetFileName(path) : $"{LC.Combine("NotFound")}",
                    EditorStyles.miniLabel, GUILayout.Width(200f));
                GUI.contentColor = prevColor;

                if (isFallback)
                {
                    EditorGUILayout.LabelField(
                        LC.Combine("Localization.FallbackCannotRemove"),
                        EditorStyles.miniLabel, GUILayout.Width(220f));
                }

                GUILayout.FlexibleSpace();

                // 兜底语言不给删除按钮；登记表为空时（回落展示中）同样不给
                if (!isDefault && !isFallback && GUILayout.Button(LC.Combine("Delete"), EditorStyles.miniButton,
                        GUILayout.Width(MiniBtnWidth)))
                {
                    _file.meta.languages.Remove(language);
                    _dirty = true;
                }

                EditorGUILayout.EndHorizontal();
            }

            if (isDefault)
                EditorGUILayout.HelpBox(
                    $"{LC.Combine("Tips")}: meta.languages {LC.Combine("Localization.IsEmpty")}，" +
                    $"{LC.Combine("Localization.CurrentUse")}: {string.Join(", ", languages)}" +
                    $"（{LC.Combine("Localization.WillWriteToRegistry")}）",
                    MessageType.None);

            EditorGUILayout.Space(SpaceRow);

            EditorGUILayout.BeginHorizontal();
            _newLanguage = EditorGUILayout.TextField(_newLanguage, GUILayout.Width(240f));

            var addColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightGreen;
            if (GUILayout.Button($"+ {LC.Combine("Localization.AddOneLanguage")}"))
                AddLanguage(_newLanguage);
            GUI.contentColor = addColor;

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(SpaceGroup);

            if (!GUILayout.Button(LC.Combine("Localization.SyncConfig"), GUILayout.Width(AvailableWidth))) return;
            SyncTablesToLuban();
        }

        // 把清单中的语言登记为 Luban 表定义（L10n.TbText_{lang}）写入 __tables__.xlsx，结果弹窗汇总。
        //
        // 同步语义是【对账】而非【追加】：
        //   · 清单里有、xlsx 里没有 → 登记；
        //   · 清单里有、xlsx 里已有 → 跳过（幂等）；
        //   · 清单里没有、xlsx 里有 → 删除（语言被移除后同步清理，避免留下指向已删 CSV 的僵尸表）。
        //
        // 删除范围严格限定在 L10n.TbText_ 前缀的行：其它模块的表（如 Example.TbItem）不受影响。
        private void SyncTablesToLuban()
        {
            if (!XlsxRowAppender.Exists())
            {
                D.Error(LC.Combine("Localization.SyncTablesMissing"));
                return;
            }

            // 前置：确保 L10n.Text bean 已登记（__beans__.xlsx；幂等，已存在自动跳过）——缺失时 Luban 导表会失败
            if (!XlsxRowAppender.AppendBean(L10NBeanName, 0, ("key", "string"), ("value", "string")))
            {
                D.Error(LC.Combine("Localization.BeanRegisterFailed"));
                return;
            }

            var languages = _file.GetLanguagesOrDefault();

            // 第二步：逐语言登记（该加的加）
            var lines = new List<string>();
            var added = 0;
            var existed = 0;
            var skipped = 0;
            var failed = 0;

            foreach (var language in languages)
            {
                var fullName = L10NTablePrefix + language;

                // value 表（CSV）不存在时 Luban 导表会直接报错，这里提前拦截
                var csvPath = LocalizationData.GetValuesPath(language);
                if (!File.Exists(csvPath))
                {
                    lines.Add(
                        $"{fullName}: {LC.Format("Localization.SkippedValueTableNotExported", Path.GetFileName(csvPath))}");
                    skipped++;
                    continue;
                }

                // 先查重：已存在 = 幂等跳过，与写入失败明确区分
                if (XlsxRowAppender.ContainsColumn(XlsxRowAppender.ColFullName, fullName))
                {
                    lines.Add($"{fullName}: {LC.Combine("Localization.AlreadyExistsSkipped")}");
                    existed++;
                    continue;
                }

                // input 相对 luban.conf 的 dataDir 解析，必须带上多语言外壳目录，
                // 否则 Luban 会去 Datas 根下找 CSV 而报文件缺失
                var cells = new Dictionary<int, object>
                {
                    [XlsxRowAppender.ColFullName] = fullName,
                    [XlsxRowAppender.ColBeanType] = L10NBeanName,
                    [XlsxRowAppender.ColReadSchema] = 0,
                    [XlsxRowAppender.ColInput] = LocalizationData.GetLubanInput(language),
                    [XlsxRowAppender.ColIndex] = "key",
                    [XlsxRowAppender.ColMode] = "map",
                    [XlsxRowAppender.ColGroup] = "c",
                    [XlsxRowAppender.ColComment] = LC.Format("Localization.L10nTextTableName", language),
                };

                if (XlsxRowAppender.AppendLastRow(cells, XlsxRowAppender.ColFullName))
                {
                    lines.Add($"{fullName}: {LC.Combine("Localization.Registered")}");
                    added++;
                }
                else
                {
                    lines.Add(
                        $"{fullName}: {LC.Combine("Localization.WriteFailedSeeConsole")}");
                    failed++;
                }
            }

            // 第三步：清理孤儿表（清单里已无该语言，但 xlsx 里还留着表定义）
            var removed = 0;
            var removeFailed = 0;
            var staleTables = FindStaleL10nTables(languages);

            if (staleTables.Count > 0)
            {
                // 删除是不可逆操作，需二次确认（列清将要删的表，让用户明确知情）
                var detail = new System.Text.StringBuilder();
                foreach (var table in staleTables) detail.AppendLine($"  - {table}");

                if (EditorUtility.DisplayDialog(
                        LC.Combine("Localization.SyncConfig"),
                        LC.Format("Localization.ConfirmDeleteStaleTables", detail),
                        LC.Combine("Confirm"),
                        LC.Combine("Cancel")))
                {
                    foreach (var table in staleTables)
                    {
                        if (XlsxRowAppender.RemoveRowsByColumnValue(XlsxRowAppender.ColFullName, table) > 0)
                        {
                            lines.Add(
                                $"{table}: {LC.Combine("Localization.RemovedLanguageNotInManifest")}");
                            removed++;
                        }
                        else
                        {
                            lines.Add(
                                $"{table}: {LC.Combine("Localization.RemovalFailedSeeConsole")}");
                            removeFailed++;
                        }
                    }
                }
                else
                {
                    lines.Add(LC.Combine("Localization.StaleTablesKept"));
                }
            }

            // 汇总行：五类状态逐项计数
            var parts = new List<string>();
            if (added > 0) parts.Add(LC.Format("Localization.SyncCountRegistered", added));
            if (existed > 0) parts.Add(LC.Format("Localization.SyncCountExisted", existed));
            if (removed > 0) parts.Add(LC.Format("Localization.SyncCountRemoved", removed));
            if (skipped > 0) parts.Add(LC.Format("Localization.SyncCountNotExported", skipped));
            if (failed > 0) parts.Add(LC.Format("Localization.SyncCountFailed", failed));
            if (removeFailed > 0) parts.Add(LC.Format("Localization.SyncCountRemovalFailed", removeFailed));
            var summary = parts.Count == 0
                ? LC.Combine("Localization.NoLanguageInManifest")
                : string.Join(LC.Combine("Localization.ListSeparator"), parts) + LC.Combine("Localization.RegenerateHint");

            // 已存在的表定义不会被改写：外壳之前登记的旧 input 仍需人工删除后重新同步
            if (existed > 0)
                summary += LC.Combine("Localization.SyncKeepInputHint");

            // 弹窗策略：有实质结果（新增 / 删除 / 失败）才弹窗
            if (added > 0 || removed > 0 || failed > 0 || removeFailed > 0)
            {
                bool partial = failed > 0 || removeFailed > 0;
                EditorUtility.DisplayDialog(LC.Combine("Tips"),
                    $"{(partial ? LC.Combine("Localization.SyncPartiallyDone") : LC.Combine("Localization.SyncDone"))}\n\n{summary}\n\n{string.Join("\n", lines)}",
                    LC.Combine("Confirm"));
            }
            else
            {
                D.Log($"[ Localization ] {LC.Combine("Localization.SyncLogPrefix")}{summary}\n{string.Join("\n", lines)}");
            }
        }

        // 找出 xlsx 中已登记、但语言清单里已不存在的多语言表（孤儿表）
        //
        // 只匹配 L10n.TbText_ 前缀：其它模块的表（如 Example.TbItem）不在本面板管辖范围内，
        // 绝不会因语言删除而被误删。
        private List<string> FindStaleL10nTables(List<string> languages)
        {
            var stale = new List<string>();

            var existing = XlsxRowAppender.GetColumnValues(XlsxRowAppender.ColFullName);
            foreach (var table in existing)
            {
                if (string.IsNullOrEmpty(table)) continue;
                if (!table.StartsWith(L10NTablePrefix, StringComparison.Ordinal)) continue;

                var language = table[L10NTablePrefix.Length..];
                if (string.IsNullOrEmpty(language)) continue;
                if (languages.Contains(language)) continue;

                stale.Add(table);
            }

            return stale;
        }

        // 导出操作区
        private void DrawExportSection()
        {
            EditorGUILayout.LabelField(LC.Combine("Localization.ExportData"), EditorStyles.boldLabel);

            EditorGUILayout.LabelField($"{LC.Combine("Path")}: {LocalizationData.ValuesPath}",
                EditorStyles.miniLabel);
            EditorGUILayout.Space(SpaceRow);

            EditorGUILayout.BeginHorizontal();

            float third = Mathf.Floor(AvailableWidth / 3f);

            if (GUILayout.Button($"{LC.Combine("Localization.ExportAllData")}",
                    GUILayout.Width(third), GUILayout.Height(ExportBtnHeight)))
                ExportAllValues();

            if (GUILayout.Button($"{LC.Combine("Localization.OpenPath")}",
                    GUILayout.Width(third), GUILayout.Height(ExportBtnHeight)))
                OpenValuesFolder();

            if (GUILayout.Button($"{LC.Combine("Localization.RefreshAllContent")}",
                    GUILayout.Width(AvailableWidth - third * 2f), GUILayout.Height(ExportBtnHeight)))
                RefreshWithConfirm();

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(10f);
            DrawPendingExportNotice();
            DrawExportPreview();
        }

        // 待确认的导出：列出将被剔除的 key，两个按钮都只能显式点击，不给破坏性操作绑默认按键
        private void DrawPendingExportNotice()
        {
            if (_pendingExport == null) return;

            EditorGUILayout.Space(SpaceRow);
            EditorGUILayout.HelpBox(
                LC.Format("Localization.ExportRemovedKeysConfirm", BuildRemovedKeysText(_pendingExport)),
                MessageType.Warning);

            EditorGUILayout.BeginHorizontal();
            float half = Mathf.Floor(AvailableWidth * 0.5f);

            if (GUILayout.Button(LC.Combine("Cancel"), GUILayout.Width(half), GUILayout.Height(MainBtnHeight)))
                _pendingExport = null;

            // 布局组必须配平：确认分支里不能提前 return（会漏掉 EndHorizontal），
            // 重活（重新规划要写清单 + 刷新资源）也留到 EndHorizontal 之后再做
            List<LocalizationExportReport> confirmed = null;

            var prevColor = GUI.contentColor;
            GUI.contentColor = GUIUtils.LightRed;
            if (GUILayout.Button(LC.Combine("Localization.ExportConfirmWrite"),
                    GUILayout.Width(AvailableWidth - half), GUILayout.Height(MainBtnHeight)))
            {
                confirmed = _pendingExport;
                _pendingExport = null;
            }
            GUI.contentColor = prevColor;

            EditorGUILayout.EndHorizontal();

            if (confirmed == null) return;

            // 确认期间清单被改过（面板里又编辑了 key，或磁盘被外部改写）：计划已过期，重新规划并重新确认
            if (_dirty || DiskChanged())
                ExportAllValues();
            else
                CommitExport(confirmed);
        }

        // 明细最多列这么多条：右侧面板没有滚动区，剔除项多了会把两个按钮挤出窗口
        private const int MaxRemovedKeysShown = 20;

        // 计划里将被剔除的 key 明细（按语言分行，超出上限只给总数）
        private static string BuildRemovedKeysText(List<LocalizationExportReport> plans)
        {
            var sb = new System.Text.StringBuilder();
            int shown = 0;
            int total = 0;

            foreach (var plan in plans)
            {
                total += plan.removedKeys.Count;

                foreach (var removed in plan.removedKeys)
                {
                    if (shown >= MaxRemovedKeysShown) break;
                    sb.AppendLine($"[{plan.language}] {removed}");
                    shown++;
                }
            }

            if (total > shown)
                sb.AppendLine(LC.Format("Localization.ExportRemovedKeysMore", total - shown));

            return sb.ToString();
        }

        private static bool HasRemovedKeys(List<LocalizationExportReport> plans)
        {
            foreach (var plan in plans)
            {
                if (plan.removedKeys.Count > 0) return true;
            }

            return false;
        }

        // 提交导出：逐语言写盘，再汇总弹窗与 Console
        private static void CommitExport(List<LocalizationExportReport> plans)
        {
            foreach (var plan in plans) plan.Commit();

            bool allOk = true;
            var sb = new System.Text.StringBuilder();
            foreach (var report in plans)
            {
                if (!report.success) allOk = false;

                // 因磁盘被外部改动而中止：一个字节都没写，汇总里的「剔除 N」与明细都不该再列出来误导用户
                if (report.diskChanged)
                {
                    sb.AppendLine(LC.Format("Localization.ExportBlockedDiskChanged", report.language, report.path));
                    continue;
                }

                sb.AppendLine(report.Summary);

                foreach (var removed in report.removedKeys)
                    sb.AppendLine($"  - {LC.Combine("Delete")}: {removed}");
            }

            D.Log(LC.Format("Localization.ExportDataLog", sb.ToString()));

            EditorUtility.DisplayDialog(
                allOk ? LC.Combine("Success") : LC.Combine("Error"), sb.ToString(),
                LC.Combine("Confirm"));
        }

        // 导出前预览：各语言的翻译完成度（读盘统计，不写文件——让人在动手前就知道哪几份表还缺翻译）
        private void DrawExportPreview()
        {
            var languages = _file.GetLanguagesOrDefault();
            if (languages.Count == 0) return;

            foreach (var language in languages)
            {
                var table = LocalizationValueTable.Load(language, out _);
                int total = table.rows.Count;
                int translated = table.TranslatedCount;

                EditorGUILayout.BeginHorizontal();

                EditorGUILayout.LabelField(language, EditorStyles.miniLabel, GUILayout.Width(80f));

                // 进度条：清单 key 数作为分母，未导出的表也能看出缺口
                int expected = _file.keys.Count;
                float ratio = expected <= 0 ? 0f : Mathf.Clamp01((float)translated / expected);
                var rect = EditorGUILayout.GetControlRect(false, GUILayout.Height(14f));
                EditorGUI.ProgressBar(rect, ratio, $"{translated} / {expected}");

                EditorGUILayout.LabelField(
                    total == 0
                        ? $"{LC.Combine("Localization.NotExport")}"
                        : $"{LC.Combine("Total")} {total}",
                    EditorStyles.miniLabel, GUILayout.Width(100f));

                EditorGUILayout.EndHorizontal();
            }
        }

        // 新增语言
        private void AddLanguage(string language)
        {
            language = (language ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(language))
                return;

            // 语言代码会直接进文件名，含路径分隔符或非法字符会写到意外位置
            if (language.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0
                || language.Contains("/") || language.Contains("\\"))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    $"{LC.Combine("NameIllegalChars")}: {language}",
                    LC.Combine("Confirm"));
                return;
            }

            _file.meta ??= new LocalizationKeyMeta();
            _file.meta.languages ??= new List<string>();

            if (_file.meta.languages.Contains(language))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    $"{language} {LC.Combine("Exist")}", LC.Combine("Confirm"));
                return;
            }

            _file.meta.languages.Add(language);
            _newLanguage = string.Empty;
            _dirty = true;
        }

        // 导出全部语言的 value 表（先落盘清单再导出：否则面板里的未保存改动不会进 CSV）
        private void ExportAllValues()
        {
            // 没有未保存改动时，磁盘被外部改过就先重新读取：否则会用过期清单导出，把外部新增 key 的译文行清掉
            if (!_dirty && DiskChanged())
                LoadOrCreate();

            if (_file == null) return;

            if (_dirty && !Save(silent: true))
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    $"{LC.Combine("Localization.SaveFailed")}，{LC.Combine("Localization.ExportCancel")}",
                    LC.Combine("Confirm"));
                return;
            }

            var issues = Validate();
            if (issues.Count > 0)
            {
                bool goOn = EditorUtility.DisplayDialog(LC.Combine("Warning"),
                    LC.Format("Localization.InvalidElementsContinueExport", issues.Count),
                    LC.Combine("Confirm"), LC.Combine("Cancel"));

                if (!goOn) return;
            }

            var plans = LocalizationValueExporter.PlanAll(_file, _file.GetLanguagesOrDefault());
            if (plans.Count == 0)
            {
                // U14-15：原先静默 return，用户分不清「已经导完」与「什么都没导出」；与菜单版 ExportValuesFromMenu 同口径
                EditorUtility.DisplayDialog(LC.Combine("Warning"),
                    LC.Combine("Localization.LanguageSettingsEmpty"), LC.Combine("Confirm"));
                return;
            }

            // 会剔除清单里已删除的 key 时先停在面板里等确认，不直接写盘
            if (HasRemovedKeys(plans))
            {
                _pendingExport = plans;
                return;
            }

            CommitExport(plans);
        }

        // 在系统文件管理器中打开 value 表目录本身（显示目录内容）
        private void OpenValuesFolder()
        {
            var path = LocalizationData.ValuesPath;

            if (!Directory.Exists(path))
            {
                if (!EditorUtility.DisplayDialog(LC.Combine("Warning"),
                        LC.Format("Localization.CreateDirectoryConfirm", path, LC.Combine("NotFound")),
                        LC.Combine("Confirm"), LC.Combine("Cancel")))
                    return;

                Directory.CreateDirectory(path);
            }

            EditorCommands.OpenFolder(path);
        }

        // 静态校验（面板未打开时用）
        private static List<string> ValidateStatic(LocalizationKeyFile file)
        {
            var issues = new List<string>();
            var seen = new HashSet<string>();

            foreach (var entry in file.keys)
            {
                if (string.IsNullOrEmpty(entry.name)) issues.Add("空 name");
                else if (!seen.Add(entry.name)) issues.Add($"name 重复：{entry.name}");

                if (!entry.IsValidName()) issues.Add($"name 含非法字符：{entry.name}");
                if (string.IsNullOrEmpty(entry.des)) issues.Add($"des 为空：{entry.name}");
            }

            return issues;
        }

        // 进入面板（宿主每次点左侧菜单 / Open<T> 都会调用；面板实例由宿主长期持有，切走并不销毁）
        public override void OnEnable(string assetsPath)
        {
            // 走基类：记录 AssetsPath，并只在首次（_file == null）时读盘。
            // 这里不能无条件 LoadOrCreate，否则切换菜单会把未保存的改动整份丢掉
            base.OnEnable(assetsPath);

            HookReloadSave();

            // 没有未保存改动时，磁盘被外部改过就重新读取，保持与磁盘一致；
            // 有未保存改动时保留内存态，写盘前由 ResolveDiskConflict 兜底
            if (!_dirty && DiskChanged())
                LoadOrCreate();
        }

        // 窗口数据加载
        public override void LoadWindowData()
        {
            HookReloadSave();

            if (_file != null) return;
            LoadOrCreate();
        }

        // 脚本编译 / 域重载前的兜底落盘：域重载不保证调用 OnDestroy，宿主也没重写 SaveWindowData，
        // 没有这层兜底时「改到一半触发编译」会把未保存的 key 改动整份丢掉
        private void HookReloadSave()
        {
            // 宿主每次点菜单都会走 OnEnable，先摘再挂，避免重复订阅
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        }

        private void OnBeforeAssemblyReload()
        {
            // 编译前不能再弹窗：有冲突就保留磁盘上的外部版本，这里的未保存改动只能丢弃
            // 清单在工程根 EFTools/Localization（Assets 之外），编译前没必要也不宜触发资源刷新
            if (_dirty && !Save(silent: true, refresh: false))
                D.Error(LC.Format("Localization.ReloadWriteFailed", LocalizationData.JsonPath));
        }

        // 离开面板时自动落盘，避免未保存改动丢失
        public override void OnDestroy()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;

            // 关窗 / 退出编辑器时不能再弹窗：有冲突就保留磁盘上的外部版本，这里的未保存改动只能丢弃
            if (_dirty && !Save(silent: true))
                D.Error(LC.Format("Localization.PanelClosedWriteFailed", LocalizationData.JsonPath));
        }

        // 校验当前数据
        public List<string> Validate()
        {
            var issues = new List<string>();
            if (_file == null) return issues;

            // U14-16：与 ValidateStatic（约 :1711）的诊断口径统一——只标记「第二次及以后出现的同名项」，
            // 原来的 IsDuplicated 全表扫描会把首次出现的那个也标成重复（首项本身没错）。
            // Ordinal 与 :1709 保持一致
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in _file.keys)
            {
                if (string.IsNullOrEmpty(entry.name))
                    issues.Add($"{LC.Combine("NameIsEmpty")}");
                else if (!seen.Add(entry.name))
                    issues.Add($"{LC.Combine("Row")} {LC.Combine("Repetition")}: {entry.name}");

                if (!entry.IsValidName())
                    issues.Add(
                        $"{LC.Combine("Row")} {LC.Combine("NameIllegalChars")}: {entry.name}");

                if (string.IsNullOrEmpty(entry.des))
                    issues.Add($"des {LC.Combine("Localization.IsEmpty")}: {entry.name}");
            }

            return issues;
        }

        // 菜单路径读不到清单时的提示：必须区分「还没创建」与「存在但读不出来」，后者不能被当成未创建
        private static string DescribeManifestUnloadable(LocalizationKeyLoadState state)
        {
            return state == LocalizationKeyLoadState.Failed
                ? LC.Format("Localization.KeyManifestCorruptedMenu", LocalizationData.JsonPath)
                : LC.Format("Localization.KeyManifestNotFoundMenu", LocalizationData.JsonPath);
        }

        // 供菜单调用：校验整份清单并打印报告（面板未打开时也能跑，用于提交前检查）
        [MenuItem(MenuItemToolkit.Utility + "🔍 Validate Localization Keys", false,
            MenuItemToolkit.UtilityPriority + 30)]
        public static void ValidateFromMenu()
        {
            var state = LocalizationKeyFile.Load(LocalizationData.JsonPath, out var file);
            if (state != LocalizationKeyLoadState.Loaded)
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"), DescribeManifestUnloadable(state),
                    LC.Combine("Confirm"));
                return;
            }

            file.EnsureDefaults();
            var issues = ValidateStatic(file);

            if (issues.Count == 0)
            {
                EditorUtility.DisplayDialog(LC.Combine("Success"),
                    LC.Format("Localization.KeyCountTotal", file.keys.Count),
                    LC.Combine("Confirm"));
                return;
            }

            var text = string.Join("\n", issues);
            EditorUtility.DisplayDialog(LC.Combine("Error"), $"{issues.Count} items:\n\n{text}",
                LC.Combine("Confirm"));
        }

        // 供菜单调用：按 Key 清单导出全部语言的 value 表（与面板里的导出按钮同一条逻辑，便于 CI 用 -executeMethod 调起。
        // 面板有未保存改动时这里读的是磁盘内容，故面板导出前会先落盘）
        [MenuItem(MenuItemToolkit.Utility + "📤 Export Localization Value Tables", false,
            MenuItemToolkit.UtilityPriority + 31)]
        public static void ExportValuesFromMenu()
        {
            var state = LocalizationKeyFile.Load(LocalizationData.JsonPath, out var file);
            if (state != LocalizationKeyLoadState.Loaded)
            {
                EditorUtility.DisplayDialog(LC.Combine("Error"),
                    DescribeManifestUnloadable(state),
                    LC.Combine("Confirm"));
                return;
            }

            file.EnsureDefaults();
            var plans = LocalizationValueExporter.PlanAll(file, file.GetLanguagesOrDefault());

            if (plans.Count == 0)
            {
                EditorUtility.DisplayDialog(LC.Combine("Warning"),
                    $"{LC.Combine("Localization.LanguageSettingsEmpty")}",
                    LC.Combine("Confirm"));
                return;
            }

            // 菜单路径没有面板可摆确认按钮：会剔除已删除 key 的译文行时直接中止，让人在面板里确认后再导出
            if (HasRemovedKeys(plans))
            {
                EditorUtility.DisplayDialog(LC.Combine("Warning"),
                    LC.Format("Localization.ExportRemovedKeysMenuBlocked", BuildRemovedKeysText(plans)),
                    LC.Combine("Confirm"));
                return;
            }

            CommitExport(plans);
        }

        #endregion
    }
}