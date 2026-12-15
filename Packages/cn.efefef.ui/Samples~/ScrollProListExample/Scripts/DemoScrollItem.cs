using System.Runtime.CompilerServices;
using EasyFramework.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace EFExample
{
    /// <summary>
    /// ScrollItemBase 子类演示。
    /// 挂载到 item prefab 上，配合 ScrollListDemo_AutoLayout 使用。
    /// </summary>
    /// <remarks>
    /// item 预制体需要两个子节点：<c>Image</c>（随机高度的图片）与 <c>ContentInfo</c>（文本）。
    /// 菜单「GameObject/UI/EF/Scroll List Pro」生成的占位 Item 只有自身一个 Image、没有子节点，
    /// 直接用本脚本会显示为空，需要自己补上这两个子节点。
    /// </remarks>
    public class DemoScrollItem : ScrollProItemBase
    {
        // ScrollListPro 没有「item 创建」回调，item 只能按父级找到自己的列表，
        // 所以用弱键表登记「列表 → 数据源」：键是列表实例，多个列表互不干扰；
        // 弱键让列表销毁后条目自动回收，不会像静态字段那样跨场景持有旧数据。
        private static readonly ConditionalWeakTable<ScrollListPro, System.Func<int, string>> DataSources = new();

        public Image Bg;
        public Image Tex;
        public Text Contents;

        RectTransform _texRect;

        /// <summary>
        /// 登记列表的数据源；列表拥有者销毁时调用 <see cref="UnregisterDataSource"/> 注销。
        /// </summary>
        public static void RegisterDataSource(ScrollListPro list, System.Func<int, string> dataSource)
        {
            if (list == null) return;
            DataSources.Remove(list);
            if (dataSource != null) DataSources.Add(list, dataSource);
        }

        /// <summary>
        /// 注销列表的数据源。
        /// </summary>
        public static void UnregisterDataSource(ScrollListPro list)
        {
            if (list == null) return;
            DataSources.Remove(list);
        }

        protected override void OnCreate()
        {
            Bg = transform.GetComponent<Image>();
            Tex = transform.Find("Image")?.GetComponent<Image>();
            Contents = transform.Find("ContentInfo")?.GetComponent<Text>();
            _texRect = Tex?.GetComponent<RectTransform>();
            if (_texRect != null)
                _texRect.sizeDelta = new Vector2(300f, Random.value * 300f + 50f);
        }

        protected override void OnShowContent(int dataIndex)
        {
            // 每次展示都重找所属列表：对象池按 itemPrefab 记账，两个列表共用同一预制体时
            // 实例会在列表之间流转，创建时缓存的列表到后面可能已经不是数据来源
            string data = null;
            ScrollListPro list = FindOwningList();
            if (list != null && DataSources.TryGetValue(list, out var source))
                data = source.Invoke(dataIndex);
            // 每次展示都重新随机图片高度，模拟不规则 item
            if (Bg != null)
                Bg.color = (dataIndex % 2 == 0)
                    ? new Color(0.18f, 0.18f, 0.22f)
                    : new Color(0.22f, 0.22f, 0.26f);
            if (Contents != null)
                Contents.text = $"#{dataIndex}: {data}";
        }

        // 逐级向上找列表组件（GetComponent 不受激活状态影响，item 创建时处于未激活状态）
        private ScrollListPro FindOwningList()
        {
            Transform t = transform;
            while (t != null)
            {
                ScrollListPro list = t.GetComponent<ScrollListPro>();
                if (list != null) return list;
                t = t.parent;
            }
            return null;
        }
    }
}
