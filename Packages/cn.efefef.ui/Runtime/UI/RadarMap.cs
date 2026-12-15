/*
 * ================================================
 * Describe:        This script is used to create radar map with iamge.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-02-06 16:08:49
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 用 Image 绘制的雷达图，顶点到中心的距离由百分比驱动。
    /// <para>Radar map drawn with Image; each vertex distance is driven by a percentage.</para>
    /// </summary>
    [AddComponentMenu("UI/Radar Map", 104)]
    [RequireComponent(typeof(CanvasRenderer))]
    public class RadarMap : Image
    {
        /// <summary>
        /// 最少顶点数（少于三条边无法构成多边形）。
        /// <para>Minimum vertex count; fewer than three cannot form a polygon.</para>
        /// </summary>
        public const int MinVertexCount = 3;

        /// <summary>
        /// 最多顶点数（保守上限：远低于 Canvas 16 位索引缓冲的 65535 顶点，够任何正常雷达图用）。
        /// <para>Maximum vertex count; a conservative cap far below the canvas 16-bit index limit of 65535 vertices.</para>
        /// </summary>
        public const int MaxVertexCount = 1024;

        // 一整圈的弧度，用于角度钳制与均分 / Full-circle radians, used for angle clamping and even division
        private const float FullRadian = Mathf.PI * 2f;

        // 半径除数：取较短边的一半 / Radius divisor: half of the shorter side
        private const float RadiusDivisor = 2f;

        // 新增顶点的默认占比（撑满到外圈） / Default ratio for new vertices (stretch to the outer ring)
        private const float DefaultPercent = 1f;

        private RadarMap()
        {
        }

        // 顶点数量，始终 >= MinVertexCount
        [HeaderPro("基础", "Basic", HeaderProType.Title)] [SerializeField]
        private int _vertexCount = MinVertexCount;

        // 顶点到中心的最小距离（只做下限钳制，上限在绘制时按当前半径收敛）
        [HeaderPro("内圈半径", "Inner Radius", HeaderProType.Title)] [SerializeField]
        private float _minDistance;

        // 每个顶点在内圈与外圈之间的插值比例 [0,1]
        [HeaderPro("顶点占比", "Vertex Ratios", HeaderProType.Title)] [SerializeField]
        private float[] _eachPercent;

        // 起始弧度，决定第一个顶点的角度
        [HeaderPro("起始弧度", "Initial Radian", HeaderProType.Title)] [SerializeField]
        private float _initialRadian;

        // 缓存的 RectTransform，避免每次取半径都 GetComponent / Cached RectTransform to avoid GetComponent on every radius read
        private RectTransform _selfTransform;

        // 单位方向缓存（cos/sin），仅在顶点数或起始弧度变化时重建 / Cached unit directions (cos/sin), rebuilt only when vertex count or initial radian changes
        private Vector2[] _unitDirections;
        private int _cachedDirectionCount = -1;
        private float _cachedInitialRadian = float.NaN;

        /// <summary>
        /// 顶点到中心的最小距离，钳制为不小于 0。
        /// <para>Minimum vertex distance from center, clamped to be non-negative.</para>
        /// </summary>
        public float MinDistance
        {
            get => _minDistance;
            set
            {
                float next = Mathf.Max(0f, value);
                if (Mathf.Approximately(_minDistance, next)) return;
                _minDistance = next;
                ChangedAndUpdate();
            }
        }

        /// <summary>
        /// 最大半径，取 RectTransform 较短边的一半，随尺寸实时变化。
        /// <para>Maximum radius: half of the shorter RectTransform side, updated with size.</para>
        /// </summary>
        public float MaxDistance => GetEffectiveRadius();

        /// <summary>
        /// 顶点数量（始终落在 [MinVertexCount, MaxVertexCount]）。
        /// <para>Vertex count (always within [MinVertexCount, MaxVertexCount]).</para>
        /// </summary>
        public int VertexCount
        {
            get => _vertexCount;
            set
            {
                int next = ClampVertexCount(value);
                if (_vertexCount == next) return;
                _vertexCount = next;
                EnsurePercentArray();
                ChangedAndUpdate();
            }
        }

        /// <summary>
        /// 起始弧度，钳制到 [0, 2π]；修改后方向缓存失效并重建网格。
        /// <para>Initial radian, clamped to [0, 2π]; changing it invalidates the direction cache and rebuilds the mesh.</para>
        /// </summary>
        public float InitialRadian
        {
            get => _initialRadian;
            set
            {
                float next = Mathf.Clamp(value, 0f, FullRadian);
                if (Mathf.Approximately(_initialRadian, next)) return;
                _initialRadian = next;
                _cachedDirectionCount = -1;
                ChangedAndUpdate();
            }
        }

        //  顶点数钳制：低于下限构不成多边形，高于上限会让扇形三角化与方向缓存无谓膨胀
        private static int ClampVertexCount(int value)
        {
            return Mathf.Clamp(value, MinVertexCount, MaxVertexCount);
        }

        /// <summary>
        /// 取得 RectTransform，首次访问时缓存。
        /// <para>Get the RectTransform, cached on first access.</para>
        /// </summary>
        private RectTransform SelfTransform
        {
            get
            {
                if (_selfTransform == null)
                    _selfTransform = GetComponent<RectTransform>();
                return _selfTransform;
            }
        }

        protected override void Awake()
        {
            base.Awake();
            _vertexCount = ClampVertexCount(_vertexCount);
            EnsurePercentArray();
            for (int i = 0; i < _eachPercent.Length; i++)
                _eachPercent[i] = Mathf.Clamp01(_eachPercent[i]);
            _minDistance = Mathf.Max(0f, _minDistance);
            _initialRadian = Mathf.Clamp(_initialRadian, 0f, FullRadian);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();

            // 绘制前确保数组容量：反序列化或 Awake 前重建网格时 _eachPercent 可能为 null/短数组，
            // 用实际长度限制循环上界，避免直接按 _vertexCount 索引越界。
            _vertexCount = ClampVertexCount(_vertexCount);
            EnsurePercentArray();
            EnsureDirections();
            int count = Mathf.Min(_vertexCount, Mathf.Min(_eachPercent.Length, _unitDirections.Length));
            if (count < MinVertexCount)
                return;

            float radius = GetEffectiveRadius();
            float minRadius = Mathf.Min(_minDistance, radius);

            // 中心顶点采样 sprite 的 UV 中心，外圈顶点按方向映射到 sprite 的 UV 矩形内的圆，
            // 图集或被裁剪的 sprite 才不会采到别的精灵区域
            const float Center = 0.5f;
            //  GetOuterUV 返回的是 Vector4(xMin, yMin, xMax, yMax)，不是 Rect
            Vector4 outer = sprite != null ? DataUtility.GetOuterUV(sprite) : new Vector4(0f, 0f, 1f, 1f);
            Rect uvRect = new Rect(outer.x, outer.y, outer.z - outer.x, outer.w - outer.y);
            Vector2 uvCenter = uvRect.center;
            Vector2 uvRadius = uvRect.size * Center;
            vh.AddVert(Vector3.zero, color, uvCenter);
            for (int i = 0; i < count; i++)
            {
                float distance = Mathf.Lerp(minRadius, radius, _eachPercent[i]);
                Vector2 direction = _unitDirections[i];
                Vector2 uv = new Vector2(uvCenter.x + direction.x * uvRadius.x, uvCenter.y + direction.y * uvRadius.y);
                vh.AddVert(new Vector3(direction.x * distance, direction.y * distance, 0f), color, uv);
            }

            // 扇形三角化：中心点 0 与各相邻顶点两两成三角形
            for (int i = 0; i < count - 1; i++)
                vh.AddTriangle(0, i + 1, i + 2);
            vh.AddTriangle(0, count, 1);
        }

        /// <summary>
        /// 按 RectTransform 当前尺寸计算有效半径（较短边的一半）。
        /// <para>Calculate effective radius from current RectTransform size (half of shorter side).</para>
        /// </summary>
        private float GetEffectiveRadius()
        {
            RectTransform rect = SelfTransform;
            if (rect == null) return 0f;
            return Mathf.Min(rect.rect.width, rect.rect.height) / RadiusDivisor;
        }

        /// <summary>
        /// 确保 _eachPercent 长度与顶点数一致，扩容部分填默认值。
        /// <para>Ensure _eachPercent length matches vertex count, filling new slots with default.</para>
        /// </summary>
        private void EnsurePercentArray()
        {
            if (_eachPercent != null && _eachPercent.Length == _vertexCount) return;
            float[] next = new float[_vertexCount];
            int copyCount = _eachPercent == null ? 0 : Mathf.Min(_eachPercent.Length, _vertexCount);
            if (copyCount > 0)
                Array.Copy(_eachPercent, next, copyCount);
            for (int i = copyCount; i < _vertexCount; i++)
                next[i] = DefaultPercent;
            _eachPercent = next;
        }

        /// <summary>
        /// 仅在顶点数或起始弧度变化时重建单位方向缓存，避免每次网格重建都算三角函数。
        /// <para>Rebuild unit-direction cache only when vertex count or initial radian changes.</para>
        /// </summary>
        private void EnsureDirections()
        {
            if (_unitDirections != null && _cachedDirectionCount == _vertexCount &&
                Mathf.Approximately(_cachedInitialRadian, _initialRadian))
                return;

            _unitDirections = new Vector2[_vertexCount];
            float delta = FullRadian / _vertexCount;
            float radian = _initialRadian;
            for (int i = 0; i < _vertexCount; i++)
            {
                _unitDirections[i] = new Vector2(Mathf.Cos(radian), Mathf.Sin(radian));
                radian += delta;
            }

            _cachedDirectionCount = _vertexCount;
            _cachedInitialRadian = _initialRadian;
        }

        /// <summary>
        /// 设置指定顶点的占比（0=内圈，1=外圈），越界索引直接忽略。
        /// <para>Set one vertex percentage (0=inner, 1=outer); out-of-range index is ignored.</para>
        /// </summary>
        /// <param name="index">顶点索引（0 到 VertexCount-1）<para>Vertex index (0 to VertexCount-1)</para></param>
        /// <param name="value">占比，钳制到 [0,1]<para>Percentage, clamped to [0,1]</para></param>
        /// <param name="forceUpdate">是否立即重建网格<para>Whether to rebuild the mesh immediately</para></param>
        public void ChangedInfoByIndex(int index, float value, bool forceUpdate = false)
        {
            //  其他组件的 Awake 可能早于本组件执行，此时 _eachPercent 仍为 null
            _vertexCount = ClampVertexCount(_vertexCount);
            EnsurePercentArray();
            if (index < 0 || index >= _vertexCount) return;
            _eachPercent[index] = Mathf.Clamp01(value);
            if (forceUpdate)
                ChangedAndUpdate();
        }

        /// <summary>
        /// 批量设置顶点占比（0=内圈，1=外圈）；只覆盖前 values.Length 个顶点，超出当前顶点数的部分被忽略。
        /// <para>Sets vertex percentages in bulk (0=inner, 1=outer); only the first values.Length vertices are written,
        /// and anything beyond the current vertex count is ignored.</para>
        /// </summary>
        /// <param name="values">占比数组，按顶点索引顺序 <para>Percentage array in vertex-index order</para></param>
        /// <param name="forceUpdate">是否立即重建网格 <para>Whether to rebuild the mesh immediately</para></param>
        public void SetPercents(float[] values, bool forceUpdate = false)
        {
            if (values == null) return;

            _vertexCount = ClampVertexCount(_vertexCount);
            EnsurePercentArray();
            int count = Mathf.Min(values.Length, _eachPercent.Length);
            for (int i = 0; i < count; i++)
                _eachPercent[i] = Mathf.Clamp01(values[i]);

            if (forceUpdate)
                ChangedAndUpdate();
        }

        /// <summary>
        /// 标记网格为脏以触发重建。
        /// <para>Mark the mesh dirty to trigger a rebuild.</para>
        /// </summary>
        public void ChangedAndUpdate()
        {
            SetVerticesDirty();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            _vertexCount = ClampVertexCount(_vertexCount);
            EnsurePercentArray();
            for (int i = 0; i < _eachPercent.Length; i++)
                _eachPercent[i] = Mathf.Clamp01(_eachPercent[i]);
            _minDistance = Mathf.Max(0f, _minDistance);
            _initialRadian = Mathf.Clamp(_initialRadian, 0f, FullRadian);
            // 尺寸可能刚改动，方向与半径缓存需在下次绘制时刷新
            _cachedDirectionCount = -1;
            SetVerticesDirty();
        }
#endif
    }
}
