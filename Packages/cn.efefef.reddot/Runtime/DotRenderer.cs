/*
 * ================================================
 * Describe:      This script is used to renderer for Dot type (show/hide).
 * Author:        Alvin5100
 * CreationTime:  2026-05-13 15:12:59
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
    /// 红点渲染器：显示/隐藏红点（Dot类型）
    /// <para>Red dot renderer for Dot type (show/hide)</para>
    /// </summary>
    [RequireComponent(typeof(Image))]
    public class DotRenderer : RedDotRendererBase
    {
        // 显示红点的目标物体 / Target object on which the red dot is displayed
        [HeaderPro("显示红点的目标物体", "The target object with a red dot displayed")]
        [SerializeField] private GameObject target;

#if UNITY_EDITOR
        private void Reset()
        {
            target = GetComponent<Image>().gameObject;
        }
#endif

        /// <summary>
        /// 渲染红点节点
        /// <para>Render red dot node</para>
        /// </summary>
        public override UniTask Render(RedDotNode node)
        {
            if (!target) return UniTask.CompletedTask; // 运行时 AddComponent 未走 Reset 时防御
            target.SetActive(node.Number > 0);
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 隐藏红点
        /// <para>Hide red dot</para>
        /// </summary>
        public override void Hide()
        {
            if (target) target.SetActive(false);
        }
    }
}