# EF.Preference

玩家偏好管理：存储后端可替换、类型化读写、键级变更通知、生命周期自动落盘。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.preference` / EF.Preference |
| 版本 / Unity | 0.0.1 / 2022.3.10f1+ |
| 依赖 | `cn.efefef.core` |
| 程序集 / 命名空间 | `EF.Preference` / `EasyFramework.Preference` |

## 核心能力

- `PreferenceManager`（`[Manager]`，`MonoSingleton<PreferenceManager>`）提供统一读写门面。
- 默认存储 `PlayerPrefStorage`；可切换 `JsonFileStorage`（`IKeyValueStorage`）。
- `Set<T>` 写内存缓存并标记脏，`Flush()` / 退出时统一落盘；`Bind<T>` 提供键级变更通知，返回 `IDisposable` 订阅句柄。
- 可选 `IPreferenceCrypto`；包内 `XorPreferenceCrypto` 仅用于避免明文，不是安全加密。
- 单键单类型：同键跨类型读写会告警并拒绝 / 回退。

## 快速开始

```csharp
using EasyFramework.Preference;

PreferenceManager.Instance.Set("audio.master", 0.8f);
float vol = PreferenceManager.Instance.Get<float>("audio.master", 1f);

IDisposable sub = PreferenceManager.Instance.Bind<float>("audio.master", v =>
{
    UnityEngine.Debug.Log($"master volume = {v}");
});

PreferenceManager.Instance.Flush();   // 需要立刻落盘时调用
sub.Dispose();                        // 成对退订
```

## API 速查

| 成员 | 作用 |
|---|---|
| `SetStorage(IKeyValueStorage storage)` | 替换存储后端 |
| `SetCrypto(IPreferenceCrypto crypto)` | 替换编解码实现 |
| `Exist(string key)` | 键是否存在 |
| `Get<T>(string key, T fallback = default)` | 类型化读取，缺键返回 fallback |
| `Set<T>(string key, T value)` | 类型化写入（内存缓存 + 脏标记） |
| `Delete(string key)` | 删除键 |
| `Bind<T>(string key, Action<T> onChanged)` | 键级订阅，返回 `IDisposable` |
| `Flush()` | 立即落盘 |

## 配置与扩展点

- `PlayerPrefStorage`：默认，基于 Unity `PlayerPrefs`。
- `JsonFileStorage`：可注入的 JSON 文件存储，适合需要查看 / 迁移文件的场景。
- `XorPreferenceCrypto`：异或混淆，防止玩家直接看到明文；**不要用于保护敏感数据**。
- 生命周期：实现 `IOnAppQuit` 的 `Quit()` 兜底落盘；调用 `Flush()` 可提前触发。
- `OpenDebug` 控制跨类型读写等提示；错误日志始终输出。

## 边界与注意

- 同一个 key 一经写入就固定类型；后续用不同类型读写会被拒绝 / 回退并提示。
- `Bind<T>` 的泛型类型要与写入类型一致，否则收不到通知。
- 退出时的兜底落盘依赖 `EFC` 生命周期正常分发；非正常终止仍应显式 `Flush()`。

## 目录结构

```
cn.efefef.preference/
├── Runtime/PreferenceManager.cs    # 门面与通知
├── Runtime/Storage/                # IKeyValueStorage / PlayerPrefStorage / JsonFileStorage
└── Runtime/IPreferenceCrypto.cs / XorPreferenceCrypto.cs
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.preference": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.preference"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.preference": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.preference&ref=cn.efefef.preference-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖
- `Runtime/PreferenceManager.cs:214,226,239,249,278,320,335,352`：公开 API 与签名
- `Runtime/Storage/IKeyValueStorage.cs:18`：存储契约
- `Runtime/XorPreferenceCrypto.cs:21`：异或实现
