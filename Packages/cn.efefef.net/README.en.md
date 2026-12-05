# EF.Net

Long-connection module: UDP + KCP client with session management, message dispatch, RPC, heartbeat and reconnect.

---

## Core Concepts

`NetworkManager` is the only public entry, `NetworkSession` is the handle for one connection, and `SessionId` is the credential for all later operations.

- **Session** `NetworkSession`: UDP + KCP link; the session object is rebuilt on reconnect, re-fetch it as needed.
- **Connection** `NetConnection`: carries the reconnect state machine, heartbeat and backoff; states are expressed by `NetConnectionState`.
- **Dispatcher** `MessageDispatcher`: handlers register by opcode, session+opcode, or typed `IMessageHandler`; session-level handlers take precedence over global ones.
- **Transport** `ISocket`: defaults to `UdpSocket`; platforms like WeChat inject their implementation via `socketFactory`.
- **Settings** `NetworkSettings`: KCP parameters, heartbeat, reconnect backoff and handshake strategy; a pure C# type.

> Diagnostics are published via `NetEvents` (`NetConnectedEvent` / `NetDisconnectedEvent` / `NetHandshakeEvent` / `NetReconnectingEvent` / `NetErrorEvent`, etc.); `OpenDebug` is a reserved switch with no log calls yet.

## Features

- **Connect and handshake**: three `Connect` overloads (no token / byte[] token / string token); an empty token skips handshake and goes straight to ready.
- **Send and receive**: `Send` is fire-and-forget, `Call<TResponse>` issues a timed RPC; timeout throws `TimeoutException`, session close throws `NetProtocolException`.
- **Heartbeat and reconnect**: `HeartbeatInterval = 5s` / `HeartbeatTimeout = 15s`, `AutoReconnect = true`, backoff 1s→30s with factor 2 and jitter 0.2.
- **Token refresh**: `SetToken` updates a short-lived token, effective on the next reconnect; `CloseSession` is terminal with no reconnect.
- **Built-in opcodes**: `NetOpcode` defines Ping / Pong / Disconnect / Handshake / HandshakeResult; business opcodes start at `BusinessBegin = 1000`.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core`):

```json
"cn.efefef.net": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.net"
```

The companion server lives in the separate repository `EFramework_Server`.

## Quick Start

```csharp
using EasyFramework.Systems.Net;

NetworkManager.Instance.RegisterHandler(1001, packet => { });
NetworkSession session = NetworkManager.Instance.Connect("127.0.0.1", 9000);
NetworkManager.Instance.Send(session.SessionId, 1001, payload);

Response res = await NetworkManager.Instance.Call<Response>(session.SessionId, 1002, payload);
NetworkManager.Instance.CloseSession(session.SessionId);
```

---

## API Reference

### Facade `NetworkManager`

```csharp
/// <summary>Whether to enable debug logs (reserved: network diagnostics currently use events, no log calls yet)</summary>
bool OpenDebug { get; set; }

/// <summary>Global dispatcher (register handlers / serializer here)</summary>
MessageDispatcher Dispatcher { get; }

/// <summary>Whether the driving is paused (no send/receive, no timeout check, no heartbeat)</summary>
bool IsPaused { get; }

/// <summary>Number of logical connections</summary>
int ConnectionCount { get; }

/// <summary>Logical connection list (read-only)</summary>
IReadOnlyList<NetConnection> Connections { get; }

/// <summary>Create and connect a session (UDP + KCP).</summary>
/// <param name="host">Server host</param>
/// <param name="port">Server port</param>
/// <param name="settings">Tuning parameters (null for defaults).</param>
/// <param name="socketFactory">Custom transport factory (null uses UdpSocket; inject the WX implementation here on WeChat).</param>
/// <returns>Connected session; null on failure</returns>
NetworkSession Connect(string host, int port, NetworkSettings settings = null, Func<ISocket> socketFactory = null);

/// <summary>Create and connect a session (UDP + KCP) with an optional handshake token.</summary>
/// <param name="host">Server host</param>
/// <param name="port">Server port</param>
/// <param name="settings">Tuning parameters (null for defaults).</param>
/// <param name="socketFactory">Custom transport factory (null uses UdpSocket).</param>
/// <param name="token">Handshake token (null/empty skips the handshake and goes straight to ready)</param>
/// <returns>Connected session; null on failure</returns>
NetworkSession Connect(string host, int port, NetworkSettings settings, Func<ISocket> socketFactory, byte[] token);

/// <summary>Create and connect a session with a string handshake token (UTF-8 encoded).</summary>
/// <param name="host">Server host</param>
/// <param name="port">Server port</param>
/// <param name="token">Handshake token (null/empty skips the handshake)</param>
/// <param name="settings">Tuning parameters (null for defaults).</param>
/// <param name="socketFactory">Custom transport factory (null uses UdpSocket).</param>
/// <returns>Connected session; null on failure</returns>
NetworkSession Connect(string host, int port, string token, NetworkSettings settings = null, Func<ISocket> socketFactory = null);

/// <summary>Get a session by id (the session object is rebuilt on reconnect; re-fetch as needed)</summary>
/// <param name="sessionId">Session id</param>
/// <returns>Session; null when absent</returns>
NetworkSession GetSession(int sessionId);

/// <summary>Get a connection by id</summary>
/// <param name="sessionId">Session id</param>
/// <returns>Connection; null when absent</returns>
NetConnection GetConnection(int sessionId);

/// <summary>Try to get a session by id</summary>
/// <param name="sessionId">Session id</param>
/// <param name="session">The session; null when absent</param>
/// <returns>Whether it exists</returns>
bool TryGetSession(int sessionId, out NetworkSession session);

/// <summary>Close a connection by id (terminal; no more reconnects)</summary>
/// <param name="sessionId">Session id</param>
/// <param name="reason">Reason</param>
void CloseSession(int sessionId, string reason = "Closed by user");

/// <summary>Close all connections</summary>
/// <param name="reason">Reason</param>
void CloseAll(string reason);

/// <summary>Update the handshake token (call when a short-lived token expires; applies to the next reconnect)</summary>
/// <param name="sessionId">Session id</param>
/// <param name="token">New token (null/empty makes the next reconnect skip the handshake)</param>
/// <returns>Whether the connection was found</returns>
bool SetToken(int sessionId, byte[] token);

/// <summary>Send a one-way message to a session (uses the current session; survives reconnects).</summary>
/// <param name="sessionId">Session id</param>
/// <param name="opcode">Message opcode</param>
/// <param name="payload">Payload bytes</param>
/// <returns>Whether it was sent</returns>
bool Send(int sessionId, int opcode, byte[] payload = null);

/// <summary>Send an RPC request and await the response (uses the current session).</summary>
/// <param name="sessionId">Session id</param>
/// <param name="opcode">Message opcode</param>
/// <param name="payload">Payload bytes</param>
/// <param name="timeoutSeconds">Timeout in seconds</param>
/// <returns>Response message</returns>
UniTask<TResponse> Call<TResponse>(int sessionId, int opcode, byte[] payload, float timeoutSeconds = 10f);

/// <summary>Register a raw handler (applies to all sessions).</summary>
/// <param name="opcode">Message opcode</param>
/// <param name="handler">Handle callback</param>
void RegisterHandler(int opcode, Action<NetPacket> handler);

/// <summary>Register a raw handler for one session only (takes precedence over the global one).</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="opcode">Message opcode</param>
/// <param name="handler">Handle callback</param>
void RegisterHandler(int sessionId, int opcode, Action<NetPacket> handler);

/// <summary>Register a raw handler object implementing IMessageHandler (applies to all sessions).</summary>
/// <param name="handler">Handler object</param>
void RegisterHandler(IMessageHandler handler);

/// <summary>Register a raw handler object implementing IMessageHandler for one session only.</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="handler">Handler object</param>
void RegisterHandler(int sessionId, IMessageHandler handler);

/// <summary>Register a typed handler (forwards to Dispatcher; applies to all sessions).</summary>
/// <param name="handler">Handler instance; created via parameterless ctor when null</param>
void RegisterHandler<TMessage, THandler>(THandler handler = null);

/// <summary>Register a typed handler for one session only.</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="handler">Handler instance; created via parameterless ctor when null</param>
void RegisterHandler<TMessage, THandler>(int sessionId, THandler handler = null);

/// <summary>Unregister a raw handler (all sessions).</summary>
/// <param name="opcode">Message opcode</param>
/// <returns>Whether unregistered</returns>
bool UnregisterHandler(int opcode);

/// <summary>Unregister a raw handler for one session.</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="opcode">Message opcode</param>
/// <returns>Whether unregistered</returns>
bool UnregisterHandler(int sessionId, int opcode);
```

### Session `NetworkSession`

```csharp
/// <summary>Session id (unique within the manager)</summary>
int SessionId { get; }

/// <summary>Transport instance</summary>
ISocket Socket { get; }

/// <summary>Message dispatcher</summary>
MessageDispatcher Dispatcher { get; }

/// <summary>KCP instance</summary>
Kcp Kcp { get; }

/// <summary>Whether connected</summary>
bool IsConnected { get; }

/// <summary>Remote endpoint (ip:port)</summary>
string RemoteEndPoint { get; }

/// <summary>Whether the link is dead (xmit exceeded; rebuild the session)</summary>
bool IsDead { get; }

/// <summary>Timestamp of the last received message (seconds, monotonic)</summary>
double LastReceiveTime { get; }

/// <summary>Latest Pong round-trip latency in ms (-1 when no Pong received yet)</summary>
int LastRttMs { get; }

/// <summary>Connect to the remote asynchronously (handshake extension point)</summary>
/// <param name="host">Remote host</param>
/// <param name="port">Remote port</param>
/// <returns>Whether connected</returns>
UniTask<bool> ConnectAsync(string host, int port);

/// <summary>Send a one-way message (rpcId = 0).</summary>
/// <param name="opcode">Message opcode</param>
/// <param name="payload">Payload bytes</param>
bool Send(int opcode, byte[] payload = null);

/// <summary>Send an RPC request (rpcId auto-allocated; the response completes Call).</summary>
/// <param name="opcode">Message opcode</param>
/// <param name="rpcId">Request pairing id</param>
/// <param name="payload">Payload bytes</param>
bool Send(int opcode, int rpcId, byte[] payload);

/// <summary>Send an RPC request and await the response (throws TimeoutException on timeout; NetProtocolException when the session closes).</summary>
/// <param name="opcode">Message opcode</param>
/// <param name="payload">Payload bytes</param>
/// <param name="timeoutSeconds">Timeout in seconds</param>
/// <returns>Response message</returns>
UniTask<TResponse> Call<TResponse>(int opcode, byte[] payload, float timeoutSeconds = 10f);

/// <summary>Drive the session: socket → KCP → frame parse → dispatch. Called by NetworkManager each frame.</summary>
void Update();

/// <summary>Close the session (and cancel its pending RPCs so waiters fail immediately).</summary>
void Close();
```

### Dispatcher `MessageDispatcher`

```csharp
/// <summary>Serializer for typed handlers and RPC responses; may be null when unused.</summary>
IMessageSerializer Serializer { get; set; }

/// <summary>Register a handler (applies to any session).</summary>
/// <param name="opcode">Message opcode</param>
/// <param name="handler">Handle callback</param>
void RegisterHandler(int opcode, Action<NetPacket> handler);

/// <summary>Register a handler for one session only (takes precedence over the any-session handler).</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="opcode">Message opcode</param>
/// <param name="handler">Handle callback</param>
void RegisterHandler(int sessionId, int opcode, Action<NetPacket> handler);

/// <summary>Register a typed handler: opcode from IMessageHandler.Opcode; payload deserialized via Serializer.</summary>
/// <param name="handler">Handler instance; created via parameterless ctor when null</param>
void RegisterHandler<TMessage, THandler>(THandler handler = null);

/// <summary>Register a typed handler for one session only.</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="handler">Handler instance; created via parameterless ctor when null</param>
void RegisterHandler<TMessage, THandler>(int sessionId, THandler handler = null);

/// <summary>Unregister a handler (any session).</summary>
/// <param name="opcode">Message opcode</param>
/// <returns>Whether unregistered</returns>
bool UnregisterHandler(int opcode);

/// <summary>Unregister a handler for one session.</summary>
/// <param name="sessionId">Target session id</param>
/// <param name="opcode">Message opcode</param>
/// <returns>Whether unregistered</returns>
bool UnregisterHandler(int sessionId, int opcode);

/// <summary>Unregister all handlers of a session (called when the session closes).</summary>
/// <param name="sessionId">Session id</param>
/// <returns>Number of unregistered handlers</returns>
int UnregisterSessionHandlers(int sessionId);

/// <summary>Allocate a new rpcId (monotonic, globally unique).</summary>
/// <returns>New rpcId</returns>
int NextRpcId();

/// <summary>Register a pending response to be paired.</summary>
/// <param name="rpcId">RpcId allocated for the request</param>
/// <param name="onResponse">Callback when the response arrives</param>
/// <param name="onFailure">Failure callback (timeout / session closed)</param>
/// <param name="timeoutMilliseconds">Timeout in ms (&lt;=0 means never)</param>
/// <param name="sessionId">Source session id (0 means unrestricted)</param>
void AddPendingCall(int rpcId, Action<NetPacket> onResponse, Action<NetRpcFailure> onFailure = null, long timeoutMilliseconds = 0, int sessionId = 0);

/// <summary>Cancel a pending response.</summary>
/// <param name="rpcId">RpcId allocated for the request</param>
/// <returns>Whether cancelled</returns>
bool RemovePendingCall(int rpcId);

/// <summary>Cancel all pending calls of a session (called when the session closes).</summary>
/// <param name="sessionId">Session id</param>
/// <returns>Number of cancelled calls</returns>
int CancelPendingCalls(int sessionId);

/// <summary>Dispatch a decoded packet: non-zero rpcId completes a pending RPC first, else routes to handlers.</summary>
/// <param name="packet">Decoded packet</param>
void Dispatch(NetPacket packet);

/// <summary>Check RPC timeouts (driven by NetworkManager each frame).</summary>
/// <param name="currentTick">Current tick (Environment.TickCount)</param>
void CheckTimeouts(int currentTick);

/// <summary>Clear all handlers and pending calls</summary>
void Clear();
```

### Settings `NetworkSettings`

```csharp
/// <summary>Enable nodelay (1 = on), default true</summary>
bool NoDelay;

/// <summary>Internal interval in ms; 10 for battle sync, default 10</summary>
int Interval;

/// <summary>Duplicate acks to trigger fast retransmit (0 = off), default 2</summary>
int FastResend;

/// <summary>Disable congestion control (1 = off, chase lowest latency), default true</summary>
bool NoCwnd;

/// <summary>Send window in segments, default 256</summary>
int SndWnd;

/// <summary>Receive window in segments, default 256</summary>
int RcvWnd;

/// <summary>MTU (470~512 on mobile weak networks to avoid IP fragmentation), default 512</summary>
int Mtu;

/// <summary>Link considered dead after this many retransmits, default 20</summary>
int DeadLink;

/// <summary>Heartbeat interval in seconds (&lt;=0 disables the heartbeat), default 5</summary>
float HeartbeatInterval;

/// <summary>Heartbeat timeout in seconds (no response within it means the link is dead), default 15</summary>
float HeartbeatTimeout;

/// <summary>Whether to reconnect automatically after a drop, default true</summary>
bool AutoReconnect;

/// <summary>Initial reconnect backoff in seconds, default 1</summary>
float ReconnectInitialDelay;

/// <summary>Maximum reconnect backoff in seconds, default 30</summary>
float ReconnectMaxDelay;

/// <summary>Backoff multiplier (delay *= this after each failure), default 2</summary>
float ReconnectBackoffFactor;

/// <summary>Reconnect backoff jitter (0~1; avoids a thundering herd of reconnects), default 0.2</summary>
float ReconnectJitter;

/// <summary>Handshake timeout in seconds (failure when exceeded), default 10</summary>
float HandshakeTimeout;
```

---

## Session and Message Semantics

- `NetOpcode` constants: `Ping = 1` / `Pong = 2` / `Disconnect = 3` / `Handshake = 4` / `HandshakeResult = 5`; business opcodes start at `BusinessBegin = 1000`.
- `MessageDispatcher` routes by opcode: non-zero `rpcId` completes a pending RPC first, otherwise routes to handlers; session-level handlers beat global ones.
- `Call<TResponse>` throws `TimeoutException` on timeout and `NetProtocolException` when the session closes; closing a session cancels all its pending RPCs.
- `NetConnectionState` expresses the connection state machine, changes published via `NetStateChangedEvent`; reconnect attempts via `NetReconnectingEvent`.

## Boundaries and Notes

> `NetworkSettings` is a pure C# type; do not introduce UnityEngine types when adding fields.

- The `Send` payload protocol is agreed between business code and the server; `Call<TResponse>` fails on timeout or connection close.
- The `NetworkSession` object is rebuilt on reconnect, re-fetch via `GetSession`; `CloseSession` is terminal with no reconnect.
- `NetworkManager` drives `Update()` and timeout checks each frame; while `IsPaused`, no send/receive, timeout check or heartbeat occurs.
