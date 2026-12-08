/*
 * ================================================
 * Describe:        The class is monobehavior singleton base.
 * Author:          Xiaohei.Wang(Wenhao)
 * CreationTime:    2022-05-14:33:01
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-08 14:48:21
 * ScriptVersion:   1.1
 * ===============================================
 */

using System;
using UnityEngine;

namespace EasyFramework
{
    public abstract class MonoSingleton<T> : MonoBehaviour where T : MonoSingleton<T>, ISingleton
    {
        /// <summary>
        /// 全局唯一实例。以 EFC 注册表为唯一真源：已注册则取，未注册则复用场景对象或新建。
        /// <para>Global instance. EFC registry is the single source of truth.</para>
        /// </summary>
        public static T Instance
        {
            get
            {
                if (EFC.TryGetSingleton(out T existing))
                    return existing;

                // QuitGames 是完整卸载（宿主一并销毁）；只有显式 Initialize 之后才允许创建单例。
                if (!EFC.CanCreateSingleton)
                {
                    D.Error(EFC.LogTag + "框架未运行，拒绝创建 MonoSingleton " + typeof(T).Name +
                            "。请先调用 EFC.Initialize()。");
                    return default;
                }

                // IgnoreAutoRegister 不进注册表：本地缓存保证单实例，语义对齐 EFC.GetOrCreate<T>()
                if (Attribute.IsDefined(typeof(T), typeof(IgnoreAutoRegisterAttribute)))
                    return IgnoredCache.Value;

                // 依赖解析可能回环到本 T（此时尚未写表）：fail-fast 而非无限递归。
                // 常见诱因是在该单例的 Awake 中访问 Instance —— AddComponent 会同步触发 Awake，
                // 而此时实例尚未完成注册，门面无法取到它；Awake 内请直接使用 this。
                // 注意 OnEnable：复用预置实例时已把激活延迟到 Init 完成后，OnEnable 中访问
                // Instance 能经注册表正常取到，不会走此分支。
                if (CreationGuard.Creating)
                    throw new InvalidOperationException(
                        $"{EFC.LogTag} Re-entrant creation of {typeof(T).Name}. Check for circular dependencies, " +
                        "or accessing Instance inside Awake (use 'this' instead).");

                CreationGuard.Creating = true;
                try
                {
                    var instance = CreateInstance(out bool createdNew);
                    // 以注册表为唯一真源：Init 失败回滚后 instance 已被判定不可用，不得返回
                    if (EFC.TryGetSingleton(out T registered))
                        return registered;

                    // 回滚路径未销毁对象，此处由创建方清理刚生成的 GameObject，避免场景残留。
                    // 仅销毁本类新建的对象；复用场景中预置对象时保留原物。
                    if (createdNew && instance != null && instance.gameObject != null)
                    {
                        instance.gameObject.SetActive(false);
                        Destroy(instance.gameObject);
                    }

                    // 内部错误（创建了对象却没能注册）必须 fail-fast：返回 null 会让调用方在后续解引用时得到一个难以定位的 NRE，而非明确的初始化失败原因。
                    // 注意：上方的「框架未运行」分支仍返回 null——大量调用方用 Instance?.Xxx或 Instance != null 做防御，
                    // 改抛异常会破坏 Editor 预览与退出清理路径。
                    throw new InvalidOperationException(
                        $"{EFC.LogTag}MonoSingleton {typeof(T).Name} was created but failed to register. Check EFC.Register / dependency init.");
                }
                finally
                {
                    CreationGuard.Creating = false;
                }
            }
        }

        // 每类型独立；仅作同线程重入兜底（Unity 对象创建限主线程，跨线程靠注册表判重）
        // Per-type guard for same-thread re-entrancy only (Unity object creation is main-thread only; cross-thread dedup relies on the registry)
        private static class CreationGuard
        {
            [ThreadStatic] internal static bool Creating;
        }

        // IgnoreAutoRegister 的本地单实例缓存（不进 EFC 注册表）
        // Local single-instance cache for IgnoreAutoRegister types (not in the EFC registry)
        private static class IgnoredCache
        {
            // 保护缓存读写的锁 / Lock guarding cache access
            private static readonly object Lock = new object();
            // 缓存对应的会话代数 / Session generation the cache corresponds to
            private static int _generation = -1;
            // 缓存的单例实例 / Cached singleton instance
            private static T _cached;

            internal static T Value
            {
                get
                {
                    lock (Lock)
                    {
                        // 关闭域重载时按会话代数重建，避免拿到上一 Play 会话的 fake-null 实例；
                        // 切场景导致对象被销毁时，Unity 重载的 == null 判定为 true，同样按需重建
                        if (_generation == EFC.Generation && _cached) return _cached;
                        _cached = CreateInstance(out bool createdNew);
                        //  IgnoreAutoRegister 不进注册表也不挂父节点：新建对象必须自行
                        //  DontDestroyOnLoad，否则切场景后被销毁、缓存里留下假 null。
                        if (createdNew && _cached)
                            DontDestroyOnLoad(_cached.gameObject);

                        _generation = EFC.Generation;

                        return _cached;
                    }
                }
            }
        }

        // 创建或复用实例并注册初始化 / Creates or reuses an instance and registers/initializes it
        private static T CreateInstance(out bool createdNew)
        {
            createdNew = false;
            T instance = null;
            bool needActivate = false; // 复用的预置实例是否延迟到 Init 完成后激活
            var existing = FindObjectsOfType<T>(true);
            foreach (var candidate in existing)
            {
                // 只跳过 fake-null（Destroy 延迟到帧末期间仍可能被 FindObjectsOfType 找到）。
                // 不能把 inactive 对象一律当残留销毁：场景中预置一个默认禁用、由代码在合适时机
                // 启用的单例是常见做法，误删会丢失 Inspector 配置与预制体连线。
                if (candidate == null)
                    continue;

                if (instance == null)
                {
                    instance = candidate;
                    // 复用场景中禁用的预置实例：延迟到注册+Init 完成后再激活（见下方 needActivate）。
                    // 若在此处就 SetActive(true)，会同步触发 OnEnable，而此时实例尚未 Init，
                    // OnEnable 中访问 Instance 会拿到半初始化对象或触发创建守卫。
                    needActivate = !candidate.gameObject.activeInHierarchy;
                }
                else
                {
                    // 只销毁重复的单例组件，不能删整个 GameObject——同 GO 上可能挂着其他业务组件
                    candidate.enabled = false;
                    Destroy(candidate);
                }
            }

            if (instance == null)
            {
                instance = new GameObject().AddComponent<T>();
                createdNew = true;
            }

            instance.name = $"--------------- [ {typeof(T).Name} ] ---------------";
            RegisterAndInit(instance, needActivate);

            // 注册+Init 完成后再激活：此时 EFC 注册表已有实例，OnEnable 中访问 Instance 可正常取到。
            // 若注册/Init 失败被回滚，注册表已无此实例，激活会让 OnEnable 撞上创建守卫，故跳过。
            // IgnoreAutoRegister 类型不进注册表，以其自身作为成功标志。
            bool registered = Attribute.IsDefined(typeof(T), typeof(IgnoreAutoRegisterAttribute))
                              || (EFC.TryGetSingleton(out T reg) && ReferenceEquals(reg, instance));
            if (needActivate && registered && instance != null && instance.gameObject != null)
                instance.gameObject.SetActive(true);

            return instance;
        }

        // 注册实例并初始化，按需要延迟激活 / Registers and initializes the instance, deferring activation if needed
        private static void RegisterAndInit(T instance, bool needActivate)
        {
            // IgnoreAutoRegister 不进注册表，生命周期自行管理
            if (Attribute.IsDefined(typeof(T), typeof(IgnoreAutoRegisterAttribute)))
                return;

            // 预置对象原本 activeSelf=true 但父节点未激活时，SetParent 到已激活的根节点
            // 会同步触发 Awake/OnEnable（早于 Init）。先失活，Init 完成后由调用方恢复。
            if (needActivate && instance.gameObject.activeSelf)
                instance.gameObject.SetActive(false);

            instance.transform.SetParent(Attribute.IsDefined(typeof(T), typeof(ManagerAttribute))
                ? EFC.Manager
                : EFC.Singleton);

            EFC.Register(instance);
        }

        protected virtual void OnDestroy()
        {
            if (!Attribute.IsDefined(typeof(T), typeof(IgnoreAutoRegisterAttribute)))
                EFC.Unregister((ISingleton)this, false);
        }
    }
}