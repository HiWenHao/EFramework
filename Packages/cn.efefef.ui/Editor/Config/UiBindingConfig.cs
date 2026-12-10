/*
 * ================================================
 * Describe:        This script is used to setting auto bind.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2023-02-13 17:36:43
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-10-23 17:20:00
 * ScriptVersion:   0.2
 * ===============================================
 */

using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace EasyFramework.Edit.Windows.ConfigPanel
{
    /// <summary>
    /// 自动绑定全局设置
    /// </summary>
    public class UiBindingConfig : ScriptableObject
    {
        private static UiBindingConfig _instance;

        public static UiBindingConfig Instance
        {
            get
            {
                // 统一走 ConfigManager（内部已含缓存+查找），不再自己重复 CheckAssets。
                if (!_instance)
                    _instance = ConfigManager.Get<UiBindingConfig>(ConfigManager.ConfigEditPath);
                return _instance;
            }
        }

        /// <summary> 图集在工程下的路径 <para>The path of the atlas under the project</para> </summary>
        [SerializeField, HeaderPro("图集在工程下的路径", "The path of the atlas under Engineering")]
        private string _atlasFolder = "Assets/";

        public string AtlasFolder => _atlasFolder;

        /// <summary> UI预制件保存在工程下的路径 <para>The path where the UI prefab is saved under the project</para> </summary>
        [SerializeField, HeaderPro("UI预制件保存在工程下的路径", "The path where the UI prefab is saved under the project")]
        private string _uiPrefabPath = "Assets/";

        public string UIPrefabPath => _uiPrefabPath;

        /// <summary> UI脚本保存在工程下的路径 <para>The path where the UI scripts will be saved under the project</para> </summary>
        [SerializeField, HeaderPro("UI脚本保存在工程下的路径", "The path where the UI scripts will be saved under the project")]
        private string _uiCodePath = "Assets/";

        public string UICodePath => _uiCodePath;

        /// <summary> 创建 Text 时使用的默认字体 <para>The default font used when creating Text</para> </summary>
        [SerializeField, HeaderPro("Text 默认字体", "Default font for Text")]
        private Font _defaultTextFont;

        public Font DefaultTextFont => _defaultTextFont;

        /// <summary> 创建 TextMeshProUGUI 时使用的默认字体 <para>The default font used when creating TextMeshProUGUI</para> </summary>
        [SerializeField, HeaderPro("TextMeshPro 默认字体", "Default font for TextMeshProUGUI")]
        private TMP_FontAsset _defaultTmpFont;

        public TMP_FontAsset DefaultTmpFont => _defaultTmpFont;

        /// <summary>
        /// 组件的缩略名字映射
        /// </summary>
        /// <remarks>
        /// 字段名 <c>_rulePrefixes</c> 同样被序列化进资产，改名会让用户已保存的规则静默丢失；
        /// <see cref="RulePrefixes"/> 的字段名同理。两者都禁止重命名。
        /// </remarks>
        [SerializeField, HeaderPro("组件的缩略名字映射", "Component rule settings")]
        [Space]
        private List<RulePrefixes> _rulePrefixes = new List<RulePrefixes>()
        {
            // 按钮 / 输入
            new RulePrefixes("Btn", "Button"),
            new RulePrefixes("BtnP", "ButtonPro"),
            new RulePrefixes("Tog", "Toggle"),
            new RulePrefixes("TGrp", "ToggleGroup"),
            new RulePrefixes("Sld", "Slider"),
            new RulePrefixes("SclBar", "Scrollbar"),
            new RulePrefixes("SclRect", "ScrollRect"),
            new RulePrefixes("Drop", "Dropdown"),
            new RulePrefixes("DropTmp", "TMP_Dropdown"),
            new RulePrefixes("Ipt", "InputField"),
            new RulePrefixes("IptTmp", "TMP_InputField"),

            // 图片 / 文本
            new RulePrefixes("Img", "Image"),
            new RulePrefixes("ImgP", "ImagePro"),
            new RulePrefixes("RImg", "RawImage"),
            new RulePrefixes("Map", "RadarMap"),
            new RulePrefixes("Txt", "Text"),
            new RulePrefixes("Tmp", "TextMeshProUGUI"),
            new RulePrefixes("Tmp3D", "TextMeshPro"),
            new RulePrefixes("L10n", "LocalizedText"),

            // 布局 / 遮罩
            new RulePrefixes("Cvs", "Canvas"),
            new RulePrefixes("CvsGrp", "CanvasGroup"),
            new RulePrefixes("GridGrp", "GridLayoutGroup"),
            new RulePrefixes("HGrp", "HorizontalLayoutGroup"),
            new RulePrefixes("VGrp", "VerticalLayoutGroup"),
            new RulePrefixes("LElem", "LayoutElement"),
            new RulePrefixes("Csf", "ContentSizeFitter"),
            new RulePrefixes("Arf", "AspectRatioFitter"),
            new RulePrefixes("Mask", "Mask"),
            new RulePrefixes("Mask2D", "RectMask2D"),

            // 渲染 / 其他 UGUI
            new RulePrefixes("Csc", "CanvasScaler"),
            new RulePrefixes("Ray", "GraphicRaycaster"),
            new RulePrefixes("Evt", "EventTrigger"),
            new RulePrefixes("Shadow", "Shadow"),
            new RulePrefixes("Outline", "Outline"),
            new RulePrefixes("UV1", "PositionAsUV1"),
            new RulePrefixes("Rect", "RectTransform"),
            new RulePrefixes("Tran", "Transform"),
            new RulePrefixes("NAnim", "Animator"),
            new RulePrefixes("OAnim", "Animation"),

            // EF 扩展
            new RulePrefixes("Show", "Slideshow"),
            new RulePrefixes("Csl", "CircularScrollList"),
            new RulePrefixes("Csi", "CircularScrollItem"),
            new RulePrefixes("SclList", "ScrollListPro"),
            new RulePrefixes("SclItem", "ScrollProItemBase"),
            new RulePrefixes("Saf", "SafeAreaFitter"),
            new RulePrefixes("Rdv", "RedDotView"),
            new RulePrefixes("Rdr", "RedDotRendererBase"),
        };

        /// <summary> 组件的缩略名字映射 </summary>
        public List<RulePrefixes> RulePrefixes => _rulePrefixes;
    }
}