/*
 * ================================================
 * Describe:      默认音频设置：音量、静音、混音器组、偏好持久化与淡入淡出。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 11:20
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 12:25:00
 * ScriptVersion: 1.0
 * ================================================
 */

using System.Threading;
using Cysharp.Threading.Tasks;
using EasyFramework.Preference;
using UnityEngine;
using UnityEngine.Audio;

namespace EasyFramework.Audio
{
    /// <summary>
    /// 默认音频设置实现，写入共享上下文并持久化
    /// <para>Default audio settings writing to the shared context and preferences</para>
    /// </summary>
    public sealed class DefaultAudioSettings : IAudioSettings
    {
        // 主混音器组名称 / Main mixer group name
        private const string MasterGroupName = "Master";

        // BGM 混音器组名称 / BGM mixer group name
        private const string BgmGroupName = "BGM";

        // 音效混音器组名称 / Effect mixer group name
        private const string EffectGroupName = "Effect";

        // 静音状态偏好键，与历史版本一致以保证升级不丢设置
        // Mute preference key, kept identical to legacy versions so upgrades retain settings
        private const string MuteKey = "Audio_Muted";

        // BGM 音量偏好键 / BGM volume preference key
        private const string BgmVolumeKey = "Audio_BGM_Volume";

        // 音效音量偏好键 / Effect volume preference key
        private const string EffectVolumeKey = "Audio_Effect_Volume";

        // 主音量偏好键 / Master volume preference key
        private const string MasterVolumeKey = "Audio_Master_Volume";

        // 共享运行时上下文，由门面在 Initialize 时注入 / Shared context, injected by the facade during Initialize
        private AudioContext _context;

        public bool IsMuted => _context is { IsMuted: true };

        public void Initialize(AudioContext context) => _context = context;

        public void Dispose() => _context = null;

        #region 音量与静音

        public void SetMute(bool mute)
        {
            if (_context == null) return;
            _context.IsMuted = mute;
            SetMixerVolume(_context.MasterGroup, mute ? -80f : ToDecibel(_context.MasterVolume));
            PreferenceManager.Instance.Set(MuteKey, mute);
            _context.NotifyMuteChanged();
        }

        public void SetMasterVolume(float volume)
        {
            if (_context == null) return;
            volume = Mathf.Clamp01(volume);
            _context.MasterVolume = volume;
            SetMixerVolume(_context.MasterGroup,
                _context.IsMuted ? -80f : ToDecibel(volume));
            PreferenceManager.Instance.Set(MasterVolumeKey, volume);
        }

        public void SetBgmVolume(float volume)
        {
            if (_context == null) return;
            volume = Mathf.Clamp01(volume);
            _context.BgmVolume = volume;
            // BGM 音量只通过 AudioSource.volume（线性）应用；不再写 BGM MixerGroup 的 dB，
            // 否则同一音量会被 dB(20*log10(v)) 与线性 v 各应用一次，听感约为 v²。
            _context.NotifyVolumeChanged();
            PreferenceManager.Instance.Set(BgmVolumeKey, volume);
        }

        public void SetEffectVolume(float volume)
        {
            if (_context == null) return;
            volume = Mathf.Clamp01(volume);
            _context.EffectVolume = volume;
            // 音效音量只通过 AudioSource.volume（线性）应用；Effect MixerGroup 只做总线路由，不再叠加 dB。
            _context.NotifyVolumeChanged();
            PreferenceManager.Instance.Set(EffectVolumeKey, volume);
        }

        public float GetMasterVolume() => _context?.MasterVolume ?? 1f;

        public float GetBgmVolume() => _context?.BgmVolume ?? 1f;

        public float GetEffectVolume() => _context?.EffectVolume ?? 1f;

        #endregion

        #region 混音器

        public void SetAudioMixer(AudioMixer mixer)
        {
            if (_context == null || mixer == _context.Mixer) return;

            _context.Mixer = mixer;
            _context.MasterGroup = AudioContext.FindGroup(mixer, MasterGroupName, _context.Warn);
            _context.BgmGroup = AudioContext.FindGroup(mixer, BgmGroupName, _context.Warn);
            _context.EffectGroup = AudioContext.FindGroup(mixer, EffectGroupName, _context.Warn);

            // 新混音器不继承旧的分贝值，需按当前状态重设一次。
            // 只有 Master 走 Mixer 总线；BGM / Effect 音量由 AudioSource.volume（线性）承载，
            // 不写对应 MixerGroup 参数，避免与 source.volume 叠加导致听感约为 volume²。
            SetMixerVolume(_context.MasterGroup,
                _context.IsMuted ? -80f : ToDecibel(_context.MasterVolume));

            _context.NotifyEffectGroupChanged();
        }

        // 设置混音器组音量（分贝）/ Set a mixer group's volume in decibels
        private void SetMixerVolume(AudioMixerGroup group, float db)
        {
            if (_context == null || !_context.Mixer || !group)
                return;

            // parameter = group.name + "Volume"（当前只有 Master 总线使用，如 MasterVolume）。
            // SetFloat 在参数不存在时返回 false 且不抛异常，原实现忽略返回值导致 mixer 参数名
            // 不匹配时音量设置静默失效；这里显式告警，让配置错误立即暴露。
            string parameter = group.name + "Volume";
            if (!_context.Mixer.SetFloat(parameter, db))
                _context.Warn?.Invoke(
                    $"[Audio] Mixer parameter '{parameter}' not found. Expose it in AudioMixer or volume changes will be ignored.");
        }

        // 线性值转分贝：dB = 20 * log10(linear)。仅用于 Master 总线与静音（-80dB），
        // BGM / Effect 音量保持线性直接写入 AudioSource.volume，不做二次换算。
        // Linear to decibels: dB = 20 * log10(linear), used only for the Master bus and mute (-80dB).
        // BGM / Effect volumes stay linear and are written straight to AudioSource.volume.
        private static float ToDecibel(float linear)
        {
            return linear <= 0.0001f ? -80f : 20f * Mathf.Log10(linear);
        }

        #endregion

        #region 持久化

        public void Load()
        {
            if (_context == null) return;
            var preference = PreferenceManager.Instance;
            float master = preference.Get(MasterVolumeKey, 1f);
            float bgm = preference.Get(BgmVolumeKey, _context.DefaultBgmVolume);
            float effect = preference.Get(EffectVolumeKey, _context.DefaultEffectVolume);
            bool muted = preference.Get(MuteKey, false);

            SetMasterVolume(master);
            SetBgmVolume(bgm);
            SetEffectVolume(effect);
            if (muted) SetMute(true);
        }

        public void Save()
        {
            if (_context == null) return;
            var preference = PreferenceManager.Instance;
            preference.Set(MasterVolumeKey, _context.MasterVolume);
            preference.Set(BgmVolumeKey, _context.BgmVolume);
            preference.Set(EffectVolumeKey, _context.EffectVolume);
            preference.Set(MuteKey, _context.IsMuted);
            preference.Flush();
        }

        #endregion

        #region 淡入淡出

        public async UniTask FadeBGM(float targetVolume, float duration, CancellationToken token,
            bool ignoreTimeScale = true)
        {
            if (_context == null || !_context.BgmSource) return;
            float start = _context.BgmSource.volume;
            await FadeVolume(_context.BgmSource, start, targetVolume, duration, token, ignoreTimeScale);
        }

        public async UniTask FadeOutBGM(float duration, CancellationToken token, bool ignoreTimeScale = true)
        {
            if (_context == null || !_context.BgmSource) return;
            var source = _context.BgmSource;

            var clipAtStart = source.clip;
            float from = source.volume;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                // V2-NEW-02：淡变期间 BGM 源可能被 Quit/业务 Destroy 成 fake-null，
                // 下面 .clip/.volume 裸访问会抛 MissingReferenceException。与 FadeVolume 入口守卫同口径
                if (!source) return;
                if (source.clip != clipAtStart) return;
                elapsed += ignoreTimeScale ? Time.unscaledDeltaTime : Time.deltaTime;
                source.volume = Mathf.Lerp(from, 0f, elapsed / duration);
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }

            // 循环最后一次 await 之后源仍可能被销毁，收尾前再判一次
            if (!source) return;
            if (source.clip != clipAtStart) return;
            source.Stop();
            source.volume = 0f;
        }

        public async UniTask FadeVolume(AudioSource source, float from, float to, float duration,
            CancellationToken token, bool ignoreTimeScale = true)
        {
            if (!source) return;

            if (duration <= 0f)
            {
                source.volume = to;
                return;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                // V2-NEW-02 同源：入口守卫挡不住 await 期间 source 被销毁，循环内每次都复检
                if (!source) return;
                elapsed += ignoreTimeScale ? Time.unscaledDeltaTime : Time.deltaTime;
                source.volume = Mathf.Lerp(from, to, elapsed / duration);
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }

            if (!source) return;
            source.volume = to;
        }

        #endregion
    }
}