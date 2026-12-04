/*
 * ================================================
 * Describe:        基于 PlayerPrefs 的键值存储实现
 * Author:          Alvin8412
 * CreationTime:    2026-11-03 13:20:00
 * ModifyAuthor:    Alvin8412
 * ModifyTime:      2026-11-03 13:20:00
 * ScriptVersion:   0.1
 * ===============================================
 */

using UnityEngine;

namespace EasyFramework.Preference
{
    /// <summary>
    /// PlayerPrefs 实现：平台托管存储，默认零配置
    /// <para>PlayerPrefs-backed storage: platform-managed, works out of the box</para>
    /// </summary>
    public sealed class PlayerPrefStorage : IKeyValueStorage
    {
        #region 方法 / Methods

        // 接口实现：直接委托 PlayerPrefs，与接口约定无行为差异
        public bool ExistKey(string key) => PlayerPrefs.HasKey(key);

        // 接口实现：直接委托 PlayerPrefs，与接口约定无行为差异
        public string GetString(string key, string fallback = null) => PlayerPrefs.GetString(key, fallback);

        // 接口实现：直接委托 PlayerPrefs，与接口约定无行为差异
        public void SetString(string key, string value) => PlayerPrefs.SetString(key, value);

        // 接口实现：直接委托 PlayerPrefs，与接口约定无行为差异
        public void DeleteKey(string key) => PlayerPrefs.DeleteKey(key);

        // 与接口约定的差异：立即调用 PlayerPrefs.Save 强制落盘（非懒持久化）
        public void Flush() => PlayerPrefs.Save();

        #endregion
    }
}