/*
 * ================================================
 * Describe:        框架更新接口
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-03-02 16:24:48
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-11-03 11:40:00
 * ScriptVersion:   0.1
 * ===============================================
 */

namespace EasyFramework
{
    /// <summary>
    /// Update interface in project.
    /// <para>项目中的更新接口</para>
    /// </summary>
    public interface IUpdate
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
        /// <para>Polls the frame update</para>
        /// </summary>
        /// <param name="elapse">逻辑流逝时间，以秒为单位<para>The interval in seconds from the last frame to the current one</para></param>
        /// <param name="realElapse">真实流逝时间，以秒为单位<para>The timeScale-independent interval in seconds from the last frame to the current one</para></param>
        void Update(float elapse, float realElapse);

        #endregion
    }
}