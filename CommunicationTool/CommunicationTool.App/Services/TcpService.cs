using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// TCP 粘包/半包三种经典工业分帧策略。
/// 记住核心概念：TCP 是一根“无边界的裸水管”，它只运送连续字节流，
/// 所以应用层必须约定一种“切分消息边界的规矩”，下面就是工业现场最常用的 3 种规矩。
/// </summary>
public enum TcpFramingMode
{
    /// <summary>1. 定界符分帧（默认以 \r\n 结尾），常见于网络扫码枪、ASCII 文本仪器。</summary>
    Delimiter,

    /// <summary>2. 定长分帧（默认严格每 16 字节一帧），常见于固定结构体传感器或老式 PLC 自定义包。</summary>
    FixedLength,

    /// <summary>3. 长度头分帧（前 2 字节大端无符号长度 + 后面负载 Body），相当于简化版 Modbus MBAP，工业二进制协议最常用。</summary>
    LengthPrefixed
}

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

/// <summary>
/// 服务端在线客户端的“不可变快照”（record）。
/// 为什么不直接把内部 ClientSession 对象抛给 WPF 界面？
/// 因为后台线程随时会修改或删除 ClientSession，抛一个只读快照给 UI 线程，彻底杜绝多线程并发修改集合报错！
/// </summary>
public sealed record TcpClientSnapshot(
    string ClientId,
    string RemoteEndpoint,
    string ConnectedTime,
    string LastFrame,
    bool IsOnline);

// ============================================================================
// 【第一部分：分帧层】TcpStreamFramer —— 纯内存字节编解码，完全不碰网络 Socket！
// ============================================================================

/// <summary>
/// 通用 TCP 字节流分帧器：
///   - 发前调用静态方法 EncodeFrame(...) 给业务文本“穿外壳”（加 \r\n、补齐 16 字节、或加 2 字节大端长度头）
///   - 收后调用实例方法 Feed(...) 把从网线读到的碎字节攒进 _buffer，按规矩循环“剥外壳”切出完整帧
///
/// 重要原则：每一条独立的 TCP 连接必须 new 一个自己专属的 TcpStreamFramer，绝对禁止多客户端共用同一个 _buffer！
/// </summary>
public sealed class TcpStreamFramer
{
    private const int MaxBufferBytes = 128 * 1024;               // 128KB 内存熔断上限，防异常脏数据撑爆内存(OOM)
    private static readonly byte[] CrLf = "\r\n"u8.ToArray();    // 定界符 \r\n 对应的两个字节：[0x0D, 0x0A]

    private readonly TcpFramingMode _mode;                       // 当前使用的分帧模式
    private readonly int _fixedLength;                           // 定长模式下的每帧字节数（默认 16）
    private readonly List<byte> _buffer = new(1024);             // 累积字节缓冲区：专门用来拼合“半包”数据

    public TcpStreamFramer(TcpFramingMode mode, int fixedLength = 16)
    {
        _mode = mode;
        _fixedLength = Math.Max(1, fixedLength);
    }

    /// <summary>
    /// 【发前封包】按当前分帧策略，把业务文本编码成可直接写入 NetworkStream 的字节数组。
    /// </summary>
    public static byte[] EncodeFrame(string text, TcpFramingMode mode, int fixedLength = 16)
    {
        // ① 先把用户在界面输入的转义字符 "\\r\\n" 还原成真正的回车换行控制符
        string clean = SerialPortService.UnescapeControlChars(text);

        // ② 模式 1（定界符分帧）：确保尾部一定以 \r\n 结尾，直接转 UTF-8 字节发出
        if (mode == TcpFramingMode.Delimiter)
        {
            if (!clean.EndsWith("\r\n", StringComparison.Ordinal))
            {
                clean += "\r\n";
            }
            return Encoding.UTF8.GetBytes(clean);
        }

        // ③ 模式 2 & 3（定长 / 长度头）：先去掉界面输入框里可能多带的尾随换行，保留纯净业务正文
        clean = clean.TrimEnd('\r', '\n');
        byte[] body = Encoding.UTF8.GetBytes(clean);

        // ④ 模式 2（定长分帧）：分配固定 16 字节，先全填空格(0x20)，再把正文拷进去（不足右补空格，超长截断）
        if (mode == TcpFramingMode.FixedLength)
        {
            byte[] frame = new byte[fixedLength];
            Array.Fill(frame, (byte)' ');
            int copyLen = Math.Min(body.Length, fixedLength);
            Array.Copy(body, 0, frame, 0, copyLen);
            return frame;
        }

        // ⑤ 模式 3（2 字节大端长度头 + Body）：
        //    例如发送 "PING"(4字节) -> packet = [0x00, 0x04, 0x50, 0x49, 0x4E, 0x47]
        //    原理和你项目二 Modbus TCP 的 MBAP 长度字段完全一致，只是剥掉了事务号/协议号/站号，只留最精简的 2 字节大端长度！
        if (body.Length > ushort.MaxValue)
            throw new ArgumentException($"长度头分帧单帧最大支持 {ushort.MaxValue} 字节。");

        byte[] packet = new byte[2 + body.Length];
        // WriteUInt16BigEndian：把长度写成“大端网络字节序”（高字节放下标 0，低字节放下标 1）
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), (ushort)body.Length);
        body.CopyTo(packet, 2);
        return packet;
    }

    /// <summary>
    /// 【收后解包】把刚从 NetworkStream.ReadAsync 读到的一段原始字节喂进缓冲区，循环切出 0~N 条完整业务帧。
    /// 注意：参数用 ReadOnlySpan<byte>（只读内存切片），避免每次收包都重新 new byte[] 造成内存分配和 GC 压力！
    /// </summary>
    public List<string> Feed(ReadOnlySpan<byte> incoming)
    {
        var frames = new List<string>();

        // 熔断保护：如果对方协议选错导致缓冲区攒了 128KB 还没切出一帧，果断清空重来，防止内存泄漏
        if (_buffer.Count + incoming.Length > MaxBufferBytes)
        {
            _buffer.Clear();
        }

        // 把本次到达的新碎块逐字节追加到缓冲区末尾
        for (int i = 0; i < incoming.Length; i++)
        {
            _buffer.Add(incoming[i]);
        }

        // 按选定的分帧策略循环切帧
        switch (_mode)
        {
            case TcpFramingMode.Delimiter:
                ExtractByDelimiter(frames);
                break;

            case TcpFramingMode.FixedLength:
                ExtractByFixedLength(frames);
                break;

            case TcpFramingMode.LengthPrefixed:
                ExtractByLengthPrefix(frames);
                break;
        }

        return frames;
    }

    public void Clear() => _buffer.Clear();

    /// <summary>策略 1 解码：循环查找 \r\n，只要找到就切出一帧（while 保证一次收到多条粘包能全切净）。</summary>
    private void ExtractByDelimiter(List<string> frames)
    {
        while (true)
        {
            int idx = FindCrLf(_buffer);
            if (idx < 0) break; // 找不到 \r\n 说明剩下的是“半包”，原样留在 _buffer 等下一次收包拼齐

            byte[] payload = _buffer.GetRange(0, idx).ToArray();     // 切出 \r\n 之前的纯业务负载
            _buffer.RemoveRange(0, idx + CrLf.Length);               // 从头部移走“负载 + \r\n”，后面的粘包自动顶到下标 0

            if (payload.Length > 0)
            {
                frames.Add(Encoding.UTF8.GetString(payload));
            }
        }
    }

    /// <summary>策略 2 解码：只要缓冲区凑够 16 字节，就切出 1 帧并去掉右侧补齐的空格。</summary>
    private void ExtractByFixedLength(List<string> frames)
    {
        while (_buffer.Count >= _fixedLength)
        {
            byte[] payload = _buffer.GetRange(0, _fixedLength).ToArray();
            _buffer.RemoveRange(0, _fixedLength);
            frames.Add(Encoding.UTF8.GetString(payload).TrimEnd(' '));
        }
    }

    /// <summary>
    /// 策略 3 解码（2 字节大端长度头 + Body）：
    /// 两阶段半包判定：先确认凑够 2 字节头 -> 读出 bodyLen -> 再确认凑够 2 + bodyLen 整帧！
    /// </summary>
    private void ExtractByLengthPrefix(List<string> frames)
    {
        while (true)
        {
            // ① 阶段一半包判定：连 2 字节长度头都没凑齐（比如只来了 1 字节），立刻 break 等下一包
            if (_buffer.Count < 2)
                break;

            // ② 拼出大端无符号 16 位长度：高字节左移 8 位 或 低字节（例如 [0x00, 0x04] -> 4）
            ushort bodyLen = (ushort)((_buffer[0] << 8) | _buffer[1]);
            int totalFrameLen = 2 + bodyLen; // 整帧应有总字节数 = 2B 长度头 + bodyLen 字节正文

            // ③ 阶段二半包判定：长度头凑齐了，但正文 Body 还没收齐，原样保留（含前 2 字节头）等下一包！
            if (_buffer.Count < totalFrameLen)
                break;

            // ④ 凑齐整帧！跳过前 2 字节长度头，精确切出 bodyLen 字节正文，并从缓冲区移走整帧
            byte[] body = _buffer.GetRange(2, bodyLen).ToArray();
            _buffer.RemoveRange(0, totalFrameLen);
            frames.Add(Encoding.UTF8.GetString(body));
        }
    }

    /// <summary>在字节列表中查找 0x0D 0x0A (\r\n) 首次出现的位置，找不到返回 -1。</summary>
    private static int FindCrLf(List<byte> src)
    {
        for (int i = 0; i <= src.Count - 2; i++)
        {
            if (src[i] == CrLf[0] && src[i + 1] == CrLf[1])
                return i;
        }
        return -1;
    }
}

// ============================================================================
// 【第二部分：传输层】TcpService —— 同时涵盖 TCP Client（长连接自愈）与 TCP Server（多客户端管理）
// ============================================================================

/// <summary>
/// 阶段 02 核心 TCP 通信服务（全局单例注册在 Prism 容器中，切换页面不掉线）：
///   - 对外只暴露 3 个总方法：StartAsync / StopAsync / SendTextAsync
///   - 内部按 IsServer 分成两条线：
///       1. Client 线：建连 + 后台收帧协程 + PeriodicTimer 心跳协程 + 断线 2 秒自动重连循环
///       2. Server 线：TcpListener 接待协程 + ConcurrentDictionary 多客户端会话 + 每客户端独立收帧协程 + 单播/广播
/// </summary>
public sealed class TcpService : IDisposable
{
    /// <summary>
    /// TCP Server 模式下，为【每一台连入的客户端】建立的独立档案袋（会话对象）。
    /// 核心设计原则：每台客户端必须独享自己的 Framer（防半包互相污染）和 WriteLock（防一台慢设备拖垮全局广播）！
    /// </summary>
    private sealed class ClientSession : IDisposable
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

    // ---- 公共运行状态 ----
    private TcpOptions? _currentOptions;                      // 当前生效的连接/监听配置
    private CancellationTokenSource? _runCts;                 // ★ 外层总开关：只有用户点击【断开/停止】才会取消它！

    // ---- TCP Client 模式专属字段 ----
    private TcpClient? _client;                               // 当前客户端连接对象（断线重连时会销毁旧的并 new 新的）
    private NetworkStream? _clientStream;                     // 客户端网络读写流
    private readonly SemaphoreSlim _clientWriteLock = new(1, 1); // 异步互斥写锁：防止“心跳”和“业务/10并发压测”同时写流串包
    private volatile bool _isClientConnected;                 // volatile 确保跨线程立即可见（后台线程改，UI/心跳线程立刻读到最新值）

    // ---- TCP Server 模式专属字段 ----
    private TcpListener? _listener;                           // 服务端监听套接字
    private readonly ConcurrentDictionary<string, ClientSession> _sessions = new(); // 线程安全在线客户端字典，支持并发上下线与遍历广播
    private int _clientSequence;                              // 递增序号（配合 Interlocked.Increment 原子自增生成 Client-01/02）
    private volatile bool _isServerListening;                 // 服务端是否处于监听中

    private bool _disposed;                                   // 防止重复 Dispose 的标志位

    /// <summary>
    /// 只要正在连接、监听、或断线后正在后台自动重连（_runCts 还没取消），IsRunning 就是 true。
    /// 界面用它控制【断开/停止】按钮：即使重连期间断网了，用户依然可以随时点停止！
    /// </summary>
    public bool IsRunning => _isClientConnected || _isServerListening || (_runCts is { IsCancellationRequested: false });

    /// <summary>此刻底层连接或监听是否真正处于就绪状态（界面用它控制【发送指令】等按钮能否点击）。</summary>
    public bool IsConnectedOrListening => _isClientConnected || _isServerListening;

    // ---- 对外通知事件（底层服务绝不碰任何 WPF 控件，全部通过事件通知 ViewModel，由 ViewModel 用 Dispatcher.BeginInvoke 刷 UI） ----

    /// <summary>连接 / 监听状态变更事件（参数1：是否绿灯在线，参数2：状态胶囊文字）。</summary>
    public event Action<bool, string>? ConnectionStateChanged;

    /// <summary>收到完整业务帧事件（参数1：来源端点/客户端ID，参数2：解包后的业务文本）。</summary>
    public event Action<string, string>? FrameReceived;

    /// <summary>服务端客户端列表变化事件（每次有客户端上线、发新帧、下线时推送一份最新快照列表）。</summary>
    public event Action<List<TcpClientSnapshot>>? ClientsChanged;

    /// <summary>通信日志事件（参数：方向 TX/RX/SYS/WARN/ERR，耗时，说明，原始 HEX 或端点）。</summary>
    public event Action<string, string, string, string>? LogGenerated;

    // ==================== 对外三大总入口方法 ====================

    /// <summary>
    /// 【总入口 1：启动】根据 options.IsServer 自动分流到 Server 监听模式或 Client 长连接模式。
    /// </summary>
    public async Task StartAsync(TcpOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // 启动前先彻底清理上一轮残留连接/监听，保证幂等安全
        await StopAsync().ConfigureAwait(false);

        _currentOptions = options;
        _runCts = new CancellationTokenSource(); // 造一把新的“外层总开关”

        if (options.IsServer)
        {
            StartServerInternal(options, _runCts.Token);
        }
        else
        {
            await StartClientInternalAsync(options, _runCts.Token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 【总入口 2：停止】优雅停掉所有后台协程、心跳、监听器和 Socket，释放全部系统句柄。
    /// </summary>
    public async Task StopAsync()
    {
        // ① 先把总开关摘下来并触发取消：所有正在等待的 Accept / ReadAsync / PeriodicTimer / 重连 Delay 会瞬间收到取消信号退出！
        var cts = _runCts;
        _runCts = null;

        if (cts is not null)
        {
            try { await cts.CancelAsync().ConfigureAwait(false); } catch { }
            cts.Dispose();
        }

        // ② 如果是 Server 模式：先停监听器（释放端口），再清空并 Dispose 所有已接入客户端
        if (_listener is not null)
        {
            try { _listener.Stop(); } catch { }
            _listener = null;
        }
        _isServerListening = false;

        foreach (var kv in _sessions)
        {
            if (_sessions.TryRemove(kv.Key, out var session))
            {
                session.Dispose();
            }
        }
        NotifyClientsChanged(); // 通知 WPF 表格清空在线客户端

        // ③ 如果是 Client 模式：关闭并释放客户端 Socket 与流
        CloseClientSocket();

        // ④ 通知界面变红并写一条系统日志
        ConnectionStateChanged?.Invoke(false, "未连接");
        EmitLog("SYS", "0 ms", "TCP 连接 / 监听已停止并释放全部 Socket 资源。", "-");
    }

    /// <summary>
    /// 【总入口 3：发送】先把业务文本交给分帧层封包，再按当前角色走服务端发送或客户端发送。
    /// Server 模式下：targetClientId 有值 = 单播给该客户端；为 null = 并行广播给所有在线客户端。
    /// </summary>
    public async Task SendTextAsync(string text, string? targetClientId = null, CancellationToken ct = default)
    {
        if (_currentOptions is null)
            throw new InvalidOperationException("TCP 尚未启动，请先建立连接或启动监听。");

        // 统一先走【分帧层】加壳封包（自动加 \r\n / 补齐 16B / 加 2B 大端长度头）
        byte[] packet = TcpStreamFramer.EncodeFrame(text, _currentOptions.FramingMode, _currentOptions.FixedLengthBytes);

        if (_currentOptions.IsServer)
        {
            if (!_isServerListening)
                throw new InvalidOperationException("TCP Server 尚未启动监听。");

            await SendFromServerAsync(packet, text, targetClientId, ct).ConfigureAwait(false);
        }
        else
        {
            if (!_isClientConnected || _clientStream is null)
                throw new InvalidOperationException("TCP Client 当前未连接（可能正在等待自动重连）。");

            await SendFromClientAsync(packet, text, ct).ConfigureAwait(false);
        }
    }

    // ============================================================================
    // 【TCP Client 传输层】长连接建立 + 后台收帧 + 定时心跳 + 断线 2 秒自动重连
    // ============================================================================

    /// <summary>启动客户端模式：先同步感尝试首次连接，再把长期守护循环丢给后台线程池运行。</summary>
    private async Task StartClientInternalAsync(TcpOptions options, CancellationToken runToken)
    {
        // ① 先立刻试连一次，让用户点下按钮后马上看到“已连接”或“连接失败”的即时反馈
        bool firstConnected = await TryConnectClientOnceAsync(options, runToken).ConfigureAwait(false);

        // ② 只要首次连上了，或者用户勾选了“断线自动重连”，就启动后台长期守护循环
        if (firstConnected || options.AutoReconnect)
        {
            _ = Task.Run(() => RunClientLifecycleLoopAsync(options, firstConnected, runToken), runToken);
        }
        else
        {
            // 首次没连上且没勾自动重连 -> 直接抛异常告诉 ViewModel 打印错误日志
            throw new IOException($"无法连接到 TCP 服务器 {options.IpAddress}:{options.Port}（未勾选自动重连）。");
        }
    }

    /// <summary>
    /// 尝试执行一次 TCP 三次握手连接（跟你项目二 ModbusTcpDriver.ConnectAsync 核心完全一样！）。
    /// </summary>
    private async Task<bool> TryConnectClientOnceAsync(TcpOptions options, CancellationToken runToken)
    {
        // 重连前必须销毁旧连接（.NET 的 TcpClient 断掉后不能复用，必须 new 一个新的！）
        CloseClientSocket();

        // NoDelay = true：关闭 TCP Nagle 攒包算法，保证工业短指令一调用 WriteAsync 就立刻发出，不额外等 200ms！
        var client = new TcpClient { NoDelay = true };

        // 链接外部停止令牌 + 3 秒连接超时令牌：两者谁先触发都能立刻中止握手
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        timeoutCts.CancelAfter(options.ConnectTimeoutMs);

        var sw = Stopwatch.StartNew();
        try
        {
            // 核心 2 行：发起异步 TCP 三次握手 + 获取双向读写流 NetworkStream
            await client.ConnectAsync(options.IpAddress, options.Port, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            _client = client;
            _clientStream = client.GetStream();
            _isClientConnected = true;

            string ep = $"{options.IpAddress}:{options.Port}";
            EmitLog("SYS", $"{sw.ElapsedMilliseconds} ms", $"TCP Client 长连接建立成功（分帧：{options.FramingMode}）", ep);
            ConnectionStateChanged?.Invoke(true, $"已连接 {ep}");
            return true;
        }
        catch (Exception ex) when (!runToken.IsCancellationRequested)
        {
            // 连接失败（如对端未开机、端口拒绝、3 秒超时）-> 必须 Dispose 掉刚 new 出来的 client 防句柄泄漏
            sw.Stop();
            client.Dispose();
            _isClientConnected = false;
            EmitLog("WARN", $"{sw.ElapsedMilliseconds} ms", $"连接 {options.IpAddress}:{options.Port} 失败：{ex.Message}", $"{options.IpAddress}:{options.Port}");
            ConnectionStateChanged?.Invoke(false, options.AutoReconnect ? "连接失败，等待重连..." : "未连接");
            return false;
        }
    }

    /// <summary>
    /// ★ 客户端自愈生命周期主循环（工业级长连接模板）：
    /// 负责串联【连接 -> 并行跑心跳与收帧 -> 捕获断线 -> 清理旧连接 -> 延时 2 秒重连】的完整闭环！
    /// </summary>
    private async Task RunClientLifecycleLoopAsync(TcpOptions options, bool alreadyConnected, CancellationToken runToken)
    {
        int reconnectAttempt = 0;

        // 外层大循环：只要用户没点【断开/停止】，就永远守在后台负责断线自愈！
        while (!runToken.IsCancellationRequested)
        {
            // 分支 A：当前还没连上 -> 如果允许自动重连，就休息 2 秒后再试一次
            if (!alreadyConnected)
            {
                if (!options.AutoReconnect)
                    break; // 没勾自动重连，断一次直接退出循环

                reconnectAttempt++;
                EmitLog("WARN", "-", $"准备第 {reconnectAttempt} 次自动重连（2 秒后重试）...", $"{options.IpAddress}:{options.Port}");
                try
                {
                    await Task.Delay(2000, runToken).ConfigureAwait(false); // 2 秒退避，防止断网时死循环把 CPU 跑满 100%
                }
                catch (OperationCanceledException)
                {
                    break; // 等待 2 秒期间用户点了【断开】，立刻退出
                }

                bool ok = await TryConnectClientOnceAsync(options, runToken).ConfigureAwait(false);
                if (!ok)
                    continue; // 还是连不上，继续下一轮 2 秒后重试
            }

            // 走到这里说明已经成功连上！把标记清零，准备进入本次会话
            alreadyConnected = false;
            reconnectAttempt = 0;

            // ★ 双层取消令牌的核心妙招：
            //   sessionCts 是挂在 runToken 下面的“单次会话子开关”：
            //   1. 用户点【断开】取消父开关 runToken -> 子开关 sessionCts 自动跟着取消！
            //   2. 网线突然断了 -> 我们在 finally 只取消子开关 sessionCts 杀掉本轮心跳，父开关 runToken 完好无损，于是外层 while 自动重连！
            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(runToken);

            // 在后台并行启动本轮心跳协程（注意这里不 await，让它和下面的接收循环同时跑！）
            Task heartbeatTask = RunClientHeartbeatAsync(options, sessionCts.Token);

            try
            {
                // 专心守在这里循环收数据！只要网不断，代码就一直停在下面这行里；一旦断线才会跳出！
                await RunClientReceiveLoopAsync(options, sessionCts.Token).ConfigureAwait(false);
            }
            finally
            {
                // 本轮连接结束（断线或手动停止）：
                // ① 先取消子开关，立刻叫停本轮心跳协程
                await sessionCts.CancelAsync().ConfigureAwait(false);
                // ② 等心跳协程彻底收尾退出
                try { await heartbeatTask.ConfigureAwait(false); } catch { }
                // ③ 彻底释放旧的 Stream 和 TcpClient（绝不复用坏掉的 Socket！）
                CloseClientSocket();
            }

            // 如果是用户主动点了【断开】，直接结束整个守护循环
            if (runToken.IsCancellationRequested)
                break;

            // 否则是意外断线 -> 通知 UI 状态胶囊变红，然后回到 while 顶部走 2 秒自动重连！
            ConnectionStateChanged?.Invoke(false, options.AutoReconnect ? "连接已断开，自动重连中..." : "连接已断开");
        }
    }

    /// <summary>
    /// 客户端后台持续收帧协程（拉模型）：
    /// 不停从 NetworkStream 拉取原始字节，交给 TcpStreamFramer 切帧并通过 FrameReceived 事件报给上层。
    /// </summary>
    private async Task RunClientReceiveLoopAsync(TcpOptions options, CancellationToken ct)
    {
        var stream = _clientStream;
        if (stream is null) return;

        // 每次新连上都 new 一个全新的分帧器，确保上次断线残留的半包垃圾不会污染新连接！
        var framer = new TcpStreamFramer(options.FramingMode, options.FixedLengthBytes);
        byte[] readBuf = new byte[4096]; // 复用的临时读缓冲，避免每次循环都分配新数组

        try
        {
            while (!ct.IsCancellationRequested)
            {
                // 异步挂起等待数据到达（0% CPU 占用；一旦 ct 取消或 Socket 被关闭会立刻唤醒）
                int bytesRead = await stream.ReadAsync(readBuf, ct).ConfigureAwait(false);

                // ★ TCP 面试必考核心知识点：
                //   ReadAsync 返回 0 绝不代表“暂时没数据”，而是代表对端发来了 TCP FIN 包、已经优雅关闭了连接！
                if (bytesRead == 0)
                {
                    EmitLog("WARN", "-", "检测到 TCP 服务端主动断开连接（ReadAsync 返回 0 字节）。", $"{options.IpAddress}:{options.Port}");
                    break; // 跳出循环 -> 触发外层 finally 释放旧连接 -> 进入 2 秒自动重连！
                }

                // ★ 注意：必须用 AsSpan(0, bytesRead) 只取本次真实读到的前 bytesRead 字节！
                //   如果误传了整个 4096 字节的 readBuf，后面未使用的 0x00 会全部污染分帧缓冲区！
                List<string> frames = framer.Feed(readBuf.AsSpan(0, bytesRead));
                foreach (string frame in frames)
                {
                    EmitLog("RX", "-", $"Client 分帧收到：{frame}", SerialPortService.FormatHex(readBuf.AsSpan(0, Math.Min(bytesRead, 24))));
                    FrameReceived?.Invoke($"{options.IpAddress}:{options.Port}", frame);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 用户点【断开】触发正常取消，安静退出即可
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // 对端强杀(RST)、拔网线、或心跳探测失败主动关流时进入这里 -> 退出循环触发重连
            EmitLog("ERR", "-", $"TCP 接收链路异常中断：{ex.Message}", $"{options.IpAddress}:{options.Port}");
        }
    }

    /// <summary>
    /// 客户端定时心跳协程：用 .NET 6+ 的 PeriodicTimer（天然防重入、原生 async/await）定期发 "PING" 探活。
    /// 为什么必须有心跳？因为网线拔掉时 TcpClient.Connected 会说谎，静默无流量时只有发心跳才能把“僵死半开连接”探出来！
    /// </summary>
    private async Task RunClientHeartbeatAsync(TcpOptions options, CancellationToken ct)
    {
        if (options.HeartbeatSeconds <= 0)
            return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.HeartbeatSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (!_isClientConnected || _clientStream is null)
                    break;

                byte[] pingPacket = TcpStreamFramer.EncodeFrame("PING", options.FramingMode, options.FixedLengthBytes);
                await SendFromClientAsync(pingPacket, "PING (心跳)", ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 本轮会话结束（sessionCts 取消），正常退出
        }
        catch (Exception ex)
        {
            // 心跳写出失败，说明底层链路其实已经断了！
            EmitLog("WARN", "-", $"心跳发送失败，触发断线判定：{ex.Message}", "PING");
            // ★ 主动关闭底层 Socket：逼迫正卡在 ReadAsync 的接收循环立刻抛异常退出，从而触发自动重连！
            CloseClientSocket();
        }
    }

    /// <summary>
    /// 客户端并发安全发送：使用 SemaphoreSlim(1, 1) 异步互斥锁保护 _clientStream。
    /// 即使“定时心跳”和“10 并发压测”同一微秒一起调用，也会排好队每次完整写完一帧再放行下一帧，绝不字节交叉！
    /// </summary>
    private async Task SendFromClientAsync(byte[] packet, string label, CancellationToken ct)
    {
        // ★ 牢记铁律：WaitAsync 必须写在 try 外面！防止排队时被取消却误进 finally 多调一次 Release() 炸掉！
        await _clientWriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var stream = _clientStream;
            if (!_isClientConnected || stream is null)
                throw new InvalidOperationException("TCP 连接已断开，无法发送。");

            var sw = Stopwatch.StartNew();
            await stream.WriteAsync(packet, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"Client 发送 ({packet.Length}B)：{label}", SerialPortService.FormatHex(packet));
        }
        finally
        {
            // 只要前面 WaitAsync 成功拿到通行证，无论发送成功还是抛异常，出门必定归还！
            _clientWriteLock.Release();
        }
    }

    /// <summary>统一关闭并销毁客户端旧 Socket 与流（可安全重复调用）。</summary>
    private void CloseClientSocket()
    {
        _isClientConnected = false;
        try { _clientStream?.Dispose(); } catch { }
        try { _client?.Close(); } catch { }
        _clientStream = null;
        _client = null;
    }

    // ============================================================================
    // 【TCP Server 传输层】1 个接待员协程 + N 个独立客户端服务员协程 + 单播/广播
    // ============================================================================

    /// <summary>启动服务端监听，并把“接待新客户端循环”丢到后台运行。</summary>
    private void StartServerInternal(TcpOptions options, CancellationToken runToken)
    {
        // 填 "0.0.0.0" 表示监听本机所有网卡（局域网其他电脑也能连进来）；填 "127.0.0.1" 则仅限本机访问
        IPAddress bindIp = string.Equals(options.IpAddress, "0.0.0.0", StringComparison.Ordinal)
            ? IPAddress.Any
            : IPAddress.Parse(options.IpAddress);

        var listener = new TcpListener(bindIp, options.Port);
        listener.Start(); // 向 Windows 操作系统申请占用该 TCP 端口并开始排队接收连接

        _listener = listener;
        _isServerListening = true;
        _clientSequence = 0;

        string ep = $"{bindIp}:{options.Port}";
        EmitLog("SYS", "0 ms", $"TCP Server 已启动监听（分帧：{options.FramingMode}），等待客户端接入...", ep);
        ConnectionStateChanged?.Invoke(true, $"监听中 {ep}");

        // 派出“接待员协程”，专门负责迎宾接入新设备
        _ = Task.Run(() => AcceptClientsLoopAsync(listener, options, runToken), runToken);
    }

    /// <summary>
    /// 服务端“接待员”循环：不断等待新设备连入 -> 建档案袋(ClientSession) -> 存字典 -> 派独立“服务员”去伺候它！
    /// </summary>
    private async Task AcceptClientsLoopAsync(TcpListener listener, TcpOptions options, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // ① 异步等待下一台客户端完成 TCP 三次握手连进来
                TcpClient incoming = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                incoming.NoDelay = true;

                // ② 线程安全原子自增编号，生成 Client-01、Client-02...
                int seq = Interlocked.Increment(ref _clientSequence);
                string clientId = $"Client-{seq:D2}";
                string remoteEp = incoming.Client.RemoteEndPoint?.ToString() ?? "Unknown";

                // ③ 给这台新设备建独立档案袋（带上它自己专属的 Framer 和 WriteLock！）
                var session = new ClientSession
                {
                    ClientId = clientId,
                    RemoteEndpoint = remoteEp,
                    ConnectedTime = DateTime.Now.ToString("HH:mm:ss"),
                    TcpClient = incoming,
                    Stream = incoming.GetStream(),
                    Framer = new TcpStreamFramer(options.FramingMode, options.FixedLengthBytes)
                };

                // ④ 登记进线程安全字典，并通知 WPF 多客户端表格立刻新增一行
                _sessions[clientId] = session;
                NotifyClientsChanged();
                EmitLog("SYS", "0 ms", $"新客户端上线：{clientId}（当前在线 {_sessions.Count} 台）", remoteEp);

                // ⑤ 立刻派出一名独立后台“服务员协程”专职伺候这台设备，接待员马上回头等下一台设备敲门！
                _ = Task.Run(() => HandleServerClientLoopAsync(session, options, ct), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // 点击【断开/停止】触发正常退出
        }
        catch (SocketException ex) when (ct.IsCancellationRequested)
        {
            _ = ex; // Stop() 关闭 listener 时可能抛出 SocketException，属正常停机现象
        }
        catch (Exception ex)
        {
            EmitLog("ERR", "-", $"TCP Server Accept 循环异常：{ex.Message}", $"{options.IpAddress}:{options.Port}");
        }
    }

    /// <summary>
    /// 服务端单客户端专属“服务员”协程：只负责这一台客户端的收帧、自动应答，以及下线时的彻底清理。
    /// </summary>
    private async Task HandleServerClientLoopAsync(ClientSession session, TcpOptions options, CancellationToken ct)
    {
        byte[] readBuf = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // ① 读这台客户端自己的流
                int bytesRead = await session.Stream.ReadAsync(readBuf, ct).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    EmitLog("WARN", "-", $"客户端 {session.ClientId} 主动断开连接。", session.RemoteEndpoint);
                    break;
                }

                // ② 喂给这台客户端【自己专属的 session.Framer】切帧（绝不和其他客户端混在一起！）
                List<string> frames = session.Framer.Feed(readBuf.AsSpan(0, bytesRead));
                foreach (string frame in frames)
                {
                    session.LastFrame = frame;
                    NotifyClientsChanged(); // 刷新 WPF 表格里这台设备的“最近业务帧”列

                    EmitLog("RX", "-", $"收到 [{session.ClientId}]：{frame}", session.RemoteEndpoint);
                    FrameReceived?.Invoke($"{session.ClientId} ({session.RemoteEndpoint})", frame);

                    // ③ 内置模拟工业设备自动应答：收到 PING 回 PONG；收到 SCAN 回模拟条码
                    if (string.Equals(frame.Trim(), "PING", StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] pong = TcpStreamFramer.EncodeFrame("PONG", options.FramingMode, options.FixedLengthBytes);
                        await WriteToSessionAsync(session, pong, "PONG (自动心跳应答)", ct).ConfigureAwait(false);
                    }
                    else if (frame.Contains("SCAN", StringComparison.OrdinalIgnoreCase))
                    {
                        string barcode = $"BARCODE:SN{DateTime.Now:yyyyMMddHHmmss}{Random.Shared.Next(10, 99)}";
                        byte[] reply = TcpStreamFramer.EncodeFrame(barcode, options.FramingMode, options.FixedLengthBytes);
                        await WriteToSessionAsync(session, reply, barcode, ct).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 服务端主动停止
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            EmitLog("WARN", "-", $"客户端 {session.ClientId} 通信中断：{ex.Message}", session.RemoteEndpoint);
        }
        finally
        {
            // ★ 防句柄与内存泄漏铁律：无论客户端怎么断开，必须从字典踢除、释放资源、并刷新 WPF 表格！
            if (_sessions.TryRemove(session.ClientId, out var removed))
            {
                removed.Dispose();
                NotifyClientsChanged();
                EmitLog("SYS", "0 ms", $"已移除离线客户端 {session.ClientId}（剩余在线 {_sessions.Count} 台）", session.RemoteEndpoint);
            }
        }
    }

    /// <summary>服务端发送路由：选中单个客户端 -> 精准单播；未选中 -> 并行广播给所有在线客户端。</summary>
    private async Task SendFromServerAsync(byte[] packet, string label, string? targetClientId, CancellationToken ct)
    {
        if (_sessions.IsEmpty)
            throw new InvalidOperationException("当前没有任何在线客户端，无法发送。");

        // 分支 1：定向单播（你在 WPF 表格里点击选中了某一行，例如 Client-01）
        if (!string.IsNullOrWhiteSpace(targetClientId))
        {
            if (!_sessions.TryGetValue(targetClientId, out var session))
                throw new InvalidOperationException($"目标客户端 {targetClientId} 已离线。");

            await WriteToSessionAsync(session, packet, label, ct).ConfigureAwait(false);
            return;
        }

        // 分支 2：全员并行广播（每台设备有自己独立的 WriteLock，用 Task.WhenAll 同时发，互不阻塞！）
        var tasks = _sessions.Values.Select(s => WriteToSessionAsync(s, packet, $"[广播] {label}", ct));
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>向指定客户端会话写入一帧（锁的是该客户端自己的 session.WriteLock，绝不卡住其他客户端！）。</summary>
    private async Task WriteToSessionAsync(ClientSession session, byte[] packet, string label, CancellationToken ct)
    {
        await session.WriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var sw = Stopwatch.StartNew();
            await session.Stream.WriteAsync(packet, ct).ConfigureAwait(false);
            await session.Stream.FlushAsync(ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"发往 [{session.ClientId}] ({packet.Length}B)：{label}", SerialPortService.FormatHex(packet));
        }
        finally
        {
            session.WriteLock.Release();
        }
    }

    /// <summary>生成一份全新的客户端只读快照列表，抛给 TcpViewModel 去刷新 DataGrid。</summary>
    private void NotifyClientsChanged()
    {
        var snapshot = _sessions.Values
            .OrderBy(s => s.ClientId, StringComparer.Ordinal)
            .Select(s => s.ToSnapshot())
            .ToList();

        ClientsChanged?.Invoke(snapshot);
    }

    private void EmitLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        LogGenerated?.Invoke(direction, elapsedMs, message, rawFrame);
    }

    /// <summary>
    /// 程序退出时由 App.xaml.cs 的 OnExit 调用：先停所有监听与连接，最后再销毁信号量（顺序绝不能反！）。
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { }
        _clientWriteLock.Dispose();
    }
}
