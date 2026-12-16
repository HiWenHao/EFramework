/*
 * ================================================
 * Describe:        GM示例总面板
 * Author:          Alvin5100
 * CreationTime:    2026-11-24 18:36:41
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 16:05:00
 * ScriptVersion:   0.1
 * ================================================
 */

using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using EasyFramework;
using EasyFramework.GameMaster;
using EasyFramework.Ui;

namespace ExampleGame
{
    public struct SectionChanged
    {
        public string CurrentSection;
    }

    /// <summary>
    /// GM示例总面板
    /// </summary>
    public partial class GmPanelView : IUiEnable
    {
        void IUiView.Awake()
        {
            GmData.Init();
            // U07-08：按 group 订阅，Quit 时只退订本面板的订阅，
            // 不用 UnsubscribeAll<SectionChanged>() 全局清空其它订阅者
            EFC.GetOrCreate<EventManager>().Subscribe<SectionChanged>(OnSectionChanged, GmSectionGroup);
        }

        // U07-08：本面板的订阅分组名
        private const string GmSectionGroup = "GmPanelExample.Section";

        public void Enable()
        {
            RefreshAll();
        }

        void IUiView.Quit()
        {
            GmData.SetToNull();
            // U07-08：只退订本面板 group，不误伤其它订阅者
            EFC.GetOrCreate<EventManager>().UnsubscribeGroup<SectionChanged>(GmSectionGroup);
        }

        #region Event

        private void OnSectionChanged(SectionChanged section) => RefreshSection(section.CurrentSection);

        #endregion

        #region Helper

        private void RefreshAll()
        {
            GmData.Clear();
            string firstSection = "";
            List<GmCommandInfo> all = GameMasterManager.GetInfos();
            foreach (var item in all)
            {
                if (!GmData.SectionList.Contains(item.Section))
                {
                    if (string.IsNullOrEmpty(firstSection))
                        firstSection = item.Section;
                    GmData.SectionList.Add(item.Section);
                    GmData.Map.Add(item.Section, new List<GmCommandInfo>());
                }

                GmData.Map[item.Section].Add(item);
            }

            ScrList_SectionList.Initialize(GmData.SectionList.Count);
            RefreshSection(firstSection);
        }

        /// <summary>
        /// 刷新指定分组的命令列表；分组不存在（如零命令或失效事件）时渲染空列表而不抛异常
        /// <para>Refreshes a section's command list; renders an empty list when the section is
        /// absent (e.g. zero commands or a stale event) instead of throwing.</para>
        /// </summary>
        /// <param name="section">分组名<para>Section name.</para></param>
        private void RefreshSection(string section)
        {
            // 零命令时 Map 无任何条目、firstSection 仍为空串；事件也可能带来已失效的分组名。
            // 直接索引会抛 KeyNotFoundException，这里统一回退到空列表；非空分组逻辑保持不变。
            // <para>With zero commands Map has no entry and firstSection stays empty; an event may
            // also carry a stale section name. Direct indexing throws KeyNotFoundException, so fall
            // back to an empty list; the logic for existing sections is unchanged.</para>
            if (GmData.Map == null || string.IsNullOrEmpty(section) ||
                !GmData.Map.TryGetValue(section, out List<GmCommandInfo> commands))
                commands = new List<GmCommandInfo>();

            GmData.CurrentCommandList = commands;
            ScrList_CommandList.Initialize(GmData.CurrentCommandList.Count);
            D.Log($"Section changed to: {section}, Count: {GmData.CurrentCommandList.Count}");
        }

        #endregion

        #region Button invoke event. Do not change here.不要更改这行 -- Auto

        private void OnClickBtn_CloseButton()
        {
            EFC.GetOrCreate<UiManager>().CloseView(this).Forget();
        }

        private void OnClickBtn_RefreshButton()
        {
            D.Emphasize($"OnClickBtn_RefreshButton()--------------------------");
            RefreshAll();
        }

        #endregion button invoke event. Do not change here.不要更改这行 -- Auto
    }
}