/*
 * ================================================
 * Describe:        简单混淆器：多字节 XOR 混淆 + Base64 编码，防止明文直接可见（类名沿用 Crypto 历史命名）
 * Author:          Alvin5100
 * CreationTime:    2026-11-03 16:35:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-10 14:46:44
 * ScriptVersion:   0.1
 * ===============================================
 */

using System;
using Newtonsoft.Json;

namespace EasyFramework.Preference
{
    /// <summary>
    /// 简单混淆器：字符串逐字节 XOR 混淆后经 Base64 编码，仅防明文直接可见，非安全实现；安全需求请自行实现 <see cref="IPreferenceCrypto"/> 接入 AES 等算法
    /// <para>Simple obfuscator: per-byte XOR obfuscation with Base64 encoding, hides plain text only, NOT secure; implement <see cref="IPreferenceCrypto"/> with AES for real security</para>
    /// </summary>
    /// <remarks>
    /// 类名与 <c>Encrypt</c> / <c>Decrypt</c> 方法名来自 <see cref="IPreferenceCrypto"/> 契约的历史命名，
    /// 语义上是混淆而非加密；保留原名只为不破坏公共 API。
    /// </remarks>
    public sealed class XorPreferenceCrypto : IPreferenceCrypto
    {
        #region 字段 / Fields

        // 异或密钥字节序列，循环使用 / XOR key bytes, used cyclically
        private readonly byte[] _keys;

        #endregion

        #region 方法 / Methods

        // 原地异或：按密钥序列循环逐字节翻转，返回同一数组 / In-place XOR: cycles the key bytes over the array, returns it
        private byte[] Xor(byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] ^= _keys[i % _keys.Length];
            return bytes;
        }

        // 字节转 Base64 字符串 / Bytes to a Base64 string
        private static string ToBase64(byte[] bytes) => Convert.ToBase64String(bytes);

        /// <summary>
        /// 创建简单混淆器，密钥为 UTF8 字节序列循环使用
        /// <para>Creates the obfuscator with the UTF8 bytes of the key used cyclically</para>
        /// </summary>
        /// <param name="key">任意非空字符串密钥<para>Any non-empty key string</para></param>
        public XorPreferenceCrypto(string key)
        {
            _keys = string.IsNullOrEmpty(key)
                ? new byte[] { 0x5A }
                : System.Text.Encoding.UTF8.GetBytes(key);
        }

        // 与接口约定的差异：输出为 JSON 字符串值包装的 Base64 密文（适配 JSON 文件存储内嵌），空串无变化
        public string Encrypt(string plain)
        {
            if (plain == null) return null; // GetBytes(null) 会抛 ArgumentNullException
            return JsonConvert.SerializeObject(ToBase64(Xor(System.Text.Encoding.UTF8.GetBytes(plain))));
        }

        // 与接口约定的差异：输入须为本实现 Encrypt 输出的 JSON 字符串值包装密文，null 直通返回
        public string Decrypt(string cipher)
        {
            if (cipher == null) return null; // FromBase64String(null) 会抛 ArgumentNullException
            return System.Text.Encoding.UTF8.GetString(
                Xor(Convert.FromBase64String(JsonConvert.DeserializeObject<string>(cipher))));
        }

        #endregion
    }
}