/*
 * ================================================
 * Describe:      Net module session (one logical connection: KCP + socket + pipe).
 * Author:        Alvin5100
 * CreationTime:  2026-10-23 18:45:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:24:35
 * ScriptVersion: 0.1
 * ===============================================
 */

using System;
using System.Diagnostics;
using Cysharp.Threading.Tasks;

namespace EasyFramework.Systems.Net
{
    /// <summary>
    /// 网络会话：一条逻辑连接 = 一个 KCP 实例 + 一个传输层 + 帧编解码。
    /// <para>Network session: one logical connection = one KCP instance + one transport + frame codec.</para>
    /// </summary>
    /// <remarks>
    /// 会话不感知 Unity，可在 .NET 侧独立测试；生命周期由 <see cref="NetworkManager"/> 统一驱动。
    /// <para>The session is Unity-agnostic and testable on the .NET side; its lifecycle is
    /// driven by NetworkManager.</para>
    /// <para>非线程安全：收发缓冲与帧缓冲都是复用的共享数组，全部 API 仅主线程可用。
    /// <para>Not thread-safe: send/receive and frame buffers are reused shared arrays; all APIs are main-thread only.</para>
    /// </remarks>
    public sealed class NetworkSession
    {
        #region Fields

        // 出站帧缓冲的初始容量（够放 12B 帧头 + 小消息，按需扩容）
        // Initial capacity of the outbound frame buffer (12B header + small message; grows on demand).
        private const int MinFrameBufferSize = 256;

        // 传输层
        // Transport layer.
        private readonly ISocket _socket;
        // 消息路由（与其它会话共用）
        // Message routing (shared with other sessions).
        private readonly MessageDispatcher _dispatcher;

        // 可靠层实例
        // Reliability layer instance.
        private readonly Kcp _kcp;

        // socket → kcp.Input
        private readonly byte[] _socketRecvBuffer;

        // kcp.Recv → 帧解析（大消息时扩容，故非 readonly）
        // kcp.Recv → frame parsing (grows for large messages, hence not readonly).
        private byte[] _kcpRecvBuffer;
        private const int MaxRecvBufferSize = 4 * 1024 * 1024; // 单帧接收缓冲上限，防恶意超长帧 OOM

        // 出站复用帧缓冲（按需扩容）：每条消息只做一次拷贝，不再每条新建数组
        // Reusable outbound frame buffer: one copy per message, no per-message array allocation.
        private byte[] _frameBuffer;

        // 最近一次收到消息的时刻（秒，单调时钟）
        // Timestamp of the last received message (seconds, monotonic clock).
        private double _lastReceiveTime;

        // 最近一次 Pong 往返延迟（毫秒）
        // Latest Pong round-trip latency in milliseconds.
        private int _lastRttMs = -1;

        #endregion
        #region Properties

        /// <summary>
        /// 会话 Id（管理器内唯一）
        /// <para>Session id (unique within the manager)</para>
        /// </summary>
        public int SessionId { get; }

        /// <summary>
        /// 传输层实例
        /// <para>Transport instance</para>
        /// </summary>
        public ISocket Socket => _socket;

        /// <summary>
        /// 消息分发器
        /// <para>Message dispatcher</para>
        /// </summary>
        public MessageDispatcher Dispatcher => _dispatcher;

        /// <summary>
        /// KCP 实例
        /// <para>KCP instance</para>
        /// </summary>
        public Kcp Kcp => _kcp;

        /// <summary>
        /// 是否已连接
        /// <para>Whether connected</para>
        /// </summary>
        public bool IsConnected => _socket.IsConnected;

        /// <summary>
        /// 远端地址（ip:port）
        /// <para>Remote endpoint (ip:port)</para>
        /// </summary>
        public string RemoteEndPoint => _socket.RemoteEndPoint ?? string.Empty;

        /// <summary>
        /// 链路是否已死亡（重传超限，需重建会话）
        /// <para>Whether the link is dead (xmit exceeded; rebuild the session)</para>
        /// </summary>
        public bool IsDead => _kcp.IsDead;

        /// <summary>
        /// 最近一次收到任意消息的时刻（秒，单调时钟）—— 心跳保活据此判断链路是否还有响应
        /// <para>Timestamp of the last received message (seconds, monotonic) — the heartbeat uses it
        /// to tell whether the link is still responsive</para>
        /// </summary>
        public double LastReceiveTime => _lastReceiveTime;

        /// <summary>
        /// 最近一次 Pong 的往返延迟（毫秒，-1 表示尚未收到过 Pong）
        /// <para>Latest Pong round-trip latency in ms (-1 when no Pong received yet)</para>
        /// </summary>
        public int LastRttMs => _lastRttMs;

        #endregion

        #region Methods

        /// <summary>
        /// 创建会话（未连接；调用 <see cref="ConnectAsync"/> 建立连接）。
        /// <para>Create a session (not connected; call ConnectAsync to establish).</para>
        /// </summary>
        /// <param name="sessionId">会话 Id<para>Session id</para></param>
        /// <param name="conv">KCP 会话号（收发双方必须一致）<para>KCP conversation id (must match on both peers)</para></param>
        /// <param name="socket">传输层实例<para>Transport instance</para></param>
        /// <param name="dispatcher">消息分发器<para>Message dispatcher</para></param>
        /// <param name="settings">调参数（null 用默认）<para>Tuning parameters (null for defaults).</para></param>
        public NetworkSession(int sessionId, uint conv, ISocket socket, MessageDispatcher dispatcher, NetworkSettings settings = null)
        {
            SessionId = sessionId;
            _socket = socket ?? throw new ArgumentNullException(nameof(socket));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            settings ??= NetworkSettings.Default;

            // 接收时刻初始化为「现在」：0 会让心跳超时判定在第一帧就误判死链
            _lastReceiveTime = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

            int mtu = settings.Mtu;
            _kcp = new Kcp(conv, (data, size) => _socket.Send(data, 0, size));
            settings.ApplyTo(_kcp);

            // UDP 包可能大于 mss+24（对方 mtu 可能不同），缓冲区按 64KB 上限留足
            _socketRecvBuffer = new byte[65536];
            _kcpRecvBuffer = new byte[mtu * 4];
        }

        /// <summary>
        /// 异步连接远端（预留握手扩展点：后续在此等待 KCP 首包 / Token 校验）。
        /// <para>Connect to the remote asynchronously (handshake extension point:
        /// wait for the first KCP packet / token validation later).</para>
        /// </summary>
        /// <param name="host">远端地址<para>Remote host</para></param>
        /// <param name="port">远端端口<para>Remote port</para></param>
        /// <returns>是否连接成功<para>Whether connected</para></returns>
        public UniTask<bool> ConnectAsync(string host, int port)
        {
            bool connected = _socket.Connect(host, port);
            return UniTask.FromResult(connected);
        }

        /// <summary>
        /// 发送单向消息（rpcId = 0）。
        /// <para>Send a one-way message (rpcId = 0).</para>
        /// </summary>
        /// <param name="opcode">消息操作码<para>Message opcode</para></param>
        /// <param name="payload">载荷字节<para>Payload bytes</para></param>
        public bool Send(int opcode, byte[] payload = null)
        {
            return Send(opcode, 0, payload);
        }

        /// <summary>
        /// 发送 RPC 请求（自动分配 rpcId，等待响应由 <see cref="Call{TResponse}"/> 完成）。
        /// <para>Send an RPC request (rpcId auto-allocated; the response completes Call{TResponse}).</para>
        /// </summary>
        /// <param name="opcode">消息操作码<para>Message opcode</para></param>
        /// <param name="rpcId">请求配对号<para>Request pairing id</para></param>
        /// <param name="payload">载荷字节<para>Payload bytes</para></param>
        public bool Send(int opcode, int rpcId, byte[] payload)
        {
            if (!_socket.IsConnected) return false;

            // 复用帧缓冲：编码直接写进去，KCP 再拷进段，全程不新建数组
            int required = MessagePipe.HeaderSize + (payload?.Length ?? 0);
            if (_frameBuffer == null || _frameBuffer.Length < required)
                _frameBuffer = new byte[Math.Max(required, MinFrameBufferSize)];

            if (!MessagePipe.Encode(opcode, rpcId, payload, _frameBuffer, out int length)) return false;

            // 原实现忽略 Kcp.Send 返回值：KCP 拒绝入队（窗口满/分片过多）时消息根本没发出，
            // 但上层仍认为发送成功——RPC 会一直挂到超时，调用方看不到真实原因。
            return _kcp.Send(_frameBuffer, 0, length) >= 0;
        }

        /// <summary>
        /// 发起 RPC 请求并等待响应（超时抛出 <see cref="TimeoutException"/>；会话关闭时抛出
        /// <see cref="NetProtocolException"/>）。
        /// <para>Send an RPC request and await the response (throws TimeoutException on timeout;
        /// throws NetProtocolException when the session closes).</para>
        /// </summary>
        /// <typeparam name="TResponse">响应消息类型<para>Response message type</para></typeparam>
        /// <param name="opcode">消息操作码<para>Message opcode</para></param>
        /// <param name="payload">载荷字节<para>Payload bytes</para></param>
        /// <param name="timeoutSeconds">超时秒数（&lt;=0 表示永不超时）<para>Timeout in seconds (&lt;=0 means never)</para></param>
        /// <returns>响应消息<para>Response message</para></returns>
        public UniTask<TResponse> Call<TResponse>(int opcode, byte[] payload, float timeoutSeconds = 10f)
        {
            if (!_socket.IsConnected)
                return UniTask.FromException<TResponse>(new NetProtocolException("Session is not connected."));

            int rpcId = _dispatcher.NextRpcId();
            var tcs = new UniTaskCompletionSource<TResponse>();

            _dispatcher.AddPendingCall(rpcId, packet =>
            {
                var serializer = _dispatcher.Serializer;
                if (serializer == null)
                {
                    tcs.TrySetException(new NetProtocolException("Serializer is not set; cannot decode RPC response."));
                    return;
                }
                if (packet.PayloadLength <= 0)
                {
                    tcs.TrySetException(new NetProtocolException($"Empty RPC response payload (opcode={packet.Opcode}, rpcId={rpcId})."));
                    return;
                }
                try
                {
                    var response = serializer.Deserialize<TResponse>(packet.Payload, 0, packet.PayloadLength);
                    tcs.TrySetResult(response);
                }
                catch (Exception e)
                {
                    tcs.TrySetException(e);
                }
            }, failure =>
            {
                switch (failure)
                {
                    case NetRpcFailure.Timeout:
                        tcs.TrySetException(new TimeoutException($"RPC timeout (opcode={opcode}, rpcId={rpcId}, {timeoutSeconds}s)."));
                        break;
                    case NetRpcFailure.SessionClosed:
                        tcs.TrySetException(new NetProtocolException($"Session closed before RPC response (opcode={opcode}, rpcId={rpcId})."));
                        break;
                }
            }, (long)(timeoutSeconds * 1000f), SessionId);

            // 发送失败（KCP 窗口满/编码失败/未连接）时立即失败，不要挂到超时——
            // 否则调用方只会看到一个笼统的 RPC timeout，无法知道消息根本没发出去。
            if (!Send(opcode, rpcId, payload))
            {
                _dispatcher.RemovePendingCall(rpcId);
                tcs.TrySetException(new NetProtocolException(
                    $"RPC send failed (opcode={opcode}, rpcId={rpcId}); the request was never queued."));
            }

            return tcs.Task;
        }

        /// <summary>
        /// 驱动会话：socket → KCP → 帧解析 → 分发。由 <see cref="NetworkManager"/> 每帧调用。
        /// <para>Drive the session: socket → KCP → frame parse → dispatch. Called by NetworkManager each frame.</para>
        /// </summary>
        public void Update()
        {
            if (!_socket.IsConnected) return;

            // 1. 下端数据喂给 KCP（分片重排 / 确认处理在此完成）
            while (true)
            {
                int received = _socket.TryReceive(_socketRecvBuffer, 0, _socketRecvBuffer.Length);
                if (received <= 0) break;
                // 畸形 / 非本 conv 的数据报只跳过自身：break 会让本帧剩余数据报全部不处理，形成队头阻塞
                if (_kcp.Input(_socketRecvBuffer, 0, received) < 0) continue;
            }

            // 2. 推进 KCP（发送 / 重传 / ACK / 探测）
            _kcp.Update();

            // 3. 取出完整消息帧并分发（一条 Send 对应一次 Recv）
            while (true)
            {
                int size = _kcp.Recv(_kcpRecvBuffer, 0);
                if (size == -3)
                {
                    // 缓冲区小于下一条完整消息：扩容后重试（消息仍留在队列，无丢失）。
                    // 但必须有上限，否则恶意/损坏的超长帧会让缓冲区指数扩容直至 OOM
                    int next = _kcpRecvBuffer.Length * 2;
                    if (next > MaxRecvBufferSize)
                    {
                        D.Error($"[ NetworkSession ] 消息超过接收缓冲上限 {MaxRecvBufferSize}，丢弃该帧");
                        // 必须真正从 KCP 队列出队：Recv 在 buffer 不足时返回 -3 且不消费，
                        // 用 Recv 丢弃会队头阻塞并每帧刷错误日志；DiscardNext 才真正移除整条消息
                        if (_kcp.DiscardNext() < 0)
                            break; // 分片未收齐，等后续分片到齐再处理
                        continue;
                    }
                    Array.Resize(ref _kcpRecvBuffer, next);
                    continue;
                }
                if (size <= 0) break;
                // 传真实消息长度而不是缓冲容量：伪造的超长 payloadLength 会被拒，而不是读出上一条的残留
                if (!MessagePipe.TryDecodePacket(SessionId, _kcpRecvBuffer, 0, size, out var packet)) continue;

                // 记录接收时刻（心跳保活据此判断链路活性）
                _lastReceiveTime = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

                // Pong 回显了客户端时间戳 → 算出往返延迟
                if (packet.Opcode == NetOpcode.Pong && packet.PayloadLength >= 8)
                {
                    long sentAt = BitConverter.ToInt64(packet.Payload, 0);
                    long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    _lastRttMs = (int)(nowMs - sentAt);
                }

                _dispatcher.Dispatch(packet);
            }
        }

        /// <summary>
        /// 关闭会话（并取消本会话挂起的 RPC，等待方立即收到失败通知）。
        /// <para>Close the session (and cancel its pending RPCs so waiters fail immediately).</para>
        /// </summary>
        public void Close()
        {
            _dispatcher.CancelPendingCalls(SessionId);
            _socket.Close();
        }

        #endregion
    }
}
