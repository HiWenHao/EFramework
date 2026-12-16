/*
 * ================================================
 * Describe:        This script is used to resolve the remote asset urls.
 * Author:          Alvin8412
 * CreationTime:    2026-11-14 15:58:00
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-16 12:20:00
 * ScriptVersion:   0.2
 * ================================================
 */

using System;
using YooAsset;

namespace EasyFramework.Launcher
{
    /// <summary>
    /// 远端资源地址查询服务。独立实现，不复用 EF.YooAsset（那个在热更层）
    /// <para>Remote URL resolver. Deliberately standalone — EF.YooAsset lives in the hot update layer.</para>
    /// </summary>
    internal sealed class LauncherRemoteServices : IRemoteServices
    {
        // 主服务器地址（去尾斜杠）/ Main host URL, with trailing slash trimmed
        private readonly string _mainHost;
        // 备用服务器地址（空则用主地址）/ Fallback host URL, falling back to the main host when empty
        private readonly string _fallbackHost;

        public LauncherRemoteServices(string mainHost, string fallbackHost)
        {
            _mainHost = (mainHost ?? string.Empty).TrimEnd('/');
            _fallbackHost = string.IsNullOrWhiteSpace(fallbackHost)
                ? _mainHost
                : fallbackHost.TrimEnd('/');

            // 只告警不拒绝：内网 http 调试必须能跑；是否强制 https / host 白名单属安全策略，需用户决策
            WarnIfNotHttps(_mainHost);
            if (!string.Equals(_fallbackHost, _mainHost, StringComparison.Ordinal))
                WarnIfNotHttps(_fallbackHost);
        }

        // 明文链路上清单与 DLL 可以被同一个中间人一起替换，SHA-256 只能发现损坏与误替换
        private static void WarnIfNotHttps(string host)
        {
            if (string.IsNullOrEmpty(host) || host.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return;

            D.Warning($"[ Launcher ] 资源地址不是 https：{host}。明文链路上清单与 DLL 可被中间人同时替换，" +
                      "SHA-256 完整性校验发现不了这种替换；正式包请走 https。");
        }

        string IRemoteServices.GetRemoteMainURL(string fileName) => $"{_mainHost}/{fileName}";

        string IRemoteServices.GetRemoteFallbackURL(string fileName) => $"{_fallbackHost}/{fileName}";
    }
}