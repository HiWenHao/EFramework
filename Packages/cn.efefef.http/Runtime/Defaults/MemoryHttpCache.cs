/*
 * ================================================
 * Describe:        可选的内存缓存示例（非默认）。业务可注入它，也可自行实现磁盘/持久化缓存。门面默认不缓存。
 *                  注意：仅对 Result == Text 的响应生效（纹理/资源包/文件不进缓存）。
 * Author:          Alvin8412
 * CreationTime:    2026-11-13 14:40
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 11:38:28
 * ScriptVersion:   0.2
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace EasyFramework.Http
{
    /// <summary>
    /// 可选的内存缓存实现，供业务按需注入。门面默认不启用缓存（Cache = null 即直通）。
    /// <para>Optional in-memory cache for business injection. The facade defaults to no cache (Cache = null = passthrough).</para>
    /// </summary>
    public sealed class MemoryHttpCache : IHttpCache
    {
        #region 字段 / Fields

        // 共享运行时上下文 / Shared runtime context
        private HttpContext _context;

        // 响应存储；命中返回副本，避免重复网络请求 / Response store; hits return a copy, avoiding duplicate network requests
        private Dictionary<string, Entry> _store;

        // 缓存条目：响应 + 写入时刻（TTL 判定用）/ Cache entry: response plus the UTC write time used for TTL
        private sealed class Entry
        {
            public HttpResponse Response;
            public DateTime StoredAtUtc;
        }

        #endregion

        /// <summary>
        /// 缓存条目上限（≤0 表示不限制）。请在 Initialize 前设置。
        /// <para>Max cached entries (≤0 = unlimited). Set before Initialize.</para>
        /// </summary>
        public int MaxEntries { get; set; } = 128;

        /// <summary>
        /// 条目存活时间（≤0 表示永不过期，默认值，等价于旧行为）。超期条目在下次命中时移除并重新请求。
        /// <para>用 <see cref="DateTime.UtcNow"/> 计时，系统时钟被回拨会让条目提前或延后过期；
        /// 需要单调时钟请自行实现 <see cref="IHttpCache"/>。</para>
        /// <para>Entry time-to-live (≤0 = never expire, the default, matching the previous behavior).
        /// Expired entries are removed and re-requested on the next hit.
        /// Timed with <see cref="DateTime.UtcNow"/>, so system clock changes shift expiry.</para>
        /// </summary>
        public TimeSpan Ttl { get; set; } = TimeSpan.Zero;

        #region 方法 / Methods

        // 接口实现：绑定共享上下文并建缓存表，与接口约定无行为差异
        public void Initialize(HttpContext context)
        {
            _context = context;
            _store = new Dictionary<string, Entry>();
        }

        // 接口实现：解绑上下文并清空缓存，仅释放运行时引用，与接口约定无行为差异
        public void Dispose()
        {
            _context = null;
            _store = null;
        }

        // 与接口约定的差异：仅缓存成功且 Result == Text 的响应；未初始化/已释放时直通不缓存；容量超限按近似插入序淘汰；
        // 命中与写入后都返回浅拷贝，改返回值的字段不会污染缓存（Bytes 数组元素除外，见 Clone）
        // Differences from the interface contract: caches only successful Result == Text responses; passthrough when
        // uninitialized/disposed; evicts in approximate insertion order over capacity; returns a shallow copy on both
        // hit and store, so mutating returned fields cannot pollute the cache (Bytes elements excepted, see Clone)
        public async UniTask<HttpResponse> GetOrLoadAsync(string key, IHttpSender sender,
            HttpRequest request, CancellationToken token)
        {
            // 捕获局部引用：Dispose 在 await 期间可能置空字段，写入时用局部引用避免 NRE
            var store = _store;
            if (store == null)
                return await sender.SendAsync(request, token); // 未初始化/已释放 → 直通，不缓存

            if (store.TryGetValue(key, out var entry))
            {
                if (Ttl <= TimeSpan.Zero || DateTime.UtcNow - entry.StoredAtUtc < Ttl)
                    return Clone(entry.Response);

                store.Remove(key); // 超期 → 移除后重新请求 / Expired → drop and re-request
            }

            var fresh = await sender.SendAsync(request, token);
            if (!fresh.IsSuccess) return fresh;

            store[key] = new Entry { Response = fresh, StoredAtUtc = DateTime.UtcNow };

            // 近似插入序淘汰：Remove（超期 / 单条失效）腾出的槽位会被后续写入复用，
            // 枚举顺序因此不等于插入时间，淘汰的可能不是最早插入项。作为示例实现足够；
            // 需要严格 LRU 请自行实现 IHttpCache
            // Approximate insertion-order eviction: slots freed by Remove get reused by later writes, so
            // enumeration order is not insertion time and the evicted entry may not be the oldest.
            // Good enough for a sample; implement IHttpCache yourself for strict LRU
            if (MaxEntries > 0 && store.Count > MaxEntries)
            {
                foreach (var old in store.Keys)
                {
                    if (old == key) continue;
                    store.Remove(old);
                    break;
                }
            }

            return Clone(fresh);
        }

        //  浅拷贝：值字段与字符串逐字段复制，Bytes / Texture / Bundle 仍共享引用。
        //  Bytes 是公开字段，直接持有本缓存的调用方原地改写数组元素仍会污染缓存；克隆数组能让每次命中
        //  多付一份完整响应体内存，故不做。门面只把 GET/HEAD 的文本请求送进缓存，Unity 对象不会进缓存。
        //  Shallow copy: value fields and strings are copied; Bytes / Texture / Bundle stay shared.
        //  Callers holding this cache directly can still pollute it by writing Bytes elements in place; cloning
        //  the array would charge every hit a second full copy of the body, so it is deliberately not done
        private static HttpResponse Clone(HttpResponse source)
        {
            return new HttpResponse
            {
                IsSuccess = source.IsSuccess,
                StatusCode = source.StatusCode,
                Error = source.Error,
                Text = source.Text,
                Bytes = source.Bytes,
                Texture = source.Texture,
                Bundle = source.Bundle,
                SavePath = source.SavePath
            };
        }

        // 接口实现：清空缓存条目，与接口约定无行为差异
        public void Clear()
        {
            _store?.Clear();
        }

        /// <summary>
        /// 按缓存键失效单条条目（键由门面生成，业务通常改用 <see cref="Clear()"/> 全清）。
        /// <para>Invalidate one entry by cache key (keys are built by the facade; business code usually calls <see cref="Clear()"/>).</para>
        /// </summary>
        /// <param name="key">缓存键，null 时不做任何事<para>Cache key; null is a no-op</para></param>
        public void Clear(string key)
        {
            if (key != null)
                _store?.Remove(key);
        }

        #endregion
    }
}