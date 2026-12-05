# EF.Localization

运行时多语言与编辑器词条管理：语言表按需加载、切换回落、Luban 词条表同步。

---

## 核心概念

`I18NManager` 是运行时门面，语言表经 `AssetsManager` 按需加载，内存中只保留当前语言一张表，适配 YooAsset 热更。

- **查询** `Get` / `GetFormat` 按 key 取词条；缺键返回 `[Missing:key]` 占位符而非抛异常。
- **切换** `SwitchLanguage` 加载目标语言表、整体替换旧表、广播 `LanguageChangedEvent` 并经偏好系统持久化；失败保持原语言并回落兜底 `en`。
- **存储** `L10nTableStore`：按语言与 key 的无状态查询，主要服务编辑器预览；`Invalidate()` 在导表同步后清缓存。
- **解析** `L10nTableParser` 自动分发到匹配的解析器，内置 `L10nJsonTableParser` / `LubanBytesL10nTableParser`，可注册自定义解析器。
- **组件** `LocalizedText` 是 TextMeshPro 组件，按 key 刷新显示文本。

> 玩家语言选择由偏好系统持久化；新增语言或字段后必须重新导表并放进资源系统，否则运行时读不到。

## 特性

- **按需加载**：`LoadLanguageAsync` 仅加载并应用，`SwitchLanguage` 额外持久化；目标语言失败自动回落兜底 `en`。
- **格式化文案**：`GetFormat` 按序替换 `{0}` `{1}` 占位符；占位符与参数不匹配时返回原文并告警，不抛异常。
- **表格解析扩展**：`Register(IL10nTableParser)` 插到解析链队首，优先于内置格式。
- **编辑器工具**：`Validate()` 校验词条键、`ExportValuesFromMenu()` 导出值表、词条面板 `SyncConfig` 同步到 Luban。
- **Luban 字节兼容**：`ByteBuf.ReadInt` 与 Luban 官方 `ReadUint` 前缀编码完全一致。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core`、`cn.efefef.datable`、`cn.efefef.preference`）：

```json
"cn.efefef.localization": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.localization"
```

## 快速开始

```csharp
using EasyFramework.Localization;

string title = I18NManager.Instance.Get("UI.Title");
string tip = I18NManager.Instance.GetFormat("UI.Tip", 3);

bool ok = await I18NManager.Instance.SwitchLanguage("zh");
```

---

## API 参考

### 门面 `I18NManager`

```csharp
/// <summary>是否已装载语言表</summary>
bool IsLoaded { get; }

/// <summary>当前语言代码</summary>
string CurrentLanguage { get; }

/// <summary>初始化</summary>
void Init();

/// <summary>退出清理</summary>
void Quit();

/// <summary>按 key 取译文（未命中返回 [Missing:key] 便于定位；未装载时同样返回占位符）</summary>
/// <param name="key">本地化 key</param>
/// <returns>译文；未命中时返回 [Missing:key]</returns>
string Get(string key);

/// <summary>按 key 取译文并格式化占位符；占位符与参数不匹配时返回原文并告警，不抛异常</summary>
/// <param name="key">本地化 key</param>
/// <param name="args">占位符参数，按序对应 {0} {1} 等</param>
/// <returns>格式化后的译文；格式化失败时返回未格式化原文</returns>
string GetFormat(string key, params object[] args);

/// <summary>切换语言：按需加载目标语言的表，成功则替换旧表、广播事件并持久化；失败保持原语言</summary>
/// <param name="language">目标语言代码（须存在对应语言表资源）</param>
/// <returns>切换是否成功</returns>
UniTask<bool> SwitchLanguage(string language);

/// <summary>装载指定语言的表并应用；目标语言失败时自动回落兜底 en</summary>
/// <param name="language">语言代码</param>
/// <returns>是否成功装载并应用了某个语言的表</returns>
UniTask<bool> LoadLanguageAsync(string language);
```

### 表存储 `L10nTableStore`

```csharp
/// <summary>按语言与 key 取译文（无状态查询，主要服务于编辑器预览）</summary>
/// <param name="key">本地化 key</param>
/// <param name="language">语言代码（如 en / zh）</param>
/// <returns>译文；key 或语言不存在时返回 null</returns>
string TryGet(string key, string language);

/// <summary>失效全部缓存，强制下次访问重新发现语言并重新读表（导表同步后调用）</summary>
void Invalidate();
```

### 解析器 `L10nTableParser`

```csharp
/// <summary>注册自定义格式解析器（插到队首，优先于内置格式尝试）</summary>
/// <param name="parser">自定义解析器</param>
void Register(IL10nTableParser parser);

/// <summary>解析入口：传入表文件原始字节，自动分发到匹配的解析器</summary>
/// <param name="data">表文件原始字节</param>
/// <param name="sourceName">来源名（用于错误定位）</param>
/// <returns>key 到译文的字典；数据为空或格式不可识别时返回空表</returns>
Dictionary<string, string> Parse(byte[] data, string sourceName);
```

### 组件 `LocalizedText`

```csharp
/// <summary>设置运行时格式化参数并立即刷新（Dynamic 文案用；传空则清除参数）</summary>
/// <param name="args">参数，按序对应 {0} {1} 等；传空则清除参数</param>
void SetFormatArgs(params object[] args);

/// <summary>刷新显示内容：按 key 从 I18NManager 取译文写入 text；未选 key 时不改写</summary>
void Refresh();
```

### 编辑器工具 `LocalizationKeyPanel`

```csharp
/// <summary>校验词条键</summary>
/// <returns>问题列表</returns>
List<string> Validate();

/// <summary>菜单入口：校验词条键</summary>
void ValidateFromMenu();

/// <summary>菜单入口：导出值表</summary>
void ExportValuesFromMenu();
```

---

## 加载与回落语义

- 内存只保留当前语言一张表；`SwitchLanguage` 成功后整体替换旧表并广播 `LanguageChangedEvent`，失败则保持原语言。
- 目标语言加载失败自动回落兜底 `en`；`IsLoaded` 为 false 时 `Get` 也返回占位符，可先判断再查询。
- `LocalizedText.Refresh` 编辑态静默返回（避免把译文写进场景文件造成 diff），语言表装载完成后由事件触发自动刷新。
- 静态文本容忍多余参数；格式化失败返回原文并告警，不抛异常。

## 边界与注意

> 编辑器菜单：`EFTools/🎈 Utility/🔍 Validate Localization Keys` 校验键、`📤 Export Localization Value Tables` 导出值表；词条面板 `SyncConfig` 同步到 Luban。

- `LocalizedText` 依赖 TextMeshPro，创建菜单为 `GameObject/UI/EF/TextMeshPro - LocalizedText`。
- 新增语言或字段后必须重新导表并放进资源系统，否则运行时读不到。
- `Get` 缺键返回兜底文本而非抛异常；`L10nTableStore.Invalidate()` 在导表同步后调用使预览立即反映最新译文。
