/*
 * ================================================
 * Describe:      This script is used to create template ui.
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2022-10-27 14:55:09
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-04-01 15:01:35
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Reflection;
using EasyFramework.Edit;
using EasyFramework.Edit.Windows.ConfigPanel;
using EasyFramework.Pool;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace EasyFramework.Ui
{
    public class CreateUITemplatePrefab
    {
        private const string CircularScrollRectField = "_scrollRect";
        private const string CircularContentField = "_content";
        private const string CircularItemPrefabField = "_itemPrefab";
        private const string ProScrollRectField = "scrollRect";
        private const string ProItemPrefabField = "itemPrefab";
        private const string ChildViewsNodeName = "ChildViews";

        [MenuItem("GameObject/UI/EF/New Ui View", false, 20)]
        static void CreateUINewUIPage(MenuCommand menuCommand)
        {
            RectTransform rect = CreateUIObject(menuCommand, "New Ui View", new[] { typeof(Image) }).transform as RectTransform;
            
            if (rect == null) 
                return;
            
            UiBinding uiBinding = rect.gameObject.AddComponent<UiBinding>();
            // Project 可能尚未创建配置资产：直接取会在半途抛 NRE，留下一个没销毁 Image、没设锚点的半成品节点
            string projectNamespace = ConfigManager.Project?.ScriptNamespace;
            // 非法命名空间不阻断创建（生成代码时会自动过滤并告警），这里只提前提醒去配置面板修正
            if (!string.IsNullOrEmpty(projectNamespace) && !CodeGenGuard.IsValidNamespace(projectNamespace))
                D.Warning(LC.Format("Ui.InvalidProjectNamespace", projectNamespace));
            uiBinding.Namespace = projectNamespace;
            uiBinding.PrefabPath = UiBindingConfig.Instance.UIPrefabPath;
            UnityEngine.Object.DestroyImmediate(rect.GetComponent<Image>());

            rect.anchorMax = Vector2.one;
            rect.anchorMin = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            rect.anchoredPosition = Vector2.zero;

            // 自动生成子面板容器：AddChild 会把子面板挂到该节点下
            GameObject childViews = CreateChild(rect, ChildViewsNodeName, typeof(RectTransform));
            RectTransform childViewsRect = childViews.GetComponent<RectTransform>();
            childViewsRect.anchorMin = Vector2.zero;
            childViewsRect.anchorMax = Vector2.one;
            childViewsRect.sizeDelta = Vector2.zero;
            childViewsRect.anchoredPosition = Vector2.zero;
        }

        [MenuItem("GameObject/UI/EF/Image Pro", false, 40)]
        static void CreateUIImagePro(MenuCommand menuCommand)
        {
            Transform tran = CreateUIObject(menuCommand, "ImagePro", new[] { typeof(ImagePro) }).transform;

            SetUIObjectSize(tran, new Vector2(100f, 100f));
        }

        [MenuItem("GameObject/UI/EF/Button Pro", false, 41)]
        static void CreateUIButtonPro(MenuCommand menuCommand)
        {
            Transform tran = CreateUIObject(menuCommand, "ButtonPro", new[] { typeof(Image), typeof(ButtonPro)}).transform;
            Text tmp = CreateChild(tran, "Text").AddComponent<Text>();

            SetTextDefault(tmp, "ButtonPro");
            SetUIObjectSize(tran, new Vector2(160f, 30f));
            SetUIObjectSize(tmp.transform, Vector2.zero, true);
        }

        [MenuItem("GameObject/UI/EF/Button Pro - TextMeshPro", false, 42)]
        static void CreateUIButtonProTmp(MenuCommand menuCommand)
        {
            Transform tran = CreateUIObject(menuCommand, "ButtonPro(TMP)", new[] { typeof(Image), typeof(ButtonPro)}).transform;
            TextMeshProUGUI tmp = CreateChild(tran, "Text (TMP)").AddComponent<TextMeshProUGUI>();

            SetTextDefault(tmp, "ButtonPro (TMP)");
            SetUIObjectSize(tran, new Vector2(160f, 30f));
            SetUIObjectSize(tmp.transform, Vector2.zero, true);
        }

        [MenuItem("GameObject/UI/EF/Radar Map", false, 44)]
        static void CreateUIRadarMap(MenuCommand menuCommand)
        {
            // RadarMap 自身用 UV 映射铺满 sprite/渐变，无需 Mask 与子 Image
            Transform tran = CreateUIObject(menuCommand, "Radar Map", new[] { typeof(RadarMap) }).transform;
            SetUIObjectSize(tran, Vector2.one * 100.0f);
        }

        [MenuItem("GameObject/UI/EF/Slideshow", false, 45)]
        static void CreateUISlideshow(MenuCommand menuCommand)
        {
            Color[] colors = new[] { Color.gray, Color.yellow, Color.cyan }; 
            Transform tran =
                CreateUIObject(menuCommand, "Slideshow", new[] { typeof(Image), typeof(Mask), typeof(Slideshow) })
                    .transform;
            SetUIObjectSize(tran, new Vector2(200f, 200f));
            for (int i = -1; i < 2; i++)
            {
                //  轮播元素由 Slideshow 运行时重排 / 克隆，不能被 Auto Bind 绑成字段：名字里不带下划线
                Image img = CreateChild(tran, $"Item {i + 2}").AddComponent<Image>();
                img.color = colors[i + 1];
                img.rectTransform.sizeDelta = Vector2.one * 100.0f;
                img.rectTransform.anchoredPosition = Vector2.right * 110.0f * i;
            }

        }

        /// <summary>
        /// 创建循环滚动列表模板
        /// <para>Create a circular scroll list template.</para>
        /// </summary>
        [MenuItem("GameObject/UI/EF/Circular Scroll List", false, 60)]
        static void CreateUICircularScrollList(MenuCommand menuCommand)
        {
            GameObject root = CreateScrollListRoot(menuCommand, "Circular Scroll List", typeof(CircularScrollList));
            CircularScrollList list = root.GetComponent<CircularScrollList>();
            if (list == null)
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ CreateUITemplatePrefab ] 循环滚动列表组件挂载失败",
                    "[ UiManager ] [ CreateUITemplatePrefab ] Failed to attach CircularScrollList component"));
                return;
            }
            RectTransform content = CreateScrollViewStructure(root.transform);

            GameObject item = CreateScrollItemTemplate(content);
            item.AddComponent<CircularScrollItem>();
            // PoolManager 回收依赖 PooledObject，缺失会走回退销毁路径，模板预先挂好
            item.AddComponent<PooledObject>();

            SerializedObject so = new SerializedObject(list);
            so.FindProperty(CircularScrollRectField).objectReferenceValue = root.GetComponent<ScrollRect>();
            so.FindProperty(CircularContentField).objectReferenceValue = content;
            so.FindProperty(CircularItemPrefabField).objectReferenceValue = item;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 创建无限不规则滚动列表模板
        /// <para>Create an infinite irregular scroll list template.</para>
        /// </summary>
        [MenuItem("GameObject/UI/EF/Scroll List Pro", false, 61)]
        static void CreateUIScrollListPro(MenuCommand menuCommand)
        {
            GameObject root = CreateScrollListRoot(menuCommand, "Scroll List Pro", typeof(ScrollListPro));
            ScrollListPro list = root.GetComponent<ScrollListPro>();
            if (list == null)
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ CreateUITemplatePrefab ] 无限滚动列表组件挂载失败",
                    "[ UiManager ] [ CreateUITemplatePrefab ] Failed to attach ScrollListPro component"));
                return;
            }
            RectTransform content = CreateScrollViewStructure(root.transform);

            GameObject item = CreateScrollItemTemplate(content);
            item.AddComponent<ScrollProItemBase>();
            // ScrollProItemBase 依赖 ContentSizeFitter 做自适应测量，占位模板预先挂好
            item.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            SerializedObject so = new SerializedObject(list);
            so.FindProperty(ProScrollRectField).objectReferenceValue = root.GetComponent<ScrollRect>();
            so.FindProperty(ProItemPrefabField).objectReferenceValue = item;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 创建滚动列表根节点（ScrollRect + 列表组件）
        /// <para>Create the scroll list root with ScrollRect and list component.</para>
        /// </summary>
        private static GameObject CreateScrollListRoot(MenuCommand menuCommand, string name, Type listComponentType)
        {
            GameObject root = CreateUIObject(menuCommand, name,
                new[] { typeof(Image), typeof(ScrollRect), listComponentType });
            SetUIObjectSize(root.transform, new Vector2(200f, 300f));
            return root;
        }

        /// <summary>
        /// 构建 Viewport + Content 层级并完成 ScrollRect 引用，返回 Content
        /// <para>Build Viewport + Content hierarchy, wire up ScrollRect, return Content.</para>
        /// </summary>
        private static RectTransform CreateScrollViewStructure(Transform root)
        {
            GameObject viewport = CreateChild(root, "Viewport", typeof(RectTransform), typeof(RectMask2D));
            RectTransform viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.pivot = Vector2.one * 0.5f;
            viewportRect.sizeDelta = Vector2.zero;
            viewportRect.anchoredPosition = Vector2.zero;

            GameObject content = CreateChild(viewport.transform, "Content", typeof(RectTransform));
            RectTransform contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = Vector2.one;
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.sizeDelta = Vector2.zero;
            contentRect.anchoredPosition = Vector2.zero;

            ScrollRect scrollRect = root.GetComponent<ScrollRect>();
            scrollRect.viewport = viewportRect;
            scrollRect.content = contentRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            return contentRect;
        }

        /// <summary>
        /// 创建占位 Item（默认隐藏，供列表克隆），返回其 GameObject
        /// <para>Create a placeholder item (inactive, for list cloning) and return it.</para>
        /// </summary>
        private static GameObject CreateScrollItemTemplate(RectTransform parent)
        {
            GameObject item = CreateChild(parent, "Item", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            RectTransform rect = item.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(200f, 300f);
            rect.anchoredPosition = Vector2.zero;
            item.SetActive(false);
            return item;
        }

        /// <summary>
        /// 创建子节点并对齐父级 layer。
        /// <para>Create a child node and align its layer with the parent.</para>
        /// </summary>
        /// <remarks>
        /// Transform.SetParent 不会复制 layer：手工创建的子节点会留在 Default 层，
        /// ScreenSpaceCamera / WorldSpace 下 UI 相机 cullingMask 只勾 UI 层时这些节点不渲染。
        /// </remarks>
        private static GameObject CreateChild(Transform parent, string name, params Type[] types)
        {
            GameObject child = new GameObject(name, types);
            child.transform.SetParent(parent, false);
            child.layer = parent.gameObject.layer;
            return child;
        }

        [MenuItem("GameObject/UI/EF/About Bind", false, 999)]
        static void CreateUIBind(MenuCommand menuCommand)
        {
            EFConfigsPanel.Open<EFUiBindingConfigPanel>();
        }

        /// <summary>
        /// 设置UI物体尺寸
        /// </summary>
        /// <param name="trans">目标</param>
        /// <param name="size">尺寸</param>
        /// <param name="full">是否填充为父物体大小</param>
        private static void SetUIObjectSize(Transform trans, Vector2 size, bool full = false)
        {
            RectTransform rect = (RectTransform)trans;
            rect.sizeDelta = size;
            rect.localPosition = Vector3.zero;
            if (full)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
            }
        }

        /// <summary>
        /// 设置TMP到默认状态
        /// </summary>
        /// <param name="tmp">目标</param>
        /// <param name="showContents">文本显示内容</param>
        private static void SetTextDefault(TextMeshProUGUI tmp, string showContents)
        {
            tmp.fontSize = 14f;
            tmp.text = showContents;
            tmp.color = Color.black;
            tmp.alignment = TextAlignmentOptions.Center;

            // 配置了默认字体时自动替换，未配置则保持组件自身字体
            UiBindingConfig config = UiBindingConfig.Instance;
            if (config != null && config.DefaultTmpFont != null)
                tmp.font = config.DefaultTmpFont;
        }
        /// <summary>
        /// 设置Text到默认状态
        /// </summary>
        /// <param name="txt">目标</param>
        /// <param name="showContents">文本显示内容</param>
        private static void SetTextDefault(Text txt, string showContents)
        {
            txt.fontSize = 14;
            txt.text = showContents;
            txt.color = Color.black;
            txt.alignment = TextAnchor.MiddleCenter;

            // 配置了默认字体时自动替换，未配置则保持组件自身字体
            UiBindingConfig config = UiBindingConfig.Instance;
            if (config != null && config.DefaultTextFont != null)
                txt.font = config.DefaultTextFont;
        }
        
        static GameObject CreateUIObject(MenuCommand menuCommand, string name, Type[] types)
        {
            GameObject go = new GameObject(name, types);

            Undo.RegisterCreatedObjectUndo(go, $"Create {name}");
            // 以下代码通过反射获取 UGUI 中新增 UI 组件的体验：会自动构建 UI 运行环境
            try
            {
                Type type = Type.GetType("UnityEditor.UI.MenuOptions,UnityEditor.UI.dll", true);
                var method = type.GetMethod("PlaceUIElementRoot", BindingFlags.Static | BindingFlags.NonPublic);
                method.Invoke(null, new object[] { go, menuCommand });
            }
            catch (TargetInvocationException e)
            {
                //  反射调用抛出的外层异常 Message 固定是「Exception has been thrown by the target of an invocation」，
                //  真实原因在 InnerException；半成品节点先回滚，别留在场景里
                D.Error(LC.Tr(
                    "[ UiManager ] [ CreateUITemplatePrefab ] {0}: 挂载组件失败，绝逼是 API 变更!   {1}",
                    "[ UiManager ] [ CreateUITemplatePrefab ] {0}: failed to attach component, the Unity API must have changed!   {1}",
                    types[0].Name, e.InnerException?.Message ?? e.Message));
                Undo.DestroyObjectImmediate(go);
                throw;
            }
            catch (Exception e)
            {
                D.Error(LC.Tr(
                    "[ UiManager ] [ CreateUITemplatePrefab ] {0}: 挂载组件失败，绝逼是 API 变更!   {1}",
                    "[ UiManager ] [ CreateUITemplatePrefab ] {0}: failed to attach component, the Unity API must have changed!   {1}",
                    types[0].Name, e.Message));
                Undo.DestroyObjectImmediate(go);
                throw;
            }

            return go;
        }
    }
}
