/*
 * ================================================
 * Describe:      框架未运行时的空上下文：红点节点/视图静默不工作，而不是解引用 null 崩溃。
 * Author:        Alvin5100
 * CreationTime:  2026-12-14 10:30:00
 * ScriptVersion: 1.0
 * ===============================================
 */

using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace EasyFramework.RedDot
{
    /// <summary>
    /// 空上下文：框架未 Initialize 或已 QuitGames 时 <c>RedDotSystem.Instance</c> 返回 null，
    /// 节点与视图的惰性 <c>Context</c> 会拿到它，避免 <c>Context.GetNode(...)</c> / <c>Context.DirtySystem</c> 直接 NRE。
    /// 框架未运行的事实仍由 <c>MonoSingleton.Instance</c> 的 <c>D.Error</c> 记录，这里只负责不崩。
    /// <para>Null context used when the framework is not running, so lazy context resolution never dereferences null.</para>
    /// </summary>
    internal sealed class NullRedDotContext : IRedDotContext
    {
        // 声明为接口类型：调用点是 _ctx ?? RedDotSystem.Instance ?? NullRedDotContext.Instance，
        // 而 ?? 右结合，会先算 RedDotSystem.Instance ?? NullRedDotContext.Instance；字段若是具体类型，
        // 这两者之间没有隐式转换 → CS0019。声明为接口后内层结果就是 IRedDotContext。
        internal static readonly IRedDotContext Instance = new NullRedDotContext();

        public RedDotDirtySystem DirtySystem { get; } = new RedDotDirtySystem();

        public RedDotEventSystem EventSystem { get; } = new RedDotEventSystem();

        // 渲染器把 null 精灵直接赋给 Image.sprite 是安全的
        public Func<string, UniTask<Sprite>> LoadSpriteAsync => _ => UniTask.FromResult<Sprite>(null);

        public RedDotNode GetNode(string key) => null;
    }
}