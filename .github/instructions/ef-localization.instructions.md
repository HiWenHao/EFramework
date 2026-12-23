---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Localization 多语言时使用，覆盖 I18NManager 三态加载与回落、运行时切语言、缺键语义、L10nTableStore 解析器、LocalizedText 组件与编辑器词条管理。输入是 Packages/cn.efefef.localization 下的 C# 代码或本地化需求，输出符合加载与回落语义的代码与修复方案。不用于非 EF 的本地化方案或第三方 I18N 库任务。"
applyTo: "Packages/cn.efefef.localization/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-localization/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Localization 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确使用多语言、理解回落与缺键语义、排查切语言与导表问题，不踩 README 与源码不一致的坑。

权威文档：`Packages/cn.efefef.localization/README.md`。依赖 core + datable + preference + textmeshpro。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.localization`，Runtime + Editor + `Editor Resources/Description/Editorlanguages.json`
- 程序集 `EF.Localization`（`Runtime/EF.Localization.asmdef`）、`EF.Localization.Editor`（Editor asmdef）
- 命名空间：运行时 `EasyFramework.Localization`（`Runtime/I18NManager.cs`）、编辑器 `EasyFramework.Localization.Edit`
- 入口：`I18NManager.Instance`（`[Manager(Order = 99700)]`、`[Dependency(typeof(EventManager))]`、`[Dependency(typeof(AssetsManager))]`、`[Dependency(typeof(PreferenceManager))]`、`MonoSingleton`，`I18NManager.cs`）
- 定位：内存只保留当前语言一张表，经 `AssetsManager` 按需加载，适配 YooAsset 热更（`README.md`）

## 2. 心智模型

1. `I18NManager` 是运行时门面；`LocalizedText : TextMeshProUGUI` 是 UI 组件（自动按语言刷新）；编辑器侧 `LocalizationKeyPanel` 管词条。
2. 只在内存保留当前语言一张表（`_table`），`IsLoaded => _table != null`；切换语言会替换表并广播 `LanguageChangedEvent`。
3. 三态加载：`Init` 静默装载初始语言 → 失败且代数未被抢占时回落 `en` → `SwitchLanguage` 单次切换（**失败不回落**）。
4. 语言表路径 `TableAssetPathFormat = "l10n_tbtext_{0}"`（`L10nTableStore.TableFilePrefix + "{0}"`，`I18NManager.cs`），须与 AssetsManager 收集配置一致；Default 模式路径不含 `/` 时补 `L10n/`。
5. 解析器顺序 JSON 在前、Luban bytes 在后；`Register` 插队首（`L10nTableParsers.cs`，**类名是 `L10nTableParser`、文件名带 s**）。

## 3. 硬性规则（不可违反）

- **`SwitchLanguage` 失败不回落、不改状态**——README 说「失败回落 en」是错的（README 原文「失败则保持原语言」与源码一致）；回落只发生在 `Init` / `LoadLanguageAsync` / `Update` 重载的 `LoadWithFallbackAsync`。
- `LanguageChangedEvent` 由 `TryApplyAsync` 广播，不是 `SwitchLanguage` 自身；**同一语言已装载时 `SwitchLanguage` 返回 false 且不广播**。
- `Get("")` 返回 `string.Empty`；未装载或缺失返回 `"[Missing:{key}]"`（`MissingPrefix = "[Missing:"` 是 public const）。
- `GetFormat` 无参返回原文；`FormatException` 时 `OpenDebug` 告警「[ Localization ] 文案格式化失败（key：{key}，参数数：{args.Length}），已返回原文。」并返回原文。
- **`LocalizedText.Refresh` 的 FormatException 静默吞掉保持原文**，与 `I18NManager.GetFormat` 会告警**口径不同**。
- 初始化语言：偏好 `Localization_Language` 优先，否则系统语言中文简/繁 → `zh`、其余 → `en`；持久化时立即 `PreferenceManager.Instance.Flush()`。
- `Update` 每帧比对 `AssetsManager.Instance.CurrentSystemType`，变化则重载当前语言或走初始装载；`OpenDebug` 下有 `D.Log` 并非全静默；并发 Switch 的窄窗口按「最后发起者胜出」接受。
- **`L10nTableStore.TryGet` 是静态且返回 null**，与 `I18NManager.Get` 实例且返回 `[Missing:key]` 不同；坏文件缓存空表。
- 解析器无接受时 `D.Error($"[ Localization ] 无法识别的语言表格式：{sourceName}")` 返回空字典；重复 key **后写胜**并汇总 `Debug.LogWarning($"[L10n] {sourceName} 存在 {duplicateCount} 个重复 key（后写覆盖先写），请检查配置表。")`。
- Luban 解析器 `MaxRecords=1_000_000`、`size > buf.Remaining/2` 与 `buf.Remaining != 0` 均 return false。
- `LocalizedText.Refresh`：`!HasKey` 或 `!Application.isPlaying` 静默 return；未装载时按 key 去重告警，`MaxUnreadyWarnedKeys = 20` 达上限清空重来。
- 订阅看护（`LocalizedText.cs`，不是 I18NManager）每秒检查 `IsSubscriptionAlive()`（`_languageChangedToken != null`、`EFC.LifetimeToken.Equals(_subscribedLifetime)`、`EventManager` 实例相同），失效重订；框架未运行时延后告警一次性并自动重订。

## 4. 标准流程

```csharp
using EasyFramework.Localization;
using Cysharp.Threading.Tasks;

var i18n = I18NManager.Instance;

// 取文案
string text = i18n.Get("ui.confirm");
string formatted = i18n.GetFormat("ui.greeting", playerName);

// 切语言（失败返回 false，不回落）
bool ok = await i18n.SwitchLanguage("zh");

// 带回落的语言表加载（失败回落 en）
bool loaded = await i18n.LoadLanguageAsync("fr");

// 导表后同步缓存
L10nTableStore.Invalidate();
```

## 5. 易错细节（命名与菜单）

- `LanguageCode` static：`En = "en"`、`Zh = "zh"`；`FallbackLanguage = LanguageCode.En`。
- `TableAssetPathFormat` 是 **static 字段非常量**；`UnsetSystemType = (AssetsSystemType)(-1)`；`L10nTableStore.ResourcesFolder` 是 **internal const**（`L10nTableStore.cs`）。
- `I18NManager.Init()` / `Quit()` 是 **public**，与 core 其他 Manager 的显式接口实现不同。
- `LocalizedText`：`[AddComponentMenu("UI/TextMeshPro - Localization")]`、`[DisallowMultipleComponent]`，`NoKey = ""`；`Key` setter 遇 null → `NoKey` 并立即 `Refresh()`。
- **组件 AddComponentMenu 与创建菜单不同**：组件是 `UI/TextMeshPro - Localization`（`LocalizedText.cs`），创建菜单是 `GameObject/UI/EF/TextMeshPro - LocalizedText`（`Editor/Create/CreateUITemplatePrefab.cs`）。
- `SyncConfig` 是**面板按钮非菜单**（`Editor/Windows/LocalizationKeyPanel.cs`），语义是对账：清单有 xlsx 无→登记；都有→跳过；清单无 xlsx 有→删除 `L10n.TbText_` 前缀行。
- 菜单：`EFTools/🎈 Utility/🔍 Validate Localization Keys`（`LocalizationKeyPanel.cs`）、`EFTools/🎈 Utility/📤 Export Localization Value Tables`。

## 6. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 以为 SwitchLanguage 失败会回落 en | 失败直接 return false，不改状态；回落只在 Init/LoadLanguageAsync/Update |
| 切同一语言期待事件广播 | 已装载时返回 false 且不广播 |
| 用 `L10nTableStore.TryGet` 期待占位符 | 它静态且返回 null；占位符由 I18NManager.Get 生成 |
| 期待 GetFormat 与 LocalizedText 都告警 | 前者告警，后者静默吞 |
| 空 key 期待 `[Missing:]` | Get("") 返回空串 |
| 编辑器文案硬编码 LC.Tr(zh, en) | 进 `Editor Resources/Description/Editorlanguages.json`，用 LC.Combine/Format |
| 改了表不 Invalidate | 导表后调 L10nTableStore.Invalidate() |
| 重复 key 期待报错 | 后写胜 + 汇总 warning |
| 以为编辑器创建菜单等于组件菜单 | 两者路径不同 |

## 7. 自检清单

- [ ] 切语言失败分支有处理（不依赖回落）
- [ ] 缺键占位符语义已理解
- [ ] 格式化参数数量正确
- [ ] 新文案进 json 键（BOM + CRLF + 末尾无换行 + 无重名）
- [ ] 导表后 Invalidate
- [ ] 新增语言/字段已重导表并进资源系统
- [ ] 表路径与 AssetsManager 收集配置一致
- [ ] 编辑器文案未硬编码 LC.Tr

## 8. 参考

- 门面：`Runtime/I18NManager.cs`；组件：`Runtime/LocalizedText.cs`
- 表存储：`Runtime/L10nTableStore.cs`；解析器：`Runtime/L10nTableParsers.cs`
- 编辑器词条：`Editor/Windows/LocalizationKeyPanel.cs`；创建：`Editor/Create/CreateUITemplatePrefab.cs`
- 语言文件：`Editor Resources/Description/Editorlanguages.json`
