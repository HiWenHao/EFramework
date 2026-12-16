/*
 * ================================================
 * Describe:        GameObject 对象池，支持空闲超时自动销毁。
 * Author:          Alvin5100
 * CreationTime:    2026-04-30 14:22:56
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 10:45:00
 * ScriptVersion:   0.3
 * ================================================
 */

#if UNITY_EDITOR || DEVELOPMENT_BUILD
#define POOL_DEBUG
#endif

using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EasyFramework.Pool
{
    /// <summary>
    /// GameObject 对象池，实现 IPool(GameObject)  和 IClearablePool。
    /// <para>GameObject pool implementing IPool(GameObject) and IClearablePool</para>
    /// </summary>
    public sealed class GameObjectPool : IGameObjectPool
    {
        // 池是否已被销毁（防止继续操作） / Whether the pool has been disposed (prevents further operations)
        private bool _disposed;
        // 占用者已全部释放，等待活跃对象归零后销毁 / All consumers released; awaits zero active objects before disposal
        private bool _releaseRequested;
        // 当前占用该池的消费者数量 / Number of consumers currently retaining this pool
        private int _retainCount;

        // 总存活对象数（包括激活和未激活） / Total live objects (active and inactive)
        private int _aliveCount;
        // 当前激活对象数 / Currently active object count
        private int _activeCount;

        // 闲置超时秒数（>0 启用，<=0 禁用） / Idle timeout in seconds (>0 enables, <=0 disables)
        private readonly float _idleTimeout;

        // 池中对象的父节点 / Parent node of pooled objects
        private Transform _root;
        // 共享时使用的全局根节点，由管理器注入 / Global root used when shared, injected by the manager
        private Transform _sharedRoot;
        // 原始预制体 / Original prefab
        private readonly GameObject _prefab;

        // 最大空闲对象数量（超过则直接销毁） / Max idle count (excess objects are destroyed)
        private readonly int _maxSize;
        // 空闲对象栈 / Idle object stack
        private readonly Stack<PooledObject> _stack;

        // 临时保存列表 / Temporary keep list
        private readonly List<PooledObject> _tempKeepList;

        // 当前激活对象集合：外部 Destroy 不会经过 Recycle，释放时以此剔除 fake-null 并校正计数
        // Active object set: external Destroy bypasses Recycle, so this set removes fake-nulls and corrects counts on release
        private readonly HashSet<PooledObject> _active = new();

#if POOL_DEBUG
        // 调试用：记录池中空闲对象（用于重复回收检测） / Debug only: tracks idle objects for duplicate-recycle detection
        private readonly HashSet<PooledObject> _pooledSet = new();
#endif
        /// <summary>
        /// 池是否未被销毁（可用状态）。
        /// <para>Whether the pool is not disposed (available).</para>
        /// </summary>
        public bool IsAlive => !_disposed;

        /// <summary>
        /// 是否已请求释放、正在等待活跃对象归零（此状态下池仍可用）。
        /// <para>Whether a release has been requested and the pool awaits zero active objects
        /// (the pool is still usable in this state).</para>
        /// </summary>
        public bool IsReleasePending => _releaseRequested && !_disposed;

        /// <summary>
        /// 当前占用该池的消费者数量。
        /// <para>Number of consumers currently retaining this pool.</para>
        /// </summary>
        public int RetainCount => _retainCount;

        /// <summary>
        /// 池的原始预制体。
        /// <para>The original prefab of this pool.</para>
        /// </summary>
        public GameObject Prefab => _prefab;

        // 接口实现：是否开启调试日志，与接口约定无行为差异（泄漏跟踪仅在 POOL_DEBUG 下生效）
        // Interface implementation of the debug-log switch; no behavioral difference (leak tracking only active under POOL_DEBUG)
        public bool OpenDebug { get; set; }
        
        // 接口实现：空闲对象数量，与接口约定无行为差异
        // Interface implementation of idle object count; no behavioral difference
        public int Count => _stack.Count;

        // 接口实现：当前激活的对象数量，与接口约定无行为差异
        // Interface implementation of active object count; no behavioral difference
        public int ActiveCount => _activeCount;

        // 接口实现：总存活对象数量（激活 + 池中闲置），与接口约定无行为差异
        // Interface implementation of total live count (active + idle); no behavioral difference
        public int TotalCount => _aliveCount;

        /// <summary>
        /// 池真正销毁时触发，参数为池自身，供管理器摘除注册表条目。
        /// <para>Raised when the pool is actually disposed; the argument is the pool itself,
        /// allowing the manager to drop its registry entry.</para>
        /// </summary>
        public event Action<GameObjectPool> Disposed;

        /// <summary>
        /// 构造函数，创建并预热池。
        /// <para>Constructor, creates and preheats the pool.</para>
        /// </summary>
        /// <param name="prefab">预制体 Prefab</param>
        /// <param name="initial">初始预热数量
        /// <para>Initial preheating quantity</para></param>
        /// <param name="max">最大空闲数量（≤0 表示无上限）
        /// <para>Maximum idle quantity (≤ 0 indicates no limit)</para></param>
        /// <param name="parent">池对象根节点的父节点
        /// <para>The parent node of the root node of the pool object</para></param>
        /// <param name="idleTimeout">空闲超时销毁时间（秒），≤0 表示不启用
        /// <para>Idle timeout destruction time (seconds), ≤ 0 indicates that it is not enabled.</para></param>
        public GameObjectPool(GameObject prefab, int initial, int max, Transform parent, float idleTimeout = -1f)
        {
            _prefab = prefab;
            _maxSize = max > 0 ? max : int.MaxValue;
            
            _idleTimeout = idleTimeout > 0f ? idleTimeout : -1f;   // -1 表示禁用

            if (initial <= 0)
                D.Warning($"[Pool] initial={initial} is invalid, falling back to 4 for {prefab.name}.");
            int init = Mathf.Min(initial > 0 ? initial : 4, _maxSize);
            _stack = new Stack<PooledObject>(init);
            _tempKeepList = new List<PooledObject>();

            // 为这个池创建一个独立的根节点，方便管理。
            // parent 为 null 时根节点会留在场景根下、切场景即被销毁；直接在池内部构造（未经 PoolManager
            // 设置共享根）时须自行常驻，避免池中空闲对象随场景卸载丢失。
            _root = new GameObject($"{prefab.name}_Pool").transform;
            if (parent)
                _root.SetParent(parent, false);
            else
                UnityEngine.Object.DontDestroyOnLoad(_root.gameObject);

            Prewarm(init);
        }

        #region 公共函数

        /// <summary>
        /// 设置共享根节点：池被第二个及以上消费者占用时，根节点会迁到该节点下，避免随任一消费者的层级被销毁。
        /// <para>Set the shared root: once a second consumer retains the pool, the root node is moved under it
        /// so it no longer dies with any single consumer's hierarchy.</para>
        /// </summary>
        /// <param name="sharedRoot">全局共享根节点
        /// <para>Global shared root</para></param>
        public void SetSharedRoot(Transform sharedRoot)
        {
            _sharedRoot = sharedRoot;

            if (_retainCount > 1)
                MoveRootToSharedRoot();
        }

        // 接口实现：预创建指定数量的对象压入空闲栈，与接口约定无行为差异（已销毁的池告警并忽略）
        // Interface implementation of prewarming; no behavioral difference (disposed pools warn and ignore)
        public void Prewarm(int count)
        {
            if (_disposed)
            {
                if (OpenDebug) Warning($"[Pool] Cannot Prewarm on disposed pool: {_prefab.name}");
                return;
            }

            for (int i = 0; i < count; i++)
            {
                if (_stack.Count >= _maxSize)
                    return;

                var obj = Create();
                if (obj == null)
                    return;

                _stack.Push(obj);
#if POOL_DEBUG
                _pooledSet.Add(obj);
#endif
            }
        }

        /// <summary>
        /// 补足空闲对象到指定数量（不足则创建，已足够则不动）。
        /// <para>Top up idle objects to the target count (creates the gap, no-op when sufficient).</para>
        /// </summary>
        /// <param name="target">目标空闲数量
        /// <para>Target idle count</para></param>
        public void PrewarmTo(int target)
        {
            if (_disposed || target <= 0)
                return;

            int gap = Mathf.Min(target, _maxSize) - _stack.Count;
            if (gap > 0)
                Prewarm(gap);
        }

        // 与接口约定的差异：池已销毁时打错误日志并返回 null（不抛异常）；空闲栈中被外部销毁的残留对象会被跳过
        // Difference from the interface: a disposed pool logs an error and returns null (never throws); externally destroyed leftovers in the stack are skipped
        public GameObject Get()
        {
            if (_disposed)
            {
                Error($"[Pool] Pool disposed: {_prefab.name}");
                return null;
            }

            // 跳过已被外部销毁的残留对象，避免访问已销毁的 GameObject
            PooledObject m;
            while (_stack.TryPop(out m))
            {
                if (m == null)
                {
                    _aliveCount = Mathf.Max(0, _aliveCount - 1);
                    continue;
                }

#if POOL_DEBUG
                _pooledSet.Remove(m);
#endif
                Activate(m);
                return m.gameObject;
            }

            m = Create();
            if (m == null)
            {
                Error($"[Pool] Create failed: {_prefab.name}");
                return null;
            }

            Activate(m);
            return m.gameObject;
        }

        [System.Obsolete("Use Return(PooledObject) instead. This is slower and allocates.")]
        public void Recycle(GameObject go)
        {
            if (go == null)
                return;

            var m = go.GetComponent<PooledObject>();
            Recycle(m);
        }

        // 与接口约定的差异：null 与重复归还（IsInPool）静默忽略或告警，不抛异常；错误池的归还转发给归属池
        // Difference from the interface: null and double returns (IsInPool) are silently ignored or warned, never throwing; wrong-pool returns are forwarded to the owner
        public void Recycle(PooledObject m)
        {
            if (m == null) 
                return;

            // 已处于池中说明是重复归还：再走一遍会重复递减活跃数，并把同一实例二次压栈
            if (m.IsInPool)
            {
                if (OpenDebug)
                    Warning($"[Pool] Double return ignored: {m.name}");
                return;
            }

            RecycleInternal(m);
            CheckPendingDispose();
        }

        // 回收主体：保留原有全部提前返回分支，销毁判定统一放在 Recycle 收尾
        // Recycle core: keeps all early-return branches, with destruction decision unified at the end of Recycle
        private void RecycleInternal(PooledObject m)
        {
            if (!m.IsFromPool)
            {
                if (OpenDebug)
                    Warning($"[Pool] Object not from pool, destroy directly: {m.name}");
                DestroyInternal(m);
                return;
            }

            // 池已销毁 → 直接销毁对象
            if (_disposed)
            {
                DestroyInternal(m);
                return;
            }

            // 根节点已失效（宿主层级被卸载）：对象无处安放，直接销毁
            if (_root == null)
            {
                DestroyInternal(m);
                return;
            }

            // 防止误归还到错误池：转发给真正的归属池，否则会减错本池的活跃计数
            if (!ReferenceEquals(m.OwnerPool, this))
            {
                if (OpenDebug)
                    Warning($"[Pool] Wrong pool return: {m.name}");

                if (m.OwnerPool is GameObjectPool ownerPool)
                {
                    ownerPool.Recycle(m);
                    return;
                }

                DestroyInternal(m);
                return;
            }

            try
            {
                m.OnDespawn();
            }
            catch (Exception e)
            {
                // 回调抛异常不能中断回收：否则对象永远留在 _active 里，活跃计数与空闲池都会漂移
                D.Error($"[Pool] OnDespawn 回调异常 ({m.name}): {e}");
            }

            _active.Remove(m);
            _activeCount = Mathf.Max(0, _activeCount - 1);

#if POOL_DEBUG
            // 重复回收检测：如果对象已经在 _pooledSet 中，说明已经处于空闲池
            if (!_pooledSet.Add(m))
            {
                if (OpenDebug) Error($"[Pool] Duplicate recycle detected! Object {m.name} is already in the pool.");
                // 根据需求：可以选择直接销毁对象，或者直接返回不处理
                // 这里选择销毁，避免池状态混乱
                DestroyInternal(m);
                return;
            }
#endif

            var go = m.gameObject;
            go.SetActive(false);
            m.CachedTransform.SetParent(_root, false);

            // 记录进入池的时间
            m.IdleEnterTime = Time.unscaledTime;

            // 如果空闲栈容量未满则存入，否则直接销毁
            if (_stack.Count < _maxSize)
                _stack.Push(m);
            else
                DestroyInternal(m);
        }

        // 与接口约定的差异：仅在编译符号 POOL_DEBUG 且 OpenDebug 时实际输出泄漏清单
        // Difference from the interface: leak list is only emitted under POOL_DEBUG with OpenDebug enabled
        public void DumpLeaks()
        {
#if POOL_DEBUG
            if (!OpenDebug) 
                return;

            _active.RemoveWhere(x => x == null);

            foreach (var m in _active)
            {
                float t = Time.time - m.SpawnTime;
                D.Error($"[Pool Leak] {m.name}\nAlive: {t:F2}s\n{m.SpawnStackTrace}, {m}");
            }

            if (_active.Count == 0)
                Log("[Pool] No leaks.");
#endif
        }

        // 与接口约定的差异：清空后池保持可用（非销毁），POOL_DEBUG 下保留 _active 供泄漏检测
        // Difference from the interface: the pool stays usable (not destroyed) after Clear; _active is kept under POOL_DEBUG for leak detection
        public void Clear()
        {
            if (_disposed)
                return;

            while (_stack.Count > 0)
            {
                var m = _stack.Pop();
                if (m != null) DestroyInternal(m);
            }

#if POOL_DEBUG
            // 注意：不清除 _active，让激活对象仍然可以被泄漏检测
            _pooledSet.Clear();
#endif
        }

        /// <summary>
        /// 占用池：计数加一，并撤销待销毁标记。
        /// <para>Retain the pool: increments the counter and cancels any pending disposal.</para>
        /// </summary>
        public void Retain()
        {
            if (_disposed)
                return;

            _retainCount++;
            _releaseRequested = false;

            // 出现第二个占用者后，池根不能再依附任何单个消费者的层级
            if (_retainCount > 1)
                MoveRootToSharedRoot();
        }

        /// <summary>
        /// 释放占用：计数减一；减到 0 且无活跃对象时立即销毁，否则等最后一个对象归还时销毁。
        /// <para>Release the hold: decrements the counter and disposes immediately when it reaches zero
        /// with no active object, otherwise when the last active object is recycled.</para>
        /// </summary>
        public void Release()
        {
            if (_disposed)
                return;

            // 没有可释放的占用（重复释放或从未占用）：直接忽略，避免误杀别人的池
            if (_retainCount <= 0)
                return;

            _retainCount--;

            if (_retainCount > 0)
                return;                     // 还有别的消费者，池必须继续可用

            _releaseRequested = true;

            // 已无人在用：先剔除被外部销毁的活跃对象，避免陈旧计数让池永远等不到归零
            PruneDestroyedActive();

            // 连空闲缓存一起销毁；仍有活跃对象则保留缓存，等最后一个归还再统一销毁
            if (_activeCount == 0)
                Dispose();
        }

        /// <summary>
        /// 彻底销毁池：清空空闲对象、销毁根节点并标记为不可用；活跃对象不主动销毁，归还时直接销毁。
        /// <para>Dispose the pool: clears idle objects, destroys the root node and marks the pool unusable;
        /// active objects are not destroyed here and are destroyed when returned.</para>
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            Clear();                        // 必须先于 _disposed 置位：Clear 内部有 disposed 守卫
            _disposed = true;
            _releaseRequested = false;
            _retainCount = 0;
            // C03-19：销毁后 TotalCount/ActiveCount 仍返回旧值，与 IsAlive == false 矛盾；
            // 按 DestroyRoot 之后的实际残留（脱到场景根的活跃对象）校正计数
            _activeCount = _active.Count;
            _aliveCount = _active.Count + _stack.Count;

            DestroyRoot();

            Disposed?.Invoke(this);
        }

        #endregion

        #region 内部函数

        /// <summary>
        /// 内部预热辅助：创建一个新对象并直接压入空闲栈（不激活）。
        /// <para>Internal preheating helper: create a new object and push it directly to the idle stack (not activated).</para>
        /// </summary>
        internal void CreateOneAndPush()
        {
            if (_disposed || _stack.Count >= _maxSize)
                return;
            
            var obj = Create();
            if (obj == null)
                return;

            _stack.Push(obj);
#if POOL_DEBUG
            // 注意：这里不要加 _active.Add(obj)，因为对象尚未激活
            _pooledSet.Add(obj);
#endif
        }
        
        /// <summary>
        /// 清理闲置超时的对象（由外部定时调用）。
        /// <para>Cleans up idle objects past their timeout (called externally on a timer).</para>
        /// </summary>
        /// <param name="now">当前时间（unscaledTime）<para>Current time (unscaledTime)</para></param>
        internal void CleanupIdleObjects(float now)
        {
            if (_idleTimeout <= 0f) 
                return;

            // 复用列表，避免 GC 分配
            _tempKeepList.Clear();

            // 遍历原栈，将未超时的对象暂存
            while (_stack.Count > 0)
            {
                var m = _stack.Pop();
                if (m == null) continue;

                // 空闲超时则销毁，否则重新入栈
                if (now - m.IdleEnterTime > _idleTimeout)
                {
                    DestroyInternal(m);
                }
                else
                {
                    _tempKeepList.Add(m);
                }
            }

            // 将未超时的对象重新压回栈（顺序会被反转，但栈顺序不重要）
            for (int i = _tempKeepList.Count - 1; i >= 0; i--)
            {
                _stack.Push(_tempKeepList[i]);
            }
            _tempKeepList.Clear();
        }

        #endregion

        #region 私有函数

        // 池被多个消费者共享后，把根节点迁到管理器提供的全局根，避免随任一消费者的层级一起被销毁
        // Once shared by multiple consumers, moves the root under the manager-provided global root so it is not destroyed with any single consumer hierarchy
        private void MoveRootToSharedRoot()
        {
            if (_sharedRoot == null || _root == null)
                return;
            if (_root.parent == _sharedRoot)
                return;

            _root.SetParent(_sharedRoot, false);
        }

        // 销毁池根节点：仍在根下的活跃对象先脱到场景根，避免被连带销毁
        // Destroys the pool root: active objects still under it are detached to the scene root to avoid collateral destruction
        private void DestroyRoot()
        {
            if (_root == null)
                return;

            for (int i = _root.childCount - 1; i >= 0; i--)
            {
                var child = _root.GetChild(i);
                var pooled = child.GetComponent<PooledObject>();
                if (pooled != null && !pooled.IsInPool)
                    child.SetParent(null, true);
            }

            Object.Destroy(_root.gameObject);
            _root = null;
        }

        // 占用者已全部释放且无活跃对象时执行销毁
        // Disposes when all consumers have released and no active object remains
        private void CheckPendingDispose()
        {
            if (!_releaseRequested || _disposed)
                return;

            PruneDestroyedActive();
            if (_activeCount > 0)
                return;

            Dispose();
        }

        // 剔除已被外部销毁的活跃对象，并以集合为准校正计数。
        // 外部 Destroy(go) 不会走 Recycle，若只看 _activeCount 会一直大于 0，池根与空闲对象永不释放。
        // External Destroy(go) bypasses Recycle; relying only on _activeCount would keep it above zero and never release the root and idle objects
        private void PruneDestroyedActive()
        {
            if (_active.Count > 0)
                _active.RemoveWhere(x => x == null);

            _activeCount = _active.Count;
        }

        // 创建一个新实例（不激活），并标记 IsFromPool = true。
        // Creates a new instance (not activated) and marks IsFromPool = true
        private PooledObject Create()
        {
            // 根节点已被外部销毁（如宿主层级被卸载）：池已失去宿主，不再实例化
            if (_root == null)
                return null;

            var go = Object.Instantiate(_prefab, _root);
            go.SetActive(false);

            var m = go.GetComponent<PooledObject>() ?? go.AddComponent<PooledObject>();
            m.Init(_prefab, OpenDebug, this);
            m.IsInPool = true;
            
            // 标记该对象是由池创建的，之后不再更改
            m.SetIsFromPool(true);
            
            // 初始进入池也记录时间
            m.IdleEnterTime = Time.unscaledTime;

            _aliveCount++;
            return m;
        }
        
        // 激活一个池对象（设置 active 为 true，调用 OnSpawn）。
        // Activates a pooled object (sets active to true and calls OnSpawn)
        private void Activate(PooledObject m)
        {
            var go = m.gameObject;
            go.SetActive(true);

            // 先登记激活再回调 OnSpawn：若回调内归还池，Recycle 的递减能与之配对，
            // 不会出现“对象已在池中却仍计为激活”的重复计数
            _active.Add(m);
            _activeCount++;

            try
            {
                m.OnSpawn();
            }
            catch (Exception e)
            {
                // 回调抛异常不能让对象停在“已激活但调用方拿不到”的状态
                D.Error($"[Pool] OnSpawn 回调异常 ({m.name}): {e}");
            }
        }
        
        // 彻底销毁一个 PooledObject 对应的 GameObject。
        // Thoroughly destroys the GameObject of a PooledObject
        private void DestroyInternal(PooledObject m)
        {
            if (m == null) 
                return;

            _active.Remove(m);
#if POOL_DEBUG
            _pooledSet.Remove(m);
#endif

            if (!m.IsInPool)
                _activeCount = Mathf.Max(0, _activeCount - 1);
            _aliveCount = Mathf.Max(0, _aliveCount - 1);

            // 标记为池主动销毁，OnDestroy 不再重复回传计数
            m.MarkDestroyedByPool();
            Object.Destroy(m.gameObject);
        }

        // 由 PooledObject.OnDestroy 调用：对象被外部销毁时同步修正池状态。
        // 池内部销毁会先 MarkDestroyedByPool，不会走到这里。
        // Internal pool destruction calls MarkDestroyedByPool first, so this path is not reached
        internal void NotifyPooledObjectDestroyed(PooledObject m)
        {
            if (_disposed || ReferenceEquals(m, null))
                return;

            bool wasActive = _active.Remove(m);
            bool wasIdle = m.IsInPool && RemoveFromIdleStack(m);

#if POOL_DEBUG
            _pooledSet.Remove(m);
#endif

            if (wasActive || wasIdle)
                _aliveCount = Mathf.Max(0, _aliveCount - 1);

            if (wasActive)
                _activeCount = Mathf.Max(0, _activeCount - 1);

            CheckPendingDispose();
        }

        // 从空闲栈中移除指定对象；栈顺序不重要，重建即可
        // Removes a specific object from the idle stack; order is irrelevant, so the stack is rebuilt
        private bool RemoveFromIdleStack(PooledObject target)
        {
            if (_stack.Count == 0)
                return false;

            bool removed = false;
            _tempKeepList.Clear();
            while (_stack.Count > 0)
            {
                var item = _stack.Pop();
                if (!removed && ReferenceEquals(item, target))
                {
                    removed = true;
                    continue;
                }

                _tempKeepList.Add(item);
            }

            for (int i = _tempKeepList.Count - 1; i >= 0; i--)
                _stack.Push(_tempKeepList[i]);
            _tempKeepList.Clear();

            return removed;
        }

        // 内部日志（受 OpenDebug 控制） / Internal logging (gated by OpenDebug)
        private void Log(string msg)
        {
            if (OpenDebug)
                D.Log(msg);
        }
        // 内部警告日志（受 OpenDebug 控制） / Internal warning log (gated by OpenDebug)
        private void Warning(string msg)
        {
            if (OpenDebug)
                D.Warning(msg);
        }
        // 内部错误日志（受 OpenDebug 控制） / Internal error log (gated by OpenDebug)
        private void Error(string msg)
        {
            if (OpenDebug)
                D.Error(msg);
        }
        
        #endregion
    }
}