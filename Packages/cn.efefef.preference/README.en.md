# EF.Preference

Player preference management: replaceable storage backend, typed read/write, key-level change notification, lifecycle auto-flush.

---

## Core Concepts

`PreferenceManager` is the only public facade. It converts typed reads/writes into a string channel for `IKeyValueStorage`; serialization and type guards stay in the facade.

- **Storage** `IKeyValueStorage`: defaults to `PlayerPrefStorage` (platform-managed); `JsonFileStorage` (JSON file under `persistentDataPath/Preference`) is also bundled.
- **Crypto** `IPreferenceCrypto`: defaults to `null` (no encryption); bundled `XorPreferenceCrypto` is XOR + Base64 obfuscation, hiding plain text only.
- **Notification** `Bind<T>(key, callback)`: invokes once with the current value, then on every change; returns an `IDisposable` unsubscribe handle.

> A key is type-locked once written: cross-type access warns and returns the fallback. Storage can be disabled with `null` — reads return fallback, writes are no-ops.

## Features

- **Typed access**: `Get<T>` / `Set<T>` via Newtonsoft serialization; missing key, type mismatch or deserialization failure returns fallback with a warning.
- **Key-level subscription**: `Bind<T>` invokes immediately with current value, no notification when unchanged, unsubscribe via the returned `IDisposable`.
- **Flush policy**: writes only on quit / app pause / explicit `Flush()` by default; `AutoFlush` writes after every `Set`.
- **Two storage implementations**: `PlayerPrefStorage` (default) and `JsonFileStorage` are switchable; `SetStorage(null)` disables storage.
- **Optional crypto**: `SetCrypto` clears cached notification values, call early at startup only.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core`):

```json
"cn.efefef.preference": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.preference"
```

## Quick Start

```csharp
using System;
using EasyFramework.Preference;

PreferenceManager.Instance.Set("audio.master", 0.8f);
float vol = PreferenceManager.Instance.Get<float>("audio.master", 1f);

IDisposable sub = PreferenceManager.Instance.Bind<float>("audio.master", v => { });
PreferenceManager.Instance.Flush();
sub.Dispose();
```

---

## API Reference

Public members of `PreferenceManager`, signatures and comments organized from the source.

### Properties and Lifecycle

```csharp
/// <summary>Whether debug logs are enabled (type guard, decrypt failure notices)</summary>
bool OpenDebug { get; set; }

/// <summary>Flush storage after every Set (off by default; writes only on Quit / app pause / explicit Flush).</summary>
bool AutoFlush { get; set; }
```

### Service Injection

```csharp
/// <summary>
/// Replaces the storage; call before any read/write.
/// Built-in: PlayerPrefStorage (default) and JsonFileStorage;
/// pass null to disable storage (reads return fallback, writes are no-ops), pass a concrete implementation again to restore.
/// </summary>
/// <param name="storage">The new storage implementation</param>
void SetStorage(IKeyValueStorage storage);

/// <summary>
/// Sets the preference crypto, pass null to disable (off by default).
/// Built-in: XorPreferenceCrypto (simple XOR+Base64 obfuscation, hides plain text only, NOT secure);
/// switching clears cached values, call early at startup only.
/// </summary>
/// <param name="crypto">The crypto instance</param>
void SetCrypto(IPreferenceCrypto crypto);
```

### Read / Write / Subscribe

```csharp
/// <summary>Returns whether the given preference key exists</summary>
/// <param name="key">The preference key</param>
/// <returns>Whether the key exists</returns>
bool Exist(string key);

/// <summary>Reads the preference value; returns the fallback with a warning when the key is missing, the type mismatches or deserialization fails</summary>
/// <param name="key">The preference key</param>
/// <param name="fallback">The fallback value</param>
/// <returns>The preference value</returns>
T Get<T>(string key, T fallback = default);

/// <summary>Writes the preference value and raises change notification; no-op notification when the value is unchanged</summary>
/// <param name="key">The preference key</param>
/// <param name="value">The preference value to write</param>
void Set<T>(string key, T value);

/// <summary>Deletes the preference key and clears its change cache</summary>
/// <param name="key">The preference key</param>
void Delete(string key);

/// <summary>Subscribes to changes: invokes once with the current value, then on every change; returns an unsubscribe handle</summary>
/// <param name="key">The preference key</param>
/// <param name="onChanged">The change callback</param>
/// <returns>The unsubscribe handle</returns>
IDisposable Bind<T>(string key, Action<T> onChanged);

/// <summary>Persists pending changes immediately</summary>
void Flush();
```

### Storage Contract `IKeyValueStorage`

```csharp
/// <summary>Returns whether the given key exists</summary>
bool ExistKey(string key);

/// <summary>Reads the string value of the given key</summary>
/// <param name="key">The preference key</param>
/// <param name="fallback">The fallback when the key is missing</param>
/// <returns>The stored string value</returns>
string GetString(string key, string fallback = null);

/// <summary>Writes the string value of the given key</summary>
/// <param name="key">The preference key</param>
/// <param name="value">The string value to write</param>
void SetString(string key, string value);

/// <summary>Deletes the given key</summary>
/// <param name="key">The preference key</param>
void DeleteKey(string key);

/// <summary>Persists pending changes immediately; must be called before quit</summary>
void Flush();
```

### Crypto Contract `IPreferenceCrypto`

```csharp
/// <summary>Encrypts the plain string before it is written to storage</summary>
/// <param name="plain">The plain string</param>
/// <returns>The cipher string</returns>
string Encrypt(string plain);

/// <summary>Decrypts the cipher string after it is read from storage; return null on failure so the manager falls back</summary>
/// <param name="cipher">The cipher string</param>
/// <returns>The plain string</returns>
string Decrypt(string cipher);
```

---

## Flush and Security

- Default policy: `Set` only changes memory; writes happen on quit / app pause / explicit `Flush()`; `AutoFlush = true` writes after every `Set`.
- Abnormal termination (force-kill) skips the fallback flush — call `Flush()` explicitly or enable `AutoFlush` for critical data.
- `XorPreferenceCrypto` only raises the plain-text peeking bar, it is not a security boundary; client-side crypto is not real tamper protection.
- `JsonFileStorage` keeps its file under `persistentDataPath/Preference`; switching crypto clears cached notification values, call only early at startup.

## Boundaries and Notes

> A key is type-locked once written: `Bind<T>`'s generic argument must match the written type, otherwise the type guard warns and falls back to the default value.

- Call `SetStorage` / `SetCrypto` before any read/write; switching types on written data makes reads fall back.
- After `SetStorage(null)` all writes are no-ops and `Exist` is always false — this disables rather than clears data; pass a concrete implementation to restore.
