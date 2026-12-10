# EF.Audio

基于 AudioMixer 的音频播放系统：BGM / 2D / 3D 音效、URL 加载、音量与静音持久化。

---

## 核心概念

`AudioManager` 是唯一对外入口。它把播放请求交给四类可替换服务，`AudioContext` 承载音量、静音与事件状态。

- **播放** `IAudioPlayer`：默认 `DefaultAudioPlayer`，管理 BGM 与音效的实际播放。
- **加载** `IAudioClipLoader`：默认 `DefaultAudioClipLoader`，按资源名或 URL 加载 `AudioClip`。
- **缓存** `IAudioClipCache`：可选，缓存已加载片段，避免重复加载。
- **设置** `IAudioSettings`：默认 `DefaultAudioSettings`，音量与静音经偏好系统持久化。

> 加载来源分两类：`AudioLoadKind.Asset`（资源名 / 地址）与 `AudioLoadKind.Url`（网络直链）。片段加载失败返回 `null`，音效播放失败返回 id `0`，不抛异常。

## 特性

- **BGM**：`PlayBGM` / `PlayBGMAsync` / `PlayBGMFromUrl` / `PlayBGMFromUrlAsync`，配 `StopBGM` / `PauseBGM` / `UnPauseBGM` / `FadeBGM` / `FadeOutBGM`。
- **音效**：2D / 3D / URL / `Immediate` 同步句柄四类播放方式，返回音效 id 或 `AudioSource`；循环音效返回播放器由调用方持有。
- **音量**：主 / BGM / 音效三级音量线性 0~1，主音量写 Master 总线 dB，BGM 与音效直接写 `AudioSource.volume`。
- **服务可替换**：`Configure(AudioServices)` 一次注入四类服务，或 `SetPlayer` / `SetClipLoader` / `SetClipCache` / `SetSettings` 单项替换。
- **混音器接入**：`SetAudioMixer` 注入项目 AudioMixer，`AudioContext.FindGroup` 按名定位 MixerGroup。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core` 与 `cn.efefef.preference`）：

```json
"cn.efefef.audio": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.audio"
```

## 快速开始

```csharp
using EasyFramework.Audio;

AudioManager.Instance.PlayBGM("bgm_lobby");
uint id = await AudioManager.Instance.Play2DEffect("click");
AudioManager.Instance.StopEffect(id);
AudioManager.Instance.SetMasterVolume(0.8f);
```

---

## API 参考

以下为 `AudioManager` 的公开成员，签名与注释按源码整理。

### 属性

```csharp
/// <summary>当前混音器</summary>
AudioMixer CurrentMixer { get; }

/// <summary>是否全局静音</summary>
bool IsMuted { get; }

/// <summary>音频系统是否暂停</summary>
bool IsPaused { get; }

/// <summary>开启调试日志</summary>
bool OpenDebug { get; set; }

/// <summary>当前活跃音效数量</summary>
int ActiveEffectCount { get; }

/// <summary>当前生效的音频加载实现</summary>
IAudioClipLoader CurrentLoader { get; }

/// <summary>当前生效的音频缓存实现</summary>
IAudioClipCache CurrentCache { get; }

/// <summary>当前生效的音频播放实现</summary>
IAudioPlayer CurrentPlayer { get; }

/// <summary>当前生效的音频设置实现</summary>
IAudioSettings CurrentSettings { get; }
```

### 服务注入

```csharp
/// <summary>一次性配置四类服务</summary>
/// <param name="services">四类服务配置包</param>
void Configure(AudioServices services);

/// <summary>恢复全部默认实现</summary>
void ResetToDefaults();

/// <summary>替换音频加载实现</summary>
/// <param name="loader">下游加载器</param>
void SetClipLoader(IAudioClipLoader loader);

/// <summary>替换音频缓存实现</summary>
/// <param name="cache">缓存实现</param>
void SetClipCache(IAudioClipCache cache);

/// <summary>替换音频播放实现</summary>
/// <param name="player">播放实现</param>
void SetPlayer(IAudioPlayer player);

/// <summary>替换音频设置实现</summary>
/// <param name="settings">设置实现</param>
void SetSettings(IAudioSettings settings);
```

### 加载与混音器

```csharp
/// <summary>按资源名加载音频</summary>
/// <param name="key">资源键</param>
/// <param name="token">取消令牌</param>
/// <returns>可播放的 AudioClip；失败为 null</returns>
UniTask<AudioClip> LoadClipAsync(string key, CancellationToken token = default);

/// <summary>按 URL 加载音频</summary>
/// <param name="url">网络音频直链</param>
/// <param name="token">取消令牌</param>
/// <returns>可播放的 AudioClip；失败为 null</returns>
UniTask<AudioClip> LoadClipFromUrlAsync(string url, CancellationToken token = default);

/// <summary>设置主混音器</summary>
/// <param name="newMixer">新的主混音器</param>
void SetAudioMixer(AudioMixer newMixer);

/// <summary>设置默认背景音乐音量</summary>
/// <param name="volume">音量（0~1）</param>
void SetDefaultBgmVolume(float volume);

/// <summary>设置默认音效音量</summary>
/// <param name="volume">音量（0~1）</param>
void SetDefaultEffectVolume(float volume);
```

### BGM

```csharp
/// <summary>播放背景音乐</summary>
/// <param name="clip">待播放的音频片段</param>
/// <param name="isLoop">是否循环</param>
/// <param name="startTime">起始播放时间（秒）</param>
void PlayBGM(AudioClip clip, bool isLoop = true, float startTime = 0f);

/// <summary>按资源名播放背景音乐</summary>
/// <param name="clipName">资源名</param>
/// <param name="isLoop">是否循环</param>
/// <param name="startTime">起始播放时间（秒）</param>
void PlayBGM(string clipName, bool isLoop = true, float startTime = 0f);

/// <summary>按资源名播放背景音乐（可等待）</summary>
/// <param name="clipName">资源名</param>
/// <param name="isLoop">是否循环</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <param name="token">取消令牌</param>
UniTask PlayBGMAsync(string clipName, bool isLoop = true, float startTime = 0f, CancellationToken token = default);

/// <summary>按 URL 播放背景音乐</summary>
/// <param name="url">网络音频直链</param>
/// <param name="isLoop">是否循环</param>
/// <param name="startTime">起始播放时间（秒）</param>
void PlayBGMFromUrl(string url, bool isLoop = true, float startTime = 0f);

/// <summary>按 URL 播放背景音乐（可等待）</summary>
/// <param name="url">网络音频直链</param>
/// <param name="isLoop">是否循环</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <param name="token">取消令牌</param>
UniTask PlayBGMFromUrlAsync(string url, bool isLoop = true, float startTime = 0f, CancellationToken token = default);

/// <summary>停止背景音乐</summary>
void StopBGM();

/// <summary>暂停背景音乐</summary>
void PauseBGM();

/// <summary>恢复背景音乐</summary>
void UnPauseBGM();

/// <summary>指定名字的 BGM 是否正在播放</summary>
/// <param name="clipName">资源名</param>
/// <returns>是否处于目标状态</returns>
bool IsPlayingBGM(string clipName);
```

### 音效

```csharp
/// <summary>播放 2D 音效</summary>
/// <param name="clip">待播放的音频片段</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败或取消为 0</returns>
UniTask<uint> Play2DEffect(AudioClip clip, CancellationToken token = default, float startTime = 0f);

/// <summary>按资源名播放 2D 音效</summary>
/// <param name="clipName">资源名</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败或取消为 0</returns>
UniTask<uint> Play2DEffect(string clipName, CancellationToken token = default, float startTime = 0f);

/// <summary>播放 3D 音效</summary>
/// <param name="clip">待播放的音频片段</param>
/// <param name="worldPos">世界坐标</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败或取消为 0</returns>
UniTask<uint> Play3DEffect(AudioClip clip, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>按资源名播放 3D 音效</summary>
/// <param name="clipName">资源名</param>
/// <param name="worldPos">世界坐标</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败或取消为 0</returns>
UniTask<uint> Play3DEffect(string clipName, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>按 URL 播放 2D 音效</summary>
/// <param name="url">网络音频直链</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败或取消为 0</returns>
UniTask<uint> Play2DEffectFromUrl(string url, CancellationToken token = default, float startTime = 0f);

/// <summary>按 URL 播放 3D 音效</summary>
/// <param name="url">网络音频直链</param>
/// <param name="worldPos">世界坐标</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败或取消为 0</returns>
UniTask<uint> Play3DEffectFromUrl(string url, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>立即播放 2D 音效并同步返回句柄，配合 WaitEffectComplete 感知结束</summary>
/// <param name="clip">待播放的音频片段</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败为 0</returns>
uint Play2DEffectImmediate(AudioClip clip, CancellationToken token = default, float startTime = 0f);

/// <summary>立即播放 3D 音效并同步返回句柄，配合 WaitEffectComplete 感知结束</summary>
/// <param name="clip">待播放的音频片段</param>
/// <param name="worldPos">世界坐标</param>
/// <param name="token">取消令牌</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>音效 ID；失败为 0</returns>
uint Play3DEffectImmediate(AudioClip clip, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>等待指定音效播放结束；已结束 / 不存在 / 循环音效立即返回，取消只结束等待不停音效</summary>
/// <param name="id">音效 ID（来自 Immediate 系列）</param>
/// <param name="token">取消令牌</param>
UniTask WaitEffectComplete(uint id, CancellationToken token = default);

/// <summary>播放循环音效</summary>
/// <param name="clip">待播放的音频片段</param>
/// <param name="is3D">是否按 3D 空间播放</param>
/// <param name="pos">世界坐标</param>
/// <param name="startTime">起始播放时间（秒）</param>
/// <returns>循环音效播放器；失败为 null</returns>
AudioSource PlayLoopEffect(AudioClip clip, bool is3D = false, Vector3 pos = default, float startTime = 0f);

/// <summary>通过 ID 停止指定的音效</summary>
/// <param name="id">音效 ID</param>
void StopEffect(uint id);

/// <summary>通过 ID 暂停指定的音效</summary>
/// <param name="id">音效 ID</param>
void PauseEffect(uint id);

/// <summary>通过 ID 恢复指定的音效</summary>
/// <param name="id">音效 ID</param>
UniTask UnPauseEffect(uint id);

/// <summary>暂停所有当前正在播放的音效</summary>
void PauseAllEffect();

/// <summary>恢复所有被暂停的音效</summary>
UniTask UnPauseAllEffect();

/// <summary>停止所有音效</summary>
void StopAllEffects();

/// <summary>停止循环音效</summary>
/// <param name="source">待停止的循环音效播放器</param>
void StopLoopEffect(AudioSource source);

/// <summary>指定名字的音效是否正在播放</summary>
/// <param name="clipName">资源名</param>
/// <returns>是否处于目标状态</returns>
bool IsPlayingEffect(string clipName);
```

### 全局控制与音量

```csharp
/// <summary>暂停所有音频</summary>
void PauseAll();

/// <summary>恢复所有音频</summary>
UniTask UnPauseAll();

/// <summary>停止所有音频</summary>
void StopAll();

/// <summary>设置全局静音</summary>
/// <param name="mute">是否静音</param>
void SetMute(bool mute);

/// <summary>设置主音量</summary>
/// <param name="volume">音量（0~1）</param>
void SetMasterVolume(float volume);

/// <summary>设置 BGM 音量</summary>
/// <param name="volume">音量（0~1）</param>
void SetBgmVolume(float volume);

/// <summary>设置音效音量</summary>
/// <param name="volume">音量（0~1）</param>
void SetEffectVolume(float volume);

/// <summary>获取主音量</summary>
/// <returns>当前音量（0~1）</returns>
float GetMasterVolume();

/// <summary>获取 BGM 音量</summary>
/// <returns>当前音量（0~1）</returns>
float GetBgmVolume();

/// <summary>获取音效音量</summary>
/// <returns>当前音量（0~1）</returns>
float GetEffectVolume();

/// <summary>背景音乐淡入到目标音量</summary>
/// <param name="targetVolume">目标音量</param>
/// <param name="duration">淡变时长（秒）</param>
/// <param name="token">取消令牌</param>
/// <param name="ignoreTimeScale">true 时不受 Time.timeScale 影响（游戏暂停仍继续淡变）</param>
UniTask FadeBGM(float targetVolume, float duration, CancellationToken token = default, bool ignoreTimeScale = true);

/// <summary>背景音乐淡出并停止</summary>
/// <param name="duration">淡变时长（秒）</param>
/// <param name="token">取消令牌</param>
/// <param name="ignoreTimeScale">true 时不受 Time.timeScale 影响（游戏暂停仍继续淡变）</param>
UniTask FadeOutBGM(float duration, CancellationToken token = default, bool ignoreTimeScale = true);

/// <summary>淡入淡出 AudioSource 音量</summary>
/// <param name="source">目标播放器</param>
/// <param name="from">起始音量</param>
/// <param name="to">目标音量</param>
/// <param name="duration">淡变时长（秒）</param>
/// <param name="token">取消令牌</param>
/// <param name="ignoreTimeScale">true 时不受 Time.timeScale 影响（游戏暂停仍继续淡变）</param>
UniTask FadeVolume(AudioSource source, float from, float to, float duration, CancellationToken token = default, bool ignoreTimeScale = true);
```

---

## 音量与混音器

- **主音量**走 Master 总线：`dB = 20 * log10(volume)`，静音时为 `-80dB`。
- **BGM / 音效音量**只写 `AudioSource.volume`，不再写 MixerGroup——避免同一音量同时经 Mixer dB 与 `AudioSource.volume` 应用导致听感约为 `volume²`。
- `SetAudioMixer` 后按组名定位 BGM / Effect 通道；组缺失时返回 `null` 并告警。
- 音量默认值经偏好系统持久化，退出时由偏好系统落盘；设置服务切换会重载已保存值。

## 边界与注意

> `PlayLoopEffect` 返回 `AudioSource`，调用方需持有并主动 `StopLoopEffect(source)`。

- `OpenDebug` 控制警告日志；URL 播放依赖 `IAudioClipLoader`，离线场景建议预加载片段。
- `WaitEffectComplete` 对循环音效立即返回；取消等待只结束 `await`，不停止音效本身。
- `PlayBGM` / `PlayBGMFromUrl` 是同步引爆、`PlayBGMAsync` / `PlayBGMFromUrlAsync` 可等待加载完成。
