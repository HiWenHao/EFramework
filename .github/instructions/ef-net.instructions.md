---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.Net 长连接时使用，覆盖 NetworkManager 门面、NetworkSession/NetConnection 分工、握手与心跳、重连退避、RPC 与消息分发、ISocket 注入。输入是 Packages/cn.efefef.net 下的 C# 代码或网络需求，输出符合会话与消息语义的代码与修复方案。不用于非 EF 的 KCP 直连或第三方网络库任务。"
applyTo: "Packages/cn.efefef.net/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-net/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.Net 使用技能

面向任何 AI 编码工具的可执行指南。目标：正确连接、发消息、处理 RPC 与重连，不踩会话/连接计数差异与线程安全边界。

权威文档：`Packages/cn.efefef.net/README.md`。纯 Runtime（Editor 目录只有 asmdef、无代码）。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.net`，Runtime（13 cs）+ 空 Editor（仅 asmdef）
- 程序集 `EF.Net`（`Runtime/EF.Net.asmdef`）、`EF.Net.Editor`（Editor，仅 asmdef）
- 命名空间 `EasyFramework.Systems.Net`（所有 Runtime 文件）
- 依赖 `cn.efefef.core: 1.0.0`
- 入口：`NetworkManager.Instance`（`[Manager(Order = 88000)]`、`[Dependency(typeof(EventManager))]`、`MonoSingleton`、`ISingleton` + `IUpdate`）（`NetworkManager.cs`）

## 2. 心智模型

1. `NetworkManager` 是门面：Register/Unregister 全部转发 `Dispatcher`，`Send`/`Call` 转发当前 `session`，`Connect` 创建 `NetConnection` 并 `Start`。
2. 三层对象：`NetConnection`（连接状态机 + 握手 + 重连）→ `NetworkSession`（会话 + KCP + 收发）→ `MessageDispatcher`（消息分发 + RPC pending）。
3. `SessionCount` / `Sessions` 只含 **Connected**；`ConnectionCount` / `Connections` 含**全部**——不要混用。
4. `NetworkSettings` 全是可写 public 字段且**必须保持纯 C#**，`Default` 提供默认值，`ApplyTo(Kcp)` 下发参数。
5. `NetworkSession` 与 `MessageDispatcher` **非线程安全、仅主线程**（`NetworkSession.cs`、`MessageDispatcher.cs`）。

## 3. 硬性规则（不可违反）

- **core `EventManager` 的事件类型必须是 struct**（`Publish<T> where T:struct`，`EventManager.cs`）；**本包类型化消息 `TMessage : class`**（`NetworkManager.cs`）——两者不要混淆。分发器隔离单个 handler 异常（`MessageDispatcher.cs`），连接事件逐订阅者隔离在 `NetConnection.cs`。
- `Connect` 仅当 `State == Closed` 才移除并返回 null；有 Token 时进入 `Handshaking` 并发 `NetOpcode.Handshake`。
- 握手：载荷 1 字节结果码 + UTF-8 原因；空载荷 → `OnHandshakeResult(-1, "Empty handshake result payload.")`；码 0 成功、非 0 按 `HandshakeFailureRetries` 决定重连或终态；超时 `HandshakeTimeout=10` → `HandleLinkLost("Handshake timeout")`。
- 心跳仅 `State == Connected && HeartbeatEnabled` 生效，依据 `_session.LastReceiveTime`；超 `HeartbeatTimeout=15` → `HandleLinkLost("Heartbeat timeout")`；Ping 8 字节小端 Unix ms，服务端原样回显，Pong ≥8 字节算 RTT；`LastRttMs` 初始 -1。
- 重连退避：`1→30s`、倍率 2、抖动 ±0.2、下限 0.1s；`_reconnectAttempt` 成功后归零但 `TotalReconnectCount` **不清零**；重连重建 `NetworkSession` 与新 conv，**`SessionId` 不变**。
- `Send` 三处 false：未连接、编码失败、`Kcp.Send < 0`。
- `Call<TResponse>` 失败通常抛 `NetProtocolException` / `TimeoutException`，但**反序列化异常经 `TrySetException(e)` 原样透传**（`NetworkSession.cs`）：未连接 `"Session is not connected."`、Serializer 为 null `"Serializer is not set; cannot decode RPC response."`、空响应 `"Empty RPC response payload (opcode=..., rpcId=...)."`、超时 `"RPC timeout (...)"`、会话关闭 `"Session closed before RPC response (...)"`、发送失败 `"RPC send failed (...); the request was never queued."`
- `timeoutSeconds <= 0` → `DeadlineTick = 0` **永不超时**（`MessageDispatcher.cs`）。
- `NetworkManager.Call` 会话不存在 → 抛 `NetProtocolException("Session {sessionId} does not exist.")`；`Send` → 返回 false。
- `Dispatch` 优先 `rpcId != 0` 配对 pending（校验 `pending.SessionId == 0 || == packet.SessionId`），否则 session 级 handler 优先于全局（sessionId=0）。
- `NetConnection.Close(reason)` **忽略 reason、不广播 NetDisconnected**——由 `NetworkManager.CloseSession` / `CloseAll` 发布。
- `UnregisterSessionHandlers(0)` 返回 0；类型化注册 opcode ≤ 0 抛 `ArgumentException`；Serializer 为 null 时静默跳过。
- `IsPaused` 期间不收发、不检查超时、不心跳（`README.md`）。
- 微信小游戏禁 `System.Net.Sockets`，需注入 `ISocket` 实现（`ISocket.cs`、`UdpSocket.cs`）。
- `NetworkManager.OpenDebug` **无读取点**，诊断直走 `D.Error`——不要指望它静默日志。

## 4. 标准流程

```csharp
using EasyFramework.Systems.Net;
using Cysharp.Threading.Tasks;

var net = NetworkManager.Instance;

// 类型化消息处理器：TMessage 必须是 class（不是 struct！）
// net.RegisterHandler<MyMsg, MyHandler>();  // MyHandler : IMessageHandler<MyMsg>
// opcode 由 [NetOpcode] / IMessageHandler.Opcode 提供
net.RegisterHandler(1001, packet => { /* 处理原始包 */ });

// 连接（有 token 时走握手）
NetworkSession session = net.Connect("127.0.0.1", 9000, NetworkSettings.Default);
// token 重载：net.Connect(host, port, tokenString, ...) 或 net.Connect(host, port, settings, socketFactory, tokenBytes)
// —— 没有 byte[] 第三参重载

// 发送 / RPC
bool sent = net.Send(session.SessionId, 1001, payload);
MyResp resp = await net.Call<MyResp>(session.SessionId, 1002, payload, timeoutSeconds: 5f);

// 关闭
net.CloseSession(session.SessionId, "bye");
net.CloseAll("shutdown");
```

## 5. 配置默认值（`NetworkSettings` 全字段）

`NoDelay=true`、`Interval=10`、`FastResend=2`、`NoCwnd=true`、`SndWnd=RcvWnd=256`、`Mtu=512`、`DeadLink=20`、`HeartbeatInterval=5`、`HeartbeatTimeout=15`、`AutoReconnect=true`、`ReconnectInitialDelay=1`、`ReconnectMaxDelay=30`、`ReconnectBackoffFactor=2`、`ReconnectJitter=0.2`、`HandshakeTimeout=10`、`HandshakeFailureRetries=true`（`NetworkSettings.cs`）。

`NetOpcode` 常量：`Ping=1`、`Pong=2`、`Disconnect=3`、`Handshake=4`、`HandshakeResult=5`、`BusinessBegin=1000`（`NetOpcode.cs`）。`MessagePipe.HeaderSize=12`（`MessagePipe.cs`）。

## 6. 易错细节（命名与作用域）

- `ReconnectAttempt` vs `TotalReconnectCount`（`NetConnection.cs`）。
- `SessionCount` / `Sessions`（仅 Connected）vs `ConnectionCount` / `Connections`（全部）。
- `NetOpcode` 是静态类（`NetOpcode.cs`）vs `NetOpcodeAttribute`（`MessageHandler.cs`）。
- README 写 `NetHandshakeEvent`，源码是 **`NetHandshakeResultEvent`**（`NetEvents.cs`）。
- `NetworkSettings.HandshakeFailureRetries`README 未列。
- `NetworkManager.Serializer` 是 `Dispatcher.Serializer` 的透传。
- `UdpSocket.IsConnected` 仅 `_client != null`，**不代表握手完成**；`TryReceive` 无数据返回 0、超容量截断返回 -1，每包 2 次 GC 分配。
- `NetErrorEvent` 仅 RPC 超时发布，编解码失败不发布（`NetEvents.cs`、`NetworkManager.cs`）。

## 7. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 用非 struct 事件类型 | 事件必须是 struct |
| 混用 SessionCount 与 ConnectionCount | 前者仅 Connected，后者含全部 |
| 以为 NetConnection.Close(reason) 会广播断开 | reason 被忽略，广播由 Manager 做 |
| 以为 OpenDebug=false 能静默日志 | OpenDebug 无读取点，诊断直走 D.Error |
| RPC 传 timeoutSeconds=0 期待立即超时 | 0 = 永不超时 |
| 主线程外调用 Session / Dispatcher | 非线程安全，仅主线程 |
| 微信小游戏用默认 UdpSocket | 注入自定义 ISocket |
| 以为重连后 SessionId 会变 | SessionId 不变，conv 与会话重建 |
| 以为 TotalReconnectCount 会重置 | 成功后 Attempt 归零但 Total 不清 |

## 8. 自检清单

- [ ] 事件类型为 struct
- [ ] 区分了 SessionCount 与 ConnectionCount
- [ ] 关闭走 Manager 的 CloseSession/CloseAll
- [ ] RPC 超时参数 > 0（或明确要永不超时）
- [ ] 所有调用在主线程
- [ ] 心跳/重连参数按 NetworkSettings 语义配置
- [ ] 特殊平台注入了 ISocket
- [ ] 未依赖 OpenDebug 静默日志

## 9. 参考

- 门面：`Runtime/NetworkManager.cs`
- 连接状态机：`Runtime/NetConnection.cs`；会话：`Runtime/NetworkSession.cs`
- 分发与 RPC：`Runtime/MessageDispatcher.cs`；协议：`Runtime/MessagePipe.cs`、`NetOpcode.cs`
- 配置：`Runtime/NetworkSettings.cs`；事件：`Runtime/NetEvents.cs`
- 接口：`Runtime/ISocket.cs`；`IMessageSerializer` 在 `Runtime/MessagePipe.cs`；`IMessageHandler` / `IMessageHandler<TMessage>` 在 `Runtime/MessageHandler.cs`；默认 UDP：`Runtime/UdpSocket.cs`
