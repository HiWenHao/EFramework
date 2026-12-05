# EF.Localization

Runtime localization and editor entry management: on-demand language tables, switch fallback, Luban entry-table sync.

---

## Core Concepts

`I18NManager` is the runtime facade; language tables load on demand through `AssetsManager`, with only the current language kept in memory — friendly to YooAsset hot updates.

- **Lookup** `Get` / `GetFormat` fetch entries by key; a miss returns `[Missing:key]` rather than throwing.
- **Switch** `SwitchLanguage` loads the target table, replaces the old one atomically, broadcasts `LanguageChangedEvent` and persists via the preference system; failure keeps the old language and falls back to `en`.
- **Store** `L10nTableStore`: stateless lookup by key and language, mainly for editor preview; `Invalidate()` clears caches after table sync.
- **Parsing** `L10nTableParser` dispatches to a matching parser, with built-in `L10nJsonTableParser` / `LubanBytesL10nTableParser`; custom parsers can be registered.
- **Component** `LocalizedText` is a TextMeshPro component refreshing display text by key.

> Player language choice persists through the preference system; after adding a language or field, re-export tables into the asset system or runtime reads will miss.

## Features

- **On-demand loading**: `LoadLanguageAsync` only loads and applies, `SwitchLanguage` additionally persists; target failure falls back to `en`.
- **Format texts**: `GetFormat` replaces `{0}` `{1}` placeholders in order; a placeholder/argument mismatch returns the raw text with a warning, no exception.
- **Parser extension**: `Register(IL10nTableParser)` inserts at the head of the chain, ahead of built-in formats.
- **Editor tools**: `Validate()` checks entry keys, `ExportValuesFromMenu()` exports value tables, panel `SyncConfig` syncs to Luban.
- **Luban bytes**: `ByteBuf.ReadInt` matches Luban's official `ReadUint` prefix encoding exactly.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core`, `cn.efefef.datable` and `cn.efefef.preference`):

```json
"cn.efefef.localization": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.localization"
```

## Quick Start

```csharp
using EasyFramework.Localization;

string title = I18NManager.Instance.Get("UI.Title");
string tip = I18NManager.Instance.GetFormat("UI.Tip", 3);

bool ok = await I18NManager.Instance.SwitchLanguage("zh");
```

---

## API Reference

### Facade `I18NManager`

```csharp
/// <summary>Whether a language table is loaded</summary>
bool IsLoaded { get; }

/// <summary>Current language code</summary>
string CurrentLanguage { get; }

/// <summary>Initialize</summary>
void Init();

/// <summary>Quit cleanup</summary>
void Quit();

/// <summary>Looks up a translation by key; missing entries become a visible placeholder.</summary>
/// <param name="key">Localization key.</param>
/// <returns>The translation, or [Missing:key] on a miss.</returns>
string Get(string key);

/// <summary>Fetches a translation and formats its placeholders; format failures return the raw value with a warning.</summary>
/// <param name="key">Localization key.</param>
/// <param name="args">Placeholder args, matched in order.</param>
/// <returns>Formatted text; the raw value when formatting fails.</returns>
string GetFormat(string key, params object[] args);

/// <summary>Switches language on demand; keeps the old language on failure.</summary>
/// <param name="language">Target language code.</param>
/// <returns>Whether the switch succeeded.</returns>
UniTask<bool> SwitchLanguage(string language);

/// <summary>Loads and applies a language table; falls back to en on failure.</summary>
/// <param name="language">Language code.</param>
/// <returns>Whether a language table was loaded and applied.</returns>
UniTask<bool> LoadLanguageAsync(string language);
```

### Store `L10nTableStore`

```csharp
/// <summary>Stateless lookup by language and key; mainly serves editor preview.</summary>
/// <param name="key">Localization key.</param>
/// <param name="language">Language code (e.g. en / zh).</param>
/// <returns>The translation, or null when the key or language is missing.</returns>
string TryGet(string key, string language);

/// <summary>Drops all caches so the next access re-scans and re-reads tables.</summary>
void Invalidate();
```

### Parser `L10nTableParser`

```csharp
/// <summary>Registers a custom parser at the head of the chain.</summary>
/// <param name="parser">The custom parser.</param>
void Register(IL10nTableParser parser);

/// <summary>Parses raw table bytes and dispatches to the matching parser.</summary>
/// <param name="data">Raw bytes of the table file.</param>
/// <param name="sourceName">Source name for error reports.</param>
/// <returns>The parsed table, or an empty one on failure.</returns>
Dictionary<string, string> Parse(byte[] data, string sourceName);
```

### Component `LocalizedText`

```csharp
/// <summary>Sets runtime format args and refreshes immediately; empty clears them.</summary>
/// <param name="args">Args matched in order; empty clears them.</param>
void SetFormatArgs(params object[] args);

/// <summary>Refreshes the displayed text from the key. Does nothing when no key is set.</summary>
void Refresh();
```

### Editor Tool `LocalizationKeyPanel`

```csharp
/// <summary>Validate entry keys</summary>
/// <returns>List of issues</returns>
List<string> Validate();

/// <summary>Menu entry: validate entry keys</summary>
void ValidateFromMenu();

/// <summary>Menu entry: export value tables</summary>
void ExportValuesFromMenu();
```

---

## Loading and Fallback Semantics

- Only the current language table is kept in memory; a successful `SwitchLanguage` replaces it atomically and broadcasts `LanguageChangedEvent`, failure keeps the old language.
- Target load failure falls back to `en`; while `IsLoaded` is false `Get` also returns the placeholder, check first if needed.
- `LocalizedText.Refresh` returns silently in edit mode (avoids writing translations into scene files causing diffs); after the language table loads, events trigger automatic refresh.
- Static texts tolerate extra args; format failures return the raw text with a warning, no exception.

## Boundaries and Notes

> Editor menus: `EFTools/🎈 Utility/🔍 Validate Localization Keys` validates keys, `📤 Export Localization Value Tables` exports value tables; panel `SyncConfig` syncs to Luban.

- `LocalizedText` depends on TextMeshPro; create menu is `GameObject/UI/EF/TextMeshPro - LocalizedText`.
- After adding a language or field, re-export tables into the asset system or runtime reads will miss.
- `Get` returns fallback text on missing keys rather than throwing; call `L10nTableStore.Invalidate()` after table sync so preview reflects the latest translations.
