/*
 * ================================================
 * Describe:      默认资产管理器 —— 基于 Resources API
 * Author:        Alvin8412
 * CreationTime:  2026-05-01 21:26:21
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 10:45:00
 * ScriptVersion: 0.4
 * ===============================================
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 默认资产管理器 —— 基于 Unity Resources API
    /// <para>Default asset manager implementation using Unity's Resources API</para>
    /// </summary>
    public class DefaultAssetsSystem : IAssetsSystem
    {
        public AssetsSystemType SystemType => AssetsSystemType.Default;
        public bool OpenDebug { get; set; }

        // 本实现基于 Resources，LoadFromPackage 忽略包名直接转发到 Load(path)，缓存按 (path, 类型)。
        // 故所有包名都归一为空串，与门面引用计数键保持一致。
        // So all package names normalize to an empty string, matching the facade ref-count key
        public string NormalizePackageName(string packageName) => string.Empty;

        // 缓存键：同一路径的 Texture2D 与 Sprite 是不同对象，必须分类型缓存
        // Cache key: a Texture2D and a Sprite at the same path are different objects and must be cached separately by type
        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            // 资源路径 / Asset path
            private readonly string _path;
            // 资源类型 / Asset type
            private readonly Type _type;

            public CacheKey(string path, Type type)
            {
                _path = path;
                _type = type;
            }

            public bool Equals(CacheKey other) =>
                string.Equals(_path, other._path, StringComparison.Ordinal) && _type == other._type;

            public override bool Equals(object obj) => obj is CacheKey other && Equals(other);

            public override int GetHashCode() =>
                ((_path != null ? _path.GetHashCode() : 0) * 397) ^ (_type != null ? _type.GetHashCode() : 0);
        }

        /// <summary>已加载资源缓存（key = 路径 + 类型）<para>Loaded asset cache (key = path + type)</para></summary>
        private Dictionary<CacheKey, Object> _assetsDictionary;

        public async UniTask Initialize()
        {
            await UniTask.CompletedTask;
            _assetsDictionary = new Dictionary<CacheKey, Object>();
            Log("DefaultAssetsSystem initialized.");
        }

        public async UniTask Destroy()
        {
            await ReleaseAll();
            await CleanupUnusedAssets();
            _assetsDictionary = null;
            Log("DefaultAssetsSystem destroyed.");
        }

        public T Load<T>(string path) where T : Object
        {
            // 初始化未完成或已 Destroy 时字典为 null，直接访问会 NRE
            if (_assetsDictionary == null)
            {
                Error($"Load called before initialization or after destroy: {path}");
                return null;
            }

            var key = new CacheKey(path, typeof(T));
            if (_assetsDictionary.TryGetValue(key, out var assetsObject))
            {
                // C03-28：缓存对象可能已被外部卸载成 fake-null —— 死条目不移除的话，
                // 此后每次 Load 都命中死条目永远失败。命中即校验，失效则移除后走重新加载。
                if (assetsObject == null)
                {
                    _assetsDictionary.Remove(key);
                    Log($"Cache entry for '{path}' was destroyed externally, reloading.");
                }
                else
                {
                    return assetsObject as T;
                }
            }

            T asset = Resources.Load<T>(path);
            if (asset == null)
            {
                Error($"Failed to load: {path}");
                return null;
            }

            _assetsDictionary[key] = asset;
            Log($"Loaded: {path}");
            return asset;
        }

        public async UniTask<T> LoadAsync<T>(string path, CancellationToken token = default) where T : Object
        {
            if (_assetsDictionary == null)
            {
                Error($"LoadAsync called before initialization or after destroy: {path}");
                return null;
            }

            var key = new CacheKey(path, typeof(T));
            if (_assetsDictionary.TryGetValue(key, out var existing))
            {
                // C03-28：异步路径与同步路径同规则——命中死条目（fake-null）先移除再重新加载
                if (existing == null)
                {
                    _assetsDictionary.Remove(key);
                    Log($"Cache entry for '{path}' was destroyed externally, reloading async.");
                }
                else
                {
                    return existing as T;
                }
            }

            var asyncOp = Resources.LoadAsync<T>(path);
            // 尊重调用方取消，避免取消后仍继续加载并写入缓存
            await asyncOp.ToUniTask(cancellationToken: token);

            if (asyncOp.asset == null)
            {
                Error($"Failed to load async: {path}");
                return null;
            }

            // 二次检查：await 期间可能已被并发调用填充，复用已有结果避免覆盖与句柄泄漏
            if (_assetsDictionary.TryGetValue(key, out var concurrent))
                return concurrent as T;

            _assetsDictionary[key] = asyncOp.asset;
            Log($"Loaded async: {path}");
            return asyncOp.asset as T;
        }

        public T LoadFromPackage<T>(string packageName, string path) where T : Object => Load<T>(path);

        public async UniTask<T> LoadAsyncFromPackage<T>(string packageName, string path,
            CancellationToken token = default) where T : Object => await LoadAsync<T>(path, token);

        public async UniTask Release(string packageName, string path, Type assetType)
        {
            await UniTask.CompletedTask;
            // 与 Load / LoadAsync / ReleaseAll 一致：Destroy 后字典为 null，直接访问会 NRE
            if (_assetsDictionary == null)
            {
                Error($"Release called before initialization or after destroy: {path}");
                return;
            }

            var key = new CacheKey(path, assetType);
            ReleaseHelper(key);
            _assetsDictionary.Remove(key);
            Log($"Released: {path} ({assetType?.Name})");
        }

        public async UniTask ReleaseAll()
        {
            await UniTask.CompletedTask;
            if (_assetsDictionary == null)
                return;

            foreach (var kvp in _assetsDictionary)
                ReleaseObject(kvp.Value);

            _assetsDictionary.Clear();
            Log("All assets released.");
        }

        public async UniTask CleanupUnusedAssets()
        {
            await Resources.UnloadUnusedAssets();
            Log("Unused assets cleaned up.");
        }

        // 释放助手：跳过 GameObject 和 Component（避免销毁场景中的实例），其余调用 Resources.UnloadAsset
        // Release helper: skips GameObject and Component (to avoid destroying scene instances), calling Resources.UnloadAsset for the rest
        private void ReleaseHelper(CacheKey key)
        {
            if (!_assetsDictionary.TryGetValue(key, out var assetsObject))
                return;
            ReleaseObject(assetsObject);
        }

        // 释放单个资源对象（跳过 GameObject/Component） / Releases one asset object (skips GameObject/Component)
        private void ReleaseObject(Object assetsObject)
        {
            // GameObject / Component 实例可能仍在场景中引用，跳过 UnloadAsset
            if (assetsObject is GameObject or Component)
                return;
            Resources.UnloadAsset(assetsObject);
        }

        // 内部日志（受 OpenDebug 控制） / Internal logging (gated by OpenDebug)
        private void Log(string msg)
        {
            if (OpenDebug) D.Log($"[ DefaultAssetsSystem ] {msg}");
        }

        // 内部错误日志 / Internal error log
        private void Error(string msg) => D.Error($"[ DefaultAssetsSystem ] {msg}");
    }
}