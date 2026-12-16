/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin5100
 * CreationTime:    2026-11-26 18:19:44
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 16:05:00
 * ScriptVersion:   0.1
 * ================================================
 */

using Cysharp.Threading.Tasks;
using EasyFramework;
using EasyFramework.GameMaster;
using EasyFramework.Ui;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ExampleGame
{
    /// <summary>
    /// GM示例
    /// </summary>
    public class GmExample : MonoBehaviour
    {
        // 面板分区名（示例）
        private const string GmSectionScene = "场景";
        private const string GmSectionDebug = "调试";

        private void Start()
        {
            RegisterGmCommands();

            EFC.GetOrCreate<UiManager>().OpenView<GmPanelView>().Forget();
        }

        // 注册 GM 总控台示例命令（使用项目内真实存在的类型）
        private static void RegisterGmCommands()
        {
            // 流程/场景跳转：带参数 scene，面板会显示输入框
            GameMasterManager.Register(
                "flow.scene",
                "切换场景",
                GmRisk.Dangerous,
                ctx =>
                {
                    if (string.IsNullOrEmpty(ctx.Args)) return UniTask.CompletedTask;

                    // U07-12：未校验的用户输入直接 LoadScene 会加载失败。Unity 对不存在的场景只 LogError
                    // 不抛异常（try-catch 无效），所以用 CanStreamedLevelBeLoaded 预校验并给可读日志。
                    // 该 API 运行时可用（示例会进玩家包，不能用 UnityEditor.EditorBuildSettings）
                    if (!Application.CanStreamedLevelBeLoaded(ctx.Args))
                    {
                        D.Error($"[ Gm ] 场景名无效或不在构建设置中：{ctx.Args}");
                        return UniTask.CompletedTask;
                    }

                    SceneManager.LoadScene(ctx.Args);
                    D.Log("[ Gm ] 切换场景：" + ctx.Args);
                    return UniTask.CompletedTask;
                },
                "要切换的场景名", GmSectionScene);

            // 数据/资源调试：打印当前已注册单例数量（只读）
            GameMasterManager.Register(
                "data.singletons", "统计单例数量", GmRisk.ReadOnly,
                ctx =>
                {
                    int count = EFC.GetAllSingletons().Count;
                    D.Log("[ Gm ] 已注册单例数：" + count);
                    return UniTask.CompletedTask;
                }, null, GmSectionDebug);


            // 开关类：切换 UiManager 调试日志
            GameMasterManager.Register(
                "toggle.uidebug", "UI 调试日志开关", GmRisk.Normal,
                ctx =>
                {
                    UiManager.Instance.OpenDebug = !UiManager.Instance.OpenDebug;
                    D.Log("[ Gm ] UI 调试日志：" + UiManager.Instance.OpenDebug);
                    return UniTask.CompletedTask;
                }, null, GmSectionDebug);


            GameMasterManager.Register(
                "test.panel", "测试", GmRisk.Normal,
                ctx =>
                {
                    D.Log(int.TryParse(ctx.Args, out int value)
                        ? $"[ Gm ] 传递参数: {value}"
                        : $"[ Gm ] 参数错误，输入内容为： {ctx.Args}");

                    return UniTask.CompletedTask;
                }, 
                "int值");
        }
    }
}