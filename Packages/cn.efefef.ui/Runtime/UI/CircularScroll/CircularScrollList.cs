/*
 * ================================================
 * Describe:        循环滚动列表 - 核心控制器
 * Author:          Alvin8412
 * CreationTime:    2026-06-18 16:45:51
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.1
 * ================================================
 */

using System.Collections;
using System.Collections.Generic;
using EasyFramework.Pool;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 循环滚动列表 — 核心控制器
    /// <para>Circular scrolling list - core controller</para>
    /// </summary>
    [RequireComponent(typeof(ScrollRect))]
    public class CircularScrollList : MonoBehaviour, IBeginDragHandler, IEndDragHandler
    {
        #region Inspector - 序列化字段

        [HeaderPro("基础配置", "Base Config", HeaderProType.Title)]
        [HeaderPro("滚动区域", "Scroll Rect", HeaderProType.Note)]
        [SerializeField, Tooltip("ScrollRect 组件（自动获取）")]
        private ScrollRect _scrollRect;

        [HeaderPro("内容节点", "Content", HeaderProType.Note)]
        [SerializeField, Tooltip("Content 节点（自动获取）")]
        private RectTransform _content;

        [HeaderPro("元素预制体", "Item Prefab", HeaderProType.Note)]
        [SerializeField, Tooltip("列表项 Prefab，需挂载 CircularScrollItem 或其子类")]
        private GameObject _itemPrefab;

        [HeaderPro("元素尺寸", "Item Size", HeaderProType.Note)]
        [SerializeField, Tooltip("单个 Item 的高度（垂直模式）或宽度（水平模式）")]
        private float _itemSize = 100f;

        [HeaderPro("数据总数", "Total Count", HeaderProType.Note)]
        [SerializeField, Tooltip("数据总条数")]
        private int _totalCount;

        [HeaderPro("缓冲数量", "Buffer Count", HeaderProType.Note)]
        [SerializeField, Tooltip("额外缓冲的 Item 数量（视口外预创建，减少闪烁）")]
        private int _bufferCount = 2;

        [HeaderPro("方向", "Direction", HeaderProType.Title)]
        [HeaderPro("滚动方向", "Scroll Direction", HeaderProType.Note)]
        [SerializeField, Tooltip("滚动方向，选择后自动配置 ScrollRect")]
        private Direction _direction = Direction.Vertical;

        [HeaderPro("循环模式", "Loop Mode", HeaderProType.Title)]
        [HeaderPro("启用循环", "Enable Loop", HeaderProType.Note)]
        [SerializeField, Tooltip("是否开启循环滚动")]
        private bool _enableLoop = true;

        [HeaderPro("吸附配置", "Snap Config", HeaderProType.Title)]
        [HeaderPro("吸附模式", "Snap Mode", HeaderProType.Note)]
        [SerializeField, Tooltip("吸附模式")]
        private SnapAlignment _snapMode = SnapAlignment.None;

        [HeaderPro("吸附时长（秒）", "Snap Duration (s)", HeaderProType.Note)]
        [SerializeField, Tooltip("吸附动画时长（秒）")]
        private float _snapDuration = 0.25f;

        [HeaderPro("吸附曲线", "Snap Curve", HeaderProType.Note)]
        [SerializeField, Tooltip("吸附缓动曲线")]
        private AnimationCurve _snapCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [HeaderPro("吸附速度阈值", "Snap Velocity Threshold", HeaderProType.Note)]
        [SerializeField, Tooltip("ScrollRect 惯性速度低于此值（像素/秒）时触发自动吸附，让滑动先自然减速再贴靠")]
        private float _snapVelocityThreshold = 50f;

        [HeaderPro("滚动动画", "Scroll Animation", HeaderProType.Title)]
        [HeaderPro("默认滚动时长（秒）", "Default Scroll Duration (s)", HeaderProType.Note)]
        [SerializeField, Tooltip("ScrollToIndex 默认动画时长（秒）")]
        private float _defaultScrollDuration = 0.4f;

        [HeaderPro("默认滚动曲线", "Default Scroll Curve", HeaderProType.Note)]
        [SerializeField, Tooltip("ScrollToIndex 默认缓动曲线")]
        private AnimationCurve _defaultScrollCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [HeaderPro("事件", "Events", HeaderProType.Title)]
        [HeaderPro("开始滚动", "Scroll Started", HeaderProType.Note)]
        [SerializeField, Tooltip("开始拖拽/滚动时触发")]
        private UnityEvent _onScrollStarted = new UnityEvent();

        [HeaderPro("滚动结束", "Scroll Ended", HeaderProType.Note)]
        [SerializeField, Tooltip("滚动停止（含吸附完成）时触发，参数为当前选中索引")]
        private UnityEvent<int> _onScrollEnded = new UnityEvent<int>();

        [HeaderPro("元素创建", "Item Created", HeaderProType.Note)]
        [SerializeField, Tooltip("Item 被创建/复用时触发，参数：Item GameObject、数据索引")]
        private UnityEvent<GameObject, int> _onItemCreated = new UnityEvent<GameObject, int>();

        [HeaderPro("元素回收", "Item Recycled", HeaderProType.Note)]
        [SerializeField, Tooltip("Item 被回收时触发，参数：Item GameObject、数据索引")]
        private UnityEvent<GameObject, int> _onItemRecycled = new UnityEvent<GameObject, int>();

        #endregion

        #region Event - 订阅事件

        /// <summary>
        /// 开始滚动
        /// <para>Invoked when scrolling starts</para>
        /// </summary>
        public UnityEvent OnScrollStarted => _onScrollStarted;

        /// <summary>
        /// 滚动结束 [int selectedIndex]
        /// <para>Invoked when scrolling ends [int selectedIndex]</para>
        /// </summary>
        public UnityEvent<int> OnScrollEnded => _onScrollEnded;

        /// <summary>
        /// Item 创建/复用
        /// <para>Invoked when an item is created or reused</para>
        /// </summary>
        public UnityEvent<GameObject, int> OnItemCreated => _onItemCreated;

        /// <summary>
        /// Item 回收
        /// <para>Invoked when an item is recycled</para>
        /// </summary>
        public UnityEvent<GameObject, int> OnItemRecycled => _onItemRecycled;

        #endregion

        #region 公开属性

        /// <summary>
        /// 当前选中的数据索引
        /// <para>Currently selected data index</para>
        /// </summary>
        public int SelectedIndex { get; private set; }

        /// <summary>
        /// 当前数据总量
        /// <para>Current total data count</para>
        /// </summary>
        public int TotalCount => _totalCount;

        /// <summary>
        /// 开启循环
        /// <para>Enable circular scrolling</para>
        /// </summary>
        public bool EnableLoop
        {
            get => _enableLoop;
            set
            {
                if (_enableLoop == value) return;
                _enableLoop = value;
                ApplyLoopMode();
                Reinitialize(_totalCount);
            }
        }

        /// <summary>
        /// 滚动方向
        /// <para>Scroll direction</para>
        /// </summary>
        public Direction ScrollDirection
        {
            get => _direction;
            set
            {
                if (_direction == value) return;
                _direction = value;
                ApplyDirection();
                Reinitialize(_totalCount);
            }
        }

        /// <summary>
        /// 当前吸附模式
        /// <para>Current snap alignment mode</para>
        /// </summary>
        public SnapAlignment CurrentSnapMode
        {
            get => _snapMode;
            set => _snapMode = value;
        }

        /// <summary>
        /// 是否正在吸附动画中
        /// <para>Whether a snap animation is in progress</para>
        /// </summary>
        public bool IsSnapping { get; private set; }

        /// <summary>
        /// 是否正在滚动动画中
        /// <para>Whether a scroll-to-target animation is in progress</para>
        /// </summary>
        public bool IsScrollingToTarget { get; private set; }

        /// <summary>
        /// 当前活跃的 Item 数量
        /// <para>Number of currently active items</para>
        /// </summary>
        public int ActiveItemCount => _activeSlots.Count;

        #endregion

        #region 内部数据

        // 列表项槽位：记录虚拟索引与 Item 实例的映射 / Item slot: maps a virtual index to an Item instance
        private struct ItemSlot
        {
            public int VirtualIndex;
            public CircularScrollItem Item;
        }

        // PoolManager 对象池是否已初始化 / Whether the PoolManager pool is initialized
        private bool _poolInitialized;
        // 建池时的 prefab InstanceID，用于检测 prefab 变更 / Prefab InstanceID at pool creation, used to detect prefab changes
        private int _lastPoolPrefabId;
        // 创建对象池时使用的 prefab（池的 key），prefab 变更时据此销毁旧池 / Prefab used when creating the pool (the pool key); used to destroy the old pool when the prefab changes
        private GameObject _poolPrefab;
        // 预制体缺 CircularScrollItem 的错误只报一次，避免每帧刷屏 / Report a missing CircularScrollItem only once to avoid per-frame log spam
        private static bool _missingItemComponentReported;
        // viewport 回退只提示一次 / Report the viewport fallback only once
        private bool _viewportFallbackReported;

        // 当前滚动动画协程 / Current scroll animation coroutine
        private Coroutine _snapCoroutine;
        // ScrollToIndex 跳转动画协程 / ScrollToIndex jump animation coroutine
        private Coroutine _scrollToCoroutine;

        // 拖拽松手后等待 ScrollRect 惯性减速再触发吸附 / After drag release, wait for ScrollRect inertia to slow down before snapping
        private bool _pendingSnap;

        // 不吸附（None）时判定"滚动停止"的速度阈值：ScrollRect 惯性衰减到 0 才算停止，
        // 不能复用吸附阈值（50），否则惯性滚动中途就误报结束 / Velocity threshold for "scrolling stopped" in None mode
        private const float ScrollStoppedVelocity = 0.01f;

        // ScrollRect 的值变化监听 / ScrollRect value-changed listener flag
        private bool _isScrollListenerRegistered;

        // 标记：是否需要在下一帧刷新可见项（用于跳转后延迟刷新） / Flag: whether to refresh visible items next frame (for deferred refresh after a jump)
        private bool _pendingRefresh;

        // 当前活跃的 Item 槽位列表 / List of currently active item slots
        private readonly List<ItemSlot> _activeSlots = new List<ItemSlot>();

        // 缓存HashSet，避免每帧GC分配（替代 UpdateVisibleItems 中的 new HashSet<int>()） / Cached HashSet to avoid per-frame GC allocation (replaces new HashSet<int>() in UpdateVisibleItems)
        private readonly HashSet<int> _neededIndices = new HashSet<int>();

        #endregion

        #region Life Cycle - 生命周期

        private void Awake() => ApplyDirection();

        private void OnEnable()
        {
            if (_scrollRect == null) return;
            _scrollRect.onValueChanged.AddListener(OnScrollValueChanged);
            _isScrollListenerRegistered = true;
        }

        private void OnDisable()
        {
            if (_scrollRect != null && _isScrollListenerRegistered)
            {
                _scrollRect.onValueChanged.RemoveListener(OnScrollValueChanged);
                _isScrollListenerRegistered = false;
            }

            StopAllSnapAnimations();
        }

        private void OnDestroy()
        {
            ClearAllItems();

            if (_poolInitialized && _poolPrefab != null)
            {
                // 用创建池时的 prefab（池 key）销毁，而非可能已变更的 _itemPrefab
                if (TryGetPool(out var pool))
                    pool.DestroyGameObjectPool(_poolPrefab);
                _poolInitialized = false;
                _poolPrefab = null;
            }

            if (_scrollRect == null || !_isScrollListenerRegistered) return;
            _scrollRect.onValueChanged.RemoveListener(OnScrollValueChanged);
            _isScrollListenerRegistered = false;
        }

        private void Update()
        {
            if (_pendingSnap && !IsSnapping && !IsScrollingToTarget && _scrollRect != null)
            {
                // 吸附模式：速度降到阈值以下（或顶到边界）就贴靠；
                // None 模式：不吸附，必须等惯性真正归零，否则滚动中途就误报"已停止"
                bool stopped = _snapMode == SnapAlignment.None
                    ? _scrollRect.velocity.magnitude <= ScrollStoppedVelocity
                    : _scrollRect.velocity.magnitude <= _snapVelocityThreshold || IsAtScrollBoundary();

                if (stopped)
                {
                    _pendingSnap = false;
                    // 只有吸附模式才清速度：None 模式保持原有惯性衰减
                    if (_snapMode != SnapAlignment.None)
                        _scrollRect.velocity = Vector2.zero;
                    TrySnap();
                }
            }

            if (!_pendingRefresh) return;
            _pendingRefresh = false;
            Canvas.ForceUpdateCanvases();
            UpdateVisibleItems();
        }

        #endregion

        #region Public Function - 公开函数

        /// <summary>
        /// 初始化列表
        /// <para>Initialize the list.</para>
        /// </summary>
        /// <param name="totalCount">数据总条数<para>Total data count</para></param>
        public void Initialize(int totalCount)
        {
            _totalCount = Mathf.Max(0, totalCount);
            ClearAllItems();
            ApplyContentSize();
            ApplyLoopMode();
            ResetScrollPosition();
            SelectedIndex = 0;
            UpdateVisibleItems();
        }

        /// <summary>
        /// 重新初始化列表（数据条目数变更时调用）
        /// <para>Reinitialize the list (call when the data count changes).</para>
        /// </summary>
        /// <param name="totalCount">新的数据总条数<para>New total data count</para></param>
        public void Reinitialize(int totalCount)
        {
            int oldSelected = SelectedIndex;
            Initialize(totalCount);

            // 尝试恢复选中状态
            if (_totalCount > 0)
            {
                int targetIndex = Mathf.Clamp(oldSelected, 0, _totalCount - 1);
                JumpToIndex(targetIndex);
            }
        }

        /// <summary>
        /// 瞬间跳转到指定索引（无动画）
        /// <para>Instantly jump to the specified index (no animation).</para>
        /// </summary>
        /// <param name="index">目标数据索引<para>Target data index</para></param>
        public void JumpToIndex(int index)
        {
            if (_totalCount <= 0) return;

            StopAllSnapAnimations();

            index = ClampOrWrapIndex(index);
            SelectedIndex = index;

            float targetPos = CalculateSnapPosition(index);
            SetScrollPosition(targetPos);

            _pendingRefresh = true;
            _scrollRect.velocity = Vector2.zero;
        }

        /// <summary>
        /// 动画滚动到指定索引
        /// <para>Animate scrolling to the specified index.</para>
        /// </summary>
        /// <param name="index">目标数据索引<para>Target data index</para></param>
        /// <param name="duration">动画时长（秒），-1 使用默认值<para>Duration in seconds; -1 uses the default</para></param>
        /// <param name="curve">缓动曲线，null 使用默认曲线<para>Easing curve; null uses the default</para></param>
        public void ScrollToIndex(int index, float duration = -1f, AnimationCurve curve = null)
        {
            if (_totalCount <= 0) return;

            StopAllSnapAnimations();

            index = ClampOrWrapIndex(index);
            float targetPos = CalculateSnapPosition(index);
            float startPos = GetScrollPosition();

            // 循环模式下选择最近的路径
            if (_enableLoop)
            {
                targetPos = GetNearestLoopPosition(startPos, targetPos);
            }

            float animDuration = duration > 0f ? duration : _defaultScrollDuration;
            AnimationCurve animCurve = curve ?? _defaultScrollCurve;

            IsScrollingToTarget = true;
            _onScrollStarted?.Invoke();

            _scrollToCoroutine = StartCoroutine(AnimateScrollTo(startPos, targetPos, index, animDuration, animCurve));
        }

        /// <summary>
        /// 获取指定数据索引的 Item（可能为 null，如果不在当前可见范围内）
        /// <para>Get the item at the specified data index (may be null if not currently visible).</para>
        /// <para>循环模式 + 数据量小于可见槽位数时，多个槽位会映射到同一 DataIndex，此处只返回第一个；
        /// 需要全部刷新请用 <see cref="RefreshItem"/>（它会覆盖所有匹配槽位）。</para>
        /// </summary>
        public CircularScrollItem GetItemAtDataIndex(int dataIndex)
        {
            foreach (var slot in _activeSlots)
            {
                // 实例被外部销毁时跳过：与其余遍历口径一致
                if (slot.Item == null) continue;
                if (slot.Item.DataIndex == dataIndex)
                    return slot.Item;
            }

            return null;
        }

        /// <summary>
        /// 刷新全部可见 Item（重新走 OnSetup）
        /// <para>Refresh all visible items (re-runs OnSetup).</para>
        /// </summary>
        public void RefreshAllItems()
        {
            foreach (var slot in _activeSlots)
            {
                if (slot.Item == null) continue;
                slot.Item.OnSetup(slot.Item.DataIndex);
            }
        }

        /// <summary>
        /// 刷新指定索引的 Item
        /// <para>Refresh the item at the specified data index.</para>
        /// <para>循环模式下同一 DataIndex 可能占多个槽位，全部刷新，否则其余槽位仍显示旧内容。</para>
        /// </summary>
        public void RefreshItem(int dataIndex)
        {
            foreach (var slot in _activeSlots)
            {
                if (slot.Item == null || slot.Item.DataIndex != dataIndex) continue;
                slot.Item.OnSetup(dataIndex);
            }
        }

        /// <summary>
        /// 滚动到目标位置（像素），可用于微调
        /// <para>Scroll to the target position in pixels; useful for fine-tuning.</para>
        /// </summary>
        public void ScrollToPosition(float position)
        {
            StopAllSnapAnimations();
            SetScrollPosition(position);
            UpdateVisibleItems();
            UpdateSelectedFromPosition();
        }

        #endregion

        // ==================== IBeginDragHandler / IEndDragHandler ====================

        public void OnBeginDrag(PointerEventData eventData)
        {
            _pendingSnap = false;

            StopAllSnapAnimations();

            _onScrollStarted?.Invoke();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            // 不立即吸附 — 等 Update 中 velocity 自然衰减到阈值以下。
            // None 模式同样要登记：停止检测仍要跑，否则 OnScrollEnded 永不触发、SelectedIndex 永不更新。
            _pendingSnap = true;
        }

        // ==================== ScrollRect 事件 ====================

        private void OnScrollValueChanged(Vector2 normalizedPosition)
        {
            if (!IsSnapping && !IsScrollingToTarget && !_pendingRefresh)
            {
                UpdateVisibleItems();
            }
        }

        // ==================== 核心逻辑：可见项更新 ====================

        /// <summary>
        /// 计算当前应显示哪些虚拟索引的 Item，回收不可见的，创建/定位可见的
        /// <para>Compute which virtual indices should be visible, recycle the hidden ones, and create/position the visible ones</para>
        /// </summary>
        private void UpdateVisibleItems()
        {
            if (_content == null || _itemPrefab == null || _totalCount <= 0 || _itemSize <= 0f) return;

            float viewportSize = GetViewportSize();

            // Canvas 布局未完成时视口尺寸为 0，延迟到下一帧重试
            if (viewportSize <= 0f)
            {
                _pendingRefresh = true;
                return;
            }

            float scrollPos = GetScrollPosition();

            // 计算可见虚拟索引范围
            int firstVirtualIndex = Mathf.FloorToInt(scrollPos / _itemSize) - _bufferCount;
            int lastVirtualIndex = Mathf.CeilToInt((scrollPos + viewportSize) / _itemSize) + _bufferCount;

            // 非循环模式下钳制范围
            if (!_enableLoop)
            {
                firstVirtualIndex = Mathf.Max(0, firstVirtualIndex);
                lastVirtualIndex = Mathf.Min(_totalCount - 1, lastVirtualIndex);
            }

            // 构建当前需要的虚拟索引集合（使用缓存 HashSet 避免每帧 GC 分配）
            _neededIndices.Clear();
            for (int vi = firstVirtualIndex; vi <= lastVirtualIndex; vi++)
            {
                if (!_enableLoop && (vi < 0 || vi >= _totalCount)) continue;

                // 非循环模式已在上方过滤越界，循环模式本就允许任意虚拟索引 → 此处恒需创建
                _neededIndices.Add(vi);
            }

            // 回收不再需要的 Item
            for (int i = _activeSlots.Count - 1; i >= 0; i--)
            {
                if (!_neededIndices.Contains(_activeSlots[i].VirtualIndex))
                {
                    RecycleSlot(i);
                }
            }

            // 为新需要的虚拟索引分配 Item
            foreach (int vi in _neededIndices)
            {
                if (!HasSlotForVirtualIndex(vi))
                {
                    CreateSlot(vi);
                }
            }
        }

        // ==================== Item 槽位管理 ====================

        private bool HasSlotForVirtualIndex(int virtualIndex)
        {
            foreach (var slot in _activeSlots)
            {
                if (slot.VirtualIndex == virtualIndex)
                    return true;
            }

            return false;
        }

        private void CreateSlot(int virtualIndex)
        {
            int dataIndex = _enableLoop ? ModPositive(virtualIndex, _totalCount) : virtualIndex;
            if (dataIndex < 0 || dataIndex >= _totalCount) return;

            CircularScrollItem item = GetFromPool();
            if (item == null) return;

            RectTransform rt = item.RectTransform;
            rt.SetParent(_content, false);

            if (_direction == Direction.Vertical)
            {
                // 垂直模式：顶部拉伸锚点，pivot 顶部对齐
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.sizeDelta = new Vector2(0f, _itemSize);
                rt.anchoredPosition = new Vector2(0f, -virtualIndex * _itemSize);
            }
            else
            {
                // 水平模式：左侧拉伸锚点，pivot 左侧对齐
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.sizeDelta = new Vector2(_itemSize, 0f);
                rt.anchoredPosition = new Vector2(virtualIndex * _itemSize, 0f);
            }

            rt.localScale = Vector3.one;
            item.gameObject.SetActive(true);

            item.OnSetup(dataIndex);

            _activeSlots.Add(new ItemSlot { VirtualIndex = virtualIndex, Item = item });
            _onItemCreated?.Invoke(item.gameObject, dataIndex);
        }

        private void RecycleSlot(int slotIndex)
        {
            var slot = _activeSlots[slotIndex];
            _activeSlots.RemoveAt(slotIndex);

            // 实例已被外部销毁：无处可回收，直接丢弃槽位（否则访问 gameObject 会抛 MissingReference）
            if (slot.Item == null) return;

            int dataIndex = slot.Item.DataIndex;
            var itemGo = slot.Item.gameObject;

            // 先通知外部（在 Item 状态被重置前，确保 DataIndex 等数据仍可读）
            _onItemRecycled?.Invoke(itemGo, dataIndex);

            // 通过 PoolManager 回收（PooledObject 自动处理 SetActive+SetParent）
            // IPoolable.OnDespawn → CircularScrollItem.OnRecycle 自动清理业务状态
            var pooledObj = slot.Item.GetComponent<PooledObject>();
            if (pooledObj && TryGetPool(out var pool))
            {
                pool.Despawn(pooledObj);
            }
            else
            {
                // 安全回退：非池对象（或框架未运行、池不可用）直接销毁
                Destroy(itemGo);
            }
        }

        private void ClearAllItems()
        {
            StopAllSnapAnimations();

            // 回收所有活跃 Item 回到对象池（RecycleSlot 内部 RemoveAt，从尾部逐个回收）
            while (_activeSlots.Count > 0)
            {
                RecycleSlot(_activeSlots.Count - 1);
            }
        }

        // ==================== 对象池 ====================

        // 安全获取池管理器：框架未运行（未 Initialize 或正在 QuitGames）时短路返回 false，
        // 避免 Instance getter 打错误日志后返回 null 再被解引用 / Safe pool access: short-circuits when the framework is not running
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

        private CircularScrollItem GetFromPool()
        {
            if (_itemPrefab == null) return null;
            if (!TryGetPool(out var pool)) return null;

            EnsurePoolCreated(pool);

            var go = pool.Spawn(_itemPrefab);
            if (go == null) return null;

            var item = go.GetComponent<CircularScrollItem>();
            if (item == null)
            {
                // 配置错误：预制体没挂 CircularScrollItem。必须把已 Spawn 的对象还回池，
                // 否则每次刷新都会泄漏一个永不回收的池对象（池 max=-1 且无空闲回收）。
                pool.Despawn(go);
                if (!_missingItemComponentReported)
                {
                    _missingItemComponentReported = true;
                    D.Error(
                        $"[ UiManager ] [ CircularScrollList ] 预制体 [ {_itemPrefab.name} ] 未挂载 CircularScrollItem，无法生成列表项。");
                }
                return null;
            }

            return item;
        }

        /// <summary>
        /// 确保 PoolManager 中已注册当前 prefab 的对象池（首次或 prefab 变更时重建）
        /// <para>Ensure the pool for the current prefab is registered with PoolManager (created on first use or rebuilt when the prefab changes)</para>
        /// </summary>
        private void EnsurePoolCreated(PoolManager pool)
        {
            int prefabId = _itemPrefab.GetInstanceID();

            // prefab 引用变更 → 销毁旧池
            if (_poolInitialized && _lastPoolPrefabId != prefabId)
            {
                // 先回收所有活跃 Item（RecycleSlot 内部 RemoveAt，从尾部逐个回收）
                while (_activeSlots.Count > 0)
                {
                    RecycleSlot(_activeSlots.Count - 1);
                }

                // 池以创建时的 prefab 为 key，必须用旧 prefab 销毁；用 _itemPrefab 会销毁错对象并泄漏旧池
                if (_poolPrefab != null)
                    pool.DestroyGameObjectPool(_poolPrefab);
                _poolInitialized = false;
                _poolPrefab = null;
            }

            if (_poolInitialized) return;
            int visibleCount = Mathf.CeilToInt(GetViewportSize() / Mathf.Max(1f, _itemSize));
            int initialCount = Mathf.Max(visibleCount + _bufferCount * 2 + 2, 4);

            pool.CreateGameObjectPool(
                _itemPrefab,
                _content,
                initialCount,
                -1,
                -1f
            );
            _poolInitialized = true;
            _lastPoolPrefabId = prefabId;
            _poolPrefab = _itemPrefab;
        }

        // ==================== 吸附逻辑 ====================

        /// <summary>
        /// 吸附到最近的项（仅在速度已降至阈值以下时调用）
        /// <para>Snap to the nearest item (called only after velocity has dropped below the threshold)</para>
        /// </summary>
        private void TrySnap()
        {
            if (_totalCount <= 0) return;

            // 不吸附时没有吸附动画，但滚动确实停了：仍要更新选中项并派发 OnScrollEnded，
            // 否则 None 模式下这两个契约永远不生效
            if (_snapMode == SnapAlignment.None)
            {
                UpdateSelectedFromPosition();
                _onScrollEnded?.Invoke(SelectedIndex);
                return;
            }

            int nearestIndex = FindNearestSnapIndex();
            float targetPos = CalculateSnapPosition(nearestIndex);

            if (_enableLoop)
                targetPos = GetNearestLoopPosition(GetScrollPosition(), targetPos);

            StartSnapAnimation(targetPos, nearestIndex);
        }

        /// <summary>
        /// 找到最近的吸附目标索引
        /// <para>Find the nearest snap-target index</para>
        /// </summary>
        private int FindNearestSnapIndex()
        {
            float scrollPos = GetScrollPosition();
            float viewportSize = GetViewportSize();

            // 计算视口中吸附点的内容坐标
            float snapPointInContent = _snapMode switch
            {
                SnapAlignment.Top => scrollPos,
                SnapAlignment.Center => scrollPos + (viewportSize - _itemSize) * 0.5f,
                SnapAlignment.Bottom => scrollPos + viewportSize - _itemSize,
                _ => scrollPos
            };

            int nearestIndex = Mathf.RoundToInt(snapPointInContent / _itemSize);
            return _enableLoop ? ModPositive(nearestIndex, _totalCount) : Mathf.Clamp(nearestIndex, 0, _totalCount - 1);
        }

        /// <summary>
        /// 计算指定数据索引的吸附位置
        /// <para>Compute the snap position for a given data index</para>
        /// </summary>
        private float CalculateSnapPosition(int dataIndex)
        {
            float viewportSize = GetViewportSize();

            return _snapMode switch
            {
                SnapAlignment.Center =>
                    dataIndex * _itemSize - (viewportSize - _itemSize) * 0.5f,
                SnapAlignment.Bottom =>
                    dataIndex * _itemSize - (viewportSize - _itemSize),
                _ => dataIndex * _itemSize
            };
        }

        /// <summary>
        /// 循环模式下找到距离当前位置最近的目标位置
        /// <para>In loop mode, find the target position nearest to the current position</para>
        /// </summary>
        private float GetNearestLoopPosition(float currentPos, float targetPos)
        {
            float contentSize = _totalCount * _itemSize;
            float halfContent = contentSize * 0.5f;

            // 将 targetPos 调整到 currentPos 附近（在 ± halfContent 范围内）
            float diff = targetPos - currentPos;
            // 将 diff 包装到 [-halfContent, halfContent]
            diff = ((diff + halfContent) % contentSize + contentSize) % contentSize - halfContent;
            return currentPos + diff;
        }

        // ==================== 吸附/滚动动画 ====================

        private void StartSnapAnimation(float targetPos, int targetIndex)
        {
            if (_snapCoroutine != null)
                StopCoroutine(_snapCoroutine);

            IsSnapping = true;
            _snapCoroutine = StartCoroutine(AnimateSnapCoroutine(targetPos, targetIndex));
        }

        private IEnumerator AnimateSnapCoroutine(float targetPos, int targetIndex)
        {
            float startPos = GetScrollPosition();
            float startTime = Time.unscaledTime;

            while (true)
            {
                // 按绝对时间插值：原先用 smoothDeltaTime 折算帧数再逐帧推进，帧率波动时总时长会漂移
                float t = _snapDuration > 0f
                    ? Mathf.Clamp01((Time.unscaledTime - startTime) / _snapDuration)
                    : 1f;
                SetScrollPositionRaw(Mathf.LerpUnclamped(startPos, targetPos, _snapCurve.Evaluate(t)));
                UpdateVisibleItems();
                if (t >= 1f) break;
                yield return null;
            }

            // 曲线末端为 1 时，末帧(t=1)已用 Raw 写入 targetPos；非循环模式另有 SetScrollPosition 兜底。
            // 循环模式不能直接取模（会闪跳），改为等价归一：取模位置的同时同步平移虚拟索引与 Item 锚点，
            // 视觉位置不变且坐标回归规范区间（按当前实际位置归一，自定义曲线末端≠1 时会停在该位置）。
            if (_enableLoop)
                NormalizeLoopPositionAfterAnimation();
            else
                SetScrollPosition(targetPos);
            UpdateVisibleItems();

            SelectedIndex = targetIndex;
            IsSnapping = false;
            _snapCoroutine = null;

            _onScrollEnded?.Invoke(SelectedIndex);
        }

        private IEnumerator AnimateScrollTo(float startPos, float targetPos, int targetIndex, float duration,
            AnimationCurve curve)
        {
            float startTime = Time.unscaledTime;

            while (true)
            {
                float t = duration > 0f ? Mathf.Clamp01((Time.unscaledTime - startTime) / duration) : 1f;
                SetScrollPositionRaw(Mathf.LerpUnclamped(startPos, targetPos, curve.Evaluate(t)));
                UpdateVisibleItems();
                if (t >= 1f) break;
                yield return null;
            }

            // 同上：循环模式按当前实际位置做等价归一，非循环模式仍钳制到有效范围
            if (_enableLoop)
                NormalizeLoopPositionAfterAnimation();
            else
                SetScrollPosition(targetPos);
            UpdateVisibleItems();

            SelectedIndex = targetIndex;
            IsScrollingToTarget = false;
            _scrollToCoroutine = null;

            _onScrollEnded?.Invoke(SelectedIndex);
        }

        private void StopAllSnapAnimations()
        {
            _pendingSnap = false;

            if (_snapCoroutine != null)
            {
                StopCoroutine(_snapCoroutine);
                _snapCoroutine = null;
                IsSnapping = false;
            }

            if (_scrollToCoroutine != null)
            {
                StopCoroutine(_scrollToCoroutine);
                _scrollToCoroutine = null;
                IsScrollingToTarget = false;
            }
        }

        // ==================== 滚动位置辅助方法 ====================

        /// <summary>
        /// 获取标准化滚动位置（永远 >= 0，越大越靠近列表末尾）
        /// 水平模式做符号归一化：scrollPos = -content.anchoredPosition.x
        /// <para>Get the normalized scroll position (always >= 0; larger means closer to the end)</para>
        /// <para>In horizontal mode the sign is normalized: scrollPos = -content.anchoredPosition.x</para>
        /// </summary>
        private float GetScrollPosition()
        {
            if (_content == null) return 0f;
            return _direction == Direction.Vertical
                ? _content.anchoredPosition.y
                : -_content.anchoredPosition.x;
        }

        private void SetScrollPosition(float position)
        {
            if (_content == null) return;

            float contentSize = _totalCount * _itemSize;
            float viewportSize = GetViewportSize();

            if (!_enableLoop)
            {
                float maxPos = Mathf.Max(0f, contentSize - viewportSize);
                position = Mathf.Clamp(position, 0f, maxPos);
            }
            else if (contentSize > 0)
            {
                position = ModPositiveFloat(position, contentSize);
            }

            if (_direction == Direction.Vertical)
                _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, position);
            else
                _content.anchoredPosition = new Vector2(-position, _content.anchoredPosition.y);
        }

        /// <summary>
        /// 直接设置滚动位置，无取模无钳制（用于动画中间帧）
        /// <para>Set the scroll position directly, without wrapping or clamping (for animation intermediate frames)</para>
        /// </summary>
        private void SetScrollPositionRaw(float position)
        {
            if (_content == null) return;
            _content.anchoredPosition = _direction == Direction.Vertical
                ? new Vector2(_content.anchoredPosition.x, position)
                : new Vector2(-position, _content.anchoredPosition.y);
        }

        /// <summary>
        /// 循环模式动画结束后做等价归一：把残留位置取模回 [0, contentSize)，并同步平移活跃槽位的
        /// 虚拟索引与锚点位置，使每个 Item 的视觉位置保持不变。
        /// <para>Normalize the residual scroll position after a loop-mode animation without changing what is
        /// on screen: shift virtual indices and anchored positions by the same period count.</para>
        /// </summary>
        private void NormalizeLoopPositionAfterAnimation()
        {
            if (!_enableLoop || _content == null || _totalCount <= 0 || _itemSize <= 0f)
                return;

            float currentPos = GetScrollPosition();
            float contentSize = _totalCount * _itemSize;
            float normalizedPos = ModPositiveFloat(currentPos, contentSize);
            if (Mathf.Approximately(normalizedPos, currentPos))
                return;

            // 位置变化了 contentSize 的整数倍（contentSize = totalCount * itemSize），
            // 虚拟索引需同向平移相同倍数，锚点按新虚拟索引重设，视觉位置才不变。
            int virtualShift = Mathf.RoundToInt((normalizedPos - currentPos) / _itemSize);
            for (int i = 0; i < _activeSlots.Count; i++)
            {
                ItemSlot slot = _activeSlots[i];
                slot.VirtualIndex += virtualShift;
                _activeSlots[i] = slot;

                // 实例已被外部销毁：槽位索引已平移，跳过锚点重设
                if (slot.Item == null) continue;

                RectTransform rt = slot.Item.RectTransform;
                if (_direction == Direction.Vertical)
                    rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, -slot.VirtualIndex * _itemSize);
                else
                    rt.anchoredPosition = new Vector2(slot.VirtualIndex * _itemSize, rt.anchoredPosition.y);
            }

            SetScrollPosition(normalizedPos);
        }

        private void ResetScrollPosition()
        {
            SetScrollPosition(0f);
        }

        private float GetViewportSize()
        {
            if (!_scrollRect)
                return 0f;

            RectTransform viewport = _scrollRect.viewport;
            if (!viewport)
            {
                // viewport 未赋值时回退到 ScrollRect 自身的 RectTransform（对齐 ScrollListPro），
                // 否则可视区尺寸恒为 0，一个 item 都建不出来。
                viewport = _scrollRect.GetComponent<RectTransform>();
                if (!_viewportFallbackReported)
                {
                    _viewportFallbackReported = true;
                    D.Warning("[ UiManager ] [ CircularScrollList ] ScrollRect.viewport 未赋值，已回退使用 ScrollRect 自身的 RectTransform。");
                }
            }

            if (!viewport)
                return 0f;

            return _direction == Direction.Vertical
                ? viewport.rect.height
                : viewport.rect.width;
        }

        // ==================== 配置应用 ====================

        private void ApplyLoopMode()
        {
            if (_scrollRect == null) return;

            _scrollRect.movementType =
                _enableLoop ? ScrollRect.MovementType.Unrestricted : ScrollRect.MovementType.Clamped;
        }

        private void ApplyContentSize()
        {
            if (_content == null) return;

            float totalSize = _totalCount * _itemSize;
            // 非滚动轴设 0 配合 stretch anchor 自动适配视口尺寸
            if (_direction == Direction.Vertical)
                _content.sizeDelta = new Vector2(0f, totalSize);
            else
                _content.sizeDelta = new Vector2(totalSize, 0f);
        }

        /// <summary>
        /// 根据当前滚动方向配置 ScrollRect 和 Content 锚点
        /// <para>Configure the ScrollRect and Content anchors according to the current scroll direction</para>
        /// </summary>
        private void ApplyDirection()
        {
            if (_scrollRect == null)
                _scrollRect = GetComponent<ScrollRect>();

            if (_scrollRect != null)
            {
                _scrollRect.horizontal = _direction == Direction.Horizontal;
                _scrollRect.vertical = _direction == Direction.Vertical;

                // 运行时自动获取 Content：打包后 OnValidate/Reset 不执行，此处是唯一的运行时兜底
                if (_content == null)
                    _content = _scrollRect.content;
            }

            if (_content == null) return;
            if (_direction == Direction.Vertical)
            {
                _content.anchorMin = new Vector2(0f, 1f);
                _content.anchorMax = new Vector2(1f, 1f);
                _content.pivot = new Vector2(0.5f, 1f);
            }
            else
            {
                _content.anchorMin = new Vector2(0f, 0f);
                _content.anchorMax = new Vector2(0f, 1f);
                _content.pivot = new Vector2(0f, 0.5f);
            }
        }

        // ==================== 工具方法 ====================

        private int ClampOrWrapIndex(int index)
        {
            return _enableLoop ? ModPositive(index, _totalCount) : Mathf.Clamp(index, 0, _totalCount - 1);
        }

        /// <summary>
        /// 非循环模式：内容是否已到边界（忽略速度直接吸附）
        /// <para>In non-loop mode: whether the content has reached a boundary (snap immediately, ignoring velocity)</para>
        /// </summary>
        private bool IsAtScrollBoundary()
        {
            if (_enableLoop || _totalCount <= 0) return false;
            float pos = GetScrollPosition();
            float maxPos = _totalCount * _itemSize - GetViewportSize();
            return pos <= 0f || pos >= maxPos - 0.01f;
        }

        private void UpdateSelectedFromPosition()
        {
            if (_totalCount <= 0) return;

            int index = FindNearestSnapIndex();
            if (index != SelectedIndex)
            {
                SelectedIndex = index;
            }
        }

        /// <summary>
        /// 正数取模（C# 的 % 对负数不友好）—— 整数版本
        /// <para>Positive modulo (C#'s % behaves poorly for negatives) - integer version</para>
        /// </summary>
        private static int ModPositive(int value, int mod)
        {
            if (mod <= 0) return 0;
            int r = value % mod;
            return r < 0 ? r + mod : r;
        }

        /// <summary>
        /// 正数取模 —— 浮点版本
        /// <para>Positive modulo - floating-point version</para>
        /// </summary>
        private static float ModPositiveFloat(float value, float mod)
        {
            if (mod <= 0f) return 0f;
            float r = value % mod;
            return r < 0f ? r + mod : r;
        }

        // ==================== Editor 校验 ====================

#if UNITY_EDITOR
        private void OnValidate()
        {
            // 自动获取组件引用
            if (_scrollRect == null)
                _scrollRect = GetComponent<ScrollRect>();
            if (_scrollRect != null && _content == null)
                _content = _scrollRect.content;

            // 确保参数合法
            _itemSize = Mathf.Max(1f, _itemSize);
            _snapDuration = Mathf.Max(0f, _snapDuration);
            _bufferCount = Mathf.Max(0, _bufferCount);

            // 滚动方向变更时自动配置 ScrollRect + Content 锚点
            if (_scrollRect != null)
            {
                ApplyDirection();
            }
        }

        private void Reset()
        {
            _scrollRect = GetComponent<ScrollRect>();
            if (_scrollRect != null)
            {
                _content = _scrollRect.content;
            }

            _direction = Direction.Vertical;
            ApplyDirection();
        }
#endif
    }
}