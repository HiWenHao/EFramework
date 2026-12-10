/*
 * ================================================
 * Describe:        框架物理更新接口
 * Author:          Alvin8412
 * CreationTime:    2026-05-15 21:16:57
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-11-03 11:40:00
 * ScriptVersion:   0.1
 * ===============================================
 */

namespace EasyFramework
{
    /// <summary>
    /// 物理更新接口
    /// <para>Physics update interface</para>
    /// </summary>
    public interface IFixedUpdate
    {
        #region Properties

        /// <summary>
        /// 只表示实现方自身暂停轮询：由实现方自己置位，EFC 只读取、不改写。
        /// 框架整体的运行/停止由 EFC 统一控制，不会读写本属性，因此不要把它当作全局暂停开关。
        /// <para>Pauses only this listener's own ticking: set by the implementer, read-only for EFC.
        /// Framework-level run/stop is driven by EFC and never reads or writes this property.</para>
        /// </summary>
        bool IsPaused { get; }

        #endregion

        #region Methods

        /// <summary>
        /// 轮询更新
        /// <para>Polls the fixed update</para>
        /// </summary>
        /// <param name="fixedDeltaTime">物理帧间隔，以秒为单位<para>The fixed interval in seconds from the last physics frame to the current one</para></param>
        void FixedUpdate(float fixedDeltaTime);

        #endregion
    }
}