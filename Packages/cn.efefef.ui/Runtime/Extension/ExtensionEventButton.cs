/*
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-05-05 21:47:21
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 15:21:01
 * ScriptVersion:   0.1
 */

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.Events;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 扩展按钮事件
    /// <para>Extension button event</para>
    /// </summary>
    public static class ExtensionEventButton
    {
        // 每个列表经本扩展注册的委托：释放时只摘除自己的，不动业务在别处（Inspector / 其它代码）注册的监听。
        // 键用列表而非按钮：同一按钮注册进两个列表时各自记账，释放其中一个不会摘掉另一个的委托。
        // 弱键表避免列表被丢弃后残留条目 / Weak-keyed table so discarded lists leave no entries behind
        private static readonly ConditionalWeakTable<List<ButtonPro>, Dictionary<ButtonPro, UnityAction>>
            RegisteredActions = new();

        #region ButtonPro

        /// <summary>
        /// 向列表注册自身，并且绑定事件（同一按钮在同一列表中重复注册时替换为新委托）
        /// <para>Register in a list and bind the event (re-registering the same button in one list replaces the delegate).</para>
        /// </summary>
        /// <param name="button">按钮<para>The button</para></param>
        /// <param name="events">事件<para>The event callback</para></param>
        /// <param name="list">按钮列表<para>Button list manager</para></param>
        /// <returns>按钮自身，支持链式调用<para>The button itself, for chaining</para></returns>
        /// <remarks>
        /// 记账按「列表实例」保存：调用方不得把同一个引用重新赋成新的 List 实例后再注册，
        /// 否则旧列表记下的委托摘不掉，同一次点击会触发两次。
        /// </remarks>
        public static ButtonPro RegisterInListAndBindEvent(this ButtonPro button, UnityAction events,
            ref List<ButtonPro> list)
        {
            list ??= new List<ButtonPro>();

            // 空委托不注册：AddListener(null) 记不进表，释放时摘不掉
            if (events == null)
                return button;

            if (!RegisteredActions.TryGetValue(list, out var map))
            {
                map = new Dictionary<ButtonPro, UnityAction>();
                RegisteredActions.Add(list, map);
            }

            // 重复注册必须先摘旧委托：只早退会把新委托静默丢弃，旧委托继续响应，一次点击触发多次
            if (map.TryGetValue(button, out var previous))
                button.onClick.RemoveListener(previous);

            button.onClick.AddListener(events);
            map[button] = events;

            if (!list.Contains(button))
                list.Add(button);

            return button;
        }

        #endregion

        #region List<ButtonPro>

        /// <summary>
        /// 释放本扩展注册的按钮事件并且从列表中逐一删除按钮
        /// <para>Release the events registered through this extension and remove the buttons from the list one by one.</para>
        /// </summary>
        /// <param name="buttons">按钮列表<para>Button list</para></param>
        /// <remarks>
        /// 只摘除经 <see cref="RegisterInListAndBindEvent"/> 注册到本列表的委托；按钮上其它来源的监听保持不变。
        /// </remarks>
        public static List<ButtonPro> ReleaseAndRemoveEvent(this List<ButtonPro> buttons)
        {
            if (null == buttons)
                return null;

            // RemoveAllListeners 会把业务自己的监听一并清空，改为按记录的委托摘除
            if (RegisteredActions.TryGetValue(buttons, out var map))
            {
                foreach (var pair in map)
                {
                    // 按钮可能已被外部销毁（Unity 对象判空走重载运算符）
                    if (pair.Key == null)
                        continue;

                    pair.Key.onClick.RemoveListener(pair.Value);
                }

                RegisteredActions.Remove(buttons);
            }

            buttons.Clear();
            return buttons;
        }

        #endregion
    }
}
