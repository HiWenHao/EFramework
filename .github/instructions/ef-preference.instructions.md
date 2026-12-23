---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Preference 玩家偏好时使用，覆盖类型化读写、键级订阅、可替换存储与加密、生命周期自动落盘、类型守卫与失败回退。输入是 Packages/cn.efefef.preference 下的 C# 代码或偏好存储需求，输出符合类型与落盘语义的代码与修复方案。不用于非 EF 的 PlayerPrefs 直连或第三方存档库任务。"
applyTo: "Packages/cn.efefef.preference/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-preference/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Preference 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确读写偏好、订阅变更、替换存储/加密，不踩类型守卫与落盘的坑。

权威文档：`Packages/cn.efefef.preference/README.md`。纯 Runtime 包，依赖 core + newtonsoft-json。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.preference`，只有 `Runtime/`（含 `Runtime/Storage/`），无 Editor / Samples
- 程序集 `EF.Preference`（`Runtime/EF.Preference.asmdef`，references 仅 EF.Core GUID）
- 命名空间 `EasyFramework.Preference`
- 入口：`PreferenceManager.Instance`（`[Manager(Order = 99850)]`，`MonoSingleton`，`ISingleton` + `IOnAppPause`）（`Runtime/PreferenceManager.cs`）
- 生命周期：`void ISingleton.Init()` / `Quit()` 是**显式接口实现，非 public**；`public void OnAppPause(bool paused)`

## 2. 心智模型

1. `PreferenceManager` 是唯一门面（`README.md`），负责序列化、类型守卫、加密调用、通知与落盘调度；存储与加密可替换（`README.md`）。
2. 存储接口 `IKeyValueStorage`：`ExistKey` / `GetString` / `SetString` / `DeleteKey` / `Flush`（`Storage/IKeyValueStorage.cs`）；实现 `PlayerPrefStorage`（直接委托 PlayerPrefs，`Flush()` 立即 `PlayerPrefs.Save()`）、`JsonFileStorage`（内存缓存 + 脏标记 + 整文件原子写，`Runtime/Storage/JsonFileStorage.cs`）。
3. 加密接口 `IPreferenceCrypto`：`Encrypt` / `Decrypt`（`IPreferenceCrypto.cs`）；实现 `XorPreferenceCrypto`——**只是 XOR + Base64 混淆，不是安全边界**（`README.md`、`XorPreferenceCrypto.cs`）。
4. 默认存储 `PlayerPrefStorage`（`Init` 时 `_storage ??=`）；默认无加密（`_crypto == null` 时原样返回）。
5. 同一 key 一经写入即**固定类型**，Get/Set 有类型守卫；**`Bind<T>` 本身不查类型守卫**（`PreferenceManager.cs`），它直接 `Deserialize<T>(raw, default)`，反序列化失败记 Error 并回退 `default`——README 把 Bind 与 Get/Set 的守卫混为一谈。

## 3. 硬性规则（不可违反）

- **所有门面读写都是实例成员，不是 static**——用 `PreferenceManager.Instance.Get<T>(...)`，不要写 `PreferenceManager.Get<T>(...)`。
- `SetStorage` / `SetCrypto` 必须在**任何读写前**调用；替换前会 `FlushOldStorage()` 并清 `_properties` / `_types` 缓存。切换已写入数据的类型会导致读取回退。
- `SetStorage(null)` 后所有写入是**空操作**、`Exist` 恒 false——是**禁用而非清空**（见 README）；恢复需重新传入具体实现。
- **类型守卫**：`IsCompatible` 中 `object` 在任一侧恒 true、两侧均为数值族（int/long/float/double）恒 true、其余严格相等；不符时 `Get` 告警并返回 fallback、`Set` 告警并拒绝写入。
- `Get<T>` 的常见失败返回 fallback：`_types == null`（Quit 后）告警、`_storage` 无 key 静默、解密后空串静默、类型不符告警、反序列化异常记 Error；**门面未捕获存储实现自身抛出的异常**。
- `Set<T>` 失败一律记日志并 return 不抛：Quit 后告警、`_storage == null` 静默、类型不符告警、序列化异常 Error、落盘异常**回滚 `_types` 与新 `_properties`** 后 Error；**成功才写 `property.Value` 触发通知**。
- `Bind<T>`：`onChanged == null` **显式 `throw ArgumentNullException`**（唯一显式 throw 的 API）；**立即回调一次** `onChanged(Deserialize<T>(property.Value, default))`（用 `default` 不是业务 fallback）；返回 `IDisposable` 退订句柄。
- **Quit 后 `Bind` 同样会隐式 NRE**：它经 `GetProperty`（→）直接 `_properties.TryGetValue`，而 Quit 已把 `_properties` 置 null——与 `Delete` / `SetStorage` / `SetCrypto` 是同一类无守卫路径，**Quit 后一律不要调用**。
- `Delete` 在 Quit 后**无 `_types == null` 判空会 NRE**——Quit 后别调 Delete；它刻意不清 `_properties` 而把 `property.Value = null` 保留订阅对象。
- `Exist` 只判 `_storage != null && _storage.ExistKey(key)`，**不检查 `_types`**。
- 缓存命中路径 `GetProperty` **不检查 `_storage` 或加密器**；由 `SetStorage` / `SetCrypto` 清缓存补偿。
- `OpenDebug` 默认 **true**（`DefaultOpenDebug = true`）且只守卫 `PreferenceManager.Warning/Error`；`FlushOldStorage` 与 `JsonFileStorage` 的日志**不检查该开关**（`JsonFileStorage.cs`）。
- 落盘时机：`Quit` 先 `Flush()` 再清空并置 `_storage/_crypto/_properties/_types = null`；`OnAppPause(true)` 调 `Flush()`；`AutoFlush` 默认 false。**强杀进程不走兜底**（见 README）。
- `XorPreferenceCrypto` 构造 key 为空回退 `new byte[] { 0x5A }`；`Encrypt(null)` / `Decrypt(null)` 返回 null；密文是 JSON 字符串值包装的 Base64，非法 Base64 抛 `FormatException` 被门面捕获回退。
- `JsonFileStorage` 文件在 `Application.persistentDataPath/Preference/{fileName}`，默认文件名 `"preferences.json"`；损坏回退空缓存并置 `_loadFailed=true`，`Flush` 时先备份 `.corrupt.<时间戳>` 再原子写，异常保留 `_dirty=true`。

## 4. 标准流程

```csharp
using System;                     // IDisposable
using EasyFramework.Preference;

var prefs = PreferenceManager.Instance;

// 读写（类型固定）
prefs.Set("audio.master", 0.8f);
float vol = prefs.Get<float>("audio.master", 0.5f);  // 失败回退 0.5f

// 存在性 / 删除
bool has = prefs.Exist("audio.master");
prefs.Delete("audio.master");

// 订阅（立即回调一次！返回 IDisposable）
IDisposable sub = prefs.Bind<float>("audio.master", v => ApplyVolume(v));
// 不用时 sub.Dispose();

// 启动前替换存储 / 加密
prefs.SetStorage(new JsonFileStorage("my_prefs.json"));
prefs.SetCrypto(new XorPreferenceCrypto("my-key"));

// 显式落盘
prefs.Flush();
```

## 5. 易错细节（命名与作用域）

- 门面方法 `Exist` / `Get` / `Set` / `Delete` 与存储接口 `ExistKey` / `GetString` / `SetString` / `DeleteKey` **不同名**，勿混写。
- `SetStorage` / `SetCrypto` 对应私有字段 `_storage` / `_crypto`，**没有公开 `Storage` / `Crypto` 属性**；`GetProperty` 是私有辅助。
- `ProbeType` 刻意**不用** `PreferenceJson.Settings`（用默认 `JsonConvert.DeserializeObject<object>(raw)`），日期串读成 `DateTime` 以兼容跨会话 `Get<DateTime>`；`PreferenceJson.Settings` 的 `DateParseHandling.None` 只用于 `Deserialize` / `ToNode` / `EnsureCache`（`PreferenceJson.cs`）。
- 常量：`DefaultOpenDebug = true`（`PreferenceManager.cs`）、`RootFolder = "Preference"`（`JsonFileStorage.cs`）；实例默认 `OpenDebug = DefaultOpenDebug`、`AutoFlush = false`。

## 6. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| `PreferenceManager.Get<T>(...)` 静态调用 | 用 `PreferenceManager.Instance.Get<T>(...)` 实例调用 |
| 同一 key 先写 int 后 `Get<string>` | 类型固定，读会告警并回退默认值 |
| 用 `Bind<T>` 的 T 与写入类型不同 | 保持一致，否则立即回调拿到 default |
| 以为 `Bind` 只在变化时回调 | **立即回调一次** |
| 读写中途 `SetStorage` / `SetCrypto` | 必须在任何读写前调用 |
| 以为 `SetStorage(null)` 清空数据 | 是禁用（Exist 恒 false、写入空操作），不是清空 |
| Quit 后调 `Delete` / `Bind` / `SetStorage` / `SetCrypto` | 四者都无 null 守卫，会隐式 NRE；Quit 后一律不调 |
| 用 `XorPreferenceCrypto` 当安全加密 | 只是混淆，不是安全边界 |
| 以为强杀进程会落盘 | 只有 Quit / 退后台 / 显式 Flush 写盘 |
| 期望 `OpenDebug=false` 静默所有日志 | FlushOldStorage / JsonFileStorage 日志不受该开关控制 |

## 7. 自检清单

- [ ] 走 `PreferenceManager.Instance` 实例调用
- [ ] 同一 key 的写入类型与所有 `Get<T>` / `Bind<T>` 一致
- [ ] 知道 `Bind` 会立即回调一次，回调里做了默认处理
- [ ] 存储/加密替换在读写前完成
- [ ] Quit 后未调 `Delete` / `Bind` / `SetStorage` / `SetCrypto`（均无 null 守卫）
- [ ] 未把 XOR 当安全边界
- [ ] 关键数据在退出/退后台/显式 Flush 时落盘
- [ ] 退订句柄已 Dispose（不需要订阅时）

## 8. 参考

- 门面：`Runtime/PreferenceManager.cs`（`Get`/`Set`/`Exist`/`Delete`/`Bind`/`Flush`/`SetStorage`/`SetCrypto`）
- 存储接口与实现：`Runtime/Storage/IKeyValueStorage.cs`、`PlayerPrefStorage.cs`、`JsonFileStorage.cs`
- 加密：`Runtime/IPreferenceCrypto.cs`、`Runtime/XorPreferenceCrypto.cs`
- JSON 设置：`Runtime/PreferenceJson.cs`（`internal static`）
