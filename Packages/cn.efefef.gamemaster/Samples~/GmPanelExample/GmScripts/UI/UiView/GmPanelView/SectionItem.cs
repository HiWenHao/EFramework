/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin5100
 * CreationTime:    2026-11-25 11:18:25
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 16:05:00
 * ScriptVersion:   0.1
 * ================================================
 */

using EasyFramework;
using EasyFramework.Ui;
using UnityEngine.UI;
using EasyFramework.Managers;

namespace ExampleGame
{
    /// <summary>
    /// 单个标题元素
    /// </summary>
    public class SectionItem : ScrollProItemBase
    {
        private Text _content;
        private Button _selfButton;

        private string _section;

        protected override void OnCreate()
        {
            _content = EFC.GetOrCreate<ToolManager>().Find<Text>(transform, "Content");
            _selfButton = transform.GetComponent<Button>();

            _selfButton.onClick.AddListener(OnClickSelf);
        }

        protected override void OnShowContent(int dataIndex)
        {
            // U07-09：SetToNull() 后晚到回调里 SectionList 已置 null，判空避免 NRE
            if (GmData.SectionList == null || dataIndex < 0 || dataIndex >= GmData.SectionList.Count)
                return;
            string data = GmData.SectionList[dataIndex];
            if (_content == null) return;
            if (!string.IsNullOrEmpty(_section) && _section.Equals(data)) return;
            _section = data;
            _content.text = data;
        }

        protected override void OnDestroyed()
        {
            // U07-10：重复销毁时判空
            if (_selfButton != null)
                _selfButton.onClick.RemoveListener(OnClickSelf);
            _content = null;
            _selfButton = null;
        }

        private void OnClickSelf()
        {
            EFC.GetOrCreate<EventManager>().Publish(new SectionChanged()
            {
                CurrentSection = _section,
            });
        }
    }
}