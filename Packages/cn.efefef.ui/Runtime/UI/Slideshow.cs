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

        [SerializeField] private UnityEvent<int> onIndexChanged = new UnityEvent<int>(); //  索引变化事件

        /// <summary>索引变化事件 <para>Raised when the centered index changes</para></summary>
        public UnityEvent<int> OnIndexChanged => onIndexChanged;

        /// <summary>当前处于正中的元素 <para>Index of the element currently at the center</para></summary>
        public int CurrentIndex => _index;

        /// <summary>元素总数 <para>Total number of elements</para></summary>
        public int ElementCount => _elementCount;

        protected Slideshow()
        {
        }

        [HeaderPro("行为", "Behavior", HeaderProType.Title)]
        [HeaderPro("移动轴", "Move Axis", HeaderProType.Note)]
        [SerializeField]
        // 移动轴 / Movement axis
        private AxisType _moveAxis = AxisType.Horizontal;

        [HeaderPro("循环方向", "Loop Direction", HeaderProType.Note)] [SerializeField]
        // 循环方向 / Loop direction
        private LoopDirectionType _loopDirection = LoopDirectionType.LeftOrDown;

        [HeaderPro("允许拖拽", "Can Drag", HeaderProType.Note)] [SerializeField]
        // 是否允许拖拽 / Whether dragging is allowed
        private bool _canDrag = false;

        [HeaderPro("自动循环", "Auto Loop", HeaderProType.Note)] [SerializeField]
        // 是否自动循环 / Whether auto-loop is enabled
        private bool _autoLoop = true;

        [HeaderPro("时序", "Timing", HeaderProType.Title)]
        [HeaderPro("切换间隔（帧）", "Spacing Time (frames)", HeaderProType.Note)]
        [SerializeField]
        // 缓动帧数 / Easing frame count
        private int _spacingTime = 150;

        [HeaderPro("循环间隔（秒）", "Loop Space Time (s)", HeaderProType.Note)] [SerializeField]
        // 自动循环间隔 / Auto-loop interval
        private float _loopSpaceTime = 1;

        [HeaderPro("布局", "Layout", HeaderProType.Title)]
        [HeaderPro("元素间距", "Spacing", HeaderProType.Note)]
        [SerializeField]
        // 元素间距 / Element spacing
        private Vector2 _spacing = new Vector2(10, 10);

        [HeaderPro("元素尺寸", "Element Size", HeaderProType.Note)] [SerializeField]
        // 元素尺寸 / Element size
        private Vector2 _elementSize = new Vector2(100, 100);

        // 当前索引（可能为无界计数值） / Current index (may be an unbounded count)
        private int _index = 0;
        // 上次上报的索引 / Last reported index
        private int _preIndex = 0;
        // 缓动已走帧数 / Number of easing frames elapsed
        private int _currentStep = 0;
        // 子元素数量 / Child element count
        private int _elementCount = 0;
        // 自动循环计时 / Auto-loop timer
        private float _currTimeDelta = 0;
        // 是否正在拖拽 / Whether currently dragging
        private bool _dragging = false;
        // 是否正在缓动归位 / Whether easing back into place
        private bool _isNormalizing = false;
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

        protected virtual void Update()
        {
            if (_viewRectTran == null || !ContentIsLongerThanSelf())
                return;

            int s = GetBoundaryState();
            LoopElement(s);
            //缓动回指定位置
            if (_isNormalizing && !_dragging)
            {
                int spacingFrames = Mathf.Max(1, _spacingTime);
                if (_currentStep >= spacingFrames)
                {
                    _isNormalizing = false;
                    _currentStep = 0;
                    _currentPos = Vector2.zero;
                }
                else
                {
                    Vector2 delta = _currentPos / spacingFrames;
                    _currentStep++;

                    foreach (RectTransform i in _viewRectTran)
                    {
                        i.localPosition -= (Vector3)delta;
                    }
                }
            }

            //自动loop
            if (_autoLoop && !_isNormalizing && !_dragging)
            {
                _currTimeDelta += Time.deltaTime;
                if (_currTimeDelta > _loopSpaceTime)
                {
                    _currTimeDelta = 0;
                    MoveToIndex(_index + (int)_loopDirection);
                }
            }

            //检测index是否变化：索引已取模，始终落在 [0, ElementCount)
            UpdateIndex();
        }

        #region Drag Handler

        void IBeginDragHandler.OnBeginDrag(PointerEventData eventData)
        {
            if (!_canDrag || !_contentCheckCache || _viewRectTran == null)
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
            if (!_canDrag || !_contentCheckCache || !_dragging || _viewRectTran == null)
                return;

            if (eventData.button == PointerEventData.InputButton.Left && IsActive() &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewRectTran, eventData.position,
                    eventData.pressEventCamera, out Vector2 vector))
            {
                _isNormalizing = false;
                _currentPos = Vector2.zero;
                _currentStep = 0;

                Vector2 vector2 = vector - _prePos;
                if (_moveAxis == AxisType.Horizontal)
                    vector2.y = 0;
                else
                    vector2.x = 0;

                foreach (RectTransform i in _viewRectTran)
                {
                    i.localPosition += (Vector3)vector2;
                }

                _prePos = vector;
            }
        }

        void IEndDragHandler.OnEndDrag(PointerEventData eventData)
        {
            if (!_canDrag || !_contentCheckCache || !_dragging || _viewRectTran == null)
                return;

            _dragging = false;
            _isNormalizing = true;
            _currentPos = CalcCorrectDeltaPos();
            _currentStep = 0;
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

            float position = _moveAxis == AxisType.Horizontal ? _header.localPosition.x : _header.localPosition.y;
            //  header 每移动一个真实步长即切换一个元素；取负号是因为向正方向拖动时居中元素序号前移。
            //  RoundToInt 消除整步长附近的浮点误差，取模保证索引非负且不越界。
            int rawIndex = Mathf.RoundToInt(-position / step);
            _index = ((rawIndex % ElementCount) + ElementCount) % ElementCount;

            if (_index != _preIndex)
            {
                _preIndex = _index;
                onIndexChanged.Invoke(_index);
            }
        }

        //  单个元素在布局轴上占据的步长 / The step a single element occupies along the layout axis
        private float GetElementStep()
        {
            return _moveAxis == AxisType.Horizontal
                ? _elementSize.x + _spacing.x
                : _elementSize.y + _spacing.y;
        }

        /// <summary>
        /// 调整元素尺寸与初始位置
        /// <para>Resizes elements and resets their initial positions</para>
        /// </summary>
        private void ResizeChildren()
        {
            Vector2 delta = _moveAxis == AxisType.Horizontal
                ? new Vector2(_elementSize.x + _spacing.x, 0)
                : new Vector2(0, _elementSize.y + _spacing.y);

            for (int i = 0; i < ElementCount; i++)
            {
                RectTransform t = GetChild(i);
                if (t != null)
                {
                    t.localPosition = delta * i;
                    t.sizeDelta = _elementSize;
                }
            }

            _isNormalizing = false;
            _currentPos = Vector2.zero;
            _currentStep = 0;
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
            float contentLen = ElementCount * step - (_moveAxis == AxisType.Horizontal ? _spacing.x : _spacing.y);
            float rectLen = _moveAxis == AxisType.Horizontal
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

            if (_moveAxis == AxisType.Horizontal)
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

            Vector2 target = _moveAxis == AxisType.Horizontal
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
            foreach (RectTransform child in _viewRectTran)
            {
                float distance = Mathf.Abs(child.localPosition.x) + Mathf.Abs(child.localPosition.y);
                if (distance >= minDistance)
                    continue;

                minDistance = distance;
                result = child.localPosition;
            }

            return result;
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
        public void MoveToIndex(int ind)
        {
            if (_isNormalizing)
                return;
            if (ind == _index)
                return;

            _isNormalizing = true;
            Vector2 offset = _moveAxis == AxisType.Horizontal
                ? new Vector2(GetElementStep(), 0)
                : new Vector2(0, GetElementStep());

            Vector2 delta = CalcCorrectDeltaPos();
            _currentPos = delta + offset * (ind - _index);
            _currentStep = 0;
        }
    }
}
