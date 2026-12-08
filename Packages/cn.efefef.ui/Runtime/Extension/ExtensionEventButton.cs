/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-05-05 21:47:21
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:21:01
 * ScriptVersion:   0.1
 * ===============================================
 */

using System.Collections.Generic;
using UnityEngine.Events;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 扩展按钮事件
    /// <para>Extension button event</para>
    /// </summary>
    public static class ExtensionEventButton
    {
        #region ButtonPro

        /// <summary>
        /// 向列表注册自身，并且绑定事件
        /// <para>Register in a list and bind the event</para>
        /// </summary>
        /// <param name="button">按钮<para>The button</para></param>
        /// <param name="events">事件<para>The event callback</para></param>
        /// <param name="list">按钮列表<para>Button list manager</para></param>
        /// <returns>按钮自身，支持链式调用<para>The button itself, for chaining</para></returns>
        public static ButtonPro RegisterInListAndBindEvent(this ButtonPro button, UnityAction events,
            ref List<ButtonPro> list)
        {
            list ??= new List<ButtonPro>();

            button.onClick.AddListener(events);
            list.Add(button);
            return button;
        }

        #endregion

        #region List<ButtonPro>

        /// <summary>
        /// 释放所有按钮事件并且从列表中逐一删除按钮
        /// <para>Release all button events and remove the buttons from the list one by one</para>
        /// </summary>
        /// <param name="buttons">按钮列表<para>Button list</para></param>
        public static List<ButtonPro> ReleaseAndRemoveEvent(this List<ButtonPro> buttons)
        {
            if (null == buttons)
                return null;

            int tempLength = buttons.Count;

            while (--tempLength >= 0)
            {
                // 列表元素可能被外部置空（按钮销毁/热更对象释放），跳过避免 NRE
                if (buttons[tempLength] != null)
                    buttons[tempLength].onClick.RemoveAllListeners();
            }

            buttons.Clear();
            return buttons;
        }

        #endregion
    }
}