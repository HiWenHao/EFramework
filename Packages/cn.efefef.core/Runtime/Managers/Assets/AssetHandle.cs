/*
 * ================================================
 * Describe:      资源加载句柄 —— 一次加载的唯一释放凭证
 * Author:        Alvin5100
 * CreationTime:  2026-11-18 15:32:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:48:21
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Threading;

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 资源加载句柄 —— 持有一次加载的引用，Dispose 即释放该引用。
    /// 幂等（Interlocked 保证并发 Dispose 只触发一次释放）；句柄状态读写线程安全，但释放会在调用线程
    /// 触发 Unity 卸载接口，须在主线程 Dispose。资源必须经 <see cref="Asset"/> 访问。
    /// <para>Asset load handle — holds one reference to a load; disposing releases that reference.
    /// Idempotent (Interlocked); state access is thread-safe, but disposal synchronously invokes Unity unload
    /// on the calling thread — dispose on the main thread. Access the asset only via <see cref="Asset"/>.</para>
    /// </summary>
    /// <typeparam name="T">资源类型<para>Asset type</para></typeparam>
    public sealed class AssetHandle<T> : IDisposable where T : UnityEngine.Object
    {
        // 所属门面，Dispose 时回查释放
        // Owning facade; Dispose calls back into it for release
        private readonly AssetsManager _owner;

        // 资源包名（默认包为 null）
        // Asset package name (null for the default package)
        private readonly string _packageName;

        // 资源路径
        // Asset path
        private readonly string _path;

        // 持有的资源，Dispose 后置 null
        // Held asset; set to null on Dispose
        private T _asset;

        // 是否已释放：0=有效，1=已释放
        // Disposal flag: 0 = valid, 1 = disposed
        private int _disposed;

        // 创建时的资源代际：ReleaseAll 会递增门面代际，旧句柄 Dispose 时据此跳过计数扣减，
        // 避免误释放 ReleaseAll 期间新加载的同 key 资源。
        // Avoids mistakenly releasing same-key assets loaded during ReleaseAll
        private readonly int _generation;

        internal AssetHandle(AssetsManager owner, string packageName, string path, T asset, int generation)
        {
            _owner = owner;
            _packageName = packageName;
            _path = path;
            _asset = asset;
            _generation = generation;
        }

        /// <summary>
        /// 持有的资源；已释放返回 null
        /// <para>The held asset; null if disposed</para>
        /// </summary>
        public T Asset => Volatile.Read(ref _disposed) == 0 ? _asset : null;

        /// <summary>
        /// 句柄是否有效（未释放且资源非空）
        /// <para>Whether the handle is valid (not disposed and asset present)</para>
        /// </summary>
        public bool IsValid => Volatile.Read(ref _disposed) == 0 && _asset != null;

        /// <summary>
        /// 释放该句柄持有的引用；幂等，释放动作在调用线程触发 Unity 卸载接口，须在主线程调用
        /// <para>Release the reference held by this handle; idempotent, invokes Unity unload on the calling thread — call on the main thread</para>
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _asset = null;
            _owner.ReleaseInternal(_packageName, _path, typeof(T), _generation);
        }
    }
}