/*
 * ================================================
 * Describe:        框架延迟更新接口
 * Author:          Alvin5100
 * CreationTime:    2026-05-15 16:48:42
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-11-03 11:40:00
 * ScriptVersion:   0.1
 * ===============================================
 */

namespace EasyFramework
{
    /// <summary>
    /// 延迟更新,每帧中最后更新的内容
    /// <para>Delayed update, the last updated content in each frame</para>
    /// </summary>
    public interface ILateUpdate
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
        /// 延迟更新,每帧中最后更新的内容
        /// <para>Delayed update, the last updated content in each frame</para>
        /// </summary>
        /// <param name="elapse">逻辑流逝时间，以秒为单位<para>The interval in seconds from the last frame to the current one</para></param>
        /// <param name="realElapse">真实流逝时间，以秒为单位<para>The timeScale-independent interval in seconds from the last frame to the current one</para></param>
        void LateUpdate(float elapse, float realElapse);

        #endregion
    }
}