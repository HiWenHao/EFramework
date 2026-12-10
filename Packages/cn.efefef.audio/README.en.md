# EF.Audio

AudioMixer-based playback system: BGM / 2D / 3D effects, URL loading, persistent volume and mute.

---

## Core Concepts

`AudioManager` is the only public entry. It delegates playback requests to four replaceable services, while `AudioContext` holds volume, mute and event state.

- **Player** `IAudioPlayer`: defaults to `DefaultAudioPlayer`, managing actual BGM and effect playback.
- **Loader** `IAudioClipLoader`: defaults to `DefaultAudioClipLoader`, loading `AudioClip` by asset key or URL.
- **Cache** `IAudioClipCache`: optional, caches loaded clips to avoid repeated loads.
- **Settings** `IAudioSettings`: defaults to `DefaultAudioSettings`, persisting volume and mute through the preference system.

> Clips load from two sources: `AudioLoadKind.Asset` (asset name / address) and `AudioLoadKind.Url` (remote URL). A failed load returns `null`, a failed effect returns id `0`, no exception is thrown.

## Features

- **BGM**: `PlayBGM` / `PlayBGMAsync` / `PlayBGMFromUrl` / `PlayBGMFromUrlAsync`, with `StopBGM` / `PauseBGM` / `UnPauseBGM` / `FadeBGM` / `FadeOutBGM`.
- **Effects**: four playback paths — 2D / 3D / URL / `Immediate` sync handle, returning an effect id or `AudioSource`; looping effects return a player the caller must retain.
- **Volume**: three linear 0~1 levels (master / BGM / effect); master writes the Master bus in dB, BGM and effects write `AudioSource.volume` directly.
- **Replaceable services**: `Configure(AudioServices)` injects all four at once, or `SetPlayer` / `SetClipLoader` / `SetClipCache` / `SetSettings` replaces one.
- **Mixer integration**: `SetAudioMixer` injects the project AudioMixer; `AudioContext.FindGroup` locates a MixerGroup by name.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core` and `cn.efefef.preference`):

```json
"cn.efefef.audio": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.audio"
```

## Quick Start

```csharp
using EasyFramework.Audio;

AudioManager.Instance.PlayBGM("bgm_lobby");
uint id = await AudioManager.Instance.Play2DEffect("click");
AudioManager.Instance.StopEffect(id);
AudioManager.Instance.SetMasterVolume(0.8f);
```

---

## API Reference

Public members of `AudioManager`, signatures and comments organized from the source.

### Properties

```csharp
/// <summary>Get the current AudioMixer.</summary>
AudioMixer CurrentMixer { get; }

/// <summary>Is globally muted.</summary>
bool IsMuted { get; }

/// <summary>Audio system paused</summary>
bool IsPaused { get; }

/// <summary>Enable debug log</summary>
bool OpenDebug { get; set; }

/// <summary>Count of active effects</summary>
int ActiveEffectCount { get; }

/// <summary>Active clip loader.</summary>
IAudioClipLoader CurrentLoader { get; }

/// <summary>Active clip cache</summary>
IAudioClipCache CurrentCache { get; }

/// <summary>Active audio player.</summary>
IAudioPlayer CurrentPlayer { get; }

/// <summary>Active audio settings.</summary>
IAudioSettings CurrentSettings { get; }
```

### Service Injection

```csharp
/// <summary>Configure all four audio services at once</summary>
/// <param name="services">Services bundle</param>
void Configure(AudioServices services);

/// <summary>Restore all package defaults</summary>
void ResetToDefaults();

/// <summary>Replace the clip loader</summary>
/// <param name="loader">Downstream loader</param>
void SetClipLoader(IAudioClipLoader loader);

/// <summary>Replace the clip cache</summary>
/// <param name="cache">Cache implementation</param>
void SetClipCache(IAudioClipCache cache);

/// <summary>Replace the audio player</summary>
/// <param name="player">Player implementation</param>
void SetPlayer(IAudioPlayer player);

/// <summary>Replace the audio settings</summary>
/// <param name="settings">Settings implementation</param>
void SetSettings(IAudioSettings settings);
```

### Loading and Mixer

```csharp
/// <summary>Load an audio clip by asset key</summary>
/// <param name="key">Asset key</param>
/// <param name="token">Cancellation token</param>
/// <returns>Playable AudioClip, or null on failure</returns>
UniTask<AudioClip> LoadClipAsync(string key, CancellationToken token = default);

/// <summary>Load an audio clip by URL</summary>
/// <param name="url">Remote audio URL</param>
/// <param name="token">Cancellation token</param>
/// <returns>Playable AudioClip, or null on failure</returns>
UniTask<AudioClip> LoadClipFromUrlAsync(string url, CancellationToken token = default);

/// <summary>Set the main AudioMixer</summary>
/// <param name="newMixer">New main AudioMixer</param>
void SetAudioMixer(AudioMixer newMixer);

/// <summary>Set default BGM volume</summary>
/// <param name="volume">Volume (0~1)</param>
void SetDefaultBgmVolume(float volume);

/// <summary>Set default effect volume</summary>
/// <param name="volume">Volume (0~1)</param>
void SetDefaultEffectVolume(float volume);
```

### BGM

```csharp
/// <summary>Play BGM</summary>
/// <param name="clip">AudioClip to play</param>
/// <param name="isLoop">Whether to loop</param>
/// <param name="startTime">Start time in seconds</param>
void PlayBGM(AudioClip clip, bool isLoop = true, float startTime = 0f);

/// <summary>Play BGM by asset name</summary>
/// <param name="clipName">Asset name</param>
/// <param name="isLoop">Whether to loop</param>
/// <param name="startTime">Start time in seconds</param>
void PlayBGM(string clipName, bool isLoop = true, float startTime = 0f);

/// <summary>Play BGM by asset name, awaitable</summary>
/// <param name="clipName">Asset name</param>
/// <param name="isLoop">Whether to loop</param>
/// <param name="startTime">Start time in seconds</param>
/// <param name="token">Cancellation token</param>
UniTask PlayBGMAsync(string clipName, bool isLoop = true, float startTime = 0f, CancellationToken token = default);

/// <summary>Play BGM by URL</summary>
/// <param name="url">Remote audio URL</param>
/// <param name="isLoop">Whether to loop</param>
/// <param name="startTime">Start time in seconds</param>
void PlayBGMFromUrl(string url, bool isLoop = true, float startTime = 0f);

/// <summary>Play BGM by URL, awaitable</summary>
/// <param name="url">Remote audio URL</param>
/// <param name="isLoop">Whether to loop</param>
/// <param name="startTime">Start time in seconds</param>
/// <param name="token">Cancellation token</param>
UniTask PlayBGMFromUrlAsync(string url, bool isLoop = true, float startTime = 0f, CancellationToken token = default);

/// <summary>Stop BGM.</summary>
void StopBGM();

/// <summary>Pause BGM.</summary>
void PauseBGM();

/// <summary>Unpause BGM.</summary>
void UnPauseBGM();

/// <summary>Check if BGM with given name is playing.</summary>
/// <param name="clipName">Asset name</param>
/// <returns>Whether the condition holds</returns>
bool IsPlayingBGM(string clipName);
```

### Effects

```csharp
/// <summary>Play a 2D effect</summary>
/// <param name="clip">AudioClip to play</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure/cancellation</returns>
UniTask<uint> Play2DEffect(AudioClip clip, CancellationToken token = default, float startTime = 0f);

/// <summary>Play a 2D effect by asset name</summary>
/// <param name="clipName">Asset name</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure/cancellation</returns>
UniTask<uint> Play2DEffect(string clipName, CancellationToken token = default, float startTime = 0f);

/// <summary>Play a 3D effect</summary>
/// <param name="clip">AudioClip to play</param>
/// <param name="worldPos">World position</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure/cancellation</returns>
UniTask<uint> Play3DEffect(AudioClip clip, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>Play a 3D effect by asset name</summary>
/// <param name="clipName">Asset name</param>
/// <param name="worldPos">World position</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure/cancellation</returns>
UniTask<uint> Play3DEffect(string clipName, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>Play a 2D effect by URL</summary>
/// <param name="url">Remote audio URL</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure/cancellation</returns>
UniTask<uint> Play2DEffectFromUrl(string url, CancellationToken token = default, float startTime = 0f);

/// <summary>Play a 3D effect by URL</summary>
/// <param name="url">Remote audio URL</param>
/// <param name="worldPos">World position</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure/cancellation</returns>
UniTask<uint> Play3DEffectFromUrl(string url, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>Start a 2D effect and return its handle immediately; combine with WaitEffectComplete to await completion.</summary>
/// <param name="clip">AudioClip to play</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure</returns>
uint Play2DEffectImmediate(AudioClip clip, CancellationToken token = default, float startTime = 0f);

/// <summary>Start a 3D effect and return its handle immediately; combine with WaitEffectComplete to await completion.</summary>
/// <param name="clip">AudioClip to play</param>
/// <param name="worldPos">World position</param>
/// <param name="token">Cancellation token</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Effect id, or 0 on failure</returns>
uint Play3DEffectImmediate(AudioClip clip, Vector3 worldPos, CancellationToken token = default, float startTime = 0f);

/// <summary>Wait until the effect finishes; returns immediately if finished, unknown or looping. Cancelling only abandons the await, it does not stop the effect.</summary>
/// <param name="id">Effect id (from the Immediate variants)</param>
/// <param name="token">Cancellation token</param>
UniTask WaitEffectComplete(uint id, CancellationToken token = default);

/// <summary>Play a looping effect</summary>
/// <param name="clip">AudioClip to play</param>
/// <param name="is3D">Whether to play in 3D space</param>
/// <param name="pos">World position</param>
/// <param name="startTime">Start time in seconds</param>
/// <returns>Looping AudioSource, or null on failure</returns>
AudioSource PlayLoopEffect(AudioClip clip, bool is3D = false, Vector3 pos = default, float startTime = 0f);

/// <summary>Stop an effect by id.</summary>
/// <param name="id">Effect id</param>
void StopEffect(uint id);

/// <summary>Pause an effect by id.</summary>
/// <param name="id">Effect id</param>
void PauseEffect(uint id);

/// <summary>Unpause an effect by id.</summary>
/// <param name="id">Effect id</param>
UniTask UnPauseEffect(uint id);

/// <summary>Pause all effects.</summary>
void PauseAllEffect();

/// <summary>Unpause all paused effects.</summary>
UniTask UnPauseAllEffect();

/// <summary>Stop all effects</summary>
void StopAllEffects();

/// <summary>Stop the looping sound effect.</summary>
/// <param name="source">Looping AudioSource to stop.</param>
void StopLoopEffect(AudioSource source);

/// <summary>Check if any Effect with given name is playing.</summary>
/// <param name="clipName">Asset name</param>
/// <returns>Whether the condition holds</returns>
bool IsPlayingEffect(string clipName);
```

### Global Control and Volume

```csharp
/// <summary>Pause all audio</summary>
void PauseAll();

/// <summary>Unpause all audio.</summary>
UniTask UnPauseAll();

/// <summary>Stop all audio</summary>
void StopAll();

/// <summary>Set global mute.</summary>
/// <param name="mute">Whether to mute</param>
void SetMute(bool mute);

/// <summary>Set master volume</summary>
/// <param name="volume">Volume (0~1)</param>
void SetMasterVolume(float volume);

/// <summary>Set BGM volume</summary>
/// <param name="volume">Volume (0~1)</param>
void SetBgmVolume(float volume);

/// <summary>Set effect volume</summary>
/// <param name="volume">Volume (0~1)</param>
void SetEffectVolume(float volume);

/// <summary>Get master volume</summary>
/// <returns>Current volume (0~1)</returns>
float GetMasterVolume();

/// <summary>Get BGM volume</summary>
/// <returns>Current volume (0~1)</returns>
float GetBgmVolume();

/// <summary>Get effect volume</summary>
/// <returns>Current volume (0~1)</returns>
float GetEffectVolume();

/// <summary>Fade BGM to a target volume.</summary>
/// <param name="targetVolume">Target volume</param>
/// <param name="duration">Fade duration in seconds</param>
/// <param name="token">Cancellation token</param>
/// <param name="ignoreTimeScale">When true the fade ignores Time.timeScale (keeps fading while paused)</param>
UniTask FadeBGM(float targetVolume, float duration, CancellationToken token = default, bool ignoreTimeScale = true);

/// <summary>Fade out BGM and stop.</summary>
/// <param name="duration">Fade duration in seconds</param>
/// <param name="token">Cancellation token</param>
/// <param name="ignoreTimeScale">When true the fade ignores Time.timeScale (keeps fading while paused)</param>
UniTask FadeOutBGM(float duration, CancellationToken token = default, bool ignoreTimeScale = true);

/// <summary>Fade an AudioSource volume</summary>
/// <param name="source">Target AudioSource</param>
/// <param name="from">Starting volume</param>
/// <param name="to">Target volume</param>
/// <param name="duration">Fade duration in seconds</param>
/// <param name="token">Cancellation token</param>
/// <param name="ignoreTimeScale">When true the fade ignores Time.timeScale (keeps fading while paused)</param>
UniTask FadeVolume(AudioSource source, float from, float to, float duration, CancellationToken token = default, bool ignoreTimeScale = true);
```

---

## Volume and Mixer

- **Master volume** goes to the Master bus: `dB = 20 * log10(volume)`, `-80dB` when muted.
- **BGM / effect volume** writes only `AudioSource.volume`, not the MixerGroup — avoids applying the same volume through both Mixer dB and `AudioSource.volume` (perceived as `volume²`).
- After `SetAudioMixer`, BGM / Effect channels are located by group name; a missing group returns `null` with a warning.
- Default volumes persist through the preference system and are flushed on quit; switching the settings service reloads saved values.

## Boundaries and Notes

> `PlayLoopEffect` returns an `AudioSource`; the caller must retain it and call `StopLoopEffect(source)` explicitly.

- `OpenDebug` controls warning logs; URL playback depends on `IAudioClipLoader`, preload clips for offline scenarios.
- `WaitEffectComplete` returns immediately for looping effects; cancelling only ends the `await`, it does not stop the effect.
- `PlayBGM` / `PlayBGMFromUrl` fire synchronously; `PlayBGMAsync` / `PlayBGMFromUrlAsync` await loading.
