/*
 * ================================================
 * Describe:        ScrollListPro 分部类 — 对象池访问与管理
 * Author:          Alvin8412
 * CreationTime:    2026-11-26 15:40:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.1
 * ================================================
 */

using System.Runtime.CompilerServices;
using UnityEngine;

namespace EasyFramework.Ui
{
    public partial class ScrollListPro
    {
        // 对象池 ================================================================

        // OnCreate 已调用过的实例。用弱键表按 GameObject 记账：按 InstanceID 记账时，
        // 池销毁重建后 InstanceID 可能被复用，命中旧 ID 会让新实例永远收不到 OnCreate。
        private static readonly object OnCreateCalledSentinel = new();

        private ConditionalWeakTable<GameObject, object> _onCreateCalled = new();

        // ClearAll 会销毁对象池，旧实例全部失效：整表换新，避免旧条目随 GC 前一直挂着
        private void ResetOnCreateTracking() => _onCreateCalled = new ConditionalWeakTable<GameObject, object>();

        // 安全获取池管理器：框架未运行（未 Initialize 或正在 QuitGames）时短路返回 false，
        // 避免 Instance getter 打错误日志并返回 null；框架运行时走 Instance 触发按需创建
        // （PoolManager 是 [Manager] 按需单例，TryGetSingleton 只查注册表、不会创建）。 / (PoolManager is an on-demand [Manager] singleton; TryGetSingleton only queries the registry and never creates)
        private static bool TryGetPool(out PoolManager pool)
        {
            if (!EFC.IsRunning)
            {
                pool = null;
                return false;
            }

            pool = PoolManager.Instance;
            return pool != null;
        }

        // 初始化对象池 / Initialize the object pool
        private void InitPool()
        {
            if (_poolInitialized || itemPrefab == null) return;
            if (!TryGetPool(out var pool)) return; // 框架未运行，暂不建池，后续可重试

            _poolInitialized = true;

            float avgSize = _prefabDefaultSize > 0 ? _prefabDefaultSize : FallbackItemSize;
            _estimatedVisibleCount =
                Mathf.CeilToInt((_viewportSize + _viewportSize * ViewportEstimateFactor) / (avgSize + itemSpacing)) +
                (bufferCount + preCreateBuffer) * 2;

            int initial = Mathf.Max(poolPreAlloc, _estimatedVisibleCount);

            // 池的 max 是"最大空闲数"，预热被 Mathf.Min(initial, max) 截断：max 配小了，
            // 滚动时新增 item 拿不到实例（直接销毁+重建），虚拟滚动的复用收益就没了。
            if (poolMaxSize > 0 && poolMaxSize < _estimatedVisibleCount && !_poolSizeWarned)
            {
                _poolSizeWarned = true;
                D.Warning(
                    $"[ UiManager ] [ ScrollListPro ] 最大空闲数量 ({poolMaxSize}) 小于估算可视数量 ({_estimatedVisibleCount})，" +
                    "滚动时可能反复销毁/新建 item，请调大 Max Pool Size。");
            }

            pool.CreateGameObjectPool(itemPrefab, _contentRect, initial, poolMaxSize, poolIdleTimeout);
        }

        // 获取一个游戏物体 / Rent a GameObject
        private GameObject Rent()
        {
            if (!TryGetPool(out var pool)) return null;
            var go = pool.Spawn(itemPrefab);
            if (go != null)
            {
                go.transform.SetParent(_contentRect, false);
                go.SetActive(false);

                if (!_onCreateCalled.TryGetValue(go, out _))
                {
                    var item = go.GetComponent<IScrollProItem>();
                    if (item != null)
                    {
                        item.OnCreate(go.transform as RectTransform);
                        _onCreateCalled.Add(go, OnCreateCalledSentinel);
                    }
                }
            }

            return go;
        }

        // 回收一个游戏物体 / Recycle a GameObject
        private void Recycle(GameObject go)
        {
            if (go == null) return;
            if (!TryGetPool(out var pool)) return;
            pool.Despawn(go);
        }

        // 销毁对象池 / Destroy the object pool
        private void DestroyPool()
        {
            if (!_poolInitialized) return;
            _poolInitialized = false;
            if (!TryGetPool(out var pool)) return;
            pool.DestroyGameObjectPool(itemPrefab);
        }
    }
}