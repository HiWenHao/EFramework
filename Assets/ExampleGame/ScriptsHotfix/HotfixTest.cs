/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2024-10-09 09:18:34
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-11-18 21:17:38
 * ScriptVersion:   0.1
 * ===============================================
 */

using Cysharp.Threading.Tasks;
using EasyFramework;
using EasyFramework.Managers.Assets;
using EasyFramework.Audio;
using EasyFramework.Ui;
using EFExample.UI.Tips;
using Luban;
using SimpleJSON;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EFExample
{
    /// <summary>
    /// Please modify the description。
    /// </summary>
    public class HotfixTest : MonoBehaviour
    {
        public static void Init()
        {
            if (EFC.Manager == null)
                EFC.Initialize();

            D.Emphasize("Hello Game and HybridCLR");
            DontDestroyOnLoad(Camera.main);
            SceneManager.LoadScene("Empty");
            Run().Forget();
        }

        private static async UniTaskVoid Run()
        {
            if (!await EF.Assets.Register<YooAssetsSystem>())
            {
                D.Error("切换加载器失败，请检查");
                return;
            }

            //UI进入
            UiManager.Instance.OpenView<UiAView>().Forget();

            // 旧 TipsView 调用示例（已废弃，仅供参考）
            UiManager.Instance.OpenViewOverlay<TipsView, string, TipsViewExtraData>("这是一个测试提示窗", new TipsViewExtraData()
            {
                ConfirmName = "确定",
                CancelName = "取消",
                ConfirmCallBack = delegate { D.Warning("ConfirmCallBack\t1"); },
                CancelCallBack = delegate { D.Warning("CancelCallBack\t2"); },
                CloseCallBack = delegate { D.Warning("CloseCallBack\t3"); },
            }).Forget();

            Test().Forget();

            AudioManager.Instance.Play2DEffect("Haoheng").Forget();

            //var tablesCtor = typeof(cfg.LC).GetConstructors()[0];
            //var loaderReturnType = tablesCtor.GetParameters()[0].ParameterType.GetGenericArguments()[1];
            //// 根据cfg.Tables的构造函数的Loader的返回值类型决定使用json还是ByteBuf
            //System.Delegate loader = loaderReturnType == typeof(ByteBuf) ?
            //    new System.Func<string, ByteBuf>(LoadByteBuf)
            //    : new System.Func<string, JSONNode>(LoadJson);
            //var tables = (cfg.LC)tablesCtor.Invoke(new object[] { loader });
            //foreach (var item in tables.TbItem.DataList)
            //{
            //    D.Warning("reward:\t" + item);
            //}
            //EF.Get();
        }

        static async UniTask Test()
        {
            for (int i = 0; i < 20; i++)
            {
                await UniTaskToolkit.Wait(0.1f);
                //if (!EFC.IsRunning) return;
                await UiManager.Instance.OpenViewOverlay<PopupView, string>($"\t{i}\tIndex");
            }
        }

        #region Luban

        static JSONNode LoadJson(string file)
        {
            return JSON.Parse(Resources.Load<TextAsset>($"JsonData/{file}").text);
        }

        static ByteBuf LoadByteBuf(string file)
        {
            return new ByteBuf(Resources.Load<TextAsset>($"JsonData/{file}").bytes);
            //return new ByteBuf(System.IO.File.ReadAllBytes($"{Application.dataPath}/ExampleGame/Resources/JsonData/{file}.bytes"));
        }

        #endregion
    }
}