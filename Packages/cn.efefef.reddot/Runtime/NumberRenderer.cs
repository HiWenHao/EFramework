/*
 * ================================================
 * Describe:      This script is used to renderer for Number type.
 * Author:        Alvin5100
 * CreationTime:  2026-05-13 15:13:30
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-05 13:24:25
 * ScriptVersion: 0.1
 * ===============================================
 */

using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace EasyFramework.RedDot
{
    /// <summary>
    /// 红点渲染器：显示数字（Number类型）
    /// <para>Red dot renderer for Number type</para>
    /// </summary>
    [RequireComponent(typeof(Text))]
    public class NumberRenderer : RedDotRendererBase
    {
        // 数字显示上限，超过显示 "99+" / Max displayed number; shows "99+" beyond it
        private const int MaxDisplay = 99;

        // 显示数字的文本组件 / Text component displaying numbers
        [HeaderPro("显示数字的文本组件","Text component displaying numbers")]
        [SerializeField] private Text text;

#if UNITY_EDITOR
        private void Reset()
        {
            text = GetComponent<Text>();
        }
#endif

        /// <summary>
        /// 渲染数字节点
        /// <para>Render number node</para>
        /// </summary>
        public override UniTask Render(RedDotNode node)
        {
            if (!text) return UniTask.CompletedTask; // 运行时 AddComponent 未走 Reset 时防御
            bool active = node.Number > 0;
            text.gameObject.SetActive(active);
            if (active)
            {
                text.text = node.Number > MaxDisplay ? MaxDisplay + "+" : node.Number.ToString();
            }

            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 隐藏数字显示
        /// <para>Hide number display</para>
        /// </summary>
        public override void Hide()
        {
            if (text) text.gameObject.SetActive(false);
        }
    }
}