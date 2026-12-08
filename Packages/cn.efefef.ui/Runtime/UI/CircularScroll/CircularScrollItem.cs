/*
 * ================================================
 * Describe:        循环滚动列表 - 列表项基类
 * Author:          Alvin8412
 * CreationTime:    2026-06-18 16:42:21
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:16:24
 * ScriptVersion:   0.1
 * ================================================
 */

using UnityEngine;
using EasyFramework.Pool;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 循环滚动列表项基类 —— 挂载到列表项 Prefab 上
    /// <para>Base class for circular scrolling list items — attach to the item Prefab</para>
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class CircularScrollItem : MonoBehaviour, ICircularScrollItem, IPoolable
    {
        // 缓存的 RectTransform / Cached RectTransform
        private RectTransform _rectTransform;

        /// <summary>
        /// 当前绑定的数据索引
        /// <para>Currently bound data index</para>
        /// </summary>
        public int DataIndex { get; set; } = -1;

        /// <summary>
        /// 缓存的 RectTransform
        /// <para>Cached RectTransform reference</para>
        /// </summary>
        public RectTransform RectTransform
        {
            get
            {
                if (_rectTransform == null)
                    _rectTransform = transform as RectTransform;
                return _rectTransform;
            }
        }

        // 接口实现：由 PooledObject 组件同步，与接口约定无行为差异 / Interface implementation: synced by the PooledObject component; no behavioral difference from the contract
        public bool IsFromPool { get; set; }

        // 接口实现：默认空实现，子类按需重写，与接口约定无行为差异 / Interface implementation: default no-op, overridable by subclasses; no behavioral difference from the contract
        public virtual void OnSpawn() { }

        // 与接口约定的差异：额外委托到 OnRecycle 清理项自身的绑定状态 / Difference from the contract: additionally delegates to OnRecycle to clear the item's own binding state
        public virtual void OnDespawn()
        {
            OnRecycle();
        }

        /// <summary>
        /// 当 Item 被分配数据时由列表控制器调用<br/>
        /// 子类重写此方法绑定业务数据
        /// <para>Called by the list controller when the Item is assigned data<br/>
        /// Override this method in subclasses to bind business data</para>
        /// </summary>
        /// <param name="dataIndex">数据索引<para>Data index</para></param>
        public virtual void OnSetup(int dataIndex)
        {
            DataIndex = dataIndex;
        }

        /// <summary>
        /// 当 Item 被回收到对象池时调用<br/>
        /// 子类重写此方法清理业务状态（移除事件监听等）
        /// <para>Called when the Item is recycled back to the pool<br/>
        /// Override this method in subclasses to clean up business state (remove event listeners, etc.)</para>
        /// </summary>
        public virtual void OnRecycle()
        {
            DataIndex = -1;
        }
    }
}
