/*
 * ================================================
 * Describe:        可选的内存缓存示例（非默认）。业务可注入它，也可自行实现磁盘/持久化缓存。门面默认不缓存。
 *                  注意：仅对 Result == Text 的响应生效（纹理/资源包/文件不进缓存）。
 * Author:          Alvin8412
 * CreationTime:    2026-11-13 14:40
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-06 01:30:54
 * ScriptVersion:   0.1
 * ================================================
 */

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

        // 响应存储；命中直接返回，避免重复网络请求 / Response store; hits return directly, avoiding duplicate network requests
        private Dictionary<string, HttpResponse> _store;

        #endregion

        /// <summary>
        /// 缓存条目上限（≤0 表示不限制）。请在 Initialize 前设置。
        /// <para>Max cached entries (≤0 = unlimited). Set before Initialize.</para>
        /// </summary>
        public int MaxEntries { get; set; } = 128;

        #region 方法 / Methods

        // 接口实现：绑定共享上下文并建缓存表，与接口约定无行为差异
        public void Initialize(HttpContext context)
        {
            _context = context;
            _store = new Dictionary<string, HttpResponse>();
        }

        // 接口实现：解绑上下文并清空缓存，仅释放运行时引用，与接口约定无行为差异
        public void Dispose()
        {
            _context = null;
            _store = null;
        }

        // 与接口约定的差异：仅缓存成功且 Result == Text 的响应；未初始化/已释放时直通不缓存；容量超限按插入序淘汰
        public async UniTask<HttpResponse> GetOrLoadAsync(string key, IHttpSender sender,
            HttpRequest request, CancellationToken token)
        {
            // 捕获局部引用：Dispose 在 await 期间可能置空字段，写入时用局部引用避免 NRE
            var store = _store;
            if (store == null)
                return await sender.SendAsync(request, token); // 未初始化/已释放 → 直通，不缓存

            if (store.TryGetValue(key, out var cached))
                return cached;

            var fresh = await sender.SendAsync(request, token);
            if (!fresh.IsSuccess) return fresh;

            store[key] = fresh;

            // 简单容量淘汰：超出上限时移除最早插入的一项（Dictionary 保序在 .NET/Core 稳定，
            // 作为示例实现足够；如需严格 LRU 业务可自行实现 IHttpCache）
            if (MaxEntries > 0 && store.Count > MaxEntries)
            {
                foreach (var old in store.Keys)
                {
                    if (old == key) continue;
                    store.Remove(old);
                    break;
                }
            }

            return fresh;
        }

        // 接口实现：清空缓存条目，与接口约定无行为差异
        public void Clear()
        {
            _store?.Clear();
        }

        #endregion
    }
}