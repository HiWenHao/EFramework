/*
 * ================================================
 * Describe:      This script is used to renderer for Image type.
 * Author:        Alvin5100, AI
 * CreationTime:  2026-05-13 15:13:47
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-16 16:00:00
 * ScriptVersion: 0.1
 * ===============================================
 */

using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace EasyFramework.RedDot
{
    /// <summary>
    /// 红点渲染器：显示图片（Image类型）
    /// <para>Red dot renderer for Image type</para>
    /// </summary>
    [RequireComponent(typeof(Image))]
    public class ImageRenderer : RedDotRendererBase
    {
        // 显示图片的组件 / Component for displaying images
        [HeaderPro("显示图片的组件", "Component for displaying images")]
        [SerializeField] private Image image;

        // 渲染版本号（防止异步错位）/ Render version counter (guards against async races)
        private int _renderVersion = 0;

#if UNITY_EDITOR
        private void Reset()
        {
            image = GetComponent<Image>();
        }
#endif

        /// <summary>
        /// 渲染图片节点
        /// <para>Render image node</para>
        /// </summary>
        public override async UniTask Render(RedDotNode node)
        {
            if (!image) return; // 运行时 AddComponent 未走 Reset 时防御
            int currentVersion = ++_renderVersion;
            bool active = node.Number > 0;
            image.gameObject.SetActive(active);
            if (!active) return;
            if (string.IsNullOrEmpty(node.ImagePath)) return;

            var sprite = await node.LoadSpriteAsync(node.ImagePath);
            if (currentVersion != _renderVersion) return; // 旧的请求被丢弃
            // U18-09：await 期间 image 可能被销毁（如所属 GameObject 被 Destroy），
            // 只判版本号不够——裸访问 image.sprite 会抛 MissingReferenceException
            if (!image) return;
            image.sprite = sprite;
        }

        /// <summary>
        /// 隐藏图片显示
        /// <para>Hide image display</para>
        /// </summary>
        public override void Hide()
        {
            if (image) image.gameObject.SetActive(false);
        }
    }
}