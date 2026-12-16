/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-04-10 15:11:01
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 轮播图、幻灯片
    /// <para>Carousel / slideshow component with loop, drag and auto-play support</para>
    /// </summary>
    [AddComponentMenu("UI/Slideshow", 103)]
    [RequireComponent(typeof(CanvasRenderer))]
    [RequireComponent(typeof(UnityEngine.UI.Mask))]
    [RequireComponent(typeof(UnityEngine.UI.Image))]
    public class Slideshow : UIBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        // 边界循环保护额外余量 / Extra margin for the boundary-loop guard
        private const int LoopGuardExtra = 1;

        // 缓动帧数的基准帧率：spacingTime 以 60fps 为基准换算成秒，保证不同帧率下时长一致
        private const float ReferenceFps = 60f;

        /// <summary>
        /// 自动轮播间隔下限：0 或负值会让轮播每帧空转（编辑器面板按同一常量钳制）
        /// <para>Lower bound of the auto-loop interval; zero or negative makes the loop spin every frame.</para>
        /// </summary>
        public const float MinLoopInterval = 0.1f;

        [SerializeField] private UnityEvent<int> onIndexChanged = new UnityEvent<int>(); //  索引变化事件

        /// <summary>索引变化事件 <para>Raised when the centered index changes</para></summary>
        public UnityEvent<int> OnIndexChanged => onIndexChanged;

        /// <summary>当前处于正中的元素 <para>Index of the element currently at the center</para></summary>
        public int CurrentIndex => _index;

        /// <summary>元素总数 <para>Total number of elements</para></summary>
        public int ElementCount => _elementCount;

        /// <summary>
        /// 构造函数（禁止直接 new，仅由 Unity 序列化/AddComponent 创建）。
        /// <para>Constructor (direct instantiation is forbidden; created only by Unity serialization or AddComponent).</para>
        /// </summary>
        protected Slideshow()
        {
        }

        [HeaderPro("行为", "Behavior", HeaderProType.Title)]
        [HeaderPro("移动轴", "Move Axis")]
        [SerializeField]
        // 移动轴 / Movement axis
        private AxisType moveAxis = AxisType.Horizontal;

        [HeaderPro("循环方向", "Loop Direction")] [SerializeField]
        // 循环方向 / Loop direction
        private LoopDirectionType loopDirection = LoopDirectionType.LeftOrDown;

        [HeaderPro("允许拖拽", "Can Drag")] [SerializeField]
        // 是否允许拖拽 / Whether dragging is allowed
        private bool canDrag;

        [HeaderPro("自动循环", "Auto Loop")] [SerializeField]
        // 是否自动循环 / Whether auto-loop is enabled
        private bool autoLoop = true;

        [HeaderPro("时序", "Timing", HeaderProType.Title)]
        [HeaderPro("缓动帧数", "Easing Frames")]
        [SerializeField]
        // 缓动帧数（以 60fps 为基准换算成秒）/ Easing frame count (converted to seconds at a 60fps reference)
        private int spacingTime = 150;

        [HeaderPro("自动轮播间隔（秒）", "Auto-loop Interval (s)")] [SerializeField]
        // 自动循环间隔 / Auto-loop interval
        private float loopSpaceTime = 1;

        [HeaderPro("布局", "Layout", HeaderProType.Title)]
        [HeaderPro("元素间距", "Spacing")]
        [SerializeField]
        // 元素间距 / Element spacing
        private Vector2 spacing = new Vector2(10, 10);

        [HeaderPro("元素尺寸", "Element Size")] [SerializeField]
        // 元素尺寸 / Element size
        private Vector2 elementSize = new Vector2(100, 100);

        // 当前索引（可能为无界计数值） / Current index (may be an unbounded count)
        private int _index;
        // 上次上报的索引 / Last reported index
        private int _preIndex;
        // 缓动已耗时（秒）/ Elapsed easing time (seconds)
        private float _easeElapsed;
        // 子元素数量 / Child element count
        private int _elementCount;
        // 自动循环计时 / Auto-loop timer
        private float _currTimeDelta;
        // 是否正在拖拽 / Whether currently dragging
        private bool _dragging;
        // 是否正在缓动归位 / Whether easing back into place
        private bool _isNormalizing;
        // 内容是否超过视口 / Whether content exceeds the viewport
        private bool _contentCheckCache = true;

        // 上次指针本地坐标 / Last pointer position in local space
        private Vector2 _prePos;
        // 缓动总位移 / Total easing displacement
        private Vector2 _currentPos;
        // 首元素引用 / Reference to the first element
        private RectTransform _header;
        // 视口 RectTransform / Viewport RectTransform
        private RectTransform _viewRectTran;

        // 边界检测用的角坐标缓冲（复用，避免每次 GetWorldCorners 分配数组） / Corner-coordinate buffers for boundary detection (reused to avoid allocating arrays on every GetWorldCorners)
        private readonly Vector3[] _leftCorners = new Vector3[4];
        private readonly Vector3[] _rightCorners = new Vector3[4];
        private readonly Vector3[] _worldCorners = new Vector3[4];

        protected override void Awake()
        {
            base.Awake();
            _viewRectTran = GetComponent<RectTransform>();
            _elementCount = transform.childCount;
            _header = GetChild(0);
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            //  池化复用后索引可能与上次相同：复位 _preIndex 让 onIndexChanged 重新上报一次
            _preIndex = -1;
            //  拖拽中途被关闭时必须复位，否则重新启用后自动轮播永久停摆
            _dragging = false;
            ResizeChildren();
            if (!ContentIsLongerThanSelf())
                return;

            //  边界循环最多执行元素数次，避免异常数据导致死循环
            int guard = 0;
            int s;
            do
            {
                s = GetBoundaryState();
                LoopElement(s);
                guard++;
            } while (s != 0 && guard <= _elementCount + LoopGuardExtra);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            //  拖拽中途被关闭时必须复位，否则重新启用后自动轮播永久停摆
            _dragging = false;
        }

        //  UIBehaviour 没有声明 OnTransformChildrenChanged，这是 MonoBehaviour 消息，不能 override
        protected void OnTransformChildrenChanged()
        {
            //  编辑期不重排，避免改写预制体里设计师摆好的布局；
            //  LoopElement 的 SetSiblingIndex 也会触发本回调，只有数量变化才重新统计与排布
            //  （同一帧「删一个再加一个」数量不变时不重建，新子节点不摆位，由 UpdateIndex / GetChild 的兜底保证不崩）
            if (!Application.isPlaying)
                return;

            int count = transform.childCount;
            if (count == _elementCount)
                return;

            _elementCount = count;
            _header = GetChild(0);
            ResizeChildren();
        }

        protected virtual void Update()
        {
            if (_viewRectTran == null || !ContentIsLongerThanSelf())
                return;

            int s = GetBoundaryState();
            LoopElement(s);
            //缓动回指定位置
            if (_isNormalizing && !_dragging)
            {
                //  按时间而非帧数推进：60fps 与 120fps 下时长一致，且与自动轮播同样受 timeScale 影响
                float duration = Mathf.Max(1, spacingTime) / ReferenceFps;
                float dt = Time.deltaTime;
                if (dt > 0f)
                {
                    float remain = Mathf.Max(0f, duration - _easeElapsed);
                    if (dt >= remain)
                    {
                        //  最后一步把剩余位移一次补齐，避免不同帧率下终点不一致
                        MoveChildren(-(_currentPos * (remain / duration)));
                        _isNormalizing = false;
                        _easeElapsed = 0f;
                        _currentPos = Vector2.zero;
                    }
                    else
                    {
                        _easeElapsed += dt;
                        MoveChildren(-(_currentPos * (dt / duration)));
                    }
                }
            }

            //自动loop
            if (autoLoop && !_isNormalizing && !_dragging)
            {
                _currTimeDelta += Time.deltaTime;
                if (_currTimeDelta > Mathf.Max(MinLoopInterval, loopSpaceTime))
                {
                    _currTimeDelta = 0;
                    MoveToIndex(_index + (int)loopDirection);
                }
            }

            //检测index是否变化：索引已取模，始终落在 [0, ElementCount)
            UpdateIndex();
        }

        #region Drag Handler

        void IBeginDragHandler.OnBeginDrag(PointerEventData eventData)
        {
            if (!canDrag || !_contentCheckCache || _viewRectTran == null)
                return;

            if (eventData.button == PointerEventData.InputButton.Left && IsActive() &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewRectTran, eventData.position,
                    eventData.pressEventCamera, out Vector2 vector))
            {
                _dragging = true;
                _prePos = vector;
            }
        }

        void IDragHandler.OnDrag(PointerEventData eventData)
        {
            if (!canDrag || !_contentCheckCache || !_dragging || _viewRectTran == null)
                return;

            if (eventData.button == PointerEventData.InputButton.Left && IsActive() &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewRectTran, eventData.position,
                    eventData.pressEventCamera, out Vector2 vector))
            {
                _isNormalizing = false;
                _currentPos = Vector2.zero;
                _easeElapsed = 0f;

                Vector2 vector2 = vector - _prePos;
                if (moveAxis == AxisType.Horizontal)
                    vector2.y = 0;
                else
                    vector2.x = 0;

                MoveChildren(vector2);

                _prePos = vector;
            }
        }

        void IEndDragHandler.OnEndDrag(PointerEventData eventData)
        {
            if (!canDrag || !_contentCheckCache || !_dragging || _viewRectTran == null)
                return;

            _dragging = false;
            _isNormalizing = true;
            _currentPos = CalcCorrectDeltaPos();
            _easeElapsed = 0f;
        }

        #endregion

        #region Private Function

        //  按 header 累积位置反推当前居中元素索引，并取模映射到 [0, ElementCount) / Derive the centered element index from the header's accumulated position, then wrap it into [0, ElementCount)
        private void UpdateIndex()
        {
            if (_header == null)
                return;

            float step = GetElementStep();
            if (step <= 1f || ElementCount <= 0)
                return;

            float position = moveAxis == AxisType.Horizontal ? _header.localPosition.x : _header.localPosition.y;
            //  header 每移动一个真实步长即切换一个元素；取负号是因为向正方向拖动时居中元素序号前移。
            //  RoundToInt 消除整步长附近的浮点误差，取模保证索引非负且不越界。
            int rawIndex = Mathf.RoundToInt(-position / step);
            _index = ((rawIndex % ElementCount) + ElementCount) % ElementCount;

            if (_index != _preIndex)
            {
                _preIndex = _index;
                try
                {
                    onIndexChanged.Invoke(_index);
                }
                catch (Exception e)
                {
                    //  回调异常不能中断当帧 Update；_preIndex 已先行赋值，不会每帧重复抛
                    D.Error($"[ UiManager ] [ Slideshow ] onIndexChanged 回调异常 ({name}): {e}");
                }
            }
        }

        //  单个元素在布局轴上占据的步长 / The step a single element occupies along the layout axis
        private float GetElementStep()
        {
            return moveAxis == AxisType.Horizontal
                ? elementSize.x + spacing.x
                : elementSize.y + spacing.y;
        }

        /// <summary>
        /// 调整元素尺寸与初始位置
        /// <para>Resizes elements and resets their initial positions</para>
        /// </summary>
        private void ResizeChildren()
        {
            Vector2 delta = moveAxis == AxisType.Horizontal
                ? new Vector2(elementSize.x + spacing.x, 0)
                : new Vector2(0, elementSize.y + spacing.y);

            for (int i = 0; i < ElementCount; i++)
            {
                RectTransform t = GetChild(i);
                if (t != null)
                {
                    t.localPosition = delta * i;
                    t.sizeDelta = elementSize;
                }
            }

            _isNormalizing = false;
            _currentPos = Vector2.zero;
            _easeElapsed = 0f;
        }

        /// <summary>
        /// 内容是否比视口长
        /// <para>Whether the content is longer than the viewport</para>
        /// </summary>
        private bool ContentIsLongerThanSelf()
        {
            if (_viewRectTran == null)
                return false;

            float step = GetElementStep();
            float contentLen = ElementCount * step - (moveAxis == AxisType.Horizontal ? spacing.x : spacing.y);
            float rectLen = moveAxis == AxisType.Horizontal
                ? _viewRectTran.rect.xMax - _viewRectTran.rect.xMin
                : _viewRectTran.rect.yMax - _viewRectTran.rect.yMin;

            _contentCheckCache = contentLen > rectLen;
            return _contentCheckCache;
        }

        /// <summary>
        /// 检测边界：0 未触界，-1 左(下)触界，1 右(上)触界
        /// <para>Detects boundary: 0 none, -1 left/bottom, 1 right/top</para>
        /// </summary>
        private int GetBoundaryState()
        {
            RectTransform left = GetChild(0);
            RectTransform right = GetChild(ElementCount - 1);
            if (left == null || right == null)
                return 0;

            Vector3[] leftCorners = _leftCorners;
            Vector3[] rightCorners = _rightCorners;
            left.GetWorldCorners(leftCorners);
            right.GetWorldCorners(rightCorners);

            if (moveAxis == AxisType.Horizontal)
            {
                if (leftCorners[0].x >= GetWorldCorner(0, AxisType.Horizontal))
                    return -1;
                if (rightCorners[3].x < GetWorldCorner(3, AxisType.Horizontal))
                    return 1;
            }
            else
            {
                if (leftCorners[0].y >= GetWorldCorner(0, AxisType.Vertical))
                    return -1;
                if (rightCorners[1].y < GetWorldCorner(2, AxisType.Vertical))
                    return 1;
            }

            return 0;
        }

        /// <summary>
        /// 获取视口指定角的世界坐标
        /// <para>Gets a viewport corner in world space</para>
        /// </summary>
        /// <param name="corner">角索引 <para>Corner index</para></param>
        /// <param name="axis">坐标轴 <para>Axis</para></param>
        private float GetWorldCorner(int corner, AxisType axis)
        {
            _viewRectTran.GetWorldCorners(_worldCorners);
            return axis == AxisType.Horizontal ? _worldCorners[corner].x : _worldCorners[corner].y;
        }

        /// <summary>
        /// 把边界元素搬到另一端
        /// <para>Moves the boundary element to the opposite end</para>
        /// </summary>
        /// <param name="dir">循环方向 <para>Loop direction</para></param>
        private void LoopElement(int dir)
        {
            if (dir == 0)
                return;

            RectTransform moveCell;
            RectTransform border;
            if (dir == 1)
            {
                moveCell = GetChild(0);
                border = GetChild(ElementCount - 1);
                if (moveCell == null || border == null)
                    return;
                moveCell.SetSiblingIndex(ElementCount - 1);
            }
            else
            {
                moveCell = GetChild(ElementCount - 1);
                border = GetChild(0);
                if (moveCell == null || border == null)
                    return;
                moveCell.SetSiblingIndex(0);
            }

            Vector2 target = moveAxis == AxisType.Horizontal
                ? (Vector2)border.localPosition + new Vector2(GetElementStep() * dir, 0)
                : (Vector2)border.localPosition + new Vector2(0, GetElementStep() * dir);
            moveCell.localPosition = target;
        }

        /// <summary>
        /// 计算最接近原点的位置作为归位基准
        /// <para>Calculates the position closest to the origin as the normalize target</para>
        /// </summary>
        private Vector2 CalcCorrectDeltaPos()
        {
            if (_viewRectTran == null)
                return Vector2.zero;

            Vector2 result = Vector2.zero;
            float minDistance = float.MaxValue;
            int count = _viewRectTran.childCount;
            for (int i = 0; i < count; i++)
            {
                if (_viewRectTran.GetChild(i) is not RectTransform child)
                    continue;

                float distance = Mathf.Abs(child.localPosition.x) + Mathf.Abs(child.localPosition.y);
                if (distance >= minDistance)
                    continue;

                minDistance = distance;
                result = child.localPosition;
            }

            return result;
        }

        /// <summary>
        /// 整体平移全部子元素；非 RectTransform 子节点跳过，避免每帧抛 InvalidCastException
        /// <para>Moves every child by the given delta; non-RectTransform children are skipped.</para>
        /// </summary>
        private void MoveChildren(Vector2 delta)
        {
            if (_viewRectTran == null)
                return;

            int count = _viewRectTran.childCount;
            for (int i = 0; i < count; i++)
            {
                if (_viewRectTran.GetChild(i) is not RectTransform child)
                    continue;

                child.localPosition += (Vector3)delta;
            }
        }

        /// <summary>
        /// 通过索引检索子元素
        /// <para>Retrieves a child by index</para>
        /// </summary>
        /// <param name="index">子元素索引 <para>Child index</para></param>
        private RectTransform GetChild(int index)
        {
            if (index < 0 || index >= _elementCount || _elementCount != transform.childCount)
                return null;

            return transform.GetChild(index) as RectTransform;
        }

        #endregion

        /// <summary>
        /// 移动到指定索引（相对当前滚动位置的增量目标）
        /// <para>Moves to the target index relative to the current scroll position</para>
        /// </summary>
        /// <param name="ind">目标索引 <para>Target index</para></param>
        /// <returns>是否真的开始移动；正在归位时返回 false
        /// <para>Whether the move started; false while already normalizing</para></returns>
        public bool MoveToIndex(int ind)
        {
            if (_isNormalizing)
                return false;

            _isNormalizing = true;
            Vector2 offset = moveAxis == AxisType.Horizontal
                ? new Vector2(GetElementStep(), 0)
                : new Vector2(0, GetElementStep());

            Vector2 delta = CalcCorrectDeltaPos();
            _currentPos = delta + offset * (ind - _index);
            _easeElapsed = 0f;
            return true;
        }
    }
}
