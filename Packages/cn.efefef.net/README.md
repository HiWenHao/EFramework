# EF.Net

长连接模块：UDP + KCP 客户端，含会话管理、消息分发、RPC、心跳与断线重连。

---

## 核心概念

`NetworkManager` 是唯一对外入口，`NetworkSession` 是一次连接的句柄，`SessionId` 是后续所有操作的凭据。

- **会话** `NetworkSession`：UDP + KCP 链路，重连后会话对象会重建，需重新获取。
- **连接** `NetConnection`：承载重连状态机、心跳与退避；状态经 `NetConnectionState` 表达。
- **分发** `MessageDispatcher`：Handler 可按 opcode、session+opcode 或类型化 `IMessageHandler` 注册；session 级处理器优先于全局。
- **传输** `ISocket`：默认 `UdpSocket`；微信等平台通过 `socketFactory` 注入实现。
- **设置** `NetworkSettings`：集中 KCP 参数、心跳、重连退避与握手策略，纯 C# 类型。

> 诊断经 `NetEvents`（`NetConnectedEvent` / `NetDisconnectedEvent` / `NetHandshakeEvent` / `NetReconnectingEvent` / `NetErrorEvent` 等）发布；`OpenDebug` 为预留开关，当前无日志调用。

## 特性

- **连接与握手**：`Connect` 三种重载（无 Token / byte[] Token / 字符串 Token），Token 为空跳过握手直接就绪。
- **收发**：`Send` 无等待发送，`Call<TResponse>` 发起带超时 RPC；超时抛 `TimeoutException`，会话关闭抛 `NetProtocolException`。
- **心跳与重连**：`HeartbeatInterval = 5s` / `HeartbeatTimeout = 15s`，`AutoReconnect = true`，退避 1s→30s 倍率 2 + 抖动 0.2。
- **握手后续更新**：`SetToken` 更新短时效 Token，下一次重连生效；`CloseSession` 是终态不再重连。
- **内置 Opcode**：`NetOpcode` 定义 Ping / Pong / Disconnect / Handshake / HandshakeResult，业务 opcode 从 `BusinessBegin = 1000` 起。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core`）：

```json
"cn.efefef.net": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.net"
```

配套服务端在独立仓库 `EFramework_Server`。

## 快速开始

```csharp
using EasyFramework.Systems.Net;

NetworkManager.Instance.RegisterHandler(1001, packet => { });
NetworkSession session = NetworkManager.Instance.Connect("127.0.0.1", 9000);
NetworkManager.Instance.Send(session.SessionId, 1001, payload);

Response res = await NetworkManager.Instance.Call<Response>(session.SessionId, 1002, payload);
NetworkManager.Instance.CloseSession(session.SessionId);
```

---

## API 参考

### 门面 `NetworkManager`

```csharp
/// <summary>是否开启调试日志（预留开关；当前诊断走事件发布）</summary>
bool OpenDebug { get; set; }

/// <summary>全局消息分发器（业务在此注册 Handler / 设置序列化器）</summary>
MessageDispatcher Dispatcher { get; }

/// <summary>是否暂停驱动（暂停期间不收发、不检查超时、不心跳）</summary>
bool IsPaused { get; }

/// <summary>逻辑连接数量</summary>
int ConnectionCount { get; }

/// <summary>逻辑连接列表（只读）</summary>
IReadOnlyList<NetConnection> Connections { get; }

/// <summary>创建并连接一个会话（UDP + KCP）</summary>
/// <param name="host">服务端地址</param>
/// <param name="port">服务端端口</param>
/// <param name="settings">调参数（null 用默认）</param>
/// <param name="socketFactory">自定义传输层工厂（null 用 UdpSocket；微信平台在此注入 WX 实现）</param>
/// <returns>已连接的会话；失败返回 null</returns>
NetworkSession Connect(string host, int port, NetworkSettings settings = null, Func<ISocket> socketFactory = null);

/// <summary>创建并连接一个会话，可带握手 Token</summary>
/// <param name="host">服务端地址</param>
/// <param name="port">服务端端口</param>
/// <param name="settings">调参数（null 用默认）</param>
/// <param name="socketFactory">自定义传输层工厂（null 用 UdpSocket）</param>
/// <param name="token">握手 Token（null/空 = 跳过握手，直接就绪）</param>
/// <returns>已连接的会话；失败返回 null</returns>
NetworkSession Connect(string host, int port, NetworkSettings settings, Func<ISocket> socketFactory, byte[] token);

/// <summary>创建并连接一个会话（带字符串 Token 握手，UTF-8 编码）</summary>
/// <param name="host">服务端地址</param>
/// <param name="port">服务端端口</param>
/// <param name="token">握手 Token（null/空 = 跳过握手）</param>
/// <param name="settings">调参数（null 用默认）</param>
/// <param name="socketFactory">自定义传输层工厂（null 用 UdpSocket）</param>
/// <returns>已连接的会话；失败返回 null</returns>
NetworkSession Connect(string host, int port, string token, NetworkSettings settings = null, Func<ISocket> socketFactory = null);

/// <summary>按 ID 获取会话（重连后会话对象会重建，请按需重新获取）</summary>
/// <param name="sessionId">会话 Id</param>
/// <returns>会话；不存在返回 null</returns>
NetworkSession GetSession(int sessionId);

/// <summary>按 ID 获取连接</summary>
/// <param name="sessionId">会话 Id</param>
/// <returns>连接；不存在返回 null</returns>
NetConnection GetConnection(int sessionId);

/// <summary>尝试按 ID 获取会话</summary>
/// <param name="sessionId">会话 Id</param>
/// <param name="session">取到的会话；不存在为 null</param>
/// <returns>是否存在</returns>
bool TryGetSession(int sessionId, out NetworkSession session);

/// <summary>关闭指定连接（终态，不再重连）</summary>
/// <param name="sessionId">会话ID</param>
/// <param name="reason">原因简述</param>
void CloseSession(int sessionId, string reason = "Closed by user");

/// <summary>关闭所有连接</summary>
/// <param name="reason">原因简述</param>
void CloseAll(string reason);

/// <summary>更新握手 Token（短时效 Token 过期时调用，下次重连生效）</summary>
/// <param name="sessionId">会话 Id</param>
/// <param name="token">新 Token（null/空 = 之后重连将跳过握手）</param>
/// <returns>是否找到对应连接</returns>
bool SetToken(int sessionId, byte[] token);

/// <summary>发送单向消息到指定会话（自动走当前会话，重连后无需重新获取引用）</summary>
/// <param name="sessionId">会话 Id</param>
/// <param name="opcode">消息操作码</param>
/// <param name="payload">载荷字节</param>
/// <returns>是否发送成功</returns>
bool Send(int sessionId, int opcode, byte[] payload = null);

/// <summary>发起 RPC 请求并等待响应（自动走当前会话）</summary>
/// <param name="sessionId">会话 Id</param>
/// <param name="opcode">消息操作码</param>
/// <param name="payload">载荷字节</param>
/// <param name="timeoutSeconds">超时秒数</param>
/// <returns>响应消息</returns>
UniTask<TResponse> Call<TResponse>(int sessionId, int opcode, byte[] payload, float timeoutSeconds = 10f);

/// <summary>注册原始消息处理器（对所有会话生效）</summary>
/// <param name="opcode">消息操作码</param>
/// <param name="handler">处理回调</param>
void RegisterHandler(int opcode, Action<NetPacket> handler);

/// <summary>注册原始消息处理器（仅指定会话生效，优先于同 opcode 的全局处理器）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="opcode">消息操作码</param>
/// <param name="handler">处理回调</param>
void RegisterHandler(int sessionId, int opcode, Action<NetPacket> handler);

/// <summary>注册实现 IMessageHandler 的原始处理器（对所有会话生效）</summary>
/// <param name="handler">处理器对象</param>
void RegisterHandler(IMessageHandler handler);

/// <summary>注册实现 IMessageHandler 的原始处理器（仅指定会话生效）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="handler">处理器对象</param>
void RegisterHandler(int sessionId, IMessageHandler handler);

/// <summary>注册类型化消息处理器（便捷转发到 Dispatcher；对所有会话生效）</summary>
/// <param name="handler">处理器实例；传 null 时按无参构造创建</param>
void RegisterHandler<TMessage, THandler>(THandler handler = null);

/// <summary>注册类型化消息处理器（仅指定会话生效）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="handler">处理器实例；传 null 时按无参构造创建</param>
void RegisterHandler<TMessage, THandler>(int sessionId, THandler handler = null);

/// <summary>注销原始消息处理器（所有会话）</summary>
/// <param name="opcode">消息操作码</param>
/// <returns>是否注销成功</returns>
bool UnregisterHandler(int opcode);

/// <summary>注销原始消息处理器（指定会话）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="opcode">消息操作码</param>
/// <returns>是否注销成功</returns>
bool UnregisterHandler(int sessionId, int opcode);
```

### 会话 `NetworkSession`

```csharp
/// <summary>会话 Id（管理器内唯一）</summary>
int SessionId { get; }

/// <summary>传输层实例</summary>
ISocket Socket { get; }

/// <summary>消息分发器</summary>
MessageDispatcher Dispatcher { get; }

/// <summary>KCP 实例</summary>
Kcp Kcp { get; }

/// <summary>是否已连接</summary>
bool IsConnected { get; }

/// <summary>远端地址（ip:port）</summary>
string RemoteEndPoint { get; }

/// <summary>链路是否已死亡（重传超限，需重建会话）</summary>
bool IsDead { get; }

/// <summary>最近一次收到任意消息的时刻（秒，单调时钟）</summary>
double LastReceiveTime { get; }

/// <summary>最近一次 Pong 的往返延迟（毫秒，-1 表示尚未收到过 Pong）</summary>
int LastRttMs { get; }

/// <summary>异步连接远端（预留握手扩展点）</summary>
/// <param name="host">远端地址</param>
/// <param name="port">远端端口</param>
/// <returns>是否连接成功</returns>
UniTask<bool> ConnectAsync(string host, int port);

/// <summary>发送单向消息（rpcId = 0）</summary>
/// <param name="opcode">消息操作码</param>
/// <param name="payload">载荷字节</param>
bool Send(int opcode, byte[] payload = null);

/// <summary>发送 RPC 请求（自动分配 rpcId，等待响应由 Call 完成）</summary>
/// <param name="opcode">消息操作码</param>
/// <param name="rpcId">请求配对号</param>
/// <param name="payload">载荷字节</param>
bool Send(int opcode, int rpcId, byte[] payload);

/// <summary>发起 RPC 请求并等待响应；超时抛 TimeoutException，会话关闭抛 NetProtocolException</summary>
/// <param name="opcode">消息操作码</param>
/// <param name="payload">载荷字节</param>
/// <param name="timeoutSeconds">超时秒数</param>
/// <returns>响应消息</returns>
UniTask<TResponse> Call<TResponse>(int opcode, byte[] payload, float timeoutSeconds = 10f);

/// <summary>驱动会话：socket → KCP → 帧解析 → 分发，由 NetworkManager 每帧调用</summary>
void Update();

/// <summary>关闭会话（并取消本会话挂起的 RPC，等待方立即收到失败通知）</summary>
void Close();
```

### 分发器 `MessageDispatcher`

```csharp
/// <summary>序列化器（类型化 Handler 与 RPC 响应需要；不使用类型化功能时可为 null）</summary>
IMessageSerializer Serializer { get; set; }

/// <summary>注册处理器（对任意会话生效）</summary>
/// <param name="opcode">消息操作码</param>
/// <param name="handler">处理回调</param>
void RegisterHandler(int opcode, Action<NetPacket> handler);

/// <summary>注册处理器（仅对指定会话生效，优先于同 opcode 的任意会话处理器）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="opcode">消息操作码</param>
/// <param name="handler">处理回调</param>
void RegisterHandler(int sessionId, int opcode, Action<NetPacket> handler);

/// <summary>注册类型化处理器：Opcode 取自 IMessageHandler.Opcode，载荷经 Serializer 反序列化</summary>
/// <param name="handler">处理器实例；传 null 时按无参构造创建</param>
void RegisterHandler<TMessage, THandler>(THandler handler = null);

/// <summary>注册类型化处理器（仅对指定会话生效）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="handler">处理器实例；传 null 时按无参构造创建</param>
void RegisterHandler<TMessage, THandler>(int sessionId, THandler handler = null);

/// <summary>注销处理器（任意会话）</summary>
/// <param name="opcode">消息操作码</param>
/// <returns>是否注销成功</returns>
bool UnregisterHandler(int opcode);

/// <summary>注销处理器（指定会话）</summary>
/// <param name="sessionId">目标会话 Id</param>
/// <param name="opcode">消息操作码</param>
/// <returns>是否注销成功</returns>
bool UnregisterHandler(int sessionId, int opcode);

/// <summary>注销指定会话的全部处理器（会话关闭时调用，避免字典随会话数无限增长）</summary>
/// <param name="sessionId">会话 Id</param>
/// <returns>被注销的处理器数</returns>
int UnregisterSessionHandlers(int sessionId);

/// <summary>分配一个新的 RpcId（单调递增，全局唯一）</summary>
/// <returns>新的 RpcId</returns>
int NextRpcId();

/// <summary>登记一个待配对响应</summary>
/// <param name="rpcId">请求分配的 RpcId</param>
/// <param name="onResponse">响应到达时的回调</param>
/// <param name="onFailure">失败回调（超时 / 会话关闭）</param>
/// <param name="timeoutMilliseconds">超时毫秒数（&lt;=0 表示不超时）</param>
/// <param name="sessionId">发起方会话 Id（0 = 不限定来源会话）</param>
void AddPendingCall(int rpcId, Action<NetPacket> onResponse, Action<NetRpcFailure> onFailure = null, long timeoutMilliseconds = 0, int sessionId = 0);

/// <summary>取消待配对响应</summary>
/// <param name="rpcId">请求分配的 RpcId</param>
/// <returns>是否取消成功</returns>
bool RemovePendingCall(int rpcId);

/// <summary>取消指定会话的全部挂起调用（会话关闭时调用）</summary>
/// <param name="sessionId">会话 Id</param>
/// <returns>被取消的调用数</returns>
int CancelPendingCalls(int sessionId);

/// <summary>派发一个已解码的消息包：rpcId 非 0 时优先配对挂起的 RPC，否则路由到处理器</summary>
/// <param name="packet">已解码的消息包</param>
void Dispatch(NetPacket packet);

/// <summary>检查 RPC 超时（由 NetworkManager 每帧驱动）</summary>
/// <param name="currentTick">当前时间戳（Environment.TickCount）</param>
void CheckTimeouts(int currentTick);

/// <summary>清空所有处理器与挂起调用</summary>
void Clear();
```

### 配置 `NetworkSettings`

```csharp
/// <summary>启用 nodelay（1=启用），默认 true</summary>
bool NoDelay;

/// <summary>内部更新间隔(ms)，战斗同步建议 10，默认 10</summary>
int Interval;

/// <summary>触发快速重传的冗余 ACK 次数（0=关闭快重传），默认 2</summary>
int FastResend;

/// <summary>关闭拥塞控制（1=关闭，追最低延迟），默认 true</summary>
bool NoCwnd;

/// <summary>发送窗口(段数)，默认 256</summary>
int SndWnd;

/// <summary>接收窗口(段数)，默认 256</summary>
int RcvWnd;

/// <summary>MTU（移动弱网 470~512，避免 IP 分片），默认 512</summary>
int Mtu;

/// <summary>重传次数超过该值判定链路死亡，默认 20</summary>
int DeadLink;

/// <summary>心跳间隔（秒，&lt;=0 关闭心跳），默认 5</summary>
float HeartbeatInterval;

/// <summary>心跳超时（秒，超过此时长未收到任何响应即判定链路死亡），默认 15</summary>
float HeartbeatTimeout;

/// <summary>断线后是否自动重连，默认 true</summary>
bool AutoReconnect;

/// <summary>重连初始退避（秒），默认 1</summary>
float ReconnectInitialDelay;

/// <summary>重连最大退避（秒），默认 30</summary>
float ReconnectMaxDelay;

/// <summary>重连退避倍率（每次失败后 delay *= 该值），默认 2</summary>
float ReconnectBackoffFactor;

/// <summary>重连退避随机抖动（0~1，避免大量客户端同时重连造成惊群），默认 0.2</summary>
float ReconnectJitter;

/// <summary>握手超时（秒，超时判定握手失败），默认 10</summary>
float HandshakeTimeout;
```

---

## 会话与消息语义

- `NetOpcode` 常量：`Ping = 1` / `Pong = 2` / `Disconnect = 3` / `Handshake = 4` / `HandshakeResult = 5`，业务 opcode 从 `BusinessBegin = 1000` 起。
- `MessageDispatcher` 按 opcode 分发：`rpcId` 非 0 时优先配对挂起 RPC，否则路由到 handler；session 级处理器优先于全局。
- `Call<TResponse>` 超时抛 `TimeoutException`，会话关闭抛 `NetProtocolException`；关闭会话会取消其全部挂起 RPC。
- `NetConnectionState` 表达连接状态机，变更经 `NetStateChangedEvent` 发布；重连尝试经 `NetReconnectingEvent` 发布。

## 边界与注意

> `NetworkSettings` 是纯 C# 类型，新增字段不要引入 UnityEngine 类型。

- `Send` 的 payload 协议由业务与服务端共同约定；`Call<TResponse>` 超时或连接关闭会失败。
- 重连后 `NetworkSession` 对象会重建，请通过 `GetSession` 重新获取；`CloseSession` 是终态不再重连。
- `NetworkManager` 每帧驱动 `Update()` 与超时检查；`IsPaused` 期间不收发、不检查超时、不心跳。
