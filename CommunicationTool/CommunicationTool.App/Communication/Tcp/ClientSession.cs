using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// TCP Server 模式下，为【每一台连入的客户端】建立的独立档案袋（会话对象）。
/// 核心设计原则：每台客户端必须独享自己的 Framer（防半包互相污染）和 WriteLock（防一台慢设备拖垮全局广播）！
/// </summary>
internal sealed class ClientSession : IDisposable
{
    public required string ClientId { get; init; }        // 服务端分配的唯一编号，如 "Client-01"（required 表示构造时必填）
    public required string RemoteEndpoint { get; init; }  // 对端客户端的 IP:临时端口
    public required string ConnectedTime { get; init; }   // 上线时间戳，用于 WPF 表格展示
    public required TcpClient TcpClient { get; init; }    // 该客户端对应的底层 TCP 连接对象
    public required NetworkStream Stream { get; init; }   // 该客户端对应的读写字节流
    public required TcpStreamFramer Framer { get; init; } // ★ 该客户端专属的分帧缓冲区（绝不和别的客户端共享！）
    public SemaphoreSlim WriteLock { get; } = new(1, 1);  // ★ 该客户端专属的异步写锁（防止多任务同时写这条流导致字节交叉）
    public string LastFrame { get; set; } = "(刚接入)";   // 最近收到的完整业务帧（用于刷新表格最后一列）

    /// <summary>把当前状态拷贝成只读快照，安全地抛给 WPF UI 线程展示。</summary>
    public TcpClientSnapshot ToSnapshot(bool online = true) =>
        new(ClientId, RemoteEndpoint, ConnectedTime, LastFrame, online);

    /// <summary>客户端下线或服务停止时，释放它的流、Socket 和信号量（先关流/Socket，最后释放信号量！）。</summary>
    public void Dispose()
    {
        try { Stream.Dispose(); } catch { }
        try { TcpClient.Close(); } catch { }
        WriteLock.Dispose();
    }
}
