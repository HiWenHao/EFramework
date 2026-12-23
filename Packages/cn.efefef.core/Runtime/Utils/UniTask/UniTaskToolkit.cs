/*
 * ================================================
 * Describe:      UniTask 等待工具：默认绑定 EFC.LifetimeToken，框架退出时在途等待立刻终止。
 *                避免异步任务在框架 QuitGames 后恢复执行、访问已卸载的单例而空引用。
 * Author:        Alvin8412
 * CreationTime:  2026-12-03 22:04
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-12-03 22:04
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace EasyFramework
{
    /// <summary>
    /// UniTask 等待工具箱：所有 Wait 默认绑定框架生命周期令牌。
    /// <para>UniTask wait helpers bound to the framework lifetime token by default.</para>
    /// </summary>
    public static class UniTaskToolkit
    {
        /// <summary>
        /// 等待指定秒数（默认使用框架生命周期令牌）。
        /// 框架退出时等待立刻取消，后续代码不会执行。
        /// <para>Wait for seconds bound to the framework lifetime token.</para>
        /// </summary>
        /// <param name="seconds">等待秒数<para>Seconds to wait</para></param>
        /// <param name="useUnscaledTime">是否使用未缩放时间<para>Whether to use unscaled time</para></param>
        /// <param name="token">外部令牌；默认使用 EFC.LifetimeToken<para>External token; defaults to EFC.LifetimeToken</para></param>
        public static UniTask Wait(float seconds, bool useUnscaledTime = false, CancellationToken token = default)
        {
            var effective = token.CanBeCanceled ? token : EFC.LifetimeToken;
            return UniTask.Delay((int)(seconds * 1000f), ignoreTimeScale: useUnscaledTime, cancellationToken: effective);
        }

        /// <summary>
        /// 等待指定毫秒数（默认使用框架生命周期令牌）。
        /// <para>Wait for milliseconds bound to the framework lifetime token.</para>
        /// </summary>
        /// <param name="milliseconds">等待毫秒数<para>Milliseconds to wait</para></param>
        /// <param name="useUnscaledTime">是否使用未缩放时间<para>Whether to use unscaled time</para></param>
        /// <param name="token">外部令牌；默认使用 EFC.LifetimeToken<para>External token; defaults to EFC.LifetimeToken</para></param>
        public static UniTask WaitMillis(int milliseconds, bool useUnscaledTime = false,
            CancellationToken token = default)
        {
            var effective = token.CanBeCanceled ? token : EFC.LifetimeToken;
            return UniTask.Delay(milliseconds, useUnscaledTime, cancellationToken: effective);
        }

        /// <summary>
        /// 等待下一帧（默认使用框架生命周期令牌）。
        /// <para>Wait for the next frame bound to the framework lifetime token.</para>
        /// </summary>
        /// <param name="token">外部令牌；默认使用 EFC.LifetimeToken<para>External token; defaults to EFC.LifetimeToken</para></param>
        public static UniTask NextFrame(CancellationToken token = default)
        {
            var effective = token.CanBeCanceled ? token : EFC.LifetimeToken;
            return UniTask.Yield(PlayerLoopTiming.Update, effective);
        }

        /// <summary>
        /// 等待直到条件满足（默认使用框架生命周期令牌）。
        /// 框架退出时立刻终止，不会继续轮询。
        /// <para>Wait until a predicate is true, bound to the framework lifetime token.</para>
        /// </summary>
        /// <param name="predicate">条件<para>Predicate</para></param>
        /// <param name="token">外部令牌；默认使用 EFC.LifetimeToken<para>External token; defaults to EFC.LifetimeToken</para></param>
        public static UniTask Until(Func<bool> predicate, CancellationToken token = default)
        {
            var effective = token.CanBeCanceled ? token : EFC.LifetimeToken;
            return UniTask.WaitUntil(predicate, PlayerLoopTiming.Update, effective);
        }
    }
}