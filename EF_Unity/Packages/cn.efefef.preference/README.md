# EF.Preference

玩家偏好管理：存储后端可替换、类型化读写、键级变更通知、退出时自动落盘。

**依赖**：`cn.efefef.core` ｜ **程序集**：`EF.Preference` ｜ **命名空间**：`EasyFramework.Preference`

## 特性

- `PreferenceManager`（`[Manager]`）提供统一读写门面。
- 默认 `PlayerPrefStorage`，可切换 `JsonFileStorage`（`IKeyValueStorage`）。
- `Bind<T>` 提供键级变更通知，返回 `IDisposable` 句柄。
- 可选 `IPreferenceCrypto`；包内 `XorPreferenceCrypto` 只防明文，不是安全加密。
- 单键单类型：跨类型读写会告警并拒绝 / 回退。

## 安装

```json
"cn.efefef.preference": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.preference"
```

## 使用

```csharp
using System;
using EasyFramework.Preference;

PreferenceManager.Instance.Set("audio.master", 0.8f);
float vol = PreferenceManager.Instance.Get<float>("audio.master", 1f);

IDisposable sub = PreferenceManager.Instance.Bind<float>("audio.master", v => { });
PreferenceManager.Instance.Flush();
sub.Dispose();
```

## 常用 API

| API | 说明 |
|---|---|
| `SetStorage(IKeyValueStorage)` / `SetCrypto(IPreferenceCrypto)` | 替换存储 / 编解码实现 |
| `Exist(key)` / `Delete(key)` | 键存在性 / 删除 |
| `Get<T>(key, T fallback = default)` / `Set<T>(key, T value)` | 类型化读写 |
| `Bind<T>(key, Action<T>)` | 键级订阅，返回 `IDisposable` |
| `Flush()` | 立即落盘 |

## 注意

- 同一个 key 一经写入即固定类型；`Bind<T>` 的泛型需与写入类型一致。
- 非正常终止不会走兜底落盘，关键数据请显式 `Flush()`。
