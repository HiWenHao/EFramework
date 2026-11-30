# EF.Localization

运行时多语言与编辑器词条管理：语言表按需加载、切换回落、Luban 词条表同步。

**依赖**：`cn.efefef.core`、`cn.efefef.datable`、`cn.efefef.preference` ｜ **程序集**：`EF.Localization` / `EF.Localization.Editor` ｜ **命名空间**：`EasyFramework.Localization`

## 特性

- `Get(key)` / `GetFormat(key, args)` 查询当前语言词条。
- 语言表经 `AssetsManager` 按需加载，内存中只保留当前语言一张表，适配 YooAsset 热更。
- 目标语言加载失败回落到兜底语言；`LanguageChangedEvent` 广播切换，玩家选择由偏好系统持久化。
- `L10nJsonTableParser` / `LubanBytesL10nTableParser` 两种解析器；`LocalizedText` 是 TMP 组件。

## 安装

```json
"cn.efefef.localization": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.localization"
```

## 使用

```csharp
using EasyFramework.Localization;

string title = I18NManager.Instance.Get("UI.Title");
string tip = I18NManager.Instance.GetFormat("UI.Tip", 3);

bool ok = await I18NManager.Instance.SwitchLanguage("zh");
```

## 常用 API

| API | 说明 |
|---|---|
| `Get(key)` / `GetFormat(key, params object[] args)` | 词条查询 |
| `SwitchLanguage(language)` | 切换并持久化，返回是否成功 |
| `LoadLanguageAsync(language)` | 仅加载，便于自行处理失败 |
| `IsLoaded` / `CurrentLanguage` / `LanguageCode` | 状态与语言码 |
| `L10nTableStore` / `IL10nTableParser` | 表存储与解析扩展点 |

## 注意

- 编辑器菜单：`EFTools/🎈 Utility/🔍 Validate Localization Keys` 校验键、`📤 Export Localization Value Tables` 导出值表；词条面板 `SyncConfig` 同步到 Luban。
- 新增语言或字段后必须重新导表并放进资源系统，否则运行时读不到。
- `LocalizedText` 依赖 TextMeshPro；`Get` 缺键返回兜底文本而非抛异常。
