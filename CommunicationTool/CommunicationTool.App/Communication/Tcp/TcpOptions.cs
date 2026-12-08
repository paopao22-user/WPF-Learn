using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// TCP 启动配置参数对象（把连接所需的 8 个参数打包成一个对象，避免 StartAsync 出现一长串散乱参数）。
/// </summary>
public sealed class TcpOptions
{
    /// <summary>true = 本软件当 TCP Server 监听端口；false = 本软件当 TCP Client 去连外部设备。</summary>
    public bool IsServer { get; init; }

    /// <summary>Client 模式下是目标服务器 IP；Server 模式下是本地监听网卡 IP（0.0.0.0 表示所有网卡）。</summary>
    public string IpAddress { get; init; } = "127.0.0.1";

    /// <summary>TCP 端口号（默认 9000）。</summary>
    public int Port { get; init; } = 9000;

    /// <summary>双方约定的粘包/半包分帧策略（Client 和 Server 两端必须选一致！）。</summary>
    public TcpFramingMode FramingMode { get; init; } = TcpFramingMode.Delimiter;

    /// <summary>定长分帧模式下每帧固定字节数（默认 16 字节）。</summary>
    public int FixedLengthBytes { get; init; } = 16;

    /// <summary>Client 模式下后台自动发心跳 "PING" 的间隔秒数（<= 0 表示关闭自动心跳）。</summary>
    public int HeartbeatSeconds { get; init; } = 5;

    /// <summary>Client 模式下检测到断线后，是否每 2 秒自动重连直到恢复在线。</summary>
    public bool AutoReconnect { get; init; } = true;

    /// <summary>单次 TCP 握手连接超时时间（毫秒，默认 3000ms，防止连不存在的 IP 时系统傻等 21 秒）。</summary>
    public int ConnectTimeoutMs { get; init; } = 3000;
}
