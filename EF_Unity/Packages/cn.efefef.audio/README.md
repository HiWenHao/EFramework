# EF.Audio

基于 AudioMixer 的音频播放系统，支持 BGM / 2D / 3D 音效、URL 加载、音量与静音持久化。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.audio` / EF.Audio |
| 版本 / Unity | 0.0.1 / 2021.3.10f1+ |
| 依赖 | `cn.efefef.core`、`cn.efefef.preference` |
| 程序集 | `EF.Audio`（Runtime）、`EF.Audio.Editor`（Editor） |
| 门面 / 命名空间 | `EasyFramework.Audio.AudioManager`（`[Manager]`，`MonoSingleton<AudioManager>`） |

## 核心能力

- BGM：`PlayBGM` / `PlayBGMAsync` / `PlayBGMFromUrl` / `PlayBGMFromUrlAsync`，配合 `StopBGM` / `PauseBGM` / `UnPauseBGM` / `FadeBGM`。
- 音效：`Play2DEffect` / `Play3DEffect` / `Play2DEffectFromUrl` / `Play3DEffectFromUrl` 返回 effect id，可用 `StopEffect` / `PauseEffect` / `UnPauseEffect` 管理；`PlayLoopEffect` 返回 `AudioSource`。
- 音量：`SetMasterVolume` / `SetBgmVolume` / `SetEffectVolume` 与对应 `Get*`；默认值经 `cn.efefef.preference` 持久化。
- 可替换服务：`IAudioPlayer` / `IAudioClipLoader` / `IAudioClipCache` / `IAudioSettings` 四类，可单项替换或 `Configure(AudioServices)` 整体注入。
- 混音器：`SetAudioMixer(AudioMixer)` 接入项目 AudioMixer。

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.Audio;

AudioManager.Instance.PlayBGM("bgm_lobby");

uint effectId = await AudioManager.Instance.Play2DEffect("click");
AudioManager.Instance.StopEffect(effectId);

AudioManager.Instance.SetMasterVolume(0.8f);
AudioManager.Instance.SetMute(false);
```

## API 速查

| 成员 | 作用 |
|---|---|
| `Configure(AudioServices)` / `ResetToDefaults()` | 整体注入 / 恢复默认服务 |
| `SetPlayer(IAudioPlayer)` / `SetClipLoader(IAudioClipLoader)` | 替换播放 / 加载实现 |
| `SetClipCache(IAudioClipCache)` / `SetSettings(IAudioSettings)` | 替换缓存 / 设置实现 |
| `LoadClipAsync(string key, CancellationToken)` / `LoadClipFromUrlAsync(string url, ct)` | 预加载片段 |
| `SetAudioMixer(AudioMixer)` / `SetDefaultBgmVolume(float)` / `SetDefaultEffectVolume(float)` | 混音器与默认音量 |
| `PlayBGM(clip\|name, ...)` / `PlayBGMAsync(name, ...)` / `PlayBGMFromUrl(url, ...)` | 背景音乐 |
| `Play2DEffect(...)` / `Play3DEffect(...)` / `PlayLoopEffect(...)` | 音效，返回 `uint` id / `AudioSource` |
| `StopEffect(uint)` / `PauseEffect(uint)` / `UnPauseEffect(uint)` / `StopAllEffects()` | 音效控制 |
| `PauseAll()` / `UnPauseAll()` / `StopAll()` | 全局控制 |
| `FadeBGM(target, duration, ct)` / `FadeOutBGM(duration, ct)` / `FadeVolume(source, from, to, duration, ct)` | 渐变 |
| `SetMute(bool)` / `GetMasterVolume()` / `GetBgmVolume()` / `GetEffectVolume()` | 音量 / 静音状态 |

## 配置与扩展点

- `DefaultAudioPlayer` / `DefaultAudioClipLoader` / `DefaultAudioSettings` 位于 `Runtime/Defaults/`，是 `Configure(null)` 时回落的默认实现。
- `AudioLoadKind` 控制片段加载方式；`AudioContext` 为服务间共享上下文。
- 音量写入偏好后由 `cn.efefef.preference` 在退出时落盘；运行时字段缓存避免每次读偏好。
- `OpenDebug` 控制警告日志。

## 边界与注意

- 播放类 API 的 `CancellationToken` 只作用于加载 / 等待阶段；已开始的播放用 `Stop*` 系列控制。
- `PlayLoopEffect` 返回 `AudioSource`，需要调用方持有并主动 `StopLoopEffect(source)`。
- 3D 音效需要有效的 `Vector3 worldPos` 与听者配置，否则听感与预期不符。
- URL 播放依赖 `IAudioClipLoader` 的实现，离线环境下应预加载片段。

## 目录结构

```
cn.efefef.audio/
├── Runtime/AudioManager.cs        # 门面
├── Runtime/Core/                  # IAudio* 服务契约与 AudioContext
├── Runtime/Defaults/              # 默认 Player / Loader / Cache / Settings
├── Runtime/Models/                # ActiveEffect 等数据
└── Editor/AudioManagerInspector.cs
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.audio": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.audio"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.audio": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.audio&ref=cn.efefef.audio-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖
- `Runtime/AudioManager.cs:220,244,258,274,290,306,371,381,447,470,484,534,545,561,621,630,724,768`：公开 API 与签名
- `Runtime/Core/IAudioService.cs:18,38`：服务契约
- `Runtime/Defaults/DefaultAudioSettings.cs:24`：默认设置实现
