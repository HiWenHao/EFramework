/*
 * ================================================
 * Describe:      This script is used to .
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2024-01-31 16:59:58
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:48:21
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;

namespace EasyFramework
{
    /// <summary>
    /// The event trigger with on value changed.
    /// <para>值改变触发器</para>
    /// </summary>
    // 刻意不加 `where T : IEquatable<T>`：内部已用 EqualityComparer<T>.Default，
    // 实现了 IEquatable<T> 的类型照样走无装箱路径，未实现的类型退化为 object.Equals。
    // 加约束只会让使用方多写一个接口实现，不会带来任何正确性收益。
    public class BindableProperty<T>
    {
        // 当前值 / Current value
        private T _value = default;

        /// <summary>
        /// 当前值
        /// <para>Current value</para>
        /// </summary>
        public T Value
        {
            get => _value;
            set
            {
                // value 可能为 null（T 为引用类型时），直接 value.Equals 会 NRE
                if (EqualityComparer<T>.Default.Equals(value, _value))
                    return;
                _value = value;

                // 逐个订阅者隔离：一个订阅者抛异常既不能让 set 抛给调用方，也不能让后续订阅者收不到通知
                var handlers = OnValueChanged;
                if (handlers == null)
                    return;

                foreach (var @delegate in handlers.GetInvocationList())
                {
                    var handler = (Action<T>)@delegate;
                    try
                    {
                        handler(_value);
                    }
                    catch (Exception e)
                    {
                        D.Error($"[ BindableProperty<{typeof(T).Name}> ] OnValueChanged 订阅者异常：{e}");
                    }
                }
            }
        }

        /// <summary>
        /// 当值发生变化时
        /// <para>Raised when the value changes</para>
        /// </summary>
        public event Action<T> OnValueChanged;
    }
}