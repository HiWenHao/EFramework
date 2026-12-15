/*
 * ================================================
 * Describe:      承载UI系统的数据收集 .
 * Author:        Alvin8412
 * CreationTime:  2026-04-03 22:11:13
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 15:16:24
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
    /// <para>User interface system</para>
    /// </summary>
    [Manager(Order = 99400)]
    [Dependency(typeof(AssetsManager))]
    public partial class UiManager : MonoSingleton<UiManager>, ISingleton, IUpdate
    {
        /// <summary>
        /// UI相机
        /// <para>UI camera</para>
        /// </summary>
        public Camera UICamera { get; private set; }

        /// <summary>
        /// 自身轮询是否暂停；当前无置位点，恒为 false（UI 系统不自行暂停，框架整体的运行/停止由 EFC 控制）
        /// <para>Whether this manager pauses its own ticking; never set today, always false.</para>
        /// </summary>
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
        // 是否启用安全区适配（代码属性 EnableSafeArea 可运行时切换） / Whether safe-area fitting is enabled (toggle at runtime via the EnableSafeArea property)
        private bool _enableSafeArea = true;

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

        // 页面序列号 / View serial number
        private uint _serialId;

        // 场景未提供 EventSystem 时由本管理器创建并持有（挂在自身层级下，随生命周期销毁）；
        // 场景自带的实例不接管、不设 parent，随场景卸载，避免出现双输入模块 / Scene-owned instances are not adopted or reparented; they unload with the scene to avoid duplicate input modules
        private GameObject _ownedEventSystem;

        // EventSystem 滞留检测扫描间隔（秒），FindObjectsOfType 兜底用，避免每帧全场景扫描
        // EventSystem stray-scan interval (seconds) for the FindObjectsOfType fallback
        private const float EventSystemScanInterval = 1f;

        // 上次 EventSystem 扫描时间（unscaledTime 域），0 表示未扫描
        // Last EventSystem scan time (unscaledTime domain), 0 = never scanned
        private float _eventSystemScanTime;

        /// <summary>
        /// 缓存销毁倒计时（秒），主视图与子面板缓存共用
        /// <para>Cache destroy countdown in seconds, shared by main views and child views</para>
        /// </summary>
        private Dictionary<IUiView, float> _autoDestroyDic;

        /// <summary>
        /// 不同视窗类型的父节点存储字典
        /// <para>Dictionary of parent nodes keyed by view type</para>
        /// </summary>
        private Dictionary<UIViewType, Transform> _viewParentDic;

        /// <summary>
        /// 内存中存在的全部UI视窗
        /// <para>All UI views currently in memory</para>
        /// </summary>
        private Dictionary<UIViewType, List<IUiView>> _viewStackDic;

        /// <summary>
        /// 父 View → 其全部子面板（含按类型索引）
        /// <para>Parent view to all of its child views (including the by-type index)</para>
        /// </summary>
        private Dictionary<IUiView, ChildViewCollection> _childViewDic;

        /// <summary>
        /// 子 View 类型 → 可复用实例缓存
        /// <para>Child view type to its cache of reusable instances</para>
        /// </summary>
        private Dictionary<Type, List<IUiView>> _childCacheDic;

        /// <summary>
        /// 子 View → 挂载它的容器 Transform
        /// <para>Child view to the container Transform it is attached to</para>
        /// </summary>
        private Dictionary<IUiView, RectTransform> _childContainerDic;

        /// <summary>
        /// 子 View → 其父 View（反向引用，支持子面板自管）
        /// <para>Child view to its parent view (reverse reference, enables child self-management)</para>
        /// </summary>
        private Dictionary<IUiView, IUiView> _childParentDic;

        /// <summary>
        /// 视窗动画目录
        /// <para>View animation catalog</para>
        /// </summary>
        [SerializeField, HeaderPro("UI视窗开关动画", "UI view switching animation")]
        private UiAnimationConfig animationConfig;

        /// <summary>
        /// 子面板轮询的外层快照缓冲：复用避免每帧 ToArray 产生 GC.
        /// <para>Reused outer snapshot buffer for child-view polling, avoids per-frame ToArray GC</para>
        /// </summary>
        private readonly List<ChildViewCollection> _childCollectionBuffer = new();

        /// <summary>
        /// 本帧已派发过 Update 的主视图：槽位重定位后同一实例可能再次落到待处理槽位，
        /// 用它保证一帧只 Update 一次（复用避免每帧分配）
        /// <para>Main views already updated this frame; guarantees one Update per view per frame after slot relocation</para>
        /// </summary>
        private readonly HashSet<IUiView> _updatedViewBuffer = new();

        // 上一帧标记的 EventSystem 重建：DestroyObj 延迟到帧末，同帧重建会让场景里同时存在两个 EventSystem
        // Pending EventSystem rebuild flagged last frame; rebuilding in the same frame as DestroyObj would leave two EventSystems alive
        private bool _pendingEventSystemRebuild;

        // 动画配置缺失只提示一次，避免每个带动画的视图都刷一条警告
        // Report a missing animation config only once, to avoid one warning per animated view
        private bool _animationConfigMissingReported;

        // 活跃视图类型（排除 Cache）：缓存避免每次 Enum.GetValues / Dictionary.Keys 分配
        // Active view types (Cache excluded); cached to avoid per-call Enum.GetValues / Keys allocation
        private static readonly UIViewType[] ActiveViewTypes = BuildActiveViewTypes();

        private static UIViewType[] BuildActiveViewTypes()
        {
            var all = (UIViewType[])Enum.GetValues(typeof(UIViewType));
            var active = new List<UIViewType>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != UIViewType.Cache)
                    active.Add(all[i]);
            }

            return active.ToArray();
        }
    }
}