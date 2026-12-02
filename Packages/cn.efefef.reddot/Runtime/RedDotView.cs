/*
 * ================================================
 * Describe:      This script is used to attach to UI element to bind and render red dot node.
 * Author:        Alvin5100, AI
 * CreationTime:  2026-05-13 15:14:18
 * ModifyAuthor:  Alvin5100, AI
 * ModifyTime:    2026-11-20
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
        [HeaderPro("红点节点 key", "Red dot node key")]
        [SerializeField] private string key;

        [HeaderPro("渲染器列表", "Renderer list (all renderers are called on value change)")]
        [SerializeField] private List<RedDotRendererBase> renderers;

        private RedDotNode _node; // 绑定的红点节点
        private readonly List<RedDotRendererBase> _activeRenderers = new(); // 运行时生效的渲染器列表
        private RedDotRendererBase[] _rendererSnapshot; // 刷新遍历用的快照（增删时失效，稳态复用）
        private IRedDotContext _context; // 可注入的上下文（默认回退门面单例，便于测试）
        private string _pendingKey;      // Start 之前 SetKey 记录的目标 key
        private bool _initialized;       // Initialize 是否已执行（区分"未启动"与"已启动但无节点"）
        private bool _destroyed;         // 是否已销毁：Initialize/SetKey/Refresh 在异步挂起点后据此放弃订阅与渲染
        private bool _subscribed;        // 是否已订阅节点事件：防止 Initialize 异步窗口与 AddRenderer 双重订阅

        // 延迟解析上下文
        private IRedDotContext Context => _context ?? RedDotSystem.Instance;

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

        // 解绑当前节点（幂等）
        private void UnbindNode()
        {
            if (_node != null && _subscribed)
                _node.OnValueChanged -= Refresh;
            _subscribed = false;
            _node = null;
        }

        // 统一订阅入口：确保同一节点只订阅一次。
        // Initialize 的 await 窗口与 AddRenderer 可能并发调用，必须靠 _subscribed 去重。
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

        // 异步初始化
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

        // 刷新事件回调
        private void Refresh(RedDotNode node)
        {
            RefreshAsync(node).Forget();
        }

        // 异步刷新所有渲染器（每个渲染器内部根据 node.Number 自行决定显隐）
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
                    D.Error($"[RedDotView] {render} Render failed: {e.Message}");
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
        /// <param name="render">要添加的渲染器<para>Renderer to add</para>
        /// </param>
        public void AddRenderer(RedDotRendererBase render)
        {
            if (render == null || _activeRenderers.Contains(render)) return;
            _activeRenderers.Add(render);
            _rendererSnapshot = null;

            // 若此前 SetKey 因无渲染器而跳过绑定，这里补上：
            // 订阅事件并刷新，避免渲染器加入后节点变更永远不触发。
            // 用 BindNode 的 _subscribed 标记去重，覆盖 Initialize 的 await 竞态窗口。
            if (!_destroyed && _initialized && !_subscribed && !string.IsNullOrEmpty(key))
            {
                if (BindNode(key))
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
                _rendererSnapshot = null;
        }
    }
}