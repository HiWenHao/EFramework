---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Audio 音频播放时使用，覆盖 BGM 与 2D/3D 音效、URL 加载、四类可替换服务、音量静音持久化与混音器接入。输入是 Packages/cn.efefef.audio 下的 C# 代码或音频需求，输出符合门面与失败语义约定的代码与修复方案。不用于非 EF 的 AudioSource 直连或第三方音频中间件任务。"
applyTo: "Packages/cn.efefef.audio/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-audio/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Audio 使用技能

面向任何 AI 编码工具的可执行指南。目标：在本仓库中用 EF.Audio 正确播放、加载、排查音频，不绕过门面，不误判「失败返回 0」语义，不破坏混音器与音量持久化。

所有路径均为仓库根目录相对路径。权威文档：`Packages/cn.efefef.audio/README.md`（含完整 API 签名）。本技能给出心智模型、硬性规则和落地流程；API 细节以 README 和源码为准，拿不准时先读源码再写代码。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.audio`（Runtime + Editor）
- 命名空间：`EasyFramework.Audio`
- 异步模型：`Cysharp.Threading.Tasks.UniTask`（BGM 有同步引爆与可等待两版）
- 依赖程序集：业务 asmdef 引用 `EF.Audio`
- 包依赖：`cn.efefef.core`、`cn.efefef.preference`、`com.cysharp.unitask`
- 入口类：`AudioManager.Instance`（`[Manager(Order = 89700)]`，`MonoSingleton`，实现 `IUpdate`）

## 2. 心智模型

1. `AudioManager` 是唯一对外入口，把播放请求交给四类可替换服务；`AudioContext` 承载音量、静音与事件状态。
2. 四类服务：

| 服务 | 接口 | 默认实现 | 说明 |
| --- | --- | --- | --- |
| 播放 | `IAudioPlayer` | `DefaultAudioPlayer` | 管理 BGM 与音效实际播放 |
| 加载 | `IAudioClipLoader` | `DefaultAudioClipLoader` | 按资源名或 URL 加载 `AudioClip` |
| 缓存 | `IAudioClipCache` | 可选（无默认实现） | 缓存已加载片段；包内只定义接口，需自行实现 |
| 设置 | `IAudioSettings` | `DefaultAudioSettings` | 音量与静音经偏好系统持久化 |

3. 加载来源两类：`AudioLoadKind.Asset`（资源名 / 地址）与 `AudioLoadKind.Url`（网络直链）。
4. **失败语义**：片段加载失败返回 `null`；音效播放失败或取消返回 id **0**；均**不抛异常**。
5. 音量三级：主 / BGM / 音效线性 0~1；主音量写 Master 总线 dB，BGM 与音效直接写 `AudioSource.volume`；静音与音量值经 `PreferenceManager` 持久化。
6. 服务注入：`Configure(AudioServices)` 一次注入四类，或 `SetPlayer` / `SetClipLoader` / `SetClipCache` / `SetSettings` 单项替换（**注意**：`SetClipLoader` / `SetClipCache` 带 `Clip`，`SetPlayer` / `SetSettings` 不带；`AudioServices` 字段统一不带 `Clip`：`Loader` / `Cache` / `Player` / `Settings`）。

## 3. 硬性规则（不可违反）

- **不要自己 new `UnityWebRequest` 或 `AudioSource` 播放**——统一走 `AudioManager.Instance` 门面，播放细节在 `IAudioPlayer` 实现里。
- 音效播放返回 `uint` id：**失败或取消是 0**，判断成功必须 `id != 0`，不要用 try/catch 等异常。
- 片段加载失败返回 `null`；播放前判空由门面/播放器处理，业务拿到 id 0 即视为失败。
- `PlayLoopEffect` 返回的 `AudioSource` **来自对象池**：播放期间持有它并主动 `StopLoopEffect(source)`；**停止后不得长期保留引用**（回收后会指向别的音效）。Quit / StopAll 会回收源。
- `WaitEffectComplete` 对**循环音效立即返回**；取消等待只结束 `await`，**不停止音效本身**。
- `PlayBGM` / `PlayBGMFromUrl` 是**同步引爆**（不等加载完成）；`PlayBGMAsync` / `PlayBGMFromUrlAsync` 才等待加载完成。
- `OpenDebug` 过滤经 `Warning` 通道的警告（默认 false）；未就绪等致命告警绕过该开关；排查加载/播放异常先 `AudioManager.Instance.OpenDebug = true`。
- URL 播放依赖 `IAudioClipLoader`；离线场景建议预加载片段，不要指望网络直连。
- 音量参数范围 **0~1**；`SetMasterVolume` 写 Mixer 的 Master 总线 dB（参数名写错会失败并告警），BGM / 音效直接写 `AudioSource.volume`。
- 静音与音量经 `PreferenceManager` 持久化（不写裸 `PlayerPrefs`）；跨会话保留用户设置。
- `SetAudioMixer(mixer)` 注入项目 AudioMixer，`AudioContext.FindGroup` 按名定位 MixerGroup；未注入时混音器相关操作无效果。
- `Configure(AudioServices)` 是整体替换；**Init 之前到达会暂存、Init 后回放**，Init 之后调用直接 Swap 生效——**没有「运行中忽略」守卫**，与 Launcher/Http 注入口径不同。未赋值字段：`Loader` / `Player` / `Settings` 回落默认，**`Cache` 未赋值 = 关闭缓存**。传 null 会 `ResetToDefaults()` 恢复默认实现。
- BGM 淡入淡出期间源被销毁时，`FadeBGM` / `FadeOutBGM` / `FadeVolume` 由**门面转发给 `IAudioSettings`**（`AudioManager.cs:901-933`），默认实现 `DefaultAudioSettings` 在入口与循环内都有 `if (!source) return;` 守卫（`DefaultAudioSettings.cs:188/206/223/235/241`），源被销毁时静默停止；**自定义 `IAudioSettings` 需自行实现守卫**。
- 不要给 `AudioManager` 加新的序列化字段锚点——扩展走四类服务接口替换。

## 4. 标准流程：播放与排查

### 4.1 业务侧播放

```csharp
using EasyFramework.Audio;
using Cysharp.Threading.Tasks;

// BGM（同步引爆 / 可等待两版）
AudioManager.Instance.PlayBGM("bgm_lobby");
await AudioManager.Instance.PlayBGMAsync("bgm_lobby");

// 2D / 3D 音效（返回 id，失败为 0）
uint id = await AudioManager.Instance.Play2DEffect("click");
if (id == 0) { /* 播放失败，不要 try/catch */ }

// 循环音效：调用方持有 source，自己停止
AudioSource loop = AudioManager.Instance.PlayLoopEffect(clip, is3D: false, pos: default);
AudioManager.Instance.StopLoopEffect(loop);

// 音量 / 静音（0~1，持久化）
AudioManager.Instance.SetMasterVolume(0.8f);
AudioManager.Instance.SetMute(true);
```

### 4.2 服务注入

```csharp
// 启动阶段单项替换
AudioManager.Instance.SetClipCache(new MyClipCache());
AudioManager.Instance.SetClipLoader(new MyClipLoader());

// 或一次性注入（整体替换，未赋值回落默认）
AudioManager.Instance.Configure(new AudioServices
{
    Player = new MyAudioPlayer(),
    Loader = new MyClipLoader(),
    Cache = new MyClipCache(),
    Settings = new MyAudioSettings()
});

// 注入 AudioMixer（按名定位 MixerGroup）
AudioManager.Instance.SetAudioMixer(myMixer);
```

### 4.3 排查播放失败

1. `AudioManager.Instance.OpenDebug = true` 打开警告日志。
2. 看 id 是否为 0（音效）/ clip 是否为 null（加载）。
3. URL 场景确认 `IAudioClipLoader` 实现与网络；离线场景先预加载为 `AudioLoadKind.Asset`。
4. 音量/静音异常确认 `SetAudioMixer` 已注入、Mixer 参数名正确、偏好值未被外部改写。

## 5. 运行时用法模板

```csharp
using EasyFramework.Audio;
using Cysharp.Threading.Tasks;

// 带取消的音效播放
uint id = await AudioManager.Instance.Play2DEffect("ui_click", token: this.GetCancellationTokenOnDestroy());
if (id == 0) return; // 失败或取消

// 等待音效完成（循环音效会立即返回，取消等待不停止音效）
await AudioManager.Instance.WaitEffectComplete(id, token);

// 暂停 / 恢复 / 停止
AudioManager.Instance.PauseAll();
await AudioManager.Instance.UnPauseAll();
AudioManager.Instance.StopAll();

// BGM 淡出
await AudioManager.Instance.FadeOutBGM(1.0f);
```

## 6. 加载与混音器要点

- `DefaultAudioClipLoader` 按资源名 / 地址加载；容器负责把 `AudioClip` 交回门面，不直接暴露给业务。
- `AudioLoadKind.Asset` 与 `AudioLoadKind.Url` 是两条路径；URL 加载失败返回 null，不抛异常。
- `AudioMixer` 由 `SetAudioMixer` 注入后，`AudioContext.FindGroup` 按名定位 BGM / Effect 等 MixerGroup；主音量写 Master 总线 dB。
- Mixer 参数名错误时 `AudioMixer.SetFloat` 返回 false，包内会告警（受 `OpenDebug` 影响）——排查时先看日志再改参数名。
- 音量持久化键在 `DefaultAudioSettings`（`MuteKey` / `MasterVolumeKey` / `BgmVolumeKey` / `EffectVolumeKey`），走 `PreferenceManager.Instance.Set(...)`。
- `OpenDebug` 只过滤警告日志；不要用它控制功能开关。

## 7. BGM 与音效要点

- BGM：`PlayBGM` / `PlayBGMAsync` / `PlayBGMFromUrl` / `PlayBGMFromUrlAsync`；控制 `StopBGM` / `PauseBGM` / `UnPauseBGM` / `FadeBGM` / `FadeOutBGM`。
- 音效：2D / 3D / URL / `Immediate` 同步句柄四类；**`Immediate` 只有 `Play2DEffectImmediate(AudioClip, ...)` 与 `Play3DEffectImmediate(AudioClip, Vector3, ...)` 两个重载（只接受已加载的 AudioClip，不支持资源名/URL）**，直接返回 `uint`（不等加载），异步版返回 `UniTask<uint>`。
- 循环音效返回播放器由调用方持有（`PlayLoopEffect` → `AudioSource`），必须 `StopLoopEffect(source)` 停止。
- 音效 id 是播放实例标识：停止 / 暂停 / 查询都按 id；`id == 0` 表示无效。
- 淡变期间源被销毁（Quit / Destroy）由 `DefaultAudioSettings` 的守卫静默停止（不在播放器里）；自定义 `IAudioSettings` 需自行守卫，业务不需 try/catch。
- `IsPlayingBGM(clipName)` / `IsPlayingEffect(clipName)` 按 clip 名查询，可用于去重播放。

## 8. 常见错误对照

| 错误写法 | 正确做法 |
| --- | --- |
| 自己 `new AudioSource` 播放 | 走 `AudioManager.Instance` 门面 |
| 用 try/catch 判断音效播放失败 | 看返回 id 是否为 0 |
| 长期持有循环音效的 source 引用 | 播放期间持有并 `StopLoopEffect(source)`；停止后引用失效，不得再留 |
| 认为取消 `WaitEffectComplete` 会停音效 | 只结束 await，音效继续；要停就 `StopEffect(id)` |
| 用 `PlayBGM` 期待加载完成 | 用 `PlayBGMAsync` / `PlayBGMFromUrlAsync` |
| 用裸 `PlayerPrefs` 存音量 | 门面经 `PreferenceManager` 持久化，别自己写 |
| 把 Audio 的 `Configure` 当成 Launcher/Http 那种「运行中忽略」 | Audio 的 Configure 在 Init 后会直接 Swap 生效；Init 前才暂存 |
| 音量传 dB 值 | 参数范围 0~1，主音量内部换算成 dB |
| 未注入 Mixer 就调混音器 API | 先 `SetAudioMixer(mixer)`，按名定位 Group |
| `OpenDebug` 当功能开关 | 它只控制警告日志 |

## 9. 自检清单

完成一次 EF.Audio 改动前逐项确认：

- [ ] 播放走 `AudioManager.Instance` 门面，未自己 new AudioSource / UnityWebRequest
- [ ] 音效失败按 id 0 判断，未套 try/catch
- [ ] 循环音效 source 播放期间持有、`StopLoopEffect` 后不再长期保留（对象池回收）
- [ ] 取消等待与停止音效分开处理
- [ ] BGM 同步/异步选用正确（需要等加载用 Async 版）
- [ ] 音量在 0~1，未传 dB
- [ ] 服务注入时机明确（Init 前暂存 / Init 后直接 Swap），未误用 null 配置
- [ ] Mixer 已注入且参数名正确
- [ ] 未给 `AudioManager` 加序列化锚点，扩展走服务接口

## 10. 参考

- 完整 API 与边界：`Packages/cn.efefef.audio/README.md`、`README.en.md`
- 门面：`Runtime/AudioManager.cs`（`[Manager(Order = 89700)]`）
- 上下文：`Runtime/Core/AudioContext.cs`；加载类型：`Runtime/Core/AudioLoadKind.cs`
- 四服务接口：`Runtime/Core/IAudioPlayer.cs`、`IAudioClipLoader.cs`、`IAudioClipCache.cs`、`IAudioSettings.cs`
- 默认实现：`Runtime/Defaults/DefaultAudioPlayer.cs`、`DefaultAudioClipLoader.cs`、`DefaultAudioSettings.cs`（缓存只有接口 `IAudioClipCache.cs`，无默认实现）；Editor：`AudioManagerInspector.cs`（`AudioManagerApiWindow.cs` 已废弃）
- 服务包：`Runtime/Core/AudioServices.cs`
- Editor 工具：`Editor/AudioManagerInspector.cs`（`AudioManagerApiWindow.cs` 已废弃，整体注释无编译产出）
