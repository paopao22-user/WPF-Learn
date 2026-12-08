using System.Diagnostics;
using S7.Net;
using S7.Net.Types;

namespace CommunicationTool.App.Services;

/// <summary>西门子 S7 PLC 连接参数（默认 TCP 端口 102，遵循 ISO-on-TCP / RFC1006 协议）。</summary>
public sealed class SiemensS7Options
{
    public CpuType CpuType { get; init; } = CpuType.S71200;
    public string IpAddress { get; init; } = "127.0.0.1";
    /// <summary>机架号 Rack（S7-1200/1500/300 通常固定为 0）。</summary>
    public short Rack { get; init; } = 0;
    /// <summary>槽位号 Slot（S7-1200/1500 通常为 1 或 0；S7-300 经典为 2！面试高频考点）。</summary>
    public short Slot { get; init; } = 1;
    public int TimeoutMs { get; init; } = 2500;
}
