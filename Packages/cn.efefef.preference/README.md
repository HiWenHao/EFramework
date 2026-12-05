# EF.Preference

玩家偏好管理：存储后端可替换、类型化读写、键级变更通知、生命周期自动落盘。

---

## 核心概念

`PreferenceManager` 是唯一对外门面。它把类型化读写转成字符串通道交给 `IKeyValueStorage`，序列化与类型守卫由门面负责。

- **存储** `IKeyValueStorage`：默认 `PlayerPrefStorage`（平台托管）；包内可选 `JsonFileStorage`（`persistentDataPath/Preference` 下的 JSON 文件）。
- **加密** `IPreferenceCrypto`：默认 `null`（不加密）；包内 `XorPreferenceCrypto` 是 XOR + Base64 混淆，仅防明文直接可见。
- **通知** `Bind<T>(key, callback)`：订阅立即回调一次当前值，之后每次变化回调，返回 `IDisposable` 退订句柄。

> 单个键一经写入即固定类型：跨类型读写会告警并返回回退值。存储可传 `null` 禁用——读取返回回退值、写入为空操作。

## 特性

- **类型化读写**：`Get<T>` / `Set<T>` 经 Newtonsoft 序列化，键不存在 / 类型不符 / 反序列化失败时返回回退值并告警。
- **键级订阅**：`Bind<T>` 立即回调当前值，值未变化时不触发通知，退订用返回的 `IDisposable`。
- **落盘策略**：默认仅在退出 / 退后台 / 显式 `Flush()` 时写盘；`AutoFlush` 打开后每次 `Set` 立即落盘。
- **双存储实现**：`PlayerPrefStorage`（默认）与 `JsonFileStorage` 可切换；`SetStorage(null)` 禁用存储。
- **可选加密**：`SetCrypto` 切换会清空已缓存通知值，建议仅启动早期调用。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core`）：

```json
"cn.efefef.preference": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.preference"
```

## 快速开始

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

## API 参考

以下为 `PreferenceManager` 的公开成员，签名与注释按源码整理。

### 属性与生命周期

```csharp
/// <summary>是否开启调试日志（类型守卫、解密失败等提示）</summary>
bool OpenDebug { get; set; }

/// <summary>每次 Set 后立即落盘；默认关闭，仅在退出 / 退后台 / 显式 Flush 时落盘</summary>
bool AutoFlush { get; set; }
```

### 服务注入

```csharp
/// <summary>
/// 替换存储实现，须在任何读写前调用。
/// 内置 PlayerPrefStorage（默认）与 JsonFileStorage；
/// 传 null 禁用存储（读取返回回退值、写入为空操作），恢复需重新传入具体实现。
/// </summary>
/// <param name="storage">新的存储实现</param>
void SetStorage(IKeyValueStorage storage);

/// <summary>
/// 设置偏好加密器，传 null 关闭加密（默认不加密）。
/// 内置 XorPreferenceCrypto（XOR + Base64 混淆，仅防明文，非安全实现）；
/// 切换会清空已缓存通知值，建议仅启动早期调用。
/// </summary>
/// <param name="crypto">加密器实例</param>
void SetCrypto(IPreferenceCrypto crypto);
```

### 读写与订阅

```csharp
/// <summary>判断指定偏好键是否存在</summary>
/// <param name="key">偏好键名</param>
/// <returns>键是否存在</returns>
bool Exist(string key);

/// <summary>读取偏好值，键不存在、类型不符或反序列化失败时返回回退值并告警</summary>
/// <param name="key">偏好键名</param>
/// <param name="fallback">回退值</param>
/// <returns>偏好值</returns>
T Get<T>(string key, T fallback = default);

/// <summary>写入偏好值并广播变更，值未变化时不触发通知</summary>
/// <param name="key">偏好键名</param>
/// <param name="value">要写入的偏好值</param>
void Set<T>(string key, T value);

/// <summary>删除偏好键并清除其变更通知缓存</summary>
/// <param name="key">偏好键名</param>
void Delete(string key);

/// <summary>订阅偏好变更：立即回调一次当前值，之后每次变化回调，返回退订句柄</summary>
/// <param name="key">偏好键名</param>
/// <param name="onChanged">变更回调</param>
/// <returns>退订句柄</returns>
IDisposable Bind<T>(string key, Action<T> onChanged);

/// <summary>立即持久化未落盘的变更</summary>
void Flush();
```

### 存储契约 `IKeyValueStorage`

```csharp
/// <summary>判断指定键是否存在</summary>
bool ExistKey(string key);

/// <summary>读取指定键的字符串值</summary>
/// <param name="key">偏好键名</param>
/// <param name="fallback">键不存在时的回退值</param>
/// <returns>存储的字符串值</returns>
string GetString(string key, string fallback = null);

/// <summary>写入指定键的字符串值</summary>
/// <param name="key">偏好键名</param>
/// <param name="value">要写入的字符串值</param>
void SetString(string key, string value);

/// <summary>删除指定键</summary>
/// <param name="key">偏好键名</param>
void DeleteKey(string key);

/// <summary>将未落盘的变更立即持久化，退出前必须调用</summary>
void Flush();
```

### 加密契约 `IPreferenceCrypto`

```csharp
/// <summary>加密：写入存储前调用</summary>
/// <param name="plain">明文字符串</param>
/// <returns>密文字符串</returns>
string Encrypt(string plain);

/// <summary>解密：从存储读出后调用，失败时返回 null 由管理器回退默认值</summary>
/// <param name="cipher">密文字符串</param>
/// <returns>明文字符串</returns>
string Decrypt(string cipher);
```

---

## 落盘与安全

- 默认策略：`Set` 只改内存，退出 / 退后台 / 显式 `Flush()` 时写盘；`AutoFlush = true` 改为每次 `Set` 立即写盘。
- 非正常终止（强杀）不会走兜底落盘，关键数据请显式 `Flush()` 或开启 `AutoFlush`。
- `XorPreferenceCrypto` 只提高明文窥视门槛，不是安全边界；客户端加密不构成真正的防篡改。
- `JsonFileStorage` 文件位于 `persistentDataPath/Preference`；切换加密器会清空已缓存通知值，只在启动早期调用。

## 边界与注意

> 同一个 key 一经写入即固定类型：`Bind<T>` 的泛型需与写入类型一致，否则类型守卫告警并回退默认值。

- `SetStorage` / `SetCrypto` 须在任何读写前调用；切换已写入数据的类型会导致读取回退。
- `SetStorage(null)` 后所有写入为空操作、`Exist` 恒为 false——不是清空数据，恢复需重新传入具体实现。
