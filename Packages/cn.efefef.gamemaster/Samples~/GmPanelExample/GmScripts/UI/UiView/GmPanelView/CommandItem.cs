/*
 * ================================================
 * Describe:        单个命令行元素
 * Author:          Alvin5100
 * CreationTime:    2026-11-25 11:18:25
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-12-16 16:05:00
 * ScriptVersion:   0.3
 * ================================================
 */

using Cysharp.Threading.Tasks;
using EasyFramework.GameMaster;
using EasyFramework.Ui;
using UnityEngine;
using UnityEngine.UI;
using EasyFramework.Managers;

namespace ExampleGame
{
    /// <summary>
    /// 单个命令行元素
    /// </summary>
    public class CommandItem : ScrollProItemBase
    {
        private Text DisplayID;
        private Text DisplayName;
        private Button Run;
        private Image Bg;

        private Text Placeholder;
        private InputField IptContents;

        private GmCommandInfo _data;

        protected override void OnCreate()
        {
            Bg = transform.GetComponent<Image>();
            DisplayID = EFC.GetOrCreate<ToolManager>().Find<Text>(transform, nameof(DisplayID));
            DisplayName = EFC.GetOrCreate<ToolManager>().Find<Text>(transform, nameof(DisplayName));
            Placeholder = EFC.GetOrCreate<ToolManager>().Find<Text>(transform, nameof(Placeholder));
            Run = EFC.GetOrCreate<ToolManager>().Find<Button>(transform, nameof(Run));
            IptContents = EFC.GetOrCreate<ToolManager>().Find<InputField>(transform, nameof(IptContents));

            Run.onClick.AddListener(OnClickSelf);
        }

        protected override void OnShowContent(int dataIndex)
        {
            // U07-09：SetToNull() 后晚到的滚动/事件回调可能带着 dataIndex 进来，
            // 此时 CurrentCommandList 已置 null，裸访问会 NRE
            if (GmData.CurrentCommandList == null || dataIndex < 0 || dataIndex >= GmData.CurrentCommandList.Count)
                return;
            GmCommandInfo data = GmData.CurrentCommandList[dataIndex];
            if (data == null) return;
            if (_data != null && _data.Equals(data)) return;
            _data = data;
            DisplayID.text = _data.Id;
            DisplayName.text = _data.DisplayName;
            bool isEmpty = string.IsNullOrEmpty(data.ParamHint);
            if (!isEmpty)
            {
                IptContents.text = "";
                Placeholder.text = data.ParamHint;
            }
            else
            {
                // U07-07：虚拟滚动复用时，无 ParamHint 的命令会拿到上一个命令残留的输入文本
                IptContents.text = "";
                Placeholder.text = "";
            }

            IptContents.gameObject.SetActive(!isEmpty);

            // 按风险等级着色（示例局部配色）
            if (Bg != null) Bg.color = GetRiskColor(_data.Risk);
        }

        protected override void OnDestroyed()
        {
            // U07-10：OnDestroyed 可能被调用两次（面板销毁 + 会话切换），RemoveListener 需判空
            if (Run != null)
                Run.onClick.RemoveListener(OnClickSelf);
            Bg = null;
            _data = null;
            IptContents = null;
            DisplayID = null;
            DisplayName = null;
            Placeholder = null;
            Run = null;
        }


        // 风险等级 -> 背景色（示例局部配色，浅色低饱和不压文字）
        private static Color GetRiskColor(GmRisk risk)
        {
            return risk switch
            {
                GmRisk.ReadOnly => new Color(0.82f, 0.85f, 0.88f, 1f),
                GmRisk.Normal => new Color(0.82f, 0.92f, 0.84f, 1f),
                GmRisk.Dangerous => new Color(0.98f, 0.91f, 0.78f, 1f),
                GmRisk.Destructive => new Color(0.96f, 0.82f, 0.82f, 1f),
                _ => Color.white
            };
        }

        private void OnClickSelf()
        {
            if (_data == null) return;
            GameMasterManager.Run(_data.Id, IptContents.text).Forget();
        }
    }
}