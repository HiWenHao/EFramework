/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-10-17 14:02:47
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:49:00
 * ScriptVersion: 0.2
 * ===============================================
 */

using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// 项目设置面板
    /// <para>Project settings panel.</para>
    /// </summary>
    [EFConfigPanel(Priority = 0)]
    internal class EFProjectConfigPanel : EFSerializedConfigPanelBase<ProjectConfig>
    {
        #region 品牌横幅常量 / Brand banner constants

        private const string BrandTitle = "Easy Framework";
        private const string BrandPoweredBy = "—— Powered by EFORIGIN ——";
        private const string BrandLogoPath = "Logo/EFOriginLogo.png"; // 包内 Logo（相对 Editor Resources）
        private const float HeroCardHeight = 110f;          // Hero 卡片高度（放大后给 Logo 留呼吸空间）
        private const int CardTextureSize = 64;             // 卡片圆角纹理尺寸
        private const int CardCornerRadius = 12;            // 卡片圆角半径
        private const float MarkBlockSize = 100f;            // Logo 显示边长（卡片加高后略微回落，避免贴边）
        private const float MarkToTitleGap = 15f;           // Logo 与标题间距
        private const int TitleFontSize = 28;
        private const int PoweredByFontSize = 11;
        private const float TitleLineGap = 2f;          // 标题与 powered by 行间距
        private const float MascotButtonWidth = 26f;    // 吉祥物切换按钮宽度
        private const float MascotButtonHeight = 22f;   // 吉祥物切换按钮高度
        private const float MascotButtonMargin = 6f;    // 吉祥物切换按钮边距

        // 以下色值取样自 EF_Icon.png 的实际像素：深灰底 + 青/红双色（跑马灯沿用）
        private static readonly Color HeroCardBg = new Color(0.1843f, 0.1412f, 0.1647f, 1f);
        private static readonly Color BrandCyanBright = new Color(0.345f, 0.933f, 0.933f, 1f);
        private static readonly Color BrandRed = new Color(0.82f, 0.529f, 0.529f, 1f);
        private static readonly Color TitleTextColor = Color.white;//new Color(0.9726f, 0.7569f, 0.2902f, 1f);
        private static readonly Color PoweredByTextColor = new Color(0.7098f, 0.4549f, 0.1177f, 1f);

        private static readonly GUIContent TitleContent = new GUIContent(BrandTitle);
        private static readonly GUIContent PoweredByContent = new GUIContent(BrandPoweredBy);

        #endregion

        #region 跑马灯动画常量 / Marquee animation constants

        private const float MarqueeSpeed = 16f;          // 光团每秒前进的格数
        private const float MarqueeDotSpacing = 12f;     // 光点间距（像素）
        private const float MarqueeDotSize = 4f;         // 光点方块边长
        private const int MarqueeHeadCount = 3;          // 同时流动的光团数量
        private const int MarqueeTrail = 6;              // 每个光团的拖尾格数
        private const int MarqueeMaxDots = 96;           // 光点数量上限（宽窗口下不再线性增长）
        private const float MarqueeInset = 4f;           // 光点距卡片内边缘的距离
        private const float MarqueeMinAlpha = 0.06f;     // 光点最暗透明度
        private const float MarqueeMaxAlpha = 1f;        // 光点最亮透明度

        #endregion

        #region 字段 / Fields

        private static Texture2D _cardTexture;               // 卡片圆角底纹（程序化生成）
        private static Texture2D _logoTexture;               // Logo 贴图（包内 Editor Resources）
        private static GUIStyle _cardStyle;                  // 卡片九宫格样式
        private static GUIStyle _heroTitleStyle;             // Hero 标题样式
        private static GUIStyle _poweredByStyle;             // 底部署名小字样式

        private readonly EFCatMascot _cat = new EFCatMascot(); // 通用猫咪吉祥物

        bool _systemInfoSwitch;
        string _editorUser;
        private string _systemInfoText; // 缓存的系统信息文本（持续重绘下避免每帧重建）

        private int _systemInfoTextVersion; // 构建缓存时的语言状态版本（语言变更需重建）

        private string[] _languageDisplayNames; // 缓存的语言下拉显示名（持续重绘下避免每帧分配）

        private int _languageDisplayNamesVersion; // 构建缓存时的语言状态版本

        // 署名是逐用户设置（EFTools/Local/EditorUser.txt），不是 ProjectConfig 的字段
        string _authorInput;

        private SerializedProperty _scriptVersion;
        private SerializedProperty _resourcesArea;
        private SerializedProperty _appConstConfig;
        private SerializedProperty _scriptNamespace;
        private string _namespaceRejected; // 最近一次被拦下的非法命名空间输入

        #endregion

        public override string Name => LC.Combine("Core.ProjectSettings");

        public override bool NeedsContinuousRepaint => true;

        public override void OnEnable(string assetsPath)
        {
            LC.ReloadLanguages();
            base.OnEnable(assetsPath);
        }

        public override void OnDestroy()
        {
            FlushConfig();
            _cat.Dispose();
            ReleaseBannerAssets();
            base.OnDestroy();
        }

        public override void LoadWindowData()
        {
            // ConfigManager.Get 在重入或创建失败时返回 null，new SerializedObject(null) 会让整个设置窗口进错误覆盖层
            var projectConfig = ConfigManager.Project;
            if (projectConfig != null)
            {
                BindConfig(projectConfig);
                _appConstConfig = FindConfigProperty("_appConst");
                _scriptVersion = FindConfigProperty("_scriptVersion");
                _resourcesArea = FindConfigProperty("_resourcesArea");
                _scriptNamespace = FindConfigProperty("_scriptNamespace");
            }
            else
            {
                // 重新加载时配置可能已缺失：留着旧 SerializedObject 会让面板继续编辑上一份资产
                UnbindConfig();
                _appConstConfig = _scriptVersion = _resourcesArea = _scriptNamespace = null;
                D.Error(LC.Format("Core.ConfigAssetMissingLog", nameof(ProjectConfig)));
            }

            _authorInput = LocalUserSettings.Author;

            // Unity 未公开 API 逐级判空：版本升级后类型/方法/属性任一改名即静默降级，
            // 不让整个项目设置面板因反射 NRE 进入错误覆盖层
            _editorUser = null;
            try
            {
                var type = typeof(UnityEditor.Connect.UnityOAuth).Assembly.GetType("UnityEditor.Connect.UnityConnect");
                var methodInfo = type?.GetMethod("GetUserInfo");
                var instance = type?.GetProperty("instance");
                var instanceValue = instance?.GetValue(null);
                if (methodInfo != null && instanceValue != null)
                {
                    var userInfo = methodInfo.Invoke(instanceValue, null);
                    var propertyInfo = userInfo?.GetType().GetProperty("displayName");
                    _editorUser = propertyInfo?.GetValue(userInfo) as string;
                }
            }
            catch (Exception)
            {
                _editorUser = null; // 反射失败走下面的降级
            }

            if (string.IsNullOrEmpty(_editorUser))
                _editorUser = Environment.UserName;

            // AppConst 是可选配置（ProjectConfig._appConst 无初始值，全仓无赋值点），
            // 直接解引用会在首次打开设置面板时 NRE。回退到默认前缀（与 LocalUserSettings 一致）。
            string appPrefix = ConfigManager.Project?.AppConst?.AppPrefix ?? AppConstConfig.DefaultAppPrefix;
            EditorPrefs.SetString($"{appPrefix}EditorUser", _editorUser);

            _systemInfoSwitch = true;
        }

        protected override void OnPanelGUI()
        {
            DrawBrandBanner();
            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight * 0.5f);
            DrawLanguageSelector();

            // 全部内容（脚本作者以下 + 硬件信息）统一放进同一个滚动视窗
            ScrollPosition = EditorGUILayout.BeginScrollView(ScrollPosition, GUIUtils.ScrollViewBackground());

            // 逐用户信息必须放在「配置改动检查」之外：改名字只该写本机偏好，
            // 不能把 ProjectConfig 变脏——否则 A、B 两台机器各自改名，都会让同一个资产进提交
            EditorGUILayout.LabelField(LC.Combine("Core.EditorUser"), _editorUser);

            // DelayedTextField：只在回车/失焦时提交，避免每敲一个字符写一次偏好
            _authorInput = EditorGUILayout.DelayedTextField(LC.Combine("Core.ScriptAuthor"), _authorInput);
            if (!string.Equals(_authorInput, LocalUserSettings.Author, System.StringComparison.Ordinal))
                LocalUserSettings.SaveAuthor(_authorInput);

            bool configChanged = false;
            if (_scriptVersion == null || _scriptNamespace == null || _appConstConfig == null ||
                _resourcesArea == null)
            {
                // 配置字段被改名后 FindConfigProperty 返回 null，直接解引用会让整个设置面板进错误覆盖层；
                // 资产缺失时属性同样全为 null（已 UnbindConfig），两种原因要分开提示，否则排查方向会被带偏
                EditorGUILayout.HelpBox(
                    LC.Combine(SerializedConfig == null ? "Core.ConfigAssetMissing" : "Core.ConfigFieldMissing"),
                    MessageType.Warning);
            }
            else
            {
                bool namespaceChanged = false;
                using (var changeCheckScope = new EditorGUI.ChangeCheckScope())
                {
                    _scriptVersion.stringValue = EditorGUILayout.TextField(LC.Combine("Core.ScriptVersion"),
                        _scriptVersion.stringValue);

                    // 非法命名空间（尾点、空段、数字开头等）会让后续所有模板脚本编译失败，必须拦在写进资产之前
                    string namespaceInput = EditorGUILayout.DelayedTextField(LC.Combine("ScriptNamespace"),
                        _scriptNamespace.stringValue);
                    if (!string.Equals(namespaceInput, _scriptNamespace.stringValue, StringComparison.Ordinal))
                    {
                        if (CodeGenGuard.IsValidNamespace(namespaceInput))
                        {
                            _scriptNamespace.stringValue = namespaceInput;
                            _namespaceRejected = null;
                            namespaceChanged = true;
                        }
                        else
                        {
                            _namespaceRejected = namespaceInput;
                        }
                    }

                    if (_namespaceRejected != null)
                        EditorGUILayout.HelpBox(LC.Format("Core.NamespaceInvalid", _namespaceRejected),
                            MessageType.Error);

                    EditorGUILayout.PropertyField(_appConstConfig);

                    EditorGUILayout.Space(6);
                    EditorGUILayout.PropertyField(_resourcesArea);
                    EditorGUILayout.Space(20);

                    configChanged = changeCheckScope.changed || namespaceChanged;
                }
            }

            // 硬件信息并入同一滚动视窗：折叠时标题仍留在视窗内，不再掉到最下方
            SystemInfos();

            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
            ApplyConfigIfChanged(configChanged, withoutUndo: true);
        }

        /// <summary>
        /// 绘制编辑器语言选择行：下拉 + 新增语言 + 刷新，附当前语言摘要（复合语句）
        /// <para>Draw the editor language row: dropdown + add + refresh, with a composite-sentence summary.</para>
        /// </summary>
        private void DrawLanguageSelector()
        {
            var options = LC.GetLanguageOptions();
            // 下拉显示名数组按语言状态版本缓存，避免持续重绘下每帧分配
            if (_languageDisplayNames == null || _languageDisplayNamesVersion != LC.LanguageVersion)
            {
                _languageDisplayNames = new string[options.Count];
                for (int i = 0; i < options.Count; i++)
                    _languageDisplayNames[i] = options[i].DisplayName;
                _languageDisplayNamesVersion = LC.LanguageVersion;
            }

            EditorGUILayout.BeginHorizontal();
            if (options.Count == 0)
            {
                // 空数组下 Popup 会返回 -1，随后 options[selectedIndex] 越界
                EditorGUILayout.HelpBox(LC.Combine("Core.NoLanguageOption"), MessageType.Warning);
            }
            else
            {
                int previousIndex = LC.GetSelectedIndex();
                int selectedIndex = EditorGUILayout.Popup(
                    LC.Combine("Core.DisplayLanguage"), previousIndex, _languageDisplayNames);
                if (selectedIndex != previousIndex && selectedIndex >= 0 && selectedIndex < options.Count)
                    LC.EditorLanguageCode = options[selectedIndex].Code;
            }
            if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(22f)))
                EFEditorLanguageCreateWindow.OpenWindow();
            if (GUILayout.Button("↻", EditorStyles.miniButton, GUILayout.Width(22f)))
                LC.ReloadLanguages();
            EditorGUILayout.EndHorizontal();
        }

        // 纹理与样式均为懒加载
        private static void EnsureBannerAssets()
        {
            if (_cardTexture)
                return;

            _cardTexture = MakeRoundedTexture(CardTextureSize, CardCornerRadius, HeroCardBg);
            string logoPath = Utility.Path.GetEfAssetsPath() + "/" + BrandLogoPath;
            _logoTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(logoPath);
            if (!_logoTexture)
                D.Warning(LC.Format("Core.LogoNotFound", logoPath));

            _cardStyle = new GUIStyle
            {
                border = new RectOffset(CardCornerRadius, CardCornerRadius, CardCornerRadius, CardCornerRadius)
            };
            FillBackground(_cardStyle, _cardTexture);

            _heroTitleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = TitleFontSize,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            FillTextColor(_heroTitleStyle, TitleTextColor);

            _poweredByStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = PoweredByFontSize,
                alignment = TextAnchor.UpperCenter
            };
            FillTextColor(_poweredByStyle, PoweredByTextColor);
        }

        // 为样式所有状态填充同一背景，避免鼠标悬停时切到空白 hover 状态而变色
        private static void FillBackground(GUIStyle style, Texture2D texture)
        {
            style.normal.background = texture;
            style.hover.background = texture;
            style.active.background = texture;
            style.focused.background = texture;
            style.onNormal.background = texture;
            style.onHover.background = texture;
            style.onActive.background = texture;
            style.onFocused.background = texture;
        }

        // 为样式所有状态填充同一文字色，避免鼠标交互导致文字变色
        private static void FillTextColor(GUIStyle style, Color color)
        {
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
            style.focused.textColor = color;
            style.onNormal.textColor = color;
            style.onHover.textColor = color;
            style.onActive.textColor = color;
            style.onFocused.textColor = color;
        }

        // 窗口销毁时释放全部程序化生成的纹理与样式
        private static void ReleaseBannerAssets()
        {
            if (_cardTexture)
                Object.DestroyImmediate(_cardTexture);
            _cardTexture = null;
            _logoTexture = null;
            _cardStyle = null;
            _heroTitleStyle = null;
            _poweredByStyle = null;
        }

        // 面板是普通托管对象，OnDestroy 只由宿主窗口 EFConfigsPanel 转发，域重载不会触发；
        // _cardTexture 带 HideFlags.HideAndDontSave，托管静态引用被重置后原生纹理仍在，
        // 每重载一次就泄漏一张 64×64 纹理，必须在重载前主动释放
        [InitializeOnLoadMethod]
        private static void RegisterBannerRelease()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ReleaseBannerAssets;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseBannerAssets;
        }

        // 生成圆角矩形纹理；end 不为空时按横向做 start→end 渐变
        private static Texture2D MakeRoundedTexture(int size, int radius, Color start, Color? end = null)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;
            float inner = half - radius;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f - half;
                    float py = y + 0.5f - half;
                    float qx = Mathf.Abs(px) - inner;
                    float qy = Mathf.Abs(py) - inner;
                    float mx = Mathf.Max(qx, 0f);
                    float my = Mathf.Max(qy, 0f);
                    float dist = Mathf.Sqrt(mx * mx + my * my) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                    float coverage = Mathf.Clamp01(0.5f - dist);
                    Color color = end.HasValue ? Color.Lerp(start, end.Value, (float)x / (size - 1)) : start;
                    color.a *= coverage;
                    pixels[y * size + x] = color;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        // 绘制品牌横幅：圆角 Hero 卡片内居中放置 Logo + 标题，边框跑马灯 + 通用猫咪吉祥物
        private void DrawBrandBanner()
        {
            Rect card = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                GUILayout.Height(HeroCardHeight), GUILayout.ExpandWidth(true));
            EnsureBannerAssets();

            // Label 非交互、内部按 Repaint 绘制；配合全状态背景，既不 hover 变色也不触发 Draw 事件异常
            GUI.Label(card, GUIContent.none, _cardStyle);
            DrawMarquee(card);

            // CalcSize 含 style padding：用它当 Label 高度，避免降部字母（P/g）被裁掉
            Vector2 titleSize = _heroTitleStyle.CalcSize(TitleContent);
            Vector2 poweredBySize = _poweredByStyle.CalcSize(PoweredByContent);
            float textWidth = Mathf.Max(titleSize.x, poweredBySize.x);
            float contentWidth = MarkBlockSize + MarkToTitleGap + textWidth;
            float contentX = card.center.x - contentWidth * 0.5f;
            float contentY = card.center.y - MarkBlockSize * 0.5f;
            Rect markRect = new Rect(contentX, contentY, MarkBlockSize, MarkBlockSize);

            // 标题 + 底部署名两行，整体在卡片内垂直居中；署名相对标题水平居中
            float textBlockHeight = titleSize.y + TitleLineGap + poweredBySize.y;
            float textX = markRect.xMax + MarkToTitleGap;
            float textY = card.center.y - textBlockHeight * 0.5f;

            // 标题先画：猫咪路过时可覆盖 "Easy Framework"
            GUI.Label(new Rect(textX, textY, titleSize.x, titleSize.y), TitleContent, _heroTitleStyle);
            // 署名与标题同宽 + UpperCenter，落在标题正下方居中
            GUI.Label(new Rect(textX, textY + titleSize.y + TitleLineGap, titleSize.x, poweredBySize.y),
                PoweredByContent, _poweredByStyle);

            // 猫咪在标题之上绘制
            _cat.Draw(card, EditorApplication.timeSinceStartup);

            // Logo 最后画：压在猫咪之上，猫路过时不会遮盖品牌标识。
            // 只画一次：透明 PNG 放大做光晕会与本体叠出重影。
            if (_logoTexture)
                GUI.DrawTexture(markRect, _logoTexture, ScaleMode.ScaleToFit, true);
            else
            {
                // 图片缺失时保留文字降级，不让横幅变成空白
                GUI.Label(markRect, new GUIContent("EF"), EditorStyles.boldLabel);
            }

            DrawMascotSelector(card);
        }

        // 绘制吉祥物切换按钮：下拉选择内置/已有自定义素材，或新建自定义素材目录
        private void DrawMascotSelector(Rect card)
        {
            Rect buttonRect = new Rect(card.xMax - MascotButtonWidth - MascotButtonMargin,
                card.y + MascotButtonMargin, MascotButtonWidth, MascotButtonHeight);
            if (!GUI.Button(buttonRect, EditorGUIUtility.IconContent("d_FilterByLabel"), EditorStyles.miniButton))
                return;

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(LC.Combine("Core.MascotBuiltin")), string.IsNullOrEmpty(_cat.MascotName),
                () => _cat.MascotName = string.Empty);

            string[] existing = EFMascotConfig.GetExistingMascotNames();
            foreach (string name in existing)
            {
                string captured = name;
                menu.AddItem(new GUIContent(captured), _cat.MascotName == name, () => _cat.MascotName = captured);
            }

            if (existing.Length > 0)
                menu.AddSeparator(string.Empty);

            menu.AddItem(new GUIContent(LC.Combine("Core.MascotNewCustom")), false, EFMascotCreateWindow.OpenWindow);
            menu.ShowAsContext();
        }

        // 沿卡片矩形边框绘制循环跑马灯：光点按周长均匀分布，多个光团带拖尾循环推进
        private static void DrawMarquee(Rect card)
        {
            float width = card.width - MarqueeInset * 2f;
            float height = card.height - MarqueeInset * 2f;
            if (width <= 0f || height <= 0f)
                return;

            float perimeter = 2f * (width + height);
            int dotCount = Mathf.Clamp(Mathf.FloorToInt(perimeter / MarqueeDotSpacing), 1, MarqueeMaxDots);
            // 光团头部位置按「一个光团间距」取模：timeSinceStartup 持续累加，直接乘速度会让 headDot 无限增长，
            // 转成 float 后尾数精度衰减，窗口开久了光点会一顿一顿
            float cycle = dotCount / (float)MarqueeHeadCount;
            float headDot = (float)((EditorApplication.timeSinceStartup * MarqueeSpeed) % cycle);

            for (int i = 0; i < dotCount; i++)
            {
                // 该光点到最近光团头部的环形距离（格数）
                float phase = (i - headDot) / dotCount * MarqueeHeadCount;
                float delta = Mathf.Repeat(-phase, 1f) * (dotCount / (float)MarqueeHeadCount);

                float tail = 1f - Mathf.Clamp01(delta / MarqueeTrail);
                float intensity = tail * tail;
                Color color = Color.Lerp(BrandCyanBright, BrandRed, (float)i / dotCount);
                color.a = Mathf.Lerp(MarqueeMinAlpha, MarqueeMaxAlpha, intensity);

                Vector2 point = BorderPoint(card, i, dotCount, width, height);
                EditorGUI.DrawRect(new Rect(point.x, point.y, MarqueeDotSize, MarqueeDotSize), color);
            }
        }

        // 把第 index 个光点映射到矩形边框上的坐标（沿上→右→下→左顺时针分布）
        private static Vector2 BorderPoint(Rect card, int index, int dotCount, float width, float height)
        {
            float distance = (float)index / dotCount * (width + height) * 2f + MarqueeInset;
            float halfW = MarqueeDotSize * 0.5f;
            float top = card.y + MarqueeInset;
            float left = card.x + MarqueeInset;

            if (distance < width)
                return new Vector2(left + distance - halfW, top - halfW);
            distance -= width;
            if (distance < height)
                return new Vector2(card.xMax - MarqueeInset - halfW, top + distance - halfW);
            distance -= height;
            if (distance < width)
                return new Vector2(card.xMax - MarqueeInset - distance - halfW, card.yMax - MarqueeInset - halfW);
            distance -= width;
            return new Vector2(left - halfW, card.yMax - MarqueeInset - distance - halfW);
        }

        /// <summary>
        /// 系统信息
        /// </summary>
        private void SystemInfos()
        {
            _systemInfoSwitch = EditorGUILayout.BeginFoldoutHeaderGroup(_systemInfoSwitch,
                LC.Combine("Core.CurrentHardwareInfo"));
            if (_systemInfoSwitch)
            {
                // 面板处于持续重绘状态（吉祥物动画），此处文本按需重建而非每帧重建，避免每帧产生大字符串分配
                // 失效判据用 LC.LanguageVersion（int），直接读 EditorLanguageCode 会产生枚举转字符串的每帧分配
                if (_systemInfoText == null || _systemInfoTextVersion != LC.LanguageVersion)
                {
                    _systemInfoText = BuildSystemInfoText();
                    _systemInfoTextVersion = LC.LanguageVersion;
                }

                GUILayout.Box(_systemInfoText, "FrameBox", GUILayout.MinWidth(360f));
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.Space(EditorGUIUtility.singleLineHeight);
        }

        // 构建系统信息文本（仅在语言切换时重建）
        private static string BuildSystemInfoText()
        {
            return
                "--------------------------------------------------------------------------------\n" +
                $"{LC.Combine("Core.OperatingSystem")}: {SystemInfo.operatingSystem}\n" +
                $"{LC.Combine("Core.SystemMemorySize")}: {SystemInfo.systemMemorySize} MB\n" +
                $"{LC.Combine("Core.CpuName")}: {SystemInfo.processorType}\n" +
                $"{LC.Combine("Core.CpuCount")}: {SystemInfo.processorCount}\n" +
                "--------------------------------------------------------------------------------\n" +
                $"{LC.Combine("Core.GpuName")}: {SystemInfo.graphicsDeviceName}\n" +
                $"{LC.Combine("Core.GpuType")}: {SystemInfo.graphicsDeviceType}\n" +
                $"{LC.Combine("Core.GpuMemorySize")}: {SystemInfo.graphicsMemorySize} MB\n" +
                $"{LC.Combine("Core.GpuId")}: {SystemInfo.graphicsDeviceID}\n" +
                $"{LC.Combine("Core.GpuVendor")}: {SystemInfo.graphicsDeviceVendor}\n" +
                $"{LC.Combine("Core.GpuVendorId")}: {SystemInfo.graphicsDeviceVendorID}\n" +
                "--------------------------------------------------------------------------------\n" +
                $"{LC.Combine("Core.DeviceVersion")}: {SystemInfo.deviceModel}\n" +
                $"{LC.Combine("Core.DeviceName")}: {SystemInfo.deviceName}\n" +
                $"{LC.Combine("Core.DeviceType")}: {SystemInfo.deviceType}\n" +
                $"{LC.Combine("Core.DeviceId")}: {SystemInfo.deviceUniqueIdentifier}\n" +
                "--------------------------------------------------------------------------------\n" +
                $"{LC.Combine("Core.ScreenCurrent")} Dpi: {Screen.dpi}\n" +
                $"{LC.Combine("Core.ScreenResolution")}: {Screen.currentResolution}\n" +
                "--------------------------------------------------------------------------------";
        }
    }
}