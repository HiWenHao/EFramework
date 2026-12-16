/*
 * ================================================
 * Describe:      This script is used to attach to UI element to bind and render red dot node.
 * Author:        Alvin5100, AI
 * CreationTime:  2026-05-13 15:14:18
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 16:00:00
 * ScriptVersion: 0.2
 * ===============================================
 */

using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.RedDot
{
    /// <summary>
    /// 红点视图组件：挂载到UI元素上，自动绑定红点节点并渲染
    /// <para>Red dot view component - attach to UI element to bind and render red dot node</para>
    /// </summary>
    public class RedDotView : MonoBehaviour
    {
        // 绑定的红点节点键 / Key of the bound red dot node
        [HeaderPro("红点节点 key", "Red dot node key")]
        [SerializeField] private string key;

        // 序列化配置的渲染器列表 / Serialized renderer list
        [HeaderPro("渲染器列表", "Renderer list (all renderers are called on value change)")]
        [SerializeField] private List<RedDotRendererBase> renderers;

        // 绑定的红点节点 / Bound red dot node
        private RedDotNode _node;
        // 运行时生效的渲染器列表 / Runtime-effective renderer list
        private readonly List<RedDotRendererBase> _activeRenderers = new();
        // 刷新遍历用的快照（增删时失效，稳态复用）/ Snapshot for refresh iteration (invalidated on add/remove, reused at steady state)
        private RedDotRendererBase[] _rendererSnapshot;
        // 可注入的上下文（默认回退门面单例，便于测试）/ Injectable context (falls back to the facade singleton, for tests)
        private IRedDotContext _context;
        // Start 之前 SetKey 记录的目标 key / Target key recorded by SetKey before Start
        private string _pendingKey;
        // Initialize 是否已执行（区分"未启动"与"已启动但无节点"）/ Whether Initialize has run (distinguishes not-started from started-without-node)
        private bool _initialized;
        // 是否已销毁：异步挂起点后据此放弃订阅与渲染 / Destroyed flag: abandons subscription and rendering after async suspension points
        private bool _destroyed;
        // 是否已订阅节点事件：防止 Initialize 异步窗口与 AddRenderer 双重订阅 / Subscribed flag: prevents double subscription across Initialize's async window and AddRenderer
        private bool _subscribed;

        // 延迟解析上下文 / Lazy context resolution（框架未运行时回退空上下文，避免解引用 null）
        private IRedDotContext Context => _context ?? RedDotSystem.Instance ?? NullRedDotContext.Instance;

        /// <summary>
        /// 注入子系统上下文（用于测试或自定义门面；null 恢复默认单例）
        /// <para>Inject the subsystem context (for tests/custom facade; null restores the default singleton).</para>
        /// </summary>
        /// <param name="context">上下文实例 <para>Context instance</para></param>
        public void SetContext(IRedDotContext context) => _context = context;

        private void Start()
        {
            // 若 SetKey 在 Start 之前调用过，用记录的 key 覆盖序列化值
            if (!string.IsNullOrEmpty(_pendingKey))
            {
                key = _pendingKey;
                _pendingKey = null;
            }

            Initialize().Forget();
        }

        private void OnDestroy()
        {
            _destroyed = true;
            UnbindNode();
        }

        // 解绑当前节点（幂等）/ Unbind the current node (idempotent)
        private void UnbindNode()
        {
            if (_node != null && _subscribed)
                _node.OnValueChanged -= Refresh;
            _subscribed = false;
            _node = null;
        }

        // 统一订阅入口：确保同一节点只订阅一次。
        // Initialize 的 await 窗口与 AddRenderer 可能并发调用，必须靠 _subscribed 去重。
        // Unified subscription entry: guarantees a node is subscribed only once.
        // Initialize's await window and AddRenderer may race; _subscribed deduplicates.
        private bool BindNode(string targetKey)
        {
            if (_destroyed || string.IsNullOrEmpty(targetKey)) return false;

            var node = Context.GetNode(targetKey);
            if (node == null)
            {
                D.Error($"RedDot Node Not Found : {targetKey}");
                return false;
            }

            if (_node == node && _subscribed) return true; // 已订阅同一节点

            UnbindNode();
            _node = node;
            _node.OnValueChanged += Refresh;
            _subscribed = true;
            return true;
        }

        // 异步初始化 / Asynchronous initialization
        private async UniTaskVoid Initialize()
        {
            _initialized = true;
            await UniTask.Yield();
            if (_destroyed) return;

            // 将序列化列表中的渲染器加入运行时列表（过滤空值和重复）
            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r != null && !_activeRenderers.Contains(r))
                    {
                        _activeRenderers.Add(r);
                        _rendererSnapshot = null;
                    }
                }
            }

            if (BindNode(key))
                await RefreshAsync(_node);
        }

        // 刷新事件回调 / Refresh event callback
        private void Refresh(RedDotNode node)
        {
            RefreshAsync(node).Forget();
        }

        // 异步刷新所有渲染器（每个渲染器内部根据 node.Number 自行决定显隐）
        // Asynchronously refresh all renderers (each decides visibility from node.Number)
        private async UniTask RefreshAsync(RedDotNode node)
        {
            var activeRenderers = _rendererSnapshot ??= _activeRenderers.ToArray();
            foreach (var render in activeRenderers)
            {
                if (_destroyed) return;
                try
                {
                    await render.Render(node);
                }
                catch (System.Exception e)
                {
                    // U18-09：只打 e.Message 会丢堆栈，排查渲染失败时无法定位；改打完整异常
                    D.Error($"[RedDotView] {render} Render failed: {e}");
                }
            }
        }

        /// <summary>
        /// 设置红点节点的键
        /// <para>Set the key of the red dot node</para>
        /// <para>若已初始化（渲染器已注册），会自动解绑旧节点并绑定新节点</para>
        /// <para>If already initialized, automatically unbinds old node and binds new node</para>
        /// </summary>
        /// <param name="newKey">新的节点键 <para>New node key</para></param>
        public void SetKey(string newKey)
        {
            if (_destroyed || key == newKey) return;

            UnbindNode();
            key = newKey;

            // Start 之前调用：记录 key，Start 里统一绑定（原实现此时直接 return 导致失效）
            if (!_initialized)
            {
                _pendingKey = newKey;
                return;
            }

            if (_activeRenderers.Count <= 0) return;
            if (BindNode(key))
                RefreshAsync(_node).Forget();
        }

        /// <summary>
        /// 手动添加渲染器
        /// <para>Manually add a renderer</para>
        /// </summary>
        /// <param name="render">要添加的渲染器<para>Renderer to add</para></param>
        public void AddRenderer(RedDotRendererBase render)
        {
            if (render == null || _activeRenderers.Contains(render)) return;
            _activeRenderers.Add(render);
            _rendererSnapshot = null;

            // 若此前 SetKey 因无渲染器而跳过绑定，这里补上：
            // 订阅事件并刷新，避免渲染器加入后节点变更永远不触发。
            // 用 BindNode 的 _subscribed 标记去重，覆盖 Initialize 的 await 竞态窗口。
            // If SetKey skipped binding due to no renderers, bind here:
            // subscribe and refresh so node changes are never missed again.
            // BindNode's _subscribed flag deduplicates across Initialize's await race window.
            if (!_destroyed && _initialized && !_subscribed && !string.IsNullOrEmpty(key))
            {
                if (BindNode(key))
                    RefreshAsync(_node).Forget();
            }
            else if (_subscribed && _node != null && !_destroyed)
            {
                // U18-10：已订阅时新增的渲染器不会收到任何节点变更事件，
                // 必须主动刷一次，否则新渲染器停留在默认态
                RefreshAsync(_node).Forget();
            }
        }

        /// <summary>
        /// 手动移除渲染器
        /// <para>Manually remove a renderer</para>
        /// </summary>
        /// <param name="render">要移除的渲染器 <para>Renderer to remove</para></param>
        public void RemoveRenderer(RedDotRendererBase render)
        {
            if (render == null) return;
            if (_activeRenderers.Remove(render))
            {
                _rendererSnapshot = null;
                // U18-10：移除渲染器时它正显示着红点，不 Hide 会残留一个永远不更新的红点标记
                render.Hide();
            }
        }
    }
}