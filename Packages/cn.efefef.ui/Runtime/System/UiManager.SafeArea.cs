/*
 * ================================================
 * Describe:      UiManager 分部类 — 安全区适配：持有 UIRoot 下 SafeArea 容器的 RectTransform 与 SafeAreaFitter，
 *                按 EnableSafeArea 开关即时挂载或卸载适配器。
 * Author:        Alvin8412
 * CreationTime:  2026-11-30 20:21
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-11-30 20:21
 * ScriptVersion: 0.1
 * ===============================================
 */

using UnityEngine;

namespace EasyFramework.Ui
{
    public partial class UiManager
    {
        private SafeAreaFitter _safeAreaFitter; //  SafeArea 容器上的安全区适配器
        private RectTransform _uiRootRect; //  UIRoot 下 SafeArea 容器的 RectTransform

        //  按当前开关挂载或卸载 SafeArea 容器上的安全区适配器
        private void ApplySafeArea()
        {
            if (_uiRootRect == null)
                return;

            if (_enableSafeArea)
            {
                //  AddComponent 会同步触发 Awake/OnEnable，二者已调用 Apply，无需重复
                if (_safeAreaFitter == null)
                    _safeAreaFitter = _uiRootRect.gameObject.AddComponent<SafeAreaFitter>();
                else
                    _safeAreaFitter.enabled = true;
            }
            else if (_safeAreaFitter != null)
            {
                //  OnDisable 内部会 Restore，无需显式再调
                _safeAreaFitter.enabled = false;
            }
        }
    }
}