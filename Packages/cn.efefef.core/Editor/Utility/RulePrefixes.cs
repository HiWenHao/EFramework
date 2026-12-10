/* 
 * ================================================
 * Describe:      This script is used to setting project contents. 
 * Author:        Xiaohei.Wang(Wenhao)
 * CreationTime:  2023-02-15 15:11:29
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-04-01 14:59:28
 * ScriptVersion: 0.1
 * ===============================================
*/

using System;

namespace EasyFramework.Edit
{
    /// <summary>
    /// 规则前缀
    /// </summary>
    /// <remarks>
    /// 字段名 <c>Prefix</c> / <c>FullName</c> 已被 Unity 序列化进所有已保存的 <c>UiBindingConfig</c> 资产：
    /// 改名会让用户自定义的前缀规则**静默丢失**（反序列化得到空串，不报错）。
    /// 需要调整时只能新增字段并做迁移，禁止重命名或改类型。
    /// </remarks>
    [Serializable]
    public struct RulePrefixes
    {
        /// <summary>
        /// 前缀
        /// </summary>
        public string Prefix;

        /// <summary>
        /// 全名称
        /// </summary>
        public string FullName;

        /// <summary>
        /// 规则前缀
        /// </summary>
        /// <param name="prefix">前缀</param>
        /// <param name="fullName">全内容</param>
        public RulePrefixes(string prefix, string fullName)
        {
            Prefix = prefix;
            FullName = fullName;
        }
    }
}
