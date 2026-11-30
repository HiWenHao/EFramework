# EF.Audio

基于 AudioMixer 的音频播放系统，支持 BGM / 2D / 3D 音效、URL 加载、音量与静音持久化。

**依赖**：`cn.efefef.core`、`cn.efefef.preference` ｜ **程序集**：`EF.Audio` / `EF.Audio.Editor` ｜ **命名空间**：`EasyFramework.Audio`

## 特性

- BGM：`PlayBGM` / `PlayBGMAsync` / `PlayBGMFromUrl`，配合 `StopBGM` / `PauseBGM` / `FadeBGM`。
- 音效：`Play2DEffect` / `Play3DEffect` / `PlayLoopEffect` 返回 id 或 `AudioSource`，用 `StopEffect` / `PauseEffect` 管理。
- 音量：`SetMasterVolume` / `SetBgmVolume` / `SetEffectVolume`，默认值经偏好系统持久化。
- 四类服务可替换：`IAudioPlayer` / `IAudioClipLoader` / `IAudioClipCache` / `IAudioSettings`，或 `Configure(AudioServices)` 整体注入。
- `SetAudioMixer` 接入项目 AudioMixer。

## 安装

```json
"cn.efefef.audio": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.audio"
```

## 使用

```csharp
using EasyFramework.Audio;

AudioManager.Instance.PlayBGM("bgm_lobby");
uint id = await AudioManager.Instance.Play2DEffect("click");
AudioManager.Instance.StopEffect(id);
AudioManager.Instance.SetMasterVolume(0.8f);
```

## 常用 API

| API | 说明 |
|---|---|
| `Configure(AudioServices)` / `ResetToDefaults()` | 整体注入 / 恢复默认 |
| `SetPlayer` / `SetClipLoader` / `SetClipCache` / `SetSettings` | 单项替换服务 |
| `PlayBGM(name, ...)` / `PlayBGMFromUrl(url, ...)` / `FadeBGM(target, duration, ct)` | 背景音乐 |
| `Play2DEffect(...)` / `Play3DEffect(...)` / `PlayLoopEffect(...)` | 音效，返回 id / `AudioSource` |
| `StopEffect(id)` / `PauseEffect(id)` / `StopAllEffects()` | 音效控制 |
| `PauseAll()` / `UnPauseAll()` / `StopAll()` | 全局控制 |
| `SetMute(bool)` / `SetMasterVolume(float)` / `GetMasterVolume()` | 音量与静音 |

## 注意

- `PlayLoopEffect` 返回 `AudioSource`，调用方需持有并主动 `StopLoopEffect(source)`。
- `OpenDebug` 控制警告日志；音量写入偏好后由偏好系统退出时落盘。
- URL 播放依赖 `IAudioClipLoader`，离线场景建议预加载片段。
