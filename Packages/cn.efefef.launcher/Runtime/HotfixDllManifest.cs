/*
 * ================================================
 * Describe:        SHA-256 manifest of hot update assemblies.
 * Author:          Alvin8412
 * CreationTime:    2026-12-02 00:00:00
 * ScriptVersion:   0.2
 * ================================================
 */

using System;

namespace EasyFramework.Launcher
{
    /// <summary>
    /// 热更 DLL 的 SHA-256 清单，随热更资源一同下发。
    /// <para>SHA-256 manifest of hot update DLLs, distributed together with hot update resources.</para>
    /// </summary>
    /// <remarks>
    /// 这是完整性校验，不是代码签名：它能发现下载损坏、误替换、CDN 回源错文件，
    /// 但无法防御能同时改写清单与 DLL 的攻击者。需要对抗这类攻击时必须在清单上做公钥签名。
    /// <para>This is integrity checking, not code signing: it detects corrupted downloads, accidental
    /// replacement, and wrong CDN responses, but cannot stop an attacker who can rewrite both the
    /// manifest and the DLL. Use public-key signatures on the manifest for that threat model.</para>
    /// </remarks>
    [Serializable]
    public sealed class HotfixDllManifest
    {
        /// <summary>
        /// 当前清单格式版本。
        /// <para>Current manifest format version.</para>
        /// </summary>
        public const int CurrentVersion = 2;

        /// <summary>
        /// 清单格式版本，运行时必须与 <see cref="CurrentVersion"/> 一致。
        /// 默认值故意是 0：JsonUtility 会跑字段初始化器，默认给 CurrentVersion 会让缺 version 字段的清单也通过版本校验。
        /// <para>Manifest format version; the runtime requires it to equal <see cref="CurrentVersion"/>.
        /// The default is deliberately 0: JsonUtility runs field initializers, so defaulting to CurrentVersion
        /// would let a manifest with no version field pass the version check.</para>
        /// </summary>
        public int version = 0;

        /// <summary>
        /// 每个热更程序集的程序集名与 SHA-256（小写十六进制）。
        /// <para>Assembly name and SHA-256 (lowercase hex) of every hot update assembly.</para>
        /// </summary>
        public HotfixDllHashEntry[] assemblies = Array.Empty<HotfixDllHashEntry>();
    }

    /// <summary>
    /// 单条热更程序集哈希。
    /// <para>A single hot update assembly hash entry.</para>
    /// </summary>
    [Serializable]
    public sealed class HotfixDllHashEntry
    {
        /// <summary>
        /// 程序集名（不含路径与 .dll / .bytes 后缀）。
        /// <para>Assembly name without path or .dll / .bytes suffix.</para>
        /// </summary>
        public string name = string.Empty;

        /// <summary>
        /// 该哈希对应的 YooAsset 地址，必须与运行时实际加载的 Location 完全一致；空串表示直接使用 FallbackAsset。
        /// <para>The YooAsset address this hash belongs to. It must equal the Location the runtime actually
        /// loads; an empty string means the FallbackAsset is used directly.</para>
        /// </summary>
        public string location = string.Empty;

        /// <summary>
        /// 小写十六进制 SHA-256。
        /// <para>Lowercase hexadecimal SHA-256.</para>
        /// </summary>
        public string sha256 = string.Empty;
    }

    /// <summary>
    /// 热更条目地址解析：运行时加载与构建期生成清单共用这一份口径。
    /// <para>Single source of truth for an entry's load address, shared by the generator and the runtime.</para>
    /// </summary>
    public static class HotfixDllLocation
    {
        /// <summary>
        /// 返回该条目实际用于 <c>LoadAssetAsync</c> 的地址；为空表示走 <c>FallbackAsset</c> 直读。
        /// <para>Returns the address passed to <c>LoadAssetAsync</c>; empty means the FallbackAsset is read directly.</para>
        /// </summary>
        public static string Resolve(HotUpdateDllEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Location))
                return string.Empty;

            return entry.Location;
        }
    }
}