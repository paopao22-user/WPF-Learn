using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// UDP 绑定与发送配置对象。
/// </summary>
public sealed class UdpOptions
{
    /// <summary>本机绑定的 UDP 监听端口（默认 9500），对端回包会发到这个端口。</summary>
    public int LocalPort { get; init; } = 9500;

    /// <summary>是否开启子网广播权限（发往 255.255.255.255 时必须为 true，否则操作系统会直接拒绝发送）。</summary>
    public bool EnableBroadcast { get; init; } = true;
}
