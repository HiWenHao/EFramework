# EF.Net

长连接模块：UDP + KCP 客户端，含会话管理、消息分发、RPC、心跳与断线重连。

**依赖**：`cn.efefef.core`（配套服务端在独立仓库 `EFramework_Server`）｜ **程序集**：`EF.Net` / `EF.Net.Editor` ｜ **命名空间**：`EasyFramework.Systems.Net`

## 特性

- `Connect(host, port, ...)` 建立 `NetworkSession`，`SessionId` 是后续所有操作的句柄。
- Handler 可按 opcode、session+opcode 或类型化 `IMessageHandler` 注册。
- `Send` 无等待发送，`Call<TResponse>` 发起带超时的 RPC。
- `NetworkSettings` 集中 KCP 参数、心跳、重连退避与握手策略；`ISocket` 可替换底层传输。
- 诊断经 `NetEvents`（`NetConnectedEvent` / `NetDisconnectedEvent` / `NetErrorEvent` 等）发布。

## 安装

```json
"cn.efefef.net": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.net"
```

## 使用

```csharp
using EasyFramework.Systems.Net;

NetworkManager.Instance.RegisterHandler(1001, packet => { });
NetworkSession session = NetworkManager.Instance.Connect("127.0.0.1", 9000);
NetworkManager.Instance.Send(session.SessionId, 1001, payload);

Response res = await NetworkManager.Instance.Call<Response>(session.SessionId, 1002, payload);
NetworkManager.Instance.CloseSession(session.SessionId);
```

## 常用 API

| API | 说明 |
|---|---|
| `Connect(host, port, NetworkSettings settings = null, Func<ISocket> socketFactory = null)` | 建立会话 |
| `GetSession(id)` / `TryGetSession(id, out session)` / `GetConnection(id)` | 会话 / 连接查询 |
| `Send(id, opcode, byte[] payload = null)` | 发送，返回是否成功入队 |
| `Call<TResponse>(id, opcode, payload, float timeoutSeconds = 10f)` | RPC 等待响应 |
| `RegisterHandler(opcode, Action<NetPacket>)` / `UnregisterHandler(opcode)` | Handler 注册 / 移除（含 session 重载） |
| `SetToken(id, byte[])` / `CloseSession(id, reason)` / `CloseAll(reason)` | 握手票据 / 关闭 |
| `NetworkSettings.Default` / `ApplyTo(Kcp)` / `GetReconnectDelay(attempt)` | 调参默认值与工具 |

## 注意

- `NetworkSettings` 是纯 C#，新增字段不要引入 UnityEngine 类型。
- `Call<TResponse>` 超时或连接关闭会失败；`Send` 的 payload 协议由业务与服务端共同约定。
- `OpenDebug` 为预留开关，当前诊断以 `NetEvents` 为准。
