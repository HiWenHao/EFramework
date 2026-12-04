/*
 * ================================================
 * Describe:      默认音频加载器：按名走 AssetsManager，按 URL 走 UnityWebRequestMultimedia。
 * Author:        Alvin8412
 * CreationTime:  2026-11-13 11:20
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-13 11:20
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
        // 共享运行时上下文，仅用于输出加载警告
        private AudioContext _context;

        // 托管的资源句柄：clip 由上层 cache 长期持有，句柄随本 loader 生命周期统一释放
        private readonly Dictionary<string, System.IDisposable> _handles = new();

        public void Initialize(AudioContext context) => _context = context;

        public void Dispose()
        {
            _context = null;
            foreach (var handle in _handles.Values)
                handle.Dispose();
            _handles.Clear();
        }

        public async UniTask<AudioClip> LoadAsync(string key, CancellationToken token)
        {
            // AudioPath 来自 core 的 AppConstConfig（默认 "Sources/"），不是业务工程常量。
            // 但 EFC.Projects/AppConst 可能尚未加载，加 null 兜底避免 NRE。
            string audioPath = EFC.Projects?.AppConst?.AudioPath ?? "Sources/";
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