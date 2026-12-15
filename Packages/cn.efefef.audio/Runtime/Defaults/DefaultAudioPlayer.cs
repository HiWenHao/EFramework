/*
 * ================================================
 * Describe:      默认音频播放器：AudioMixer 分组、对象池、2D/3D/循环音效、空闲回收。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 11:20
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-15 11:00:00
 * ScriptVersion: 1.0
 * ================================================
 */

using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.Audio
{
    /// <summary>
    /// 默认音频播放器，负责池化播放与空闲回收
    /// <para>Default audio player handling pooled playback and recycling</para>
    /// </summary>
    public sealed class DefaultAudioPlayer : IAudioPlayer, IAudioTickable
    {
        // 共享运行时上下文，由门面在 Initialize 时注入 / Shared context, injected by the facade during Initialize
        private AudioContext _context;

        // 音效 ID 自增计数器 / Auto-incrementing effect ID counter
        private uint _autoIncrementID;

        // 当前活动的音效列表，Tick 中回收播放完毕项 / Active effects, finished ones reclaimed in Tick
        private List<ActiveEffect> _activeEffects;

        // 音效 ID 到活动记录的映射，供按 ID 暂停 / 停止 / ID-to-effect map for pausing/stopping by id
        private Dictionary<uint, ActiveEffect> _activeEffectDict;

        // 音效对象池预制体 / Effect object-pool prefab
        private GameObject _effectPrefab;

        public int ActiveEffectCount => _activeEffects?.Count ?? 0;

        public AudioSource BgmSource => _context?.BgmSource;

        #region 生命周期

        public void Initialize(AudioContext context)
        {
            _context = context;
            _activeEffects = new List<ActiveEffect>();
            _activeEffectDict = new Dictionary<uint, ActiveEffect>();

            // 音效对象池根节点
            _context.EffectRoot = new GameObject("EffectRoot").transform;
            _context.EffectRoot.SetParent(_context.OwnerRoot);

            // BGM 专用播放器
            var bgmGo = new GameObject("BGM_Source");
            bgmGo.transform.SetParent(_context.EffectRoot);
            _context.BgmSource = bgmGo.AddComponent<AudioSource>();
            _context.BgmSource.outputAudioMixerGroup = _context.BgmGroup;
            _context.BgmSource.loop = true;
            _context.BgmSource.playOnAwake = false;

            _effectPrefab = CreateEffectPrefab();
            PoolManager.Instance.CreateGameObjectPool(_effectPrefab, _context.EffectRoot,
                _context.PrewarmCount, _context.MaxEffectPoolSize, _context.EffectIdleTimeout);

            _context.EffectGroupChanged += OnEffectGroupChanged;
            _context.MuteChanged += OnMuteChanged;
            _context.VolumeChanged += OnVolumeChanged;
        }

        public void Dispose()
        {
            if (_context != null)
            {
                _context.EffectGroupChanged -= OnEffectGroupChanged;
                _context.MuteChanged -= OnMuteChanged;
                _context.VolumeChanged -= OnVolumeChanged;
            }

            StopAllEffects();
            StopBGM();

            if (_activeEffects != null)
            {
                _activeEffects.Clear();
                _activeEffectDict.Clear();
            }

            if (_context != null && _context.BgmSource)
                Object.Destroy(_context.BgmSource.gameObject);

            // 池根与 EffectPrototype 都挂在 EffectRoot 下：必须先释放池再销毁层级，
            // 否则 _effectPrefab 会变成 fake-null，上面的 if 直接跳过，池条目与池根永久泄漏
            var poolManager = PoolManager.Instance;
            if (_effectPrefab && poolManager != null)
                poolManager.DestroyGameObjectPool(_effectPrefab);
            _effectPrefab = null;

            if (_context != null && _context.EffectRoot)
                Object.Destroy(_context.EffectRoot.gameObject);

            _activeEffects = null;
            _activeEffectDict = null;
            _context = null;
        }

        // 混音器更换后刷新全部输出组 / Refresh all output groups after the mixer changes
        private void OnEffectGroupChanged()
        {
            if (_context == null) return;
            if (_context.BgmSource)
                _context.BgmSource.outputAudioMixerGroup = _context.BgmGroup;
            if (_activeEffects == null) return;
            foreach (var effect in _activeEffects)
            {
                if (effect.Source)
                    effect.Source.outputAudioMixerGroup = _context.EffectGroup;
            }
        }

        // 静音变更后刷新已有播放器 / Refresh existing players after mute state changes
        private void OnMuteChanged()
        {
            if (_context == null) return;
            if (_context.BgmSource)
                _context.BgmSource.mute = _context.IsMuted;
            if (_activeEffects == null) return;
            foreach (var effect in _activeEffects)
            {
                if (effect.Source)
                    effect.Source.mute = _context.IsMuted;
            }
        }

        // BGM / 音效线性音量变更后刷新已有播放器，避免只有新播放的音频使用新音量。
        // AudioSource.volume 为线性 0~1，是 BGM/Effect 音量的唯一写入点；Mixer 只承担 Master 总线与静音。
        // Refresh existing players after linear volume changes so newly started audio is not the only one updated.
        // AudioSource.volume (linear 0~1) is the sole BGM/Effect volume write point; the mixer handles Master and mute.
        private void OnVolumeChanged()
        {
            if (_context == null) return;
            if (_context.BgmSource)
                _context.BgmSource.volume = _context.BgmVolume;
            if (_activeEffects == null) return;
            foreach (var effect in _activeEffects)
            {
                if (effect.Source)
                    effect.Source.volume = _context.EffectVolume;
            }
        }

        public void Tick(float elapse, float realElapse)
        {
            if (_activeEffects == null) return;
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                var effect = _activeEffects[i];
                if (effect.IsReleased) continue;
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }
                if (effect.IsPaused || effect.Source.loop || effect.Source.isPlaying) continue;
                effect.IsReleased = true;
                effect.CompletionSource?.TrySetResult();
                effect.CompletionSource = null;
                effect.Cancellation.Dispose();
                ReturnEffectToPool(effect.Source);
                _activeEffects.RemoveAt(i);
                _activeEffectDict.Remove(effect.ID);
            }
        }

        // F-309：Source 被外部 Destroy 成 fake-null 时统一移除条目。
        // Tick 与 StopEffect / PauseEffect / UnPauseEffect / PauseAllEffect / UnPauseAllEffect /
        // StopAllEffects / IsPlayingEffect / StopLoopEffect 共用——Destroy 之后、下一帧 Tick 之前的
        // 窗口内调这些 API，裸访问 effect.Source 会抛 MissingReferenceException。
        // 归还路径跳过 ReturnEffectToPool：物体已被销毁，无事可还。
        // 查询类 API（IsPlayingEffect / StopLoopEffect）也在这里清理是有意的：死条目只靠 Tick 清，
        // 一旦 Tick 当帧没跑就会堆积，且后续任何访问都可能撞上 fake-null。
        // CompletionSource 用 TrySetResult 而非 TrySetCanceled：被外部销毁的音效对 WaitEffectComplete
        // 而言算「已结束」，与 Tick 的既有语义一致（StopEffect 主动停止才走 TrySetCanceled）。
        private void RemoveDeadEffect(ActiveEffect effect)
        {
            effect.CompletionSource?.TrySetResult();
            effect.CompletionSource = null;
            effect.Cancellation.Dispose();
            _activeEffectDict.Remove(effect.ID);
            _activeEffects.Remove(effect);
        }

        #endregion

        #region 对象池辅助

        // 创建用于对象池的预制体 / Create the prefab used by the effect object pool
        private GameObject CreateEffectPrefab()
        {
            var go = new GameObject("EffectPrototype");
            go.transform.SetParent(_context.EffectRoot);
            var source = go.AddComponent<AudioSource>();
            source.outputAudioMixerGroup = _context.EffectGroup;
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            go.SetActive(false);
            return go;
        }

        // 从池中获取激活的 AudioSource / Spawn an active AudioSource from the pool
        private AudioSource GetEffectFromPool()
        {
            var go = PoolManager.Instance.Spawn(_effectPrefab);
            if (go)
            {
                var source = go.GetComponent<AudioSource>();
                // 池内对象可能丢失 AudioSource（如被外部销毁组件后归还）：
                // 若把 null 交给调用方，PlayEffect 会在 source.clip 处直接抛 MissingComponentException，
                // 且残缺对象留在池里会让后续每次播放都失败。这里跳过它并销毁，走 fallback 新建。
                if (source == null)
                {
                    D.Error("[ AudioSystem ] Pooled object is missing AudioSource, destroying and falling back.");
                    PoolManager.Instance.Despawn(go);
                    UnityEngine.Object.Destroy(go);
                }
                else
                {
                    ResetEffectSource(source);
                    return source;
                }
            }

            D.Error("[ AudioSystem ] Failed to get AudioSource from pool. Creating fallback.");
            var goFallback = new GameObject("EffectFallback");
            goFallback.transform.SetParent(_context.EffectRoot);
            var fallback = goFallback.AddComponent<AudioSource>();
            fallback.outputAudioMixerGroup = _context.EffectGroup;
            fallback.playOnAwake = false;
            return fallback;
        }

        // 归还音效播放器到对象池 / Return an effect player to the pool
        private void ReturnEffectToPool(AudioSource source)
        {
            if (!source || _context == null) return;
            source.Stop();
            source.gameObject.SetActive(false);
            PoolManager.Instance.Despawn(source.gameObject);
        }

        // 重置从池中取出的 AudioSource 状态 / Reset the state of a pooled AudioSource
        private void ResetEffectSource(AudioSource source)
        {
            if (!source || _context == null) return;
            source.Stop();
            source.clip = null;
            source.loop = false;
            source.spatialBlend = 0f;
            source.mute = false;
            source.volume = 1f;
            source.priority = 128;
            source.pitch = 1f;
            source.outputAudioMixerGroup = _context.EffectGroup;
            source.transform.localPosition = Vector3.zero;
            source.transform.localRotation = Quaternion.identity;
            source.transform.localScale = Vector3.one;
        }

        // 内部音效播放实现 / Internal effect playback implementation
        private ActiveEffect PlayEffect(AudioClip clip, bool loop, Vector3 pos, CancellationToken token,
            bool is3D, float startTime = 0f)
        {
            var source = GetEffectFromPool();

            if (token.IsCancellationRequested)
            {
                ReturnEffectToPool(source);
                return null;
            }

            source.clip = clip;
            source.loop = loop;

            if (is3D)
            {
                source.spatialBlend = 1f;
                source.transform.position = pos;
            }
            else
            {
                source.spatialBlend = 0f;
                source.transform.localPosition = Vector3.zero;
            }

            source.volume = _context.EffectVolume; // 线性 0~1，唯一音量写入点；Effect MixerGroup 不再叠加音量
            source.mute = _context.IsMuted;
            source.Play();
            source.time = Mathf.Clamp(startTime, 0f, clip.length);

            var effect = new ActiveEffect
            {
                ID = ++_autoIncrementID,
                IsPaused = false,
                IsReleased = false,
                Source = source,
                CompletionSource = null
            };

            if (!loop)
                effect.CompletionSource = new UniTaskCompletionSource();

            RegisterCancelCallback(effect, token);

            _activeEffects.Add(effect);
            _activeEffectDict.Add(effect.ID, effect);
            return effect;
        }

        // 注册取消回调 / Register the cancellation callback
        private void RegisterCancelCallback(ActiveEffect effect, CancellationToken token)
        {
            if (!token.CanBeCanceled) return;

            effect.Cancellation = token.RegisterWithoutCaptureExecutionContext(() =>
            {
                UniTask.Post(() =>
                {
                    if (effect.IsReleased) return;
                    effect.IsReleased = true;
                    effect.IsPaused = false;

                    effect.CompletionSource?.TrySetCanceled();
                    effect.CompletionSource = null;

                    if (effect.Source)
                    {
                        effect.Source.Stop();
                        ReturnEffectToPool(effect.Source);
                    }

                    _activeEffects.Remove(effect);
                    _activeEffectDict.Remove(effect.ID);
                    effect.Cancellation.Dispose();
                });
            });
        }

        #endregion

        #region BGM

        public void PlayBGM(AudioClip clip, bool loop, float startTime)
        {
            if (!clip || _context == null || !_context.BgmSource) return;
            var source = _context.BgmSource;
            if (source.clip == clip && source.isPlaying) return;

            source.clip = clip;
            source.loop = loop;
            // FadeOutBGM 会把 source.volume 淡到 0，若此处不恢复，之后所有 BGM 都无声。
            // 静音由 source.mute 与 mixer MasterVolume 保证，与 source.volume 无关，
            // 因此即使在静音态也必须恢复 volume（否则取消静音后永久无声）。
            // AudioSource.volume 为线性 0~1，是 BGM 音量的唯一写入点；BGM MixerGroup 只做总线路由，不再叠加音量。
            source.volume = _context.BgmVolume;
            source.Play();
            source.time = Mathf.Clamp(startTime, 0f, clip.length);
        }

        public void StopBGM()
        {
            if (_context != null && _context.BgmSource)
                _context.BgmSource.Stop();
        }

        public void PauseBGM()
        {
            if (_context != null && _context.BgmSource)
                _context.BgmSource.Pause();
        }

        public void UnPauseBGM()
        {
            if (_context != null && _context.BgmSource)
                _context.BgmSource.UnPause();
        }

        #endregion

        #region Effect

        public async UniTask<uint> Play2DEffect(AudioClip clip, CancellationToken token, float startTime)
        {
            if (!clip) return 0;
            var effect = PlayEffect(clip, false, Vector3.zero, token, is3D: false, startTime: startTime);
            if (null == effect) return 0;
            // 捕获局部引用：取消回调（UniTask.Post）会把 effect.CompletionSource 置 null，
            // 局部持有保证 await 针对本次的 CompletionSource，不受后续字段清空影响。
            var completion = effect.CompletionSource;
            if (completion != null)
            {
                try
                {
                    await completion.Task;
                }
                catch (System.OperationCanceledException)
                {
                    return 0;
                }
            }

            return effect.ID;
        }

        public async UniTask<uint> Play3DEffect(AudioClip clip, Vector3 worldPos, CancellationToken token,
            float startTime)
        {
            if (!clip) return 0;
            var effect = PlayEffect(clip, false, worldPos, token, is3D: true, startTime: startTime);
            if (null == effect) return 0;
            // 捕获局部引用：取消回调（UniTask.Post）会把 effect.CompletionSource 置 null，
            // 局部持有保证 await 针对本次的 CompletionSource，不受后续字段清空影响。
            var completion = effect.CompletionSource;
            if (completion != null)
            {
                try
                {
                    await completion.Task;
                }
                catch (System.OperationCanceledException)
                {
                    return 0;
                }
            }

            return effect.ID;
        }

        public uint Play2DEffectImmediate(AudioClip clip, CancellationToken token, float startTime)
        {
            if (!clip) return 0;
            var effect = PlayEffect(clip, false, Vector3.zero, token, is3D: false, startTime: startTime);
            return effect?.ID ?? 0;
        }

        public uint Play3DEffectImmediate(AudioClip clip, Vector3 worldPos, CancellationToken token,
            float startTime)
        {
            if (!clip) return 0;
            var effect = PlayEffect(clip, false, worldPos, token, is3D: true, startTime: startTime);
            return effect?.ID ?? 0;
        }

        public async UniTask WaitEffectComplete(uint id, CancellationToken token)
        {
            if (id == 0) return;
            if (!_activeEffectDict.TryGetValue(id, out var effect))
                return;

            var completion = effect.CompletionSource;
            if (completion == null)
                return; // 循环音效或已释放：无完成源可等待

            try
            {
                if (token.CanBeCanceled)
                    await completion.Task.AttachExternalCancellation(token);
                else
                    await completion.Task;
            }
            catch (System.OperationCanceledException)
            {
                // 调用方取消等待，不代表停止音效本身，按契约正常返回
            }
        }

        public AudioSource PlayLoopEffect(AudioClip clip, bool is3D, Vector3 pos, float startTime)
        {
            return !clip ? null : PlayEffect(clip, true, pos, CancellationToken.None, is3D, startTime).Source;
        }

        public void StopEffect(uint id)
        {
            if (!_activeEffectDict.TryGetValue(id, out var effect)) return;
            if (effect.IsReleased) return;
            if (!effect.Source)
            {
                RemoveDeadEffect(effect);
                return;
            }
            effect.IsReleased = true;
            effect.IsPaused = false;
            effect.Source.Stop();
            effect.CompletionSource?.TrySetCanceled();
            effect.CompletionSource = null;
            effect.Cancellation.Dispose();
            ReturnEffectToPool(effect.Source);
            _activeEffects.Remove(effect);
            _activeEffectDict.Remove(id);
        }

        public void PauseEffect(uint id)
        {
            if (!_activeEffectDict.TryGetValue(id, out var effect)) return;
            if (effect.IsReleased || effect.IsPaused) return;
            if (!effect.Source)
            {
                RemoveDeadEffect(effect);
                return;
            }
            effect.IsPaused = true;
            effect.Source.Pause();
        }

        public async UniTask UnPauseEffect(uint id)
        {
            if (!_activeEffectDict.TryGetValue(id, out var effect)) return;
            if (effect.IsReleased || !effect.IsPaused) return;
            if (!effect.Source)
            {
                RemoveDeadEffect(effect);
                return;
            }
            effect.Source.UnPause();
            await UniTask.Yield(PlayerLoopTiming.Update);
            if (!effect.IsReleased)
                effect.IsPaused = false;
        }

        public void PauseAllEffect()
        {
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                var effect = _activeEffects[i];
                if (effect.IsReleased || effect.IsPaused) continue;
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }
                effect.IsPaused = true;
                effect.Source.Pause();
            }
        }

        public async UniTask UnPauseAllEffect()
        {
            var toUnpause = new List<ActiveEffect>();
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                var effect = _activeEffects[i];
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }

                if (!effect.IsReleased && effect.IsPaused)
                    toUnpause.Add(effect);
            }

            foreach (var effect in toUnpause)
            {
                // 收集与使用之间若被插入 await，死条目就会重新变成裸访问；守卫保持与收集段一致
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }
                effect.Source.UnPause();
            }

            await UniTask.Yield(PlayerLoopTiming.Update);

            foreach (var effect in toUnpause)
            {
                if (!effect.IsReleased)
                    effect.IsPaused = false;
            }
        }

        public void StopAllEffects()
        {
            if (_activeEffects == null) return;
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                var effect = _activeEffects[i];
                if (effect.IsReleased) continue;
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }
                effect.IsReleased = true;
                effect.Source.Stop();
                effect.CompletionSource?.TrySetResult();
                effect.CompletionSource = null;
                effect.Cancellation.Dispose();
                ReturnEffectToPool(effect.Source);
                _activeEffects.RemoveAt(i);
                _activeEffectDict.Remove(effect.ID);
            }
        }

        public void StopLoopEffect(AudioSource source)
        {
            if (source == null || _activeEffects == null) return;
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                var effect = _activeEffects[i];
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }
                if (effect.Source != source) continue;
                StopEffect(effect.ID);
                break;
            }
        }

        #endregion

        #region 查询

        public bool IsPlayingBGM(string clipName)
        {
            if (_context == null || !_context.BgmSource) return false;
            var source = _context.BgmSource;
            return source.isPlaying && source.clip != null && source.clip.name == clipName;
        }

        public bool IsPlayingEffect(string clipName)
        {
            if (_activeEffects == null) return false;
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                var effect = _activeEffects[i];
                if (!effect.Source)
                {
                    RemoveDeadEffect(effect);
                    continue;
                }
                if (effect.Source.isPlaying && effect.Source.clip != null && effect.Source.clip.name == clipName)
                    return true;
            }

            return false;
        }

        #endregion
    }
}