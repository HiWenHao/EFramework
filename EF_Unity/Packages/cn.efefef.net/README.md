# EF.Net

长连接模块：UDP + KCP 客户端，含会话管理、消息分发、RPC、心跳与断线重连扩展点。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.net` / EF.Net |
| 版本 / Unity | 0.0.2 / 2022.3+ |
| 依赖 | `cn.efefef.core`；配套服务端在独立仓库 `EFramework_Server` |
| 程序集 | `EF.Net`（Runtime）、`EF.Net.Editor`（Editor） |
| 门面 / 命名空间 | `EasyFramework.Systems.Net.NetworkManager`（`[Manager]`，`MonoSingleton<NetworkManager>`） |

## 核心能力

- `Connect(host, port, ...)` 建立 `NetworkSession`，`SessionId` 是后续所有操作的句柄。
- `RegisterHandler` 支持按 opcode、按 session+opcode、按类型化 Handler 注册；`UnregisterHandler` 成对移除。
- `Send` 无等待发送；`Call<TResponse>` 发起等待响应的 RPC（带超时）。
- `MessagePipe` 定义帧格式，`IMessageSerializer` 可替换序列化；`NetOpcode` 是操作码约定入口。
- `NetworkSettings` 集中 KCP 参数、心跳、重连退避与握手策略。
- 诊断通过 `NetEvents`（`NetConnectedEvent` / `NetDisconnectedEvent` / `NetErrorEvent` 等）经 `EventManager` 发布。

## 快速开始

```csharp
using EasyFramework.Systems.Net;

NetworkManager.Instance.RegisterHandler(1001, packet =>
{
    // packet 为 NetPacket，按项目协议解析 Payload
});

NetworkSession session = NetworkManager.Instance.Connect("127.0.0.1", 9000);
NetworkManager.Instance.Send(session.SessionId, 1001, new byte[] { 1, 2, 3 });

// RPC 等待响应，超时默认 10 秒
Response res = await NetworkManager.Instance.Call<Response>(session.SessionId, 1002, payload);

NetworkManager.Instance.CloseSession(session.SessionId);
```

## API 速查

| 成员 | 作用 |
|---|---|
| `Connect(host, port, NetworkSettings settings = null, Func<ISocket> socketFactory = null)` | 建立会话 |
| `Connect(host, port, string token, NetworkSettings settings = null, ...)` | 带握手票据建立会话 |
| `GetSession(id)` / `TryGetSession(id, out session)` / `GetConnection(id)` | 会话 / 连接查询 |
| `CloseSession(id, reason)` / `CloseAll(reason)` | 关闭会话 |
| `SetToken(id, byte[] token)` | 设置握手鉴权票据 |
| `Send(id, opcode, byte[] payload = null)` | 发送，返回是否成功入队 |
| `Call<TResponse>(id, opcode, payload, float timeoutSeconds = 10f)` | RPC 等待响应 |
| `RegisterHandler(opcode, Action<NetPacket>)` / `RegisterHandler(sessionId, opcode, handler)` | 注册原始处理器 |
| `RegisterHandler(IMessageHandler)` / `RegisterHandler<TMessage, THandler>(...)` | 注册类型化处理器 |
| `UnregisterHandler(opcode)` / `UnregisterHandler(sessionId, opcode)` | 移除处理器 |
| `MessageDispatcher` / `IMessageSerializer` / `NetPacket` | 分发与协议扩展点 |

## 配置与扩展点

`NetworkSettings`（纯 C#，不依赖 UnityEngine）关键字段：

| 类别 | 字段 | 默认值 |
|---|---|---|
| KCP | `NoDelay` / `Interval` / `FastResend` / `NoCwnd` | true / 10ms / 2 / true |
| 窗口 | `SndWnd` / `RcvWnd` / `Mtu` / `DeadLink` | 256 / 256 / 512 / 20 |
| 心跳 | `HeartbeatInterval` / `HeartbeatTimeout` | 5s / 15s（<=0 关闭） |
| 重连 | `AutoReconnect` / `ReconnectInitialDelay` / `ReconnectMaxDelay` | true / 1s / 30s |
| 退避 | `ReconnectBackoffFactor` / `ReconnectJitter` | 2 / 0.2 |
| 握手 | `HandshakeTimeout` / `HandshakeFailureRetries` | 10s / true |

- `NetworkSettings.Default` 为共享默认实例；`ApplyTo(Kcp)` 把参数写入 KCP 实例，`GetReconnectDelay(attempt)` 计算带抖动的退避。
- `ISocket` 可替换底层传输，默认 `UdpSocket`；`Kcp` 为可靠 UDP 实现。
- `IMessageHandler` / `MessageHandler<TMessage>` / `SessionAwareMessageHandler<TMessage>` 用于类型化处理。
- `OpenDebug` 为预留开关；当前诊断以 `NetEvents` 事件为准。

## 边界与注意

- `Send` 的 payload 是原始字节，协议约定由业务与服务端共同维护；`NetProtocolException` 表示协议错误。
- `Call<TResponse>` 在超时或连接关闭时失败，调用方需处理异常 / 返回值。
- `NetworkSettings` 是纯 C# 类，新增字段时不要引入 UnityEngine 类型，以保留 .NET 侧可测试性。
- 心跳与重连是客户端策略；服务端需配合握手票据与超时设置。

## 目录结构

```
cn.efefef.net/
├── Runtime/NetworkManager.cs / NetworkSession.cs / NetConnection.cs
├── Runtime/NetworkSettings.cs / UdpSocket.cs / ISocket.cs / Kcp.cs
├── Runtime/MessagePipe.cs / MessageDispatcher.cs / MessageHandler.cs / NetOpcode.cs
└── Runtime/NetEvents.cs / NetProtocolException.cs
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.net": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.net"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.net": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.net&ref=cn.efefef.net-v0.0.2"
```

## 资料来源

- `package.json`：版本、依赖
- `Runtime/NetworkManager.cs:207,222,248,261,272,284,296,311,329,344,362,376,388,398,421,449,461`：公开 API
- `Runtime/NetworkSession.cs:65`：`SessionId`
- `Runtime/NetworkSettings.cs:42-138,148,154,165,179`：配置字段与方法
- `Runtime/NetEvents.cs:18,55,92,147,202,249`：事件类型
