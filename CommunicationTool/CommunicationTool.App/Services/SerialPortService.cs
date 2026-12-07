using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace CommunicationTool.App.Services;

/// <summary>
/// 串口打开参数配置对象（集中封装连接参数，避免 Open 方法出现七八个散乱参数）。
/// </summary>
public sealed class SerialPortOptions
{
    public string PortName { get; init; } = "COM1";
    public int BaudRate { get; init; } = 9600;
    public int DataBits { get; init; } = 8;
    public Parity Parity { get; init; } = Parity.None;
    public StopBits StopBits { get; init; } = StopBits.One;

    /// <summary>
    /// 分帧定界符，默认回车换行 "\r\n"（对应字节 0x0D 0x0A）。
    /// 支持在界面上以转义文本输入 "\\r\\n"，服务内部会自动还原为真实控制字符。
    /// </summary>
    public string Delimiter { get; init; } = "\r\n";

    public int ReadTimeoutMs { get; init; } = 1500;
    public int WriteTimeoutMs { get; init; } = 1500;
}

/// <summary>
/// 阶段 01 核心通信服务：封装 System.IO.Ports.SerialPort 的全生命周期管理。
///
/// 核心职责：
///   1. 串口枚举（去重 + 按 COM 编号自然排序）
///   2. 串口打开 / 安全关闭 / 资源释放
///   3. ASCII 与 HEX 双向编解码与并发安全发送（SemaphoreSlim）
///   4. DataReceived 后台接收 + 缓冲区定界符分帧（解决串口粘包/半包）
///   5. 请求-应答与超时等待（TaskCompletionSource + CancellationTokenSource）
/// </summary>
public sealed class SerialPortService : IDisposable
{
    private const int MaxBufferBytes = 64 * 1024; // 64KB 安全上限，防止异常垃圾数据撑爆内存

    private SerialPort? _serialPort;
    private byte[] _delimiterBytes = "\r\n"u8.ToArray();

    // 接收缓冲区及短临界区锁（只锁内存拷贝与切片，绝不在锁内触发外部事件！）
    private readonly List<byte> _receiveBuffer = new(1024);
    private readonly object _bufferLock = new();

    // 异步互斥锁：保证同一时刻只有一个写操作或“请求-应答”事务占用串口，防止报文交错串包
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    // 请求-应答挂起槽位：在发送前挂载，DataReceived 切出完整帧后唤醒
    private readonly object _pendingLock = new();
    private TaskCompletionSource<string>? _pendingResponse;

    private bool _disposed;

    /// <summary>当前串口是否处于打开状态。</summary>
    public bool IsOpen => _serialPort is { IsOpen: true };

    /// <summary>当前打开的串口名称。</summary>
    public string? CurrentPortName => _serialPort?.PortName;

    /// <summary>底层收到任意原始字节块时触发（后台线程触发，订阅方更新 UI 时务必用 Dispatcher.BeginInvoke）。</summary>
    public event Action<byte[]>? RawDataReceived;

    /// <summary>缓冲区按定界符成功切出一条完整业务帧时触发（参数1：ASCII 文本帧，参数2：帧原始字节）。</summary>
    public event Action<string, byte[]>? FrameReceived;

    /// <summary>串口连接状态变更事件（参数1：是否已打开，参数2：状态描述）。</summary>
    public event Action<bool, string>? ConnectionStateChanged;

    /// <summary>通信日志事件（方向 TX/RX/SYS/WARN/ERR，耗时，说明，原始帧）。</summary>
    public event Action<string, string, string, string>? LogGenerated;

    /// <summary>
    /// 枚举本机所有可用 COM 口，自动去重并按数字大小自然排序（COM1, COM2, ..., COM11, COM12）。
    /// </summary>
    public static List<string> GetAvailablePorts()
    {
        return SerialPort.GetPortNames()
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(ExtractComNumber)
            .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 打开串口并开始监听 DataReceived 事件。
    /// </summary>
    public void Open(SerialPortOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.PortName))
            throw new ArgumentException("串口号不能为空。", nameof(options));

        // 若此前已有打开的串口，先干净释放
        if (_serialPort is not null)
        {
            Close();
        }

        // 解析定界符（如把界面输入的 "\\r\\n" 还原成真正的 CR+LF 两个字节 0x0D 0x0A）
        string unescapedDelimiter = UnescapeControlChars(options.Delimiter);
        _delimiterBytes = string.IsNullOrEmpty(unescapedDelimiter)
            ? Array.Empty<byte>()
            : Encoding.ASCII.GetBytes(unescapedDelimiter);

        lock (_bufferLock)
        {
            _receiveBuffer.Clear();
        }

        var port = new SerialPort
        {
            PortName = options.PortName,
            BaudRate = options.BaudRate,
            DataBits = options.DataBits,
            Parity = options.Parity,
            StopBits = options.StopBits,
            Encoding = Encoding.ASCII,
            ReadTimeout = options.ReadTimeoutMs,
            WriteTimeout = options.WriteTimeoutMs,
            // 工业现场许多 USB-RS232/虚拟串口设备需要拉高 DTR/RTS 才会主动发数
            DtrEnable = true,
            RtsEnable = true,
            ReceivedBytesThreshold = 1
        };

        port.DataReceived += OnDataReceived;
        port.ErrorReceived += OnErrorReceived;

        try
        {
            port.Open();
            _serialPort = port;

            string summary = $"{options.PortName} ({options.BaudRate}-{options.DataBits}-{options.Parity}-{options.StopBits})";
            EmitLog("SYS", "0 ms", $"串口打开成功：{summary}", $"定界符={FormatHex(_delimiterBytes)}");
            ConnectionStateChanged?.Invoke(true, $"已打开 {summary}");
        }
        catch
        {
            // 打开失败时务必解除事件并释放，避免句柄泄漏
            port.DataReceived -= OnDataReceived;
            port.ErrorReceived -= OnErrorReceived;
            port.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 安全关闭串口并取消所有挂起的应答等待。
    /// </summary>
    public void Close()
    {
        // ① 先让所有正在等待应答的任务立刻感知断开，避免调用方傻等到超时
        CancelPendingResponse(new InvalidOperationException("串口已关闭，取消等待应答。"));

        SerialPort? port = _serialPort;
        _serialPort = null;

        if (port is null)
            return;

        string portName = port.PortName;
        try
        {
            // ② 先退订事件再 Close/Dispose（防止关闭瞬间再触发回调）
            port.DataReceived -= OnDataReceived;
            port.ErrorReceived -= OnErrorReceived;

            if (port.IsOpen)
            {
                port.DiscardInBuffer();
                port.DiscardOutBuffer();
                port.Close();
            }
        }
        catch (Exception ex)
        {
            EmitLog("WARN", "-", $"关闭串口 {portName} 时出现异常：{ex.Message}", portName);
        }
        finally
        {
            port.Dispose();
            lock (_bufferLock)
            {
                _receiveBuffer.Clear();
            }

            EmitLog("SYS", "0 ms", $"串口已关闭并释放资源：{portName}", portName);
            ConnectionStateChanged?.Invoke(false, "串口未打开");
        }
    }

    /// <summary>
    /// 单向异步发送字节数组（使用 SemaphoreSlim 防止并发写交错）。
    /// </summary>
    public async Task SendBytesAsync(byte[] payload, CancellationToken ct = default)
    {
        EnsureOpen();
        if (payload.Length == 0)
            throw new ArgumentException("发送内容不能为空。", nameof(payload));

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureOpen();
            var sw = Stopwatch.StartNew();
            // SerialPort.BaseStream.WriteAsync 比同步 Write 更符合异步流模型，支持取消令牌
            await _serialPort!.BaseStream.WriteAsync(payload, ct).ConfigureAwait(false);
            await _serialPort.BaseStream.FlushAsync(ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"发送成功（{payload.Length} 字节）", FormatHex(payload));
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// 请求-应答模式：发送指令并挂起等待串口按定界符返回下一条完整帧，支持超时与取消。
    /// 核心练习：SemaphoreSlim（串行化）+ TaskCompletionSource（异步等事件）+ CancellationTokenSource（超时）。
    /// </summary>
    public async Task<string> SendAndWaitResponseAsync(byte[] payload, int timeoutMs = 2000, CancellationToken ct = default)
    {
        EnsureOpen();
        if (payload.Length == 0)
            throw new ArgumentException("请求内容不能为空。", nameof(payload));

        // ① 独占串口事务锁：防止线程 A 和线程 B 同时发请求导致回包张冠李戴
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureOpen();

            // ② 使用 RunContinuationsAsynchronously：防止 await 之后的代码抢占串口 DataReceived 底层线程！
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            // ③ 关键顺序：必须在 Write 发送【之前】登记 _pendingResponse！
            //    否则本地虚拟串口回包极快（<1ms），可能 Write 还没返回，回包就先到了导致漏接！
            lock (_pendingLock)
            {
                _pendingResponse = tcs;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            using var registration = timeoutCts.Token.Register(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(ct);
                }
                else
                {
                    tcs.TrySetException(new TimeoutException($"等待串口应答超时（超过 {timeoutMs} ms 未收到完整定界帧）。"));
                }
            });

            var sw = Stopwatch.StartNew();
            try
            {
                await _serialPort!.BaseStream.WriteAsync(payload, timeoutCts.Token).ConfigureAwait(false);
                await _serialPort.BaseStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                EmitLog("TX", "-", $"发送请求并等待应答（超时 {timeoutMs} ms）", FormatHex(payload));

                // ④ 挂起等待 OnDataReceived 切出完整帧后调用 tcs.TrySetResult(frame)
                string responseFrame = await tcs.Task.ConfigureAwait(false);
                sw.Stop();

                EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"请求应答匹配成功：{responseFrame}", FormatHex(Encoding.ASCII.GetBytes(responseFrame)));
                return responseFrame;
            }
            catch (TimeoutException ex)
            {
                sw.Stop();
                EmitLog("WARN", $"{sw.ElapsedMilliseconds} ms", ex.Message, FormatHex(payload));
                throw;
            }
            finally
            {
                // ⑤ 无论成功、超时还是取消，都必须清空挂起槽位
                lock (_pendingLock)
                {
                    if (ReferenceEquals(_pendingResponse, tcs))
                    {
                        _pendingResponse = null;
                    }
                }
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// SerialPort.DataReceived 回调（运行在 .NET 线程池的后台线程中，绝不是 UI 线程！）。
    /// </summary>
    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        if (sender is not SerialPort port || !port.IsOpen)
            return;

        try
        {
            int bytesToRead = port.BytesToRead;
            if (bytesToRead <= 0)
                return;

            byte[] chunk = new byte[bytesToRead];
            int actualRead = port.Read(chunk, 0, bytesToRead);
            if (actualRead <= 0)
                return;

            if (actualRead < chunk.Length)
            {
                Array.Resize(ref chunk, actualRead);
            }

            // 1. 先通知订阅者原始字节块（可用于界面观察半包/粘包现象）
            RawDataReceived?.Invoke(chunk);

            // 2. 写入环形/列表缓冲区，并按定界符尝试切分完整帧
            List<byte[]> completedFrames = ExtractFrames(chunk);

            // 3. 在锁外派发所有切分出来的完整业务帧（避免回调耗时或重入引发死锁）
            foreach (byte[] frameBytes in completedFrames)
            {
                string frameText = Encoding.ASCII.GetString(frameBytes);

                // 若当前有请求-应答任务在等待，优先唤醒它
                TaskCompletionSource<string>? pending = null;
                lock (_pendingLock)
                {
                    if (_pendingResponse is not null)
                    {
                        pending = _pendingResponse;
                        _pendingResponse = null;
                    }
                }

                pending?.TrySetResult(frameText);

                // 通知业务层（如电子秤重量解析与界面刷新）
                FrameReceived?.Invoke(frameText, frameBytes);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // 串口突然被拔出或正在关闭时的兜底保护
            EmitLog("ERR", "-", $"串口读取中断：{ex.Message}", port.PortName);
        }
    }

    private void OnErrorReceived(object sender, SerialErrorReceivedEventArgs e)
    {
        EmitLog("ERR", "-", $"串口硬件/校验错误：{e.EventType}", _serialPort?.PortName ?? "-");
    }

    /// <summary>
    /// 缓冲区定界符分帧核心算法（解决工业串口两大核心问题：半包与粘包）。
    /// 示例：
    ///   第 1 次收到 "WEIGH"                     ➜ 找不到 \r\n ➜ 暂存缓冲区（处理半包）
    ///   第 2 次收到 "T:12.56kg\r\nWEIGHT:13."   ➜ 切出完整帧 "WEIGHT:12.56kg"，剩余 "WEIGHT:13." 留在缓冲（同时处理粘包+下一条半包）
    /// </summary>
    private List<byte[]> ExtractFrames(byte[] incomingChunk)
    {
        var frames = new List<byte[]>();

        lock (_bufferLock)
        {
            // 防护：若长时间收到无定界符的噪声字节导致缓冲溢出，则清空重来
            if (_receiveBuffer.Count + incomingChunk.Length > MaxBufferBytes)
            {
                _receiveBuffer.Clear();
                EmitLog("WARN", "-", $"接收缓冲区超过 {MaxBufferBytes} 字节未匹配到定界符，已自动清空防溢出。", "-");
            }

            _receiveBuffer.AddRange(incomingChunk);

            // 如果用户刻意清空了定界符，则将本次收到的直接视作一帧
            if (_delimiterBytes.Length == 0)
            {
                frames.Add(_receiveBuffer.ToArray());
                _receiveBuffer.Clear();
                return frames;
            }

            // while 循环很关键：一次 chunk 里可能“粘”着多条完整帧，必须一口气全部切完！
            while (true)
            {
                int delimiterIndex = FindSubSequence(_receiveBuffer, _delimiterBytes);
                if (delimiterIndex < 0)
                    break; // 剩余数据不足一帧（半包），留待下一次 DataReceived 拼齐

                // 提取定界符之前的纯业务负载字节
                byte[] frameBytes = _receiveBuffer.GetRange(0, delimiterIndex).ToArray();
                // 从缓冲区移除“业务负载 + 定界符”
                _receiveBuffer.RemoveRange(0, delimiterIndex + _delimiterBytes.Length);

                if (frameBytes.Length > 0)
                {
                    frames.Add(frameBytes);
                }
            }
        }

        return frames;
    }

    /// <summary>
    /// 在字节列表中查找指定子序列（如 0x0D 0x0A）首次出现的索引，找不到返回 -1。
    /// </summary>
    private static int FindSubSequence(List<byte> source, byte[] pattern)
    {
        if (pattern.Length == 0 || source.Count < pattern.Length)
            return -1;

        int limit = source.Count - pattern.Length;
        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (source[i + j] != pattern[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
                return i;
        }

        return -1;
    }

    private void CancelPendingResponse(Exception ex)
    {
        lock (_pendingLock)
        {
            _pendingResponse?.TrySetException(ex);
            _pendingResponse = null;
        }
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
            throw new InvalidOperationException("串口尚未打开，请先在【连接配置区】打开串口。");
    }

    private void EmitLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        LogGenerated?.Invoke(direction, elapsedMs, message, rawFrame);
    }

    // ==================== 静态编解码工具方法（可直接复用） ====================

    /// <summary>
    /// 将用户输入的文本中的转义符（\r、\n、\t）还原为真实控制字符。
    /// </summary>
    public static string UnescapeControlChars(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        return input
            .Replace("\\r", "\r", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\t", "\t", StringComparison.Ordinal);
    }

    /// <summary>
    /// 将空格或短横线分隔的 HEX 字符串解析为字节数组（如 "01 03 00 00" -> [0x01, 0x03, 0x00, 0x00]）。
    /// </summary>
    public static byte[] ParseHexString(string hexText)
    {
        if (string.IsNullOrWhiteSpace(hexText))
            throw new FormatException("HEX 发送内容不能为空。");

        string cleaned = Regex.Replace(hexText, @"[\s\-:,]+", string.Empty);
        if (cleaned.Length % 2 != 0)
            throw new FormatException($"HEX 字符串长度必须为偶数（当前有效字符数：{cleaned.Length}）。");

        byte[] result = new byte[cleaned.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            string byteHex = cleaned.Substring(i * 2, 2);
            if (!byte.TryParse(byteHex, System.Globalization.NumberStyles.HexNumber, null, out result[i]))
                throw new FormatException($"包含非法十六进制字节：\"{byteHex}\"。");
        }

        return result;
    }

    /// <summary>将字节数组格式化为大写空格分隔 HEX 字符串（如 "57 45 49 47 48 54"）。</summary>
    public static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return "(空)";

        return Convert.ToHexString(bytes)
            .Chunk(2)
            .Select(chars => new string(chars))
            .Aggregate((a, b) => $"{a} {b}");
    }

    private static int ExtractComNumber(string portName)
    {
        var match = Regex.Match(portName, @"\d+");
        return match.Success && int.TryParse(match.Value, out int num) ? num : int.MaxValue;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
        _ioLock.Dispose();
    }
}
