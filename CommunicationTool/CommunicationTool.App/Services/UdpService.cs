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

/// <summary>
/// 阶段 03 核心通信服务：封装 System.Net.Sockets.UdpClient。
///
/// UDP 与 TCP 的四大核心差异（看懂这些，UDP 立刻通透）：
///   1. 无连接（Connectionless）：不需要 Connect 三次握手，只需 Bind 本地端口即可收发；
///   2. 有天然消息边界（Datagram）：发一次 50 字节的数据报，对端一次 ReceiveAsync 必定完整收到这 50 字节，不存在 TCP 的粘包/半包！
///   3. 支持局域网广播（255.255.255.255）：非常适合工业现场“一键扫描发现局域网内所有新上线设备 IP”；
///   4. 不可靠传输：UDP 不保证送达、不保证顺序，也不内置重传，因此应用层必须自己做“超时重发 / 应答收集窗口”。
/// </summary>
public sealed class UdpService : IDisposable
{
    private UdpClient? _udpClient;
    private CancellationTokenSource? _receiveCts;
    private volatile bool _isBound;
    private bool _disposed;

    public bool IsBound => _isBound;
    public int BoundLocalPort { get; private set; }

    /// <summary>绑定状态变化事件（是否已绑定，状态文字）。</summary>
    public event Action<bool, string>? BindingStateChanged;

    /// <summary>收到任意 UDP 数据报事件（来源 IP:Port，UTF-8 文本负载，原始字节）。</summary>
    public event Action<IPEndPoint, string, byte[]>? DatagramReceived;

    /// <summary>通信日志事件（方向，耗时，说明，数据报详情）。</summary>
    public event Action<string, string, string, string>? LogGenerated;

    /// <summary>
    /// 绑定本地 UDP 端口并启动后台 ReceiveAsync 数据报监听循环。
    /// </summary>
    public void Bind(UdpOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Unbind();

        // ① 创建 UdpClient 并绑定本地端口（ReuseAddress 允许快速重启复用端口）
        var client = new UdpClient();
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        client.Client.Bind(new IPEndPoint(IPAddress.Any, options.LocalPort));

        // ② 是否允许发送广播包（不设 true 直接发往 255.255.255.255 会抛 SocketException: Access Denied）
        client.EnableBroadcast = options.EnableBroadcast;

        _udpClient = client;
        BoundLocalPort = options.LocalPort;
        _isBound = true;
        _receiveCts = new CancellationTokenSource();

        EmitLog("SYS", "0 ms", $"UDP 本地端口绑定成功（0.0.0.0:{options.LocalPort}，广播={options.EnableBroadcast}）", $"LocalPort={options.LocalPort}");
        BindingStateChanged?.Invoke(true, $"已绑定 :{options.LocalPort}");

        // ③ 启动后台异步收包循环：不断识别每个数据报的 RemoteEndPoint 来源 IP 和端口
        _ = Task.Run(() => ReceiveLoopAsync(client, _receiveCts.Token), _receiveCts.Token);
    }

    /// <summary>
    /// 释放本地 UDP 端口并停止后台收包协程。
    /// </summary>
    public void Unbind()
    {
        _isBound = false;

        var cts = _receiveCts;
        _receiveCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        var client = _udpClient;
        _udpClient = null;
        if (client is not null)
        {
            try { client.Close(); } catch { }
            client.Dispose();
            EmitLog("SYS", "0 ms", $"UDP 本地端口 :{BoundLocalPort} 已释放。", "-");
        }

        BindingStateChanged?.Invoke(false, "未绑定");
    }

    /// <summary>
    /// 发送一条单播或广播 UDP 数据报。
    /// 注意：发单播填具体 IP（如 127.0.0.1），发局域网广播填 255.255.255.255（或子网广播地址如 192.168.1.255）。
    /// </summary>
    public async Task SendAsync(string remoteIp, int remotePort, string payloadText, CancellationToken ct = default)
    {
        EnsureBound();

        if (!IPAddress.TryParse(remoteIp.Trim(), out var ip))
            throw new FormatException($"目标 IP 地址格式非法：{remoteIp}");

        byte[] data = Encoding.UTF8.GetBytes(payloadText);
        var endpoint = new IPEndPoint(ip, remotePort);

        var sw = Stopwatch.StartNew();
        // UDP 无连接，每次发送都要显式指定目标 IPEndPoint
        int sent = await _udpClient!.SendAsync(data, endpoint, ct).ConfigureAwait(false);
        sw.Stop();

        string tag = IPAddress.Broadcast.Equals(ip) ? "广播" : "单播";
        EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"UDP {tag}发送成功（{sent} 字节）-> {endpoint}", payloadText);
    }

    /// <summary>
    /// 【局域网设备发现实战方法】
    /// 向广播地址（255.255.255.255）及本机回环（127.0.0.1，兼容单机无外网演练）发出设备发现请求，
    /// 并在应用层等待一个发现收集窗口（默认 1200ms），统计本轮共收到多少台设备应答！
    /// </summary>
    public async Task<int> BroadcastDiscoverAsync(int targetPort, string discoverPayload, int collectWindowMs = 1200, CancellationToken ct = default)
    {
        EnsureBound();

        int replyCount = 0;
        void OnReply(IPEndPoint ep, string text, byte[] raw) => Interlocked.Increment(ref replyCount);

        DatagramReceived += OnReply;
        try
        {
            // ① 发送全网段子网广播 255.255.255.255（真实局域网内所有监听 targetPort 的设备都会收到）
            if (_udpClient!.EnableBroadcast)
            {
                await SendAsync("255.255.255.255", targetPort, discoverPayload, ct).ConfigureAwait(false);
            }

            // ② 同时向 127.0.0.1 发一份，确保在断网/单机本机模拟器环境下也能 100% 收到应答！
            await SendAsync("127.0.0.1", targetPort, discoverPayload, ct).ConfigureAwait(false);

            // ③ 应用层收集窗口：UDP 不知道局域网里到底有几台设备，所以等一段固定窗口收集所有回包
            await Task.Delay(collectWindowMs, ct).ConfigureAwait(false);

            if (replyCount == 0)
            {
                EmitLog("WARN", $"{collectWindowMs} ms", $"广播发现窗口结束（{collectWindowMs} ms），未收到任何设备应答（请确认模拟器 [4] 已启动）。", $"Port={targetPort}");
            }
            else
            {
                EmitLog("SYS", $"{collectWindowMs} ms", $"局域网广播发现完成，本轮共收到 {replyCount} 条设备应答。", $"Port={targetPort}");
            }

            return replyCount;
        }
        finally
        {
            DatagramReceived -= OnReply;
        }
    }

    /// <summary>后台持续接收数据报协程：每个数据报天生完整，并自带 RemoteEndPoint 告诉我们是谁发来的！</summary>
    private async Task ReceiveLoopAsync(UdpClient client, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // UdpReceiveResult 包含两部分：Buffer（完整一包字节） + RemoteEndPoint（发送方 IP:Port）
                UdpReceiveResult result = await client.ReceiveAsync(ct).ConfigureAwait(false);
                string text = Encoding.UTF8.GetString(result.Buffer);

                EmitLog("RX", "-", $"收到来自 {result.RemoteEndPoint} 的数据报（{result.Buffer.Length}B）", text);
                DatagramReceived?.Invoke(result.RemoteEndPoint, text, result.Buffer);
            }
        }
        catch (OperationCanceledException)
        {
            // Unbind 取消正常退出
        }
        catch (ObjectDisposedException)
        {
            // 关闭端口正常退出
        }
        catch (SocketException ex) when (ct.IsCancellationRequested)
        {
            _ = ex;
        }
        catch (Exception ex)
        {
            EmitLog("ERR", "-", $"UDP 接收异常：{ex.Message}", "-");
        }
    }

    private void EnsureBound()
    {
        if (!_isBound || _udpClient is null)
            throw new InvalidOperationException("请先在【连接配置区】绑定 UDP 本地端口。");
    }

    private void EmitLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        LogGenerated?.Invoke(direction, elapsedMs, message, rawFrame);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unbind();
    }
}
