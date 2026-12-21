/*
 * ================================================
 * Describe:        多语言文本组件：持有本地化 key 字符串
 * Author:          Alvin5100
 * CreationTime:    2026-10-10 19:15:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-05 18:44:10
 * ScriptVersion:   0.6
 * ================================================
 */

using System;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine;

namespace EasyFramework.Localization
{
    /// <summary>
    /// 本地化文本：继承 TextMeshProUGUI，key 以字符串存储，运行时由 I18NManager 按 key 提供文案，语言切换时自动刷新
    /// <para>Inherits TextMeshProUGUI; refreshes itself on language change.</para>
    /// </summary>
    [AddComponentMenu("UI/TextMeshPro - Localization")]
    [DisallowMultipleComponent]
    public class LocalizedText : TextMeshProUGUI
    {
        #region Fields

        // 本地化 key（string 而非 enum：UPM 分发后目录只读无法生成枚举，且改 key 不触发重编译）
        // Localization key (string not enum: UPM-distributed folders are read-only so no enum can be generated, and key edits avoid recompiles)
        [SerializeField]
        [HeaderPro("本地化文案键。可在编辑器中通过下拉或搜索窗选择。",
            "Localization text key. Selectable in the editor via dropdown or search window.")]
        private string key = NoKey;

        // 格式化参数（Dynamic 文案用，与 key 值中的 {0} {1}… 按序对应；序列化保存，静态参数可直接在 Inspector 配置）
        // Format args for Dynamic texts (matched to {0} {1}... in the key's value in order; serialized so static args can be set in Inspector)
        [SerializeField]
        [HeaderPro("格式化参数（动态文案用）。key 值含 {0} 占位符时按序替换。",
            "Format args for dynamic texts. Replaces {0}/{1}... in order.")]
        private List<string> formatArgs = new List<string>();

        // 语言切换事件的订阅令牌 / Subscription token of the language changed event
        private IDisposable _languageChangedToken;

        // 订阅时的 EventManager 实例与框架会话令牌：令牌非 null 不代表订阅仍然有效（见 IsSubscriptionAlive）
        // The EventManager instance and framework session token captured at subscribe time
        private EventManager _subscribedManager;
        private CancellationToken _subscribedLifetime;

        // 「语言表未就绪」已告警过的 key（按 key 去重：同一批组件同时走到该分支时不刷屏，
        // 但每个真正出问题的 key 都能留一条线索；达到上限后清空重来，避免此后永久静默）
        // Keys already warned about as "table not ready" (deduped per key so a batch of components
        // enabling before the load finishes does not spam, yet every real key leaves a trace)
        private static readonly HashSet<string> UnreadyWarnedKeys = new HashSet<string>(StringComparer.Ordinal);

        // 「语言表未就绪」告警的 key 上限
        private const int MaxUnreadyWarnedKeys = 20;

        // 「订阅延后」告警是否已打出（框架未运行 / EventManager 未就绪时看护会每秒重试，同类告警只打一次防刷屏）
        // Whether the "subscription deferred" warning has been emitted once (one-shot guard against log spam)
        private static bool _subscribeDeferredWarned;

        /// <summary>
        /// 未选择 key 时的占位值（空串）
        /// <para>Placeholder value used when no key is selected (empty string).</para>
        /// </summary>
        public const string NoKey = "";

        #endregion

        #region Properties

        /// <summary>
        /// 本地化 key，赋 null 时自动回落为空串（运行期改 key 立即生效，不必等语言切换）
        /// <para>Localization key; null falls back to an empty string.</para>
        /// </summary>
        public string Key
        {
            get => key;
            set
            {
                key = value ?? NoKey;
                // 运行期改 key 立即生效，不必等语言切换
                Refresh();
            }
        }

        /// <summary>
        /// 是否已选择 key
        /// <para>Whether a key has been selected.</para>
        /// </summary>
        public bool HasKey => !string.IsNullOrEmpty(key);

        /// <summary>
        /// 当前格式化参数（只读，供 Inspector 预览格式化结果）
        /// <para>Current format args (read-only), for Inspector preview.</para>
        /// </summary>
        public IReadOnlyList<string> FormatArgs => formatArgs;

        #endregion

        #region Methods

        protected override void OnEnable()
        {
            base.OnEnable();

            // 非运行态不订阅也不刷新（预览由 Inspector 负责）
            if (!Application.isPlaying) return;

            TrySubscribeLanguageChanged();
            Refresh();
        }

        // 订阅重试计时器（秒）/ Subscribe retry timer in seconds
        private float _subscribeRetryTimer;

        // 订阅看护：场景先于 EventManager 初始化时 OnEnable 的订阅会失败；框架 Quit 后重建时旧令牌也已作废。
        // 两种情况都会让组件此后再也不随语言切换刷新，因此每秒检查一次订阅是否仍然有效，失效即重订。
        // Subscription watchdog: OnEnable may fail when a scene initializes before EventManager, and every token
        // is invalidated when the framework quits; either way the component would never refresh again
        private void Update()
        {
            _subscribeRetryTimer += Time.unscaledDeltaTime;
            if (_subscribeRetryTimer < 1f) return;
            _subscribeRetryTimer = 0f;

            if (!Application.isPlaying) return;
            if (IsSubscriptionAlive()) return;

            if (TrySubscribeLanguageChanged())
                Refresh();
        }

        // 订阅是否仍然有效：EventManager 在 Quit 时会批量失效全部已发出的令牌，重新 Initialize 后旧令牌不会自动恢复；
        // 同一会话内管理器被注销重建同理。会话令牌或管理器实例变了，即视为旧订阅作废
        // Whether the subscription is still alive: Quit invalidates every issued token and a re-Initialize never
        // restores it; a changed session token or manager instance means the old subscription is void
        private bool IsSubscriptionAlive()
        {
            if (_languageChangedToken == null) return false;
            if (!EFC.LifetimeToken.Equals(_subscribedLifetime)) return false;

            return EFC.TryGetSingleton<EventManager>(out EventManager current)
                   && ReferenceEquals(current, _subscribedManager);
        }

        // 尝试订阅语言切换事件（框架未运行 / EventManager 尚未就绪时返回 false，退化为等下一次手动 Refresh）
        // Tries subscribing to the language changed event; false when the framework or EventManager is not ready yet
        private bool TrySubscribeLanguageChanged()
        {
            try
            {
                // 框架未运行时 Instance 会打错误日志并返回 null：直接跳过，等下一秒看护重试
                var manager = EFC.IsRunning ? EventManager.Instance : null;
                if (manager == null)
                {
                    // 完全静默会丢掉可诊断性：只打一次，就绪后看护会自动重订
                    if (!_subscribeDeferredWarned)
                    {
                        _subscribeDeferredWarned = true;
                        D.Warning($"[ Localization ] 框架未运行或 EventManager 未就绪，语言切换订阅已延后，就绪后自动重订。key：{key}");
                    }

                    return false;
                }

                // 先摘掉旧令牌：重入（OnEnable / 看护重试）时避免同一组件重复订阅
                _languageChangedToken?.Dispose();
                _languageChangedToken = null;

                _languageChangedToken = manager.Subscribe<LanguageChangedEvent>(_ => Refresh());
                _subscribedManager = manager;
                _subscribedLifetime = EFC.LifetimeToken;
                return _languageChangedToken != null;
            }
            catch (Exception e)
            {
                _languageChangedToken = null;

                // 订阅失败不该让组件不可用：退化为「等下一次手动 Refresh」即可
                D.Warning($"[ Localization ] 订阅语言切换事件失败：{e.Message}");
                return false;
            }
        }

        protected override void OnDisable()
        {
            _languageChangedToken?.Dispose();
            _languageChangedToken = null;
            _subscribedManager = null;
            base.OnDisable();
        }
#if UNITY_EDITOR
        protected override void Reset()
        {
            base.Reset();
            key = NoKey;
        }
#endif
        /// <summary>
        /// 设置运行时格式化参数并立即刷新（Dynamic 文案用；传空则清除参数）
        /// <para>Sets runtime format args and refreshes immediately.</para>
        /// </summary>
        /// <param name="args">参数，按序对应 {0} {1}…；传空则清除参数<para>Args matched in order; empty clears them.</para></param>
        public void SetFormatArgs(params object[] args)
        {
            formatArgs.Clear();
            if (args != null)
            {
                foreach (var arg in args)
                {
                    formatArgs.Add(arg?.ToString() ?? string.Empty);
                }
            }

            Refresh();
        }

        /// <summary>
        /// 刷新显示内容：按 key 从 I18NManager 取译文写入 text
        /// <para>Refreshes the displayed text from the key. Does nothing when no key is set.</para>
        /// <para>未选 key 时不改写 text，以免覆盖美术在 Inspector 中填写的文本；查不到译文时显示 [Missing:key]。</para>
        /// <para>编辑态下静默返回（改写会把译文写进场景文件造成 diff，预览由 Inspector 负责）。</para>
        /// <para>语言表经 AssetsManager 异步装载：未就绪时保持美术原文，装载完成后的事件会触发本方法自动刷新。</para>
        /// </summary>
        public void Refresh()
        {
            if (!HasKey) return;

            if (!Application.isPlaying) return;

            var manager = I18NManager.Instance;
            if (manager == null || !manager.IsLoaded)
            {
                // U12-14：原先是进程级一次性开关，只记下「恰好第一个走到这里」的 key，与真正出问题的组件无关；
                // 改为按 key 去重 + 上限（会话级复位属 U12-04，需先决策）
                // 集合满了就清空重来：否则第 21 个 key 起整个进程内再无任何告警，而 20 个 key 远不算「极端场景」
                if (UnreadyWarnedKeys.Count >= MaxUnreadyWarnedKeys) UnreadyWarnedKeys.Clear();
                if (!UnreadyWarnedKeys.Add(key)) return;
                D.Warning($"[ Localization ] 语言表未装载（经 AssetsManager 加载失败或尚未导表），暂以原文显示；装载完成后自动刷新。key：{key}");
                return;
            }

            text = manager.Get(key);

            // Dynamic 文案：组件配置了格式化参数时，把 {0} {1}… 替换为实际值
            if (formatArgs.Count <= 0 || text.IndexOf('{') < 0) return;
            try
            {
                var args = new object[formatArgs.Count];
                for (var i = 0; i < args.Length; i++)
                {
                    args[i] = formatArgs[i];
                }

                text = string.Format(text, args);
            }
            catch (FormatException)
            {
                // 占位符与参数不匹配：保持原文（v{0} 可见比静默错误更利于排查）
            }
        }

        #endregion
    }
}