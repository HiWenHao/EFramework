/*
 * ================================================
 * Describe:      KCP reliable-UDP protocol core (C# port of the classic kcp.c algorithm).
 * Author:        Alvin5100
 * CreationTime:  2026-10-23 18:45:00
 * ModifyAuthor:  Alvin5100
 * ModifyTime:    2026-12-08 14:24:35
 * ScriptVersion: 0.1
 * ===============================================
 *
 * KCP 是一个跑在 UDP 之上的可靠传输协议（ARQ）：以“快速重传 + 激进 RTO”换取比 TCP 更低的延迟，
 * 适合战斗同步、位置广播等弱网实时场景。本文件是经典 kcp.c 算法（skywind3000，MIT）的 C# 移植，
 * 为纯 C# 实现（无 Unity 依赖），便于在 .NET 侧做闭环单元测试。
 *
 * KCP is a reliable ARQ protocol over UDP trading bandwidth for low latency (fast retransmit +
 * aggressive RTO), suited for realtime weak-network gameplay sync. This is a C# port of the
 * classic kcp.c algorithm (skywind3000, MIT), pure C# with no Unity dependency.
 *
 * 调参参考（ET 经验值）/ Recommended tuning (ET battle-tested values):
 *   NoDelay(1, 10, 2, 1)  // 启用 nodelay；间隔 10ms；触发 2 次冗余 ACK 即快重传；关闭拥塞控制
 *   WndSize(256, 256)     // 收发窗口
 *   SetMtu(512)           // 移动弱网 470~512，避免 IP 层分片
 *
 * 与 kcp.c 的函数对应 / Mapping to kcp.c:
 *   Input≈ikcp_input、Update/Flush≈ikcp_update/ikcp_flush、Send≈ikcp_send、Recv≈ikcp_recv、
 *   ParseAck≈ikcp_parse_ack、ParseUna≈ikcp_parse_una。
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace EasyFramework.Systems.Net
{
    /// <summary>
    /// KCP 命令字
    /// <para>KCP command types</para>
    /// </summary>
    internal static class KcpCmd
    {
        #region Fields

        /// <summary>
        /// 数据推送（携带用户数据）
        /// <para>Push: carries user data</para>
        /// </summary>
        public const byte Push = 81;

        /// <summary>
        /// 确认（sn = 被确认的序号，ts = 原发送时间戳，用于 RTT 采样）
        /// <para>Ack: sn = acked seq, ts = original send time (RTT sampling)</para>
        /// </summary>
        public const byte Ack = 82;

        /// <summary>
        /// 询问对端窗口大小
        /// <para>Ask peer window size</para>
        /// </summary>
        public const byte Wask = 83;

        /// <summary>
        /// 告知对端自己的窗口大小
        /// <para>Tell peer my window size</para>
        /// </summary>
        public const byte Wins = 84;

        #endregion
    }

    /// <summary>
    /// KCP 会话实例（对应一条逻辑连接，一个 conv）。
    /// <para>KCP control block representing one logical connection (one conv).</para>
    /// </summary>
    public sealed class Kcp
    {
        // KCP 数据段（对应 kcp.c 的 IKCPSEG）
        // KCP data segment (counterpart of kcp.c's IKCPSEG).
        private sealed class Segment
        {
            #region Fields

            // 会话标识
            // Conversation id.
            public uint Conv;

            // 命令字
            // Command type.
            public byte Cmd;

            // 分片序号：本段之后还剩几片（最后一片为 0）
            // Fragment index: remaining fragments after this one (0 = last).
            public int Frg;

            // 发送时携带的接收窗口通告
            // Receive-window advertisement carried on send.
            public int Wnd;

            // 发送时间戳（ACK 回显用于 RTT 采样）
            // Send timestamp (echoed by ACK for RTT sampling).
            public uint Ts;

            // 序号
            // Sequence number.
            public uint Sn;

            // 发送时携带的 snd_una（对端可据此清理）
            // snd_una carried on send (peer uses it to release buffers).
            public uint Una;

            // 数据长度
            // Data length.
            public int Len;

            // 下次重传的时间点（32 位时间戳，与 KCP 官方 IUINT32 一致，支持自然回绕）
            // Next retransmit time (32-bit timestamp, wraps like KCP's IUINT32).
            public uint ResendTs;

            // 该段当前的重传超时
            // Current retransmission timeout for this segment.
            public int Rto;

            // 被冗余 ACK 跳过的次数
            // Times skipped by duplicate ACKs.
            public int FastAck;

            // 已传输次数
            // Number of transmissions.
            public int Xmit;

            // 段数据
            // Segment data.
            public byte[] Data;

            #endregion
        }

        #region Fields

        // nodelay 模式下的最小 RTO(ms)
        // Minimum RTO in nodelay mode (ms).
        private const int RtoNdl = 30;

        // 普通模式最小 RTO(ms)
        // Minimum RTO in normal mode (ms).
        private const int RtoMin = 100;

        // 默认 RTO(ms)
        // Default RTO (ms).
        private const int RtoDef = 200;

        // 最大 RTO(ms)
        // Maximum RTO (ms).
        private const int RtoMax = 60000;

        // 默认发送窗口(段数)
        // Default send window (segments).
        private const int WndSnd = 32;

        // 默认接收窗口(段数)
        // Default receive window (segments).
        private const int WndRcv = 32;

        // 默认 MTU
        // Default MTU.
        private const int MtuDef = 1400;

        // KCP 段头长度
        // KCP segment header size.
        private const int Overhead = 24;

        // 默认内部更新间隔(ms)
        // Default internal update interval (ms).
        private const int IntervalDef = 100;

        // 超过该重传次数判定链路死亡
        // Link considered dead beyond this retransmit count.
        private const int DeadLinkDef = 20;

        // 窗口探测初始间隔(ms)
        // Initial window-probe interval (ms).
        private const int ProbeInit = 7000;

        // 窗口探测最大间隔(ms)
        // Maximum window-probe interval (ms).
        private const int ProbeLimit = 120000;

        // 待发送 ACK 队列上限
        // Pending-ACK queue cap.
        private const int AckListMax = 512;

        private const int AskSend = 1;
        private const int AskTell = 2;

        // 会话标识
        private readonly uint _conv;

        // 下层发送出口（UDP / WX 等）
        // Lower-layer send sink (UDP / WX, etc.).
        private readonly Action<byte[], int> _output;

        // 段对象池：KCP 段是热路径上的高频分配，池化避免 GC 抖动
        // Segment pool: KCP segments are hot-path allocations, pooled to avoid GC churn.
        private readonly Queue<Segment> _segPool = new Queue<Segment>();

        // 配置 / Config
        private int _mtu = MtuDef;
        private int _mss;
        private int _sndWnd = WndSnd;
        private int _rcvWnd = WndRcv;
        private bool _nodelay;
        private int _interval = IntervalDef;

        // 0 = 关闭快速重传
        // 0 disables fast retransmit.
        private int _fastresend;

        // 1 = 关闭拥塞控制
        // 1 disables congestion control.
        private int _nocwnd;

        private int _deadLink = DeadLinkDef;

        // 发送状态 / Send state
        // 最小未确认序号
        // Smallest unacknowledged sequence number.
        private uint _sndUna;

        // 下一个待分配序号
        // Next sequence number to allocate.
        private uint _sndNxt;

        // 拥塞窗口(段数)
        // Congestion window (segments).
        private int _cwnd = 1;

        // 对端通告的接收窗口
        // Peer-advertised receive window.
        private uint _rmtWnd = WndRcv;
        // 是否已收到对端窗口通告。未收到前 _rmtWnd 仍是默认常量（32），
        // 不能用于限制首包发送——否则首包大消息（配置 snd=256）会被误拒。
        private bool _rmtWndAdvertised;

        // 接收状态 / Receive state
        // 下一个期望接收的序号
        // Next expected receive sequence number.
        private uint _rcvNxt;

        // RTT 估计 / RTT estimation
        private int _rxSrtt;
        private int _rxRttval;
        private int _rxRto = RtoDef;

        // 队列 / Queues
        // 待发送(未入窗口)
        // Pending send (not yet in the window).
        private readonly LinkedList<Segment> _sndQueue = new LinkedList<Segment>();

        // 已发待确认
        // Sent but unacknowledged.
        private readonly LinkedList<Segment> _sndBuf = new LinkedList<Segment>();

        // 收到但未拼齐
        // Received but not yet reassembled.
        private readonly LinkedList<Segment> _rcvBuf = new LinkedList<Segment>();

        // 已拼齐待用户读取
        // Reassembled and awaiting user read.
        private readonly LinkedList<Segment> _rcvQueue = new LinkedList<Segment>();

        // 待发送 ACK（sn/ts 成对）
        // Pending ACKs (sn/ts pairs).
        private readonly List<uint> _ackList = new List<uint>();

        // 探测与统计 / Probe & stats
        private int _probe;
        private int _probeWait;
        private long _tsProbe;

        // 下次 flush 的时刻(TickCount)
        // Next flush time (TickCount).
        private long _tsFlushNext;

        private bool _updated;

        // 链路死亡标记
        // Link-dead flag.
        private bool _dead;

        // 复用缓冲区：避免每次 Flush 分配 / Reused buffer: no per-flush allocation
        private byte[] _flushBuffer;

        #endregion

        #region Properties

        /// <summary>
        /// 会话标识（建立后不变）
        /// <para>Conversation id (immutable after creation)</para>
        /// </summary>
        public uint Conv => _conv;

        /// <summary>
        /// 链路是否已判定死亡（重传次数超过上限）
        /// <para>Whether the link is considered dead (xmit exceeded limit)</para>
        /// </summary>
        public bool IsDead => _dead;

        /// <summary>
        /// 等待确认的数据段数
        /// <para>Number of unacknowledged segments in send buffer</para>
        /// </summary>
        public int WaitSnd => _sndBuf.Count + _sndQueue.Count;

        /// <summary>
        /// 诊断快照（调试面板 / 测试定位用）。
        /// <para>Diagnostic snapshot (for debug panels and test triage).</para>
        /// </summary>
        public string DebugInfo =>
            $"conv={_conv} una={_sndUna} nxt={_sndNxt} rmtwnd={_rmtWnd} cwnd={_cwnd} rcvnxt={_rcvNxt} " +
            $"sque={_sndQueue.Count} sbuf={_sndBuf.Count} rbuf={_rcvBuf.Count} rque={_rcvQueue.Count} " +
            $"ack={_ackList.Count / 2} dead={_dead} rto={_rxRto} srtt={_rxSrtt}";

        #endregion

        #region Methods

        // 当前时间（单调时钟，进程启动起算的毫秒数；与 kcp.c 的 iclock 一致按 32 位回绕处理）
        // Current time (monotonic clock in ms since process start; 32-bit wrap like kcp.c's iclock).
        // 不用 Environment.TickCount：它在 Windows 上约 15.6ms 精度且跨进程不单调，会让 RTT 采样呈阶梯状。
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static long Now() => Clock.ElapsedMilliseconds & 0xFFFFFFFFL;

        // 回绕安全的差值
        // Wrap-safe difference.
        private static int Itimediff(uint later, uint earlier) => (int)(later - earlier);

        // 回绕安全的「是否已到达」判定：current 是否已到达或越过 tsFlush
        // （差值落在半个 32 位周期内视为「已到达」，避免 Now() 每 49.7 天回绕时卡死）
        // Wrap-safe 'reached' test: whether current has reached/passed tsFlush.
        private static bool TimeReached(long current, long tsFlush)
        {
            uint diff = (uint)(current - tsFlush);
            return diff < 0x80000000u;
        }

        // 小端序读取 uint32
        // Read a little-endian uint32.
        private static uint ReadUInt32(byte[] data, int offset)
        {
            return (uint)data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) |
                   ((uint)data[offset + 3] << 24);
        }

        // 小端序读取 uint16
        // Read a little-endian uint16.
        private static int ReadUInt16(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8);
        }

        // 小端序写入 uint32
        // Write a little-endian uint32.
        private static void WriteUInt32(byte[] data, int offset, uint value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
            data[offset + 2] = (byte)(value >> 16);
            data[offset + 3] = (byte)(value >> 24);
        }

        // 小端序写入 uint16
        // Write a little-endian uint16.
        private static void WriteUInt16(byte[] data, int offset, int value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
        }

        // 接收窗口剩余空间（通告给对端）
        // Free receive-window space (advertised to the peer).
        private int SegmentSpaceFree()
        {
            // 乱序缓冲里的段同样占用接收侧空间，只扣 _rcvQueue 会通告出比实际可用更大的窗口，
            // 对端据此持续发包而这些包必然被丢弃
            int free = _rcvWnd - _rcvQueue.Count - _rcvBuf.Count;
            return free < 0 ? 0 : free;
        }

        // 取段（优先从池中取，避免热路径分配）
        // Rent a segment, preferring the pool to avoid hot-path allocation.
        private Segment RentSegment()
        {
            return _segPool.Count > 0 ? _segPool.Dequeue() : new Segment();
        }

        // 归还段到池
        // Return a segment to the pool.
        private void ReturnSegment(Segment seg)
        {
            // 池已满，直接丢弃
            if (_segPool.Count > 1024) return;
            _segPool.Enqueue(seg);
        }

        // 按序号有序插入接收缓冲，重复序号直接丢弃
        // Insert into the receive buffer in sequence order, dropping duplicates.
        private void InsertRcvBuf(Segment seg)
        {
            var node = _rcvBuf.First;
            while (node != null)
            {
                var existing = node.Value;
                if (existing.Sn == seg.Sn)
                {
                    // 重复段
                    ReturnSegment(seg);
                    return;
                }

                if (Itimediff(seg.Sn, existing.Sn) < 0) break;
                node = node.Next;
            }

            if (node == null) _rcvBuf.AddLast(seg);
            else _rcvBuf.AddBefore(node, seg);

            MoveRcvBufToQueue();
        }

        // 把乱序缓冲中已连续的段移入待读队列。
        // 窗口满或序号不连续时会留在 _rcvBuf 里，因此窗口释放（Recv / DiscardNext / WndSize）后必须重试，
        // 否则这些段永远不会再进队列。
        // Move the contiguous prefix of the out-of-order buffer into the readable queue.
        private void MoveRcvBufToQueue()
        {
            while (_rcvBuf.Count > 0)
            {
                var head = _rcvBuf.First.Value;
                if (head.Sn == _rcvNxt && _rcvQueue.Count < _rcvWnd)
                {
                    _rcvBuf.RemoveFirst();
                    _rcvQueue.AddLast(head);
                    _rcvNxt++;
                }
                else break;
            }
        }

        // 计算下一段完整消息的长度（Recv 前检查缓冲区用）
        // Peek the next complete message size (used before Recv).
        private int PeekSize()
        {
            if (_rcvQueue.Count == 0) return -1;

            var seg = _rcvQueue.First.Value;
            if (seg.Frg == 0) return seg.Len;

            // 多分片消息：同一消息的后续分片必须已在队列中
            int expected = seg.Frg;
            var node = _rcvQueue.First.Next;
            while (node != null && expected > 0)
            {
                if (node.Value.Frg != expected - 1) return -1;
                expected--;
                node = node.Next;
            }

            // 还没收齐
            if (expected > 0) return -1;

            int total = 0;
            foreach (var s in _rcvQueue)
            {
                total += s.Len;
                if (s.Frg == 0) break;
            }

            return total;
        }

        // 处理对端 una：清理已确认段
        // Handle the peer's una: release acknowledged segments.
        private void ParseUna(uint una)
        {
            if (Itimediff(una, _sndUna) <= 0) return;
            // una 越过 _sndNxt 意味着对端确认了本端尚未发出的序号（伪造或对端实现错误）。照此清理会把 _sndUna
            // 推到 _sndNxt 之后，之后 ParseAck 的区间校验会丢弃所有合法 ACK，连接将永久停摆。
            if (Itimediff(una, _sndNxt) > 0) return;

            var node = _sndBuf.First;
            while (node != null)
            {
                var seg = node.Value;
                var next = node.Next;
                if (Itimediff(una, seg.Sn) > 0)
                {
                    _sndBuf.Remove(node);
                    ReturnSegment(seg);
                }

                node = next;
            }

            _sndUna = una;

            // 拥塞窗口：累计确认前进时线性增长（关闭拥塞控制时不增长）
            if (_nocwnd == 0 && _cwnd < _sndWnd) _cwnd++;
        }

        // 处理 ACK：RTT 采样 / 精确清理发送缓冲 / 冗余计数 / 推进 snd_una
        // Handle an ACK: RTT sampling, exact send-buffer cleanup, fast-ack counting, snd_una advance.
        private void ParseAck(uint sn, uint ts)
        {
            if (Itimediff(sn, _sndUna) < 0 || Itimediff(sn, _sndNxt) >= 0) return;

            long current = Now();
            int rtt = Itimediff((uint)current, ts);
            if (rtt >= 0)
            {
                if (_rxSrtt == 0)
                {
                    _rxSrtt = rtt;
                    _rxRttval = rtt / 2;
                }
                else
                {
                    int delta = rtt - _rxSrtt;
                    if (delta < 0) delta = -delta;
                    _rxRttval = (3 * _rxRttval + delta) / 4;
                    _rxSrtt = (7 * _rxSrtt + rtt) / 8;
                    if (_rxSrtt < 1) _rxSrtt = 1;
                }

                int rto = _rxSrtt / 8 + 4 * _rxRttval;
                int min = _nodelay ? RtoNdl : RtoMin;
                if (rto < min) rto = min;
                if (rto > RtoMax) rto = RtoMax;
                _rxRto = rto;
            }

            // 个体 ACK：只精确删除对应段；sn 更大的段被“跳过”→ 累计快重传计数
            var node = _sndBuf.First;
            while (node != null)
            {
                var seg = node.Value;
                var next = node.Next;
                if (seg.Sn == sn)
                {
                    _sndBuf.Remove(node);
                    ReturnSegment(seg);
                }
                else if (Itimediff(seg.Sn, sn) > 0)
                {
                    seg.FastAck++;
                }

                node = next;
            }

            // 推进 snd_una = 发送缓冲中的最小未确认序号（缓冲空则 = snd_nxt）
            if (_sndBuf.Count > 0)
            {
                uint firstSn = _sndBuf.First.Value.Sn;
                if (Itimediff(firstSn, _sndUna) > 0) _sndUna = firstSn;
            }
            else if (Itimediff(_sndNxt, _sndUna) > 0)
            {
                _sndUna = _sndNxt;
            }
        }

        // 记录一个待发送 ACK
        // Record a pending ACK.
        private void AckPush(uint sn, uint ts)
        {
            // 队列满，丢弃（对端会重传，代价是多余重传）
            if (_ackList.Count >= AckListMax * 2) return;
            _ackList.Add(sn);
            _ackList.Add(ts);
        }

        // 核心刷新：发送窗口内数据 / 重传超时段 / 快重传 / ACK / 探测
        // Core flush: windowed sends, timed-out retransmits, fast retransmit, ACKs and probes.
        private void Flush(long current)
        {
            // 1. 窗口允许时把 snd_queue 移入 snd_buf
            // 注意：必须按【队首段自己的 sn】判断而非 snd_nxt——否则一条分片数超过当前窗口的
            // 大消息会一片都发不出去（无 ACK → 窗口永不前进 → 死锁）。
            uint cwnd = (uint)Math.Min(_sndWnd, _rmtWnd);
            if (_nocwnd == 0) cwnd = Math.Min(cwnd, (uint)_cwnd);

            while (_sndQueue.Count > 0)
            {
                var head = _sndQueue.First.Value;

                // 该段超出窗口，等 ACK
                if (Itimediff(head.Sn, _sndUna + cwnd) >= 0) break;
                _sndQueue.RemoveFirst();
                _sndBuf.AddLast(head);
            }

            // 2. 遍历 snd_buf：发送 / 重传
            if (_flushBuffer == null) _flushBuffer = new byte[_mtu];
            byte[] buffer = _flushBuffer;
            int ptr = 0;

            var node = _sndBuf.First;
            while (node != null)
            {
                var seg = node.Value;
                node = node.Next;

                bool needsend = false;
                if (seg.Xmit == 0)
                {
                    needsend = true;
                    seg.Xmit++;
                    seg.Rto = _rxRto;
                    seg.ResendTs = (uint)current + (uint)(seg.Rto + Math.Min(seg.Rto, _interval));
                }
                else if (Itimediff((uint)current, seg.ResendTs) >= 0)
                {
                    needsend = true;
                    seg.Xmit++;
                    seg.Rto += Math.Max(seg.Rto >> 3, RtoMin);
                    seg.ResendTs = (uint)current + (uint)seg.Rto;
                    if (seg.Xmit >= _deadLink) _dead = true;
                }
                else if (_fastresend > 0 && seg.FastAck >= _fastresend)
                {
                    needsend = true;
                    seg.Xmit++;
                    seg.FastAck = 0;
                    seg.ResendTs = (uint)current + (uint)seg.Rto;
                }

                if (!needsend) continue;
                seg.Ts = (uint)current;
                seg.Wnd = SegmentSpaceFree();

                // una = 我方接收水位，对端据此累计释放发送缓冲
                seg.Una = _rcvNxt;

                int need = Overhead + seg.Len;
                // ptr==0 时无可冲刷内容，跳过调用，避免缩 MTU 后首个超大在途段触发空 UDP 包
                if (ptr > 0 && ptr + need > _mtu)
                {
                    _output(buffer, ptr);
                    ptr = 0;
                }

                WriteUInt32(buffer, ptr, seg.Conv);
                buffer[ptr + 4] = seg.Cmd;
                buffer[ptr + 5] = (byte)seg.Frg;
                WriteUInt16(buffer, ptr + 6, seg.Wnd);
                WriteUInt32(buffer, ptr + 8, seg.Ts);
                WriteUInt32(buffer, ptr + 12, seg.Sn);
                WriteUInt32(buffer, ptr + 16, seg.Una);
                WriteUInt32(buffer, ptr + 20, (uint)seg.Len);
                Buffer.BlockCopy(seg.Data, 0, buffer, ptr + Overhead, seg.Len);
                ptr += need;
            }

            // 3. 冲刷待发送 ACK（每个 ACK 一个零长段，打包到 MTU 内）
            for (int i = 0; i < _ackList.Count; i += 2)
            {
                if (ptr + Overhead > _mtu)
                {
                    _output(buffer, ptr);
                    ptr = 0;
                }

                WriteUInt32(buffer, ptr, _conv);
                buffer[ptr + 4] = KcpCmd.Ack;
                buffer[ptr + 5] = 0;
                WriteUInt16(buffer, ptr + 6, SegmentSpaceFree());

                // ts = 原发送时间戳
                WriteUInt32(buffer, ptr + 8, _ackList[i + 1]);

                // sn = 被确认序号
                WriteUInt32(buffer, ptr + 12, _ackList[i]);

                // una = 我方接收水位
                WriteUInt32(buffer, ptr + 16, _rcvNxt);
                WriteUInt32(buffer, ptr + 20, 0);
                ptr += Overhead;
            }

            _ackList.Clear();

            // 4. 窗口探测
            if (_probe != 0)
            {
                if (ptr + Overhead > _mtu)
                {
                    _output(buffer, ptr);
                    ptr = 0;
                }

                WriteUInt32(buffer, ptr, _conv);
                buffer[ptr + 4] = (_probe & AskSend) != 0 ? KcpCmd.Wask : KcpCmd.Wins;
                buffer[ptr + 5] = 0;
                WriteUInt16(buffer, ptr + 6, SegmentSpaceFree());
                WriteUInt32(buffer, ptr + 8, (uint)current);
                WriteUInt32(buffer, ptr + 12, 0);

                // una = 我方接收水位
                WriteUInt32(buffer, ptr + 16, _rcvNxt);
                WriteUInt32(buffer, ptr + 20, 0);
                ptr += Overhead;
            }

            _probe = 0;

            if (ptr > 0)
            {
                _output(buffer, ptr);
            }

            _tsFlushNext = current + _interval;
        }

        /// <summary>
        /// 创建 KCP 实例。
        /// <para>Create a KCP instance.</para>
        /// </summary>
        /// <param name="conv">会话标识，收发双方必须一致<para>Conversation id; must match on both peers</para></param>
        /// <param name="output">下层发送出口，参数为 (数据, 长度)<para>Lower-layer sink, signature (data, size)</para></param>
        public Kcp(uint conv, Action<byte[], int> output)
        {
            _conv = conv;
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _mss = _mtu - Overhead;
        }

        /// <summary>
        /// 设置 nodelay 模式。
        /// <para>Configure nodelay mode.</para>
        /// </summary>
        /// <param name="nodelay">1=启用<para>1 = enable</para></param>
        /// <param name="interval">内部更新间隔(ms)<para>Internal update interval in ms</para></param>
        /// <param name="resend">触发快速重传的冗余 ACK 次数（0=关闭快重传）<para>Duplicate acks to trigger fast retransmit (0 = off)</para></param>
        /// <param name="nc">1=关闭拥塞控制<para>1 = disable congestion control</para></param>
        public void NoDelay(int nodelay, int interval, int resend, int nc)
        {
            if (nodelay >= 0)
            {
                _nodelay = nodelay > 0;
                _rxRto = _nodelay ? RtoNdl : RtoDef;
            }

            if (interval >= 0)
            {
                _interval = interval > 0 ? interval : IntervalDef;
            }

            if (resend >= 0) _fastresend = resend;
            if (nc >= 0) _nocwnd = nc;
        }

        /// <summary>
        /// 设置收发窗口（段数）
        /// <para>Set send/receive window (in segments)</para>
        /// </summary>
        /// <param name="snd">发送窗口段数<para>Send window in segments</para></param>
        /// <param name="rcv">接收窗口段数<para>Receive window in segments</para></param>
        public void WndSize(int snd, int rcv)
        {
            if (snd > 0) _sndWnd = snd;
            if (rcv <= 0) return;
            // 窗口通告以 16 位写入线上（WriteUInt16）：超过 65535 会被截断成任意值（含 0 → 对端停发并进入窗口探测）
            _rcvWnd = rcv > 65535 ? 65535 : rcv;

            // 窗口放大后，之前因窗口满而滞留在乱序缓冲里的段可以移入队列了
            MoveRcvBufToQueue();
        }

        /// <summary>
        /// 设置 MTU（决定分片大小 mss = mtu - 24）。移动弱网建议 470~512，避免 IP 层分片。
        /// <para>Set MTU (mss = mtu - 24). For mobile weak networks use 470~512 to avoid IP fragmentation.</para>
        /// </summary>
        /// <param name="mtu">MTU 字节数<para>MTU in bytes</para></param>
        public void SetMtu(int mtu)
        {
            if (mtu is < 50 or > 1500) throw new ArgumentOutOfRangeException(nameof(mtu));
            _mtu = mtu;
            _mss = _mtu - Overhead;

            // flushBuffer 在 Flush 中按首次的 _mtu 分配一次；这里改变 MTU 必须重建，否则：
            //   调大 MTU → 边界判断用新 _mtu、写入落在旧尺寸 buffer → BlockCopy 越界；
            //   调小 MTU → 队列里已有按旧 mss 分片的段，seg.Len 可能 > 新 mss → 同样越界。
            // 因此 buffer 尺寸取 max(新 MTU, 在途最大段长 + Overhead)，保证已入队段也能写出。
            int required = _mtu;
            for (var node = _sndQueue.First; node != null; node = node.Next)
                required = Math.Max(required, node.Value.Len + Overhead);
            for (var node = _sndBuf.First; node != null; node = node.Next)
                required = Math.Max(required, node.Value.Len + Overhead);
            _flushBuffer = new byte[required];
        }

        /// <summary>
        /// 设置判定链路死亡的重传次数上限
        /// <para>Set the xmit limit that marks the link as dead</para>
        /// </summary>
        /// <param name="deadLink">重传次数上限<para>Retransmit limit</para></param>
        public void SetDeadLink(int deadLink)
        {
            if (deadLink > 0) _deadLink = deadLink;
        }

        /// <summary>
        /// 发送一段用户数据（KCP 按 mss 自动分片，保证消息边界）。
        /// <para>Send one user message (KCP fragments by mss; message boundary preserved).</para>
        /// </summary>
        /// <param name="data">数据缓冲<para>Data buffer</para></param>
        /// <param name="offset">起始偏移<para>Start offset</para></param>
        /// <param name="count">发送字节数<para>Byte count to send</para></param>
        /// <returns>0 成功；负数为错误<para>0 on success; negative on error</para></returns>
        public int Send(byte[] data, int offset, int count)
        {
            if (data == null || offset < 0 || count < 0 || offset > data.Length || count > data.Length - offset) return -1;

            int fragmentCount = count <= _mss ? 1 : (int)(((long)count + _mss - 1) / _mss);
            if (fragmentCount > 255) return -2;

            // 发送分片上限应取发送窗口与对端窗口的较小值（对齐 kcp.c 的 min(snd_wnd, rmt_wnd)）。
            // 原实现误用本地接收窗口 _rcvWnd：调小 RcvWnd 而 SndWnd 保持较大时，大消息会被错误拒绝。
            // 未收到对端窗口通告前，_rmtWnd 仍是默认常量 32，不能据此拒绝首包——用 _sndWnd 兜底。
            int sendWindow = _rmtWndAdvertised ? Math.Min(_sndWnd, (int)_rmtWnd) : _sndWnd;
            if (fragmentCount > sendWindow) return -3;

            int remaining = count;
            int srcOffset = offset;
            for (int i = 0; i < fragmentCount; i++)
            {
                int size = remaining < _mss ? remaining : _mss;
                var seg = RentSegment();
                seg.Conv = _conv;
                seg.Cmd = KcpCmd.Push;

                // 最后一片为 0
                seg.Frg = fragmentCount - 1 - i;
                seg.Wnd = SegmentSpaceFree();
                seg.Ts = 0;
                seg.Sn = _sndNxt++;
                seg.Una = _sndUna;
                seg.Len = size;
                seg.ResendTs = 0;
                seg.Rto = 0;
                seg.FastAck = 0;
                seg.Xmit = 0;
                if (seg.Data == null || seg.Data.Length < size)
                    seg.Data = new byte[size];
                Buffer.BlockCopy(data, srcOffset, seg.Data, 0, size);

                _sndQueue.AddLast(seg);
                srcOffset += size;
                remaining -= size;
            }

            return 0;
        }

        /// <summary>
        /// 接收一段完整的用户数据（一条 Send 对应一次 Recv 的返回值）。
        /// <para>Receive one complete user message (one Send maps to one Recv result).</para>
        /// </summary>
        /// <param name="buffer">接收缓冲<para>Receive buffer</para></param>
        /// <param name="offset">写入起始偏移<para>Write start offset</para></param>
        /// <returns>数据长度；无数据返回 -1；分片未收齐返回 -2；缓冲容量不足返回 -3；0 表示收到一条零长度消息<para>Data size; -1 when nothing available; -2 when fragments are incomplete; -3 when the buffer is too small; 0 means a zero-length message was received</para></returns>
        public int Recv(byte[] buffer, int offset = 0)
        {
            if (buffer == null || offset < 0 || offset > buffer.Length) return -1;

            if (_rcvQueue.Count == 0) return -1;

            int peek = PeekSize();
            if (peek < 0) return -2;
            if (buffer.Length - offset < peek) return -3;

            int recovered = 0;
            while (_rcvQueue.Count > 0)
            {
                var seg = _rcvQueue.First.Value;
                _rcvQueue.RemoveFirst();
                Buffer.BlockCopy(seg.Data, 0, buffer, offset + recovered, seg.Len);
                recovered += seg.Len;
                ReturnSegment(seg);
                if (seg.Frg == 0) break;
            }

            MoveRcvBufToQueue();

            return recovered;
        }

        /// <summary>
        /// 丢弃接收队列中的下一条完整消息（含其所有分片），用于超长帧无法放入缓冲时解除队头阻塞。
        /// <para>Discard the next complete message (all fragments) from the receive queue.</para>
        /// </summary>
        /// <returns>丢弃的字节数；无完整消息返回 -1<para>Bytes discarded; -1 when no complete message</para></returns>
        public int DiscardNext()
        {
            if (_rcvQueue.Count == 0) return -1;
            if (PeekSize() < 0) return -1; // 分片未收齐，不能丢弃半条消息

            int discarded = 0;
            while (_rcvQueue.Count > 0)
            {
                var seg = _rcvQueue.First.Value;
                _rcvQueue.RemoveFirst();
                discarded += seg.Len;
                ReturnSegment(seg);
                if (seg.Frg == 0) break; // 与 Recv 一致：Frg==0 是末片
            }

            MoveRcvBufToQueue();

            return discarded;
        }

        /// <summary>
        /// 投喂下端收到的 UDP 数据（KCP 在此完成分片重排 / 确认处理）。
        /// <para>Feed raw UDP bytes in (KCP handles reordering and ack processing here).</para>
        /// </summary>
        /// <param name="data">数据缓冲<para>Data buffer</para></param>
        /// <param name="offset">起始偏移<para>Start offset</para></param>
        /// <param name="size">字节数<para>Byte count</para></param>
        /// <returns>0 成功；负数为协议错误<para>0 on success; negative on protocol error</para></returns>
        public int Input(byte[] data, int offset, int size)
        {
            if (data == null || offset < 0 || size < 0 || offset > data.Length || size > data.Length - offset) return -1;

            int pos = offset;
            int remaining = size;

            while (true)
            {
                if (remaining < Overhead) break;

                uint conv = ReadUInt32(data, pos);
                byte cmd = data[pos + 4];
                int frg = data[pos + 5];
                int wnd = ReadUInt16(data, pos + 6);
                uint ts = ReadUInt32(data, pos + 8);
                uint sn = ReadUInt32(data, pos + 12);
                uint una = ReadUInt32(data, pos + 16);
                int len = (int)ReadUInt32(data, pos + 20);

                if (conv != _conv) return -1;
                remaining -= Overhead;
                if (remaining < len || len < 0) return -2;
                if (cmd != KcpCmd.Push && cmd != KcpCmd.Ack && cmd != KcpCmd.Wask && cmd != KcpCmd.Wins)
                    return -3;

                _rmtWnd = (uint)wnd;
                _rmtWndAdvertised = true;
                ParseUna(una);

                switch (cmd)
                {
                    case KcpCmd.Ack:
                        ParseAck(sn, ts);
                        break;
                    case KcpCmd.Push:
                    {
                        // 窗口内的 PUSH 一律登记 ACK（重复段也 ACK，对端才能停止重传）
                        if (Itimediff(sn, _rcvNxt + (uint)_rcvWnd) < 0)
                        {
                            AckPush(sn, ts);
                            if (Itimediff(sn, _rcvNxt) >= 0)
                            {
                                var seg = RentSegment();
                                seg.Conv = conv;
                                seg.Cmd = cmd;
                                seg.Frg = frg;
                                seg.Wnd = wnd;
                                seg.Ts = ts;
                                seg.Sn = sn;
                                seg.Una = una;
                                seg.Len = len;
                                if (seg.Data == null || seg.Data.Length < len)
                                    seg.Data = new byte[len];
                                Buffer.BlockCopy(data, pos + Overhead, seg.Data, 0, len);

                                // 内部按 sn 去重
                                InsertRcvBuf(seg);
                            }
                        }

                        break;
                    }
                    case KcpCmd.Wask:
                        _probe |= AskTell;
                        break;
                }
                // Wins 只更新窗口（上面 _rmtWnd 已处理）

                pos += Overhead + len;
                remaining -= len;
            }

            return 0;
        }

        /// <summary>
        /// 推进 KCP：发送待发数据 / 处理重传 / 刷新 ACK / 窗口探测。由 NetworkManager 的 Update 统一驱动。
        /// <para>Advance KCP: flush pending sends, retransmissions, acks and window probes.
        /// Driven by NetworkManager's Update.</para>
        /// </summary>
        public void Update()
        {
            long current = Now();

            if (!_updated)
            {
                _updated = true;
                _tsFlushNext = current;
            }

            // 窗口探测：对端窗口为 0 时定期询问
            if (_rmtWnd == 0)
            {
                if (_probeWait == 0)
                {
                    _probeWait = ProbeInit;
                    _tsProbe = current + _probeWait;
                }
                else if (TimeReached(current, _tsProbe))
                {
                    _probeWait = Math.Min(_probeWait * 2, ProbeLimit);
                    _tsProbe = current + _probeWait;
                    _probe |= AskSend;
                }
            }
            else
            {
                _tsProbe = 0;
                _probeWait = 0;
            }

            if (!TimeReached(current, _tsFlushNext)) return;
            Flush(current);
        }

        /// <summary>
        /// 查询距离下一次需要 Update 的毫秒数。返回 &lt;= 0 表示应立即 Update。
        /// <para>Milliseconds until the next Update; &lt;= 0 means update immediately.</para>
        /// </summary>
        /// <returns>距下次 Update 的毫秒数<para>Milliseconds until the next Update</para></returns>
        public long Check()
        {
            if (!_updated) return 0;

            long current = Now();

            // 下次 flush 的剩余时间（回绕安全：差值取无符号后按有符号解读）
            long untilFlush = Itimediff((uint)_tsFlushNext, (uint)current);

            // 窗口探测时刻（无探测时为无限远）
            long untilProbe = _tsProbe == 0 ? long.MaxValue : Itimediff((uint)_tsProbe, (uint)current);

            long earliest = untilFlush < untilProbe ? untilFlush : untilProbe;
            return earliest < 0 ? 0 : earliest;
        }

        #endregion
    }
}
