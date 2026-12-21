/*
 * ================================================
 * Describe:      Per-user editor preferences (author name), kept out of version control.
 * Author:        Alvin8412
 * CreationTime:  2026-11-17 18:45:00
 * ModifyAuthor:  Alvin8412
 * ModifyTime:    2026-12-16 18:25:00
 * ScriptVersion: 0.2
 * ===============================================
 */

using System;
using UnityEditor;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 逐用户的编辑器本地设置。存在 <see cref="EditorPrefs"/> 里，天然不入版本库，
    /// 也不需要宿主工程额外维护 .gitignore。
    /// <para>Per-user editor preferences stored in EditorPrefs: never committed, and consuming projects
    /// need no extra .gitignore rule.</para>
    /// </summary>
    /// <remarks>
    /// 为什么不放 <c>ProjectConfig</c>：作者名是**个人信息**，写进随包资产会跟着提交同步给全组，
    /// 结果是谁最后改谁覆盖所有人，而且每次提交都在同一个字段上打架。
    /// 命名空间、脚本版本号是**团队契约**（生成的代码必须一致），仍留在 <c>ProjectConfig</c>。
    /// <para>Author is personal data and must not live in a committed asset; namespace and script version
    /// are team contracts and stay in ProjectConfig.</para>
    /// </remarks>
    public static class LocalUserSettings
    {
        // 两个 key 分工明确：EditorUser 是 Unity 登录名（配置面板自动写入，只读展示）；
        // ScriptAuthor 是用户自定义署名，为空时回落到 EditorUser。
        // 分开是为了面板每次打开重写登录名时，不会把用户自定义的名字冲掉。
        private const string AuthorKeySuffix = "ScriptAuthor";
        private const string UnityUserKeySuffix = "EditorUser";
        private const string FallbackAuthor = "Unknown";

        private static string _author;
        // C06-044：缓存所属的 AppPrefix；前缀变化后原缓存的 key 已不同，必须失效重读
        private static string _authorPrefix;

        /// <summary>
        /// 当前用户署名：自定义署名 → Unity 登录名 → 占位符（不再用操作系统登录名兜底）
        /// <para>The current user's display name: custom value, then the Unity account name, then a placeholder
        /// (the OS user name is deliberately not used — it would leak into every generated script header).</para>
        /// </summary>
        public static string Author
        {
            get
            {
                string prefix = CurrentPrefix();
                if (_author != null && string.Equals(_authorPrefix, prefix, StringComparison.Ordinal))
                    return _author;

                _authorPrefix = prefix;
                _author = Load();
                return _author;
            }
        }

        /// <summary>
        /// 写入署名；传空表示恢复默认（下次读取回落到 Unity 登录名）。
        /// <para>Persists the display name; an empty value restores the default fallback.</para>
        /// </summary>
        /// <param name="author">署名<para>Display name</para></param>
        public static void SaveAuthor(string author)
        {
            string value = author == null ? string.Empty : author.Trim();
            if (string.IsNullOrEmpty(value))
            {
                // 空值直接删掉自定义键，让 Author 回落 Unity 登录名；若把回落值写回，登录名后续变化就不再生效
                EditorPrefs.DeleteKey(Key(AuthorKeySuffix));
                // 旧版无分隔符键也一并删除，避免 ReadWithLegacyFallback 把旧值复活
                EditorPrefs.DeleteKey(CurrentPrefix() + AuthorKeySuffix);
                _author = null; // 清缓存，下次读取重新解析回落值
                _authorPrefix = null;
                return;
            }
            _authorPrefix = CurrentPrefix();
            _author = value;
            EditorPrefs.SetString(Key(AuthorKeySuffix), value);
            // 写新键后删旧键：残留旧值会被 ReadWithLegacyFallback 在清空新键后重新迁回
            EditorPrefs.DeleteKey(CurrentPrefix() + AuthorKeySuffix);
        }

        /// <summary>
        /// 写入 Unity 登录名（配置面板自动写入，只读展示用）；与 Author 共用同一套键空间
        /// <para>Persists the Unity account name (written automatically by the config panel, display-only),
        /// sharing the same key space as <see cref="Author"/>.</para>
        /// </summary>
        /// <param name="unityUser">Unity 登录名<para>Unity account name</para></param>
        public static void SaveUnityUser(string unityUser)
        {
            if (string.IsNullOrEmpty(unityUser))
                EditorPrefs.DeleteKey(Key(UnityUserKeySuffix));
            else
                EditorPrefs.SetString(Key(UnityUserKeySuffix), unityUser);
            EditorPrefs.DeleteKey(CurrentPrefix() + UnityUserKeySuffix);
            // Author 的回落链会读这个键，写后清缓存避免本会话一直返回 "Unknown"
            _author = null;
            _authorPrefix = null;
        }

        private static string Load()
        {
            string custom = ReadWithLegacyFallback(AuthorKeySuffix).Trim();
            if (!string.IsNullOrEmpty(custom))
                return custom;

            string unityUser = ReadWithLegacyFallback(UnityUserKeySuffix).Trim();
            if (!string.IsNullOrEmpty(unityUser))
                return unityUser;

            // C06-045：不再用 Environment.UserName 兜底 —— 它会随生成的脚本头进版本库，
            // 与「作者名是个人信息、不入版本库」的设计相悖；未设置时返回占位符
            return FallbackAuthor;
        }

        // 读取键值；C06-044 加了分隔符，旧版无分隔符键若存在则读一次并迁移到新键，避免存量署名丢失
        private static string ReadWithLegacyFallback(string suffix)
        {
            string value = EditorPrefs.GetString(Key(suffix), string.Empty);
            if (!string.IsNullOrEmpty(value))
                return value;

            string legacyKey = CurrentPrefix() + suffix;
            string legacy = EditorPrefs.GetString(legacyKey, string.Empty);
            if (!string.IsNullOrEmpty(legacy))
            {
                EditorPrefs.SetString(Key(suffix), legacy);
                EditorPrefs.DeleteKey(legacyKey);
            }
            return legacy;
        }

        // 以 AppPrefix 分区，避免同一台机器上不同项目互相串名
        private static string CurrentPrefix()
        {
            return ConfigManager.Project != null && ConfigManager.Project.AppConst != null
                ? ConfigManager.Project.AppConst.AppPrefix
                : AppConstConfig.DefaultAppPrefix;
        }

        // C06-044：前缀与后缀之间加分隔符，避免前缀互相包含时键名撞车（原 prefix + suffix 可能歧义）
        private static string Key(string suffix)
        {
            return CurrentPrefix() + "." + suffix;
        }
    }
}
