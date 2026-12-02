/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-05-05 21:47:21
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-11-20 08:23:11
 * ScriptVersion:   0.1
 * ===============================================
 */

using System.Collections.Generic;
using UnityEngine.Events;

namespace EasyFramework.Ui
{
    /// <summary>
    /// Extension button event.扩展按钮事件
    /// </summary>
    public static class ExtensionEventButton
    {
        #region ButtonPro

        /// <summary>
        /// Register inL list and bind event.向列表注册自身，并且绑定事件
        /// </summary>
        /// <param name="button">按钮</param>
        /// <param name="events">事件</param>
        /// <param name="list">Button list manager. 按钮列表</param>
        /// <returns></returns>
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
        /// Releases all button events and removes buttons one by one from the list.释放所有按钮事件并且从列表中逐一删除按钮
        /// </summary>
        /// <param name="buttons">Button list. 按钮列表</param>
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