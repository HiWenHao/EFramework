/*
 * ================================================
 * Describe:      This script is used to manage red dot nodes, including registration, unregistration, dirty flushing, and batching.
 * Author:        Alvin5100, AI
 * CreationTime:  2026-05-13 11:35:35
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 16:00:00
 * ScriptVersion: 0.1
 * ================================================
 */

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.RedDot
{
    /// <summary>
    /// 红点管理器（单例）
    /// <para>Red dot manager (singleton)</para>
    /// </summary>
    public class RedDotSystem : MonoSingleton<RedDotSystem>, ISingleton, IRedDotContext, ILateUpdate
    {
        // 暂停开关：true 时本系统不再驱动脏刷新 / Pause toggle: true stops driving dirty flush
        public bool IsPaused { get; set; }

        /// <summary>
        /// 脏系统，负责收集和刷新被标记为脏的红点节点。
        /// <para>Dirty system, responsible for collecting and flushing red dot nodes marked as dirty.</para>
        /// </summary>
        public RedDotDirtySystem DirtySystem { get; private set; }

        /// <summary>
        /// 批处理系统，用于控制是否在批处理模式下延迟刷新。
        /// <para>Batch system, used to control whether to delay flushing while in batching mode.</para>
        /// </summary>
        public RedDotBatchSystem BatchSystem { get; private set; }

        /// <summary>
        /// 事件系统，负责红点变更事件的发布和订阅。
        /// <para>Event system, responsible for publishing and subscribing to red dot change events.</para>
        /// </summary>
        public RedDotEventSystem EventSystem { get; private set; }

        /// <summary>
        /// 异步加载精灵图片的委托，用户可替换为自定义加载逻辑（如 Addressables、AssetBundle 等）。
        /// <para>Delegate for asynchronous sprite loading. User can replace with custom logic (e.g. Addressables, AssetBundle).</para>
        /// </summary>
        public Func<string, UniTask<Sprite>> LoadSpriteAsync { get; private set; }

        /// <summary>
        /// 节点字典，存储所有已注册的红点节点（key -> node）。
        /// <para>Node dictionary, stores all registered red dot nodes (key -> node).</para>
        /// </summary>
        private Dictionary<string, RedDotNode> _nodes;

        /// <summary>
        /// 获取所有已注册的红点节点（只读）。未初始化时返回 null。
        /// <para>Gets all registered red dot nodes (read-only). Returns null before initialization.</para>
        /// </summary>
        public IReadOnlyCollection<RedDotNode> Nodes => _nodes?.Values;

        // 是否已注册子系统 / Whether subsystems have been registered
        private bool _subsystemsSet;
        // 默认加载的精灵缓存（key 为资源路径）/ Sprite cache for default loading (keyed by resource path)
        private readonly Dictionary<string, Sprite> _spriteCache = new();

        void ISingleton.Init()
        {
            _nodes = new Dictionary<string, RedDotNode>();
            LoadSpriteAsync = DefaultLoadSpriteAsync;
            // 强制干净默认值：域重载/反复 Init 时不继承上一次的残留状态
            DirtySystem = null;
            BatchSystem = null;
            EventSystem = null;
            _subsystemsSet = false;
            _spriteCache.Clear();
        }

        void ILateUpdate.LateUpdate(float elapse, float realElapse)
        {
            // IsPaused 是对外公开的暂停开关，须在此生效（EFC 也会读取 ILateUpdate.IsPaused 跳过轮询，
            // 此处再检查一层，保证直接调用 LateUpdate 的路径也遵守暂停语义）。
            if (IsPaused) return;
            if (_subsystemsSet && _nodes != null && !BatchSystem.IsBatching)
            {
                DirtySystem.Flush();
            }
        }

        void ISingleton.Quit()
        {
            // 逆序对称清理：先断开节点关系，再清脏队列，最后置空子系统引用
            foreach (var node in _nodes.Values)
            {
                node.Dispose();
            }

            _nodes.Clear();
            DirtySystem?.Clear();
            DirtySystem = null;
            BatchSystem = null;
            EventSystem = null;
            // 不置 null：可能有在途的异步加载回调，保留默认实现避免 NRE
            LoadSpriteAsync = DefaultLoadSpriteAsync;
            _subsystemsSet = false;
            _spriteCache.Clear();
        }

        // 确保子系统就绪，未初始化时告警并返回 false / Ensure subsystems are ready; warn and return false when uninitialized
        private bool EnsureSubsystemsReady()
        {
            if (_subsystemsSet) return true;
            D.Error("[ RedDotSystem ] Subsystems not set. Call InitSubsystem before using red dot features. Operation ignored.");
            return false;
        }

        // 默认 Resources 异步加载精灵 / Default async sprite loading via Resources
        private async UniTask<Sprite> DefaultLoadSpriteAsync(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_spriteCache.TryGetValue(path, out var cached) && cached != null)
                return cached;

            var request = Resources.LoadAsync<Sprite>(path);
            await request;
            var sprite = request.asset as Sprite;
            if (sprite != null)
                _spriteCache[path] = sprite;
            return sprite;
        }

        #region 系统设置

        /// <summary>
        /// 初始化子系统（脏系统、批处理系统、事件系统）。参数为 null 时将自动创建默认实例。
        /// <para>Initialize the subsystems (dirty, batch, event). If a parameter is null, a default instance will be created automatically.</para>
        /// </summary>
        /// <param name="dirtySystem">新的脏系统（为 null 则创建默认）<para>New dirty system (creates default if null)</para></param>
        /// <param name="batchSystem">新的批处理系统（为 null 则创建默认）<para>New batch system (creates default if null)</para></param>
        /// <param name="eventSystem">新的事件系统（为 null 则创建默认）<para>New event system (creates default if null)</para></param>
        public void InitSubsystem(RedDotDirtySystem dirtySystem = null, RedDotBatchSystem batchSystem = null,
            RedDotEventSystem eventSystem = null)
        {
            if (_subsystemsSet)
            {
                D.Error("[ RedDotSystem ] Subsystems have already been set. Re-setting may cause state loss. Skipped.");
                return;
            }

            _subsystemsSet = true;

            DirtySystem = dirtySystem ?? new RedDotDirtySystem();
            BatchSystem = batchSystem ?? new RedDotBatchSystem(this);
            EventSystem = eventSystem ?? new RedDotEventSystem();
        }

        /// <summary>
        /// 设置资源加载代理器
        /// <para>Set up resource loading proxy</para>
        /// </summary>
        /// <param name="spriteLoader">资源加载代理器<para>Resource proxy</para></param>
        public void SetResourceProvider(Func<string, UniTask<Sprite>> spriteLoader)
        {
            LoadSpriteAsync = spriteLoader ?? DefaultLoadSpriteAsync;
        }

        #endregion

        /// <summary>
        /// 清理默认加载的全部图片缓存, 如果你通过“SetResourceProvider”函数重新设置了加载器，那么此函数将不会对该图像进行清理操作。
        /// <para>Clear all the cached images that are loaded by default.
        /// If you newly set a loader through the SetResourceProvider function, the image will not be cleaned up by this function.</para>
        /// </summary>
        public void ClearSpriteCache()
        {
            _spriteCache.Clear();
        }

        /// <summary>
        /// 注册红点节点。
        /// <para>Registers a red dot node.</para>
        /// </summary>
        /// <param name="key">节点的唯一标识键 <para>Unique key of the node</para></param>
        /// <param name="parentKey">父节点的键（可选） <para>Key of the parent node (optional)</para></param>
        /// <param name="displayType">红点显示类型 <para>Red dot display type</para></param>
        /// <param name="imagePath">红点图标资源路径（可选） <para>Resource path of the red dot icon (optional)</para></param>
        /// <returns>注册成功返回节点实例，失败返回null <para>Returns the node instance on success, null on failure</para></returns>
        public RedDotNode RegisterNode(string key, string parentKey = null,
            RedDotDisplayType displayType = RedDotDisplayType.Dot, string imagePath = null)
        {
            if (!EnsureSubsystemsReady() || string.IsNullOrEmpty(key))
                return null;

            if (_nodes.TryGetValue(key, out var exist))
                return exist;

            if (!string.IsNullOrEmpty(parentKey) && !_nodes.ContainsKey(parentKey))
            {
                D.Error($"Parent Node Not Found : {parentKey}");
                return null;
            }

            var node = new RedDotNode(key, displayType, imagePath, this);
            _nodes.Add(key, node);

            if (!string.IsNullOrEmpty(parentKey))
            {
                node.SetParent(_nodes[parentKey]);
            }

            return node;
        }

        /// <summary>
        /// 按拓扑序批量注册红点树（数据驱动友好，不要求调用方保证父先于子）
        /// <para>Register a red dot tree in topological order (data-driven friendly; callers need not
        /// register parents before children).</para>
        /// <para>规则：定义中引用但既未定义、也未注册过的父键，会自动创建 Dot 类型占位父节点。</para>
        /// <para>Rule: a parent key referenced but neither defined nor registered gets an auto-created Dot placeholder.</para>
        /// </summary>
        /// <param name="defs">节点定义列表 <para>Node definition list</para></param>
        /// <returns>成功注册的节点数；存在环时剩余节点跳过并告警 <para>Number registered; cyclic nodes are skipped with warnings</para></returns>
        public int RegisterTree(IReadOnlyList<RedDotTreeNodeDef> defs)
        {
            if (!EnsureSubsystemsReady() || defs == null || defs.Count == 0)
                return 0;

            // 建索引：跳过空键与重复键
            var defMap = new Dictionary<string, RedDotTreeNodeDef>();
            foreach (var def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.Key) || defMap.ContainsKey(def.Key))
                    continue;
                defMap.Add(def.Key, def);
            }

            // 为"被引用但未定义、也未注册"的父键创建占位节点
            foreach (var def in defMap.Values)
            {
                string parentKey = def.ParentKey;
                if (string.IsNullOrEmpty(parentKey) || defMap.ContainsKey(parentKey) || _nodes.ContainsKey(parentKey))
                    continue;
                RegisterNode(parentKey);
            }

            // 拓扑注册：每轮把所有"父已就绪"的定义注册掉，直到无进展（剩下的是环）
            var pending = new List<RedDotTreeNodeDef>(defMap.Values);
            int registered = 0;
            while (pending.Count > 0)
            {
                bool progressed = false;
                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    var def = pending[i];
                    if (!string.IsNullOrEmpty(def.ParentKey) && !_nodes.ContainsKey(def.ParentKey))
                        continue;

                    // U18-08：RegisterNode 对已存在的 key 静默返回旧节点；这里先判断是否为新建，
                    // 避免把"已存在"也计进 registered（返回值虚高，调用方据此误判注册数量）。
                    // 已存在的 key 属幂等复用，不告警（避免正常重复注册刷屏），只是不计入新建数
                    bool isNew = !_nodes.ContainsKey(def.Key);
                    RegisterNode(def.Key, def.ParentKey, def.DisplayType, def.ImagePath);
                    pending.RemoveAt(i);
                    if (isNew)
                        registered++;
                    progressed = true;
                }

                if (progressed)
                    continue;

                // 无进展 = 环或缺失父，逐个告警后退出
                foreach (var nodeDef in pending)
                {
                    D.Error($"[ RedDotSystem ] RegisterNode cycle detected at: {nodeDef.Key}");
                }

                break;
            }

            return registered;
        }

        /// <summary>
        /// 根据键获取红点节点。
        /// <para>Gets the red dot node by key.</para>
        /// </summary>
        /// <param name="key">节点的唯一标识键 <para>Unique key of the node</para></param>
        /// <returns>节点实例，如果不存在则返回null <para>Node instance, or null if not found</para></returns>
        public RedDotNode GetNode(string key)
        {
            if (!EnsureSubsystemsReady()) return null;
            _nodes.TryGetValue(key, out var node);
            return node;
        }

        /// <summary>
        /// 尝试根据键获取红点节点。
        /// <para>Tries to get the red dot node by key.</para>
        /// </summary>
        /// <param name="key">节点的唯一标识键 <para>Unique key of the node</para></param>
        /// <param name="node">输出节点实例 <para>Output node instance</para></param>
        /// <returns>是否成功获取节点 <para>Whether the node was successfully obtained</para></returns>
        public bool TryGetNode(string key, out RedDotNode node)
        {
            if (EnsureSubsystemsReady())
                return _nodes.TryGetValue(key, out node);

            node = null;
            return false;
        }

        /// <summary>
        /// 注销红点节点及其所有子节点。
        /// <para>Unregisters the red dot node and all its children.</para>
        /// </summary>
        /// <param name="key">节点的唯一标识键 <para>Unique key of the node</para></param>
        public void UnregisterNode(string key)
        {
            if (!EnsureSubsystemsReady()) return;
            if (!_nodes.TryGetValue(key, out var node))
                return;

            // 迭代式收集所有子孙节点（含自身），避免递归每层分配 List
            var stack = new Stack<RedDotNode>();
            stack.Push(node);
            var collected = new List<RedDotNode>();
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                collected.Add(current);
                foreach (var redDotNode in current.Children)
                {
                    stack.Push(redDotNode);
                }
            }

            // 逆序销毁：子节点先于父节点（DFS 先序收集的逆序即为后序）
            for (int i = collected.Count - 1; i >= 0; i--)
            {
                collected[i].Dispose();
                _nodes.Remove(collected[i].Key);
            }
        }

        /// <summary>
        /// 批量设置多个节点的数值（内部自动 Begin/End 批处理，一次刷新）
        /// <para>Set numbers for multiple nodes in one batch (auto Begin/End, single flush).</para>
        /// </summary>
        /// <param name="values">键与数值的键值对列表 <para>Key-value pairs of node keys and numbers</para></param>
        /// <returns>成功设置的节点数 <para>Number of nodes successfully set</para></returns>
        public int SetNumbers(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            if (!EnsureSubsystemsReady() || values == null)
                return 0;

            int applied = 0;
            BeginBatch();
            foreach (var keyValuePair in values)
            {
                var node = GetNode(keyValuePair.Key);
                if (node == null)
                    continue;
                node.SetNumber(keyValuePair.Value);
                applied++;
            }

            EndBatch();
            return applied;
        }

        /// <summary>
        /// 开始批处理
        /// <para>Begin batch processing</para>
        /// </summary>
        public void BeginBatch()
        {
            if (!EnsureSubsystemsReady()) return;
            BatchSystem.Begin();
        }

        /// <summary>
        /// 结束批处理，若深度归零则触发刷新
        /// <para>End batch processing, trigger flush when depth reaches zero</para>
        /// </summary>
        public void EndBatch()
        {
            if (!EnsureSubsystemsReady()) return;
            BatchSystem.End();
        }

        /// <summary>
        /// 手动刷新所有脏节点（忽略批处理状态）。
        /// <para>Manually flushes all dirty nodes (ignores batch status).</para>
        /// </summary>
        public void Flush()
        {
            if (!EnsureSubsystemsReady()) return;
            DirtySystem.Flush();
        }
    }
}