/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-07-04 08:50:26
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:59:51
 * ScriptVersion: 0.1
 * ===============================================
 */

namespace EasyFramework
{
    /// <summary>
    /// Direction of circulation
    /// <para>循环方向</para>
    /// </summary>
    public enum LoopDirectionType
    {
        /// <summary>
        /// 向右或向上循环（正向）
        /// <para>Loop right or up (forward direction)</para>
        /// </summary>
        RightOrUp = -1,
        /// <summary>
        /// 向左或向下循环（反向）
        /// <para>Loop left or down (reverse direction)</para>
        /// </summary>
        LeftOrDown = 1,
    }
}