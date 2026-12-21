/*
 * ================================================
 * Describe:      UdpClient based ISocket implementation (desktop / mobile).
 * Author:        Alvin5100
 * CreationTime:  2026-10-23 18:45:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:24:35
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Net;
using System.Net.Sockets;

namespace EasyFramework.Systems.Net
{
    /// <summary>
    /// 基于 <see cref="UdpClient"/> 的传输层实现（桌面 / 移动平台）。
    /// <para>UdpClient-based transport (desktop / mobile).</para>
    /// </summary>
    /// <remarks>
    /// 注意：微信小游戏平台禁用了 System.Net.Sockets，届时改为 WX.CreateUDPSocket 实现 <see cref="ISocket"/>。
    /// <para>Note: System.Net.Sockets is unavailable on WeChat mini-games; implement ISocket
    /// over WX.CreateUDPSocket there.</para>
    /// </remarks>
    public sealed class UdpSocket : ISocket
    {
        #region Fields

        // UDP 套接字（已连接时只与远端通信）
        // UDP socket (only talks to the remote peer once connected).
        private UdpClient _client;

        // 远端地址
        // Remote endpoint.
        private IPEndPoint _remote;

        #endregion

        #region Properties

        // 与接口约定的差异：以 UDP 通道是否建立为准（非握手确认的连接态）
        public bool IsConnected => _client != null;

        // 接口实现：远端地址描述，与接口约定无行为差异
        public string RemoteEndPoint { get; private set; }

        /// <summary>
        /// 最近一次 IO 错误信息（诊断用）
        /// <para>Latest IO error message (diagnostics)</para>
        /// </summary>
        public string LastError { get; private set; }

        #endregion

        #region Methods

        // 与接口约定的差异：仅做 DNS 解析与 UDP 通道绑定，不等待对端响应（无 Token 时也立即置 Connected）
        public bool Connect(string host, int port)
        {
            Close();

            try
            {
                // 不盲目取 [0]：DNS 可能先返回 IPv6，而默认 UdpClient 为 IPv4，导致协议族不匹配。
                // 优先选第一个 IPv4，无 IPv4 时再退回首个地址（保留纯 IPv6 环境可用性）。
                IPAddress[] addresses = Dns.GetHostAddresses(host);
                if (addresses == null || addresses.Length == 0)
                {
                    LastError = $"DNS 解析无结果: {host}";
                    Close();
                    return false;
                }

                IPAddress remoteAddress = addresses[0];
                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        remoteAddress = addresses[i];
                        break;
                    }
                }

                _remote = new IPEndPoint(remoteAddress, port);
                _client = new UdpClient(remoteAddress.AddressFamily);
                _client.Connect(_remote);
                RemoteEndPoint = _remote.ToString();
                LastError = null;
                return true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Close();
                return false;
            }
        }

        // 接口实现：非 0 偏移时需复制缓冲（已连接 UdpClient 的二参重载不支持 offset），与接口约定行为一致
        public int Send(byte[] data, int offset, int count)
        {
            if (_client == null) return -1;
            try
            {
                // 已连接的 UdpClient 必须用二参重载（Send(data, bytes)）：
                // 三参重载 Send(data, bytes, endpoint) 在已连接套接字上会抛异常（此前被静默吞掉 → 包发不出去）
                if (offset == 0) return _client.Send(data, count);

                var copy = new byte[count];
                Buffer.BlockCopy(data, offset, copy, 0, count);
                return _client.Send(copy, count);
            }
            catch (Exception e)
            {
                LastError = e.Message;
                return -1;
            }
        }

        // 与接口约定的差异：Receive 每包分配新数组再拷贝到调用方缓冲（2 次 GC 分配）；超容量截断并返回 -1
        public int TryReceive(byte[] buffer, int offset, int capacity)
        {
            if (_client == null) return -1;
            // 契约把 capacity 定义为「剩余容量」：不校验就会在 offset > 0 时让 BlockCopy 越界并被 catch 吞成 IO 错误
            if (buffer == null || offset < 0 || capacity < 0 || capacity > buffer.Length - offset) return -1;
            try
            {
                if (_client.Available <= 0) return 0;

                // 已连接：只会收到对端的数据
                IPEndPoint from = null;
                byte[] received = _client.Receive(ref from);
                if (received.Length == 0) return 0;
                if (received.Length > capacity)
                {
                    // 缓冲区放不下：截断并返回负值提示调用方（KCP 段不应超过 mss+24，正常不会触发）
                    Buffer.BlockCopy(received, 0, buffer, offset, capacity);
                    LastError = $"Incoming datagram {received.Length}B exceeds buffer {capacity}B";
                    return -1;
                }

                Buffer.BlockCopy(received, 0, buffer, offset, received.Length);
                return received.Length;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                return -1;
            }
        }

        // 接口实现：关闭 UdpClient 并清空远端地址，与接口约定无行为差异
        public void Close()
        {
            _client?.Close();
            _client = null;
            _remote = null;
            RemoteEndPoint = null;
        }

        #endregion
    }
}