/*
 * ================================================
 * Describe:      承载UI系统的数据收集 .
 * Author:        Alvin8412
 * CreationTime:  2026-04-03 22:11:13
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-05 22:40:33
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Collections.Generic;
using EasyFramework.Managers.Assets;
using UnityEngine;

namespace EasyFramework.Ui
{
    /// <summary>
    /// 用户界面系统
    /// </summary>
    [Manager(Order = 99400)]
    [Dependency(typeof(AssetsManager))]
    public partial class UiManager : MonoSingleton<UiManager>, ISingleton, IUpdate
    {
        /// <summary>
        /// UI相机
        /// </summary>
        public Camera UICamera { get; private set; }

        public bool IsPaused { get; private set; }

        /// <summary>
        /// 是否开启调试日志
        /// <para>Whether to enable debug logs</para>
        /// </summary>
        public bool OpenDebug { get; set; } = true;

        /// <summary>
        /// 是否启用安全区适配（开启后 UIRoot 自动避开刘海与手势条）
        /// <para>Whether to fit UIRoot into the device safe area</para>
        /// </summary>
        private bool _enableSafeArea = true; //  是否启用安全区适配（代码属性 EnableSafeArea 可运行时切换）

        /// <summary>
        /// 是否启用安全区适配；运行期修改会立即生效
        /// <para>Whether safe area fitting is enabled; changes take effect immediately at runtime</para>
        /// </summary>
        public bool EnableSafeArea
        {
            get => _enableSafeArea;
            set
            {
                if (_enableSafeArea == value)
                    return;

                _enableSafeArea = value;
                ApplySafeArea();
            }
        }

        private uint _serialId; // 页面序列号

        // 场景未提供 EventSystem 时由本管理器创建并持有（挂在自身层级下，随生命周期销毁）；
        // 场景自带的实例不接管、不设 parent，随场景卸载，避免出现双输入模块
        private GameObject _ownedEventSystem;

        // EventSystem 滞留检测扫描间隔（秒），FindObjectsOfType 兜底用，避免每帧全场景扫描
        // / EventSystem stray-scan interval (seconds) for the FindObjectsOfType fallback
        private const float EventSystemScanInterval = 0.5f;

        // 上次 EventSystem 扫描时间（unscaledTime 域），0 表示未扫描
        // / Last EventSystem scan time (unscaledTime domain), 0 = never scanned
        private float _eventSystemScanTime;

        /// <summary> 缓存销毁倒计时（秒），主视图与子面板缓存共用 </summary>
        private Dictionary<IUiView, float> _autoDestroyDic;

        /// <summary> 不同视窗类型的父节点存储字典 </summary>
        private Dictionary<UIViewType, Transform> _viewParentDic;

        /// <summary> 内存中存在的全部UI视窗 </summary>
        private Dictionary<UIViewType, List<IUiView>> _viewStackDic;

        /// <summary> 父 View → 其全部子面板（含按类型索引） </summary>
        private Dictionary<IUiView, ChildViewCollection> _childViewDic;

        /// <summary> 子 View 类型 → 可复用实例缓存 </summary>
        private Dictionary<Type, List<IUiView>> _childCacheDic;

        /// <summary> 子 View → 挂载它的容器 Transform </summary>
        private Dictionary<IUiView, RectTransform> _childContainerDic;

        /// <summary> 子 View → 其父 View（反向引用，支持子面板自管） </summary>
        private Dictionary<IUiView, IUiView> _childParentDic;

        /// <summary>
        /// 视窗动画目录
        /// </summary>
        [SerializeField, HeaderPro("UI视窗开关动画", "UI view switching animation")]
        private UiAnimationConfig animationConfig;
    }
}