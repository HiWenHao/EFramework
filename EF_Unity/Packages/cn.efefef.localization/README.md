# EF.Localization

运行时多语言（I18N）与编辑器词条管理：语言表按需加载、切换回落、Luban 词条表同步。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.localization` / EF.Localization |
| 版本 / Unity | 0.0.1 / 2022.3+ |
| 依赖 | `cn.efefef.core`、`cn.efefef.datable`、`cn.efefef.preference`（UniTask 经 core 提供） |
| 程序集 | `EF.Localization`（Runtime）、`EF.Localization.Editor`（Editor） |
| 门面 / 命名空间 | `EasyFramework.Localization.I18NManager`（`[Manager]`，`MonoSingleton<I18NManager>`） |

## 核心能力

- `Get(key)` / `GetFormat(key, args)` 查询当前语言词条；`SwitchLanguage(language)` 切换并加载，`LoadLanguageAsync` 可感知失败。
- 语言表经 `AssetsManager` 按需加载，内存中只保留当前语言一张表，适配 YooAsset 热更。
- 目标语言加载失败回落到兜底语言；`IsLoaded` / `CurrentLanguage` 查询状态，`LanguageChangedEvent` 广播切换。
- 玩家语言选择经 `cn.efefef.preference` 持久化。
- 两种解析器：`L10nJsonTableParser`（JSON）与 `LubanBytesL10nTableParser`（Luban bytes）。
- 组件：`LocalizedText : TextMeshProUGUI`，菜单 `GameObject/UI/EF/TextMeshPro - LocalizedText`。

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.Localization;

string title = I18NManager.Instance.Get("UI.Title");
string tip = I18NManager.Instance.GetFormat("UI.Tip", 3);

bool ok = await I18NManager.Instance.SwitchLanguage("zh");
if (!ok)
{
    // 目标表加载失败时已回落到兜底语言
}
```

## API 速查

| 成员 | 作用 |
|---|---|
| `Init()` / `Quit()` | 生命周期入口（由 `[Manager]` 分发） |
| `Get(string key)` | 当前语言词条；缺键返回兜底文本 |
| `GetFormat(string key, params object[] args)` | 带占位符词条 |
| `SwitchLanguage(string language)` | 切换并持久化，返回是否成功 |
| `LoadLanguageAsync(string language)` | 仅加载，便于自行处理失败 |
| `IsLoaded` / `CurrentLanguage` | 状态查询 |
| `LanguageCode` | 语言码常量 |
| `LanguageChangedEvent(string language)` | 切换事件（`struct`，可经 `EventManager` 发布） |
| `L10nTableStore` / `IL10nTableParser` / `L10nTableParser` | 表存储与解析扩展点 |

## 配置与扩展点

- 词条键清单：各包的 `Editor Resources/Description/Editorlanguages.json` 是编辑器多语言键的数据源；修改后需重新同步到 Luban 词条表。
- 编辑器菜单：`EFTools/🎈 Utility/🔍 Validate Localization Keys` 校验键，`EFTools/🎈 Utility/📤 Export Localization Value Tables` 导出值表。
- 词条面板的 `SyncConfig` 按钮触发 `SyncTablesToLuban()`，把键同步到 `__tables__.xlsx`（需先在 Data Table Config 完成初始化）。
- `OpenDebug` 控制装载 / 格式化诊断日志；兜底语言缺失等错误始终输出。

## 边界与注意

- 词条表是运行时资源，新增语言或字段后必须重新导表并放进资源系统，否则运行时读不到。
- `SwitchLanguage` 会写入偏好；仅想临时加载时使用 `LoadLanguageAsync`。
- `LocalizedText` 依赖 TextMeshPro；未安装 TMP 时该组件不可用。
- `Get` 缺键时返回兜底内容而非抛异常，调试时建议开启 `OpenDebug` 观察日志。

## 目录结构

```
cn.efefef.localization/
├── Runtime/I18NManager.cs        # 门面
├── Runtime/L10nTableParsers.cs / L10nTableStore.cs / ByteBuf.cs
├── Runtime/LocalizedText.cs      # TMP 组件
├── Editor/Windows/LocalizationKeyPanel.cs   # 词条面板与菜单
├── Editor/Data/                  # 键清单数据模型
└── Editor/Resources/Description/Editorlanguages.json
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.localization": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.localization"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.localization": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.localization&ref=cn.efefef.localization-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖
- `Runtime/I18NManager.cs:25,48,82,217,230,245,261,285,311`：语言码、事件与公开 API
- `Runtime/L10nTableParsers.cs:24,45,101,164`：解析器契约与实现
- `Editor/Windows/LocalizationKeyPanel.cs:1116,1128,1524,1554`：同步按钮与编辑器菜单
