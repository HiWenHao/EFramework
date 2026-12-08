/*
 * ================================================
 * Describe:      默认音频加载器：按名走 AssetsManager，按 URL 走 UnityWebRequestMultimedia。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 11:20
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 13:45:21
 * ScriptVersion: 1.0
 * ================================================
 */

using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EasyFramework.Managers.Assets;
using UnityEngine;
using UnityEngine.Networking;

namespace EasyFramework.Audio
{
    /// <summary>
    /// 默认音频加载器，按名走 AssetsManager、按 URL 走网络
    /// <para>Default clip loader using AssetsManager by key and network by URL</para>
    /// </summary>
    public sealed class DefaultAudioClipLoader : IAudioClipLoader
    {
        // 共享运行时上下文，仅用于输出加载警告 / Shared context, used only to emit load warnings
        private AudioContext _context;

        // 托管的资源句柄：clip 由上层 cache 长期持有，句柄随本 loader 生命周期统一释放
        // Managed asset handles: clips are held by the upper cache, handles are released with this loader
        private readonly Dictionary<string, System.IDisposable> _handles = new();

        // URL 音频缓存（含在飞任务）：同一 URL 并发只下载一次，避免重复 new AudioClip 持续泄漏
        // URL clip cache (including in-flight tasks): one download per URL, avoiding repeated AudioClip leaks
        private readonly Dictionary<string, UniTask<AudioClip>> _urlClips = new();

        // AudioPath 缺失时的兜底前缀（与 core AppConstConfig 默认值一致）
        // Fallback prefix when AudioPath is absent (matches the core AppConstConfig default)
        private const string DefaultAudioPath = "Sources/";

        public void Initialize(AudioContext context) => _context = context;

        public void Dispose()
        {
            _context = null;
            foreach (var handle in _handles.Values)
                handle.Dispose();
            _handles.Clear();
            foreach (var task in _urlClips.Values)
            {
                if (task.Status == UniTaskStatus.Succeeded)
                {
                    var clip = task.GetAwaiter().GetResult();
                    if (clip != null)
                        Object.Destroy(clip);
                }
            }
            _urlClips.Clear();
        }

        public void Unload(string keyOrUrl)
        {
            if (string.IsNullOrEmpty(keyOrUrl))
                return;

            // 资源键与 LoadAsync 内部 path 对齐（AudioPath 前缀 + 按实现归一），否则释放不到句柄
            string audioPath = EFC.Projects?.AppConst?.AudioPath ?? DefaultAudioPath;
            string path = AssetsManager.Instance.CurrentSystemType == AssetsSystemType.Default
                ? $"{audioPath}{keyOrUrl}"
                : keyOrUrl;
            if (_handles.TryGetValue(path, out var handle))
            {
                handle.Dispose();
                _handles.Remove(path);
            }

            if (_urlClips.TryGetValue(keyOrUrl, out var task))
            {
                if (task.Status == UniTaskStatus.Succeeded)
                {
                    var clip = task.GetAwaiter().GetResult();
                    if (clip != null)
                        Object.Destroy(clip);
                }
                _urlClips.Remove(keyOrUrl);
            }
        }

        public async UniTask<AudioClip> LoadAsync(string key, CancellationToken token)
        {
            // AudioPath 来自 core 的 AppConstConfig（默认 "Sources/"），不是业务工程常量。
            // 但 EFC.Projects/AppConst 可能尚未加载，加 null 兜底避免 NRE。
            string audioPath = EFC.Projects?.AppConst?.AudioPath ?? DefaultAudioPath;
            string path = AssetsManager.Instance.CurrentSystemType == AssetsSystemType.Default
                ? $"{audioPath}{key}"
                : key;

            var handle = await AssetsManager.Instance.LoadAsync<AudioClip>(path, token);
            if (handle == null)
                return null;

            // 必须在 await 成功返回后才释放旧句柄：若在 await 前释放，两个并发同 path 请求会各自释放同一个旧句柄，
            // 而先恢复者写入的新句柄会被后恢复者直接覆盖、泄漏引用计数。失败/取消不写缓存，也不影响在飞请求。
            if (_handles.TryGetValue(path, out var oldHandle) && !ReferenceEquals(oldHandle, handle))
                oldHandle.Dispose();
            _handles[path] = handle;
            return handle.Asset;
        }

        public async UniTask<AudioClip> LoadFromUrlAsync(string url, CancellationToken token)
        {
            // 命中缓存或在飞任务：await 同一个任务，避免并发重复下载/重复 new AudioClip
            if (_urlClips.TryGetValue(url, out var task))
            {
                var cached = await task;
                if (cached != null)
                    return cached;
                _urlClips.Remove(url);
            }

            task = DownloadUrlAsync(url, token);
            _urlClips[url] = task;
            return await task;
        }

        // 下载并解码网络音频，失败 / 取消返回 null 而非抛异常 / Download and decode remote audio; failures/cancel return null
        private async UniTask<AudioClip> DownloadUrlAsync(string url, CancellationToken token)
        {
            using (var request = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.UNKNOWN))
            {
                try
                {
                    await request.SendWebRequest().WithCancellation(token);
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        _context?.Warn?.Invoke($"网络音频加载失败 url={url} error={request.error}");
                        return null;
                    }

                    return DownloadHandlerAudioClip.GetContent(request);
                }
                catch (System.OperationCanceledException)
                {
                    return null;
                }
                catch (UnityWebRequestException e)
                {
                    _context?.Warn?.Invoke($"网络音频异常 url={url} error={e.Message}");
                    return null;
                }
            }
        }
    }
}