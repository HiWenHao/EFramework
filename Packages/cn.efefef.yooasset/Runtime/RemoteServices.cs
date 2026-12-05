/*
 * ================================================
 * Describe:        This script is used to .
 * Author:          Alvin8412
 * CreationTime:    2026-05-29 15:03:22
 * ModifyAuthor:    Alvin5100
 * ModifyTime:      2026-12-06 01:18:54
 * ScriptVersion:   0.1
 * ================================================
 */

using YooAsset;

namespace EasyFramework.Managers.Assets
{
    /// <summary>
    /// 远端资源地址查询服务类
    /// <para>Remote resource address query service class</para>
    /// </summary>
    internal class RemoteServices : IRemoteServices
    {
        // 默认主机服务器地址 / Default host server address
        private readonly string _defaultHostServer;
        // 备用服务器地址 / Fallback host server address
        private readonly string _fallbackHostServer;

        /// <summary>
        /// 构造远端资源服务
        /// <para>Construct a remote resource service instance</para>
        /// </summary>
        /// <param name="defaultHostServer">默认主机服务器<para>Default host server URL</para></param>
        /// <param name="fallbackHostServer">备用服务器<para>Fallback host server URL</para></param>
        public RemoteServices(string defaultHostServer, string fallbackHostServer)
        {
            _defaultHostServer = (defaultHostServer ?? string.Empty).TrimEnd('/');
            _fallbackHostServer = (fallbackHostServer ?? string.Empty).TrimEnd('/');
        }

        // 接口实现：拼接主服务器地址与文件名，与接口约定无行为差异
        string IRemoteServices.GetRemoteMainURL(string fileName)
        {
            return $"{_defaultHostServer}/{fileName}";
        }

        // 接口实现：拼接备用服务器地址与文件名，与接口约定无行为差异
        string IRemoteServices.GetRemoteFallbackURL(string fileName)
        {
            return $"{_fallbackHostServer}/{fileName}";
        }
    }
}