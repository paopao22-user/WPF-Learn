using CommunicationTool.App.Protocols.Framing;
using CommunicationTool.App.Protocols.Converters;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace CommunicationTool.App.Services;

/// <summary>
/// 阶段 01 核心通信服务：封装 System.IO.Ports.SerialPort 的全生命周期管理。
///
/// 核心职责：
///   1. 串口枚举（去重 + 按 COM 编号自然排序）
///   2. 串口打开 / 安全关闭 / 资源释放
///   3. 并发安全发送（SemaphoreSlim），字节转换交由 ByteTextConverter
///   4. DataReceived 后台接收 + 缓冲区定界符分帧（解决串口粘包/半包）
///   5. 请求-应答与超时等待（TaskCompletionSource + CancellationTokenSource）
/// </summary>
public sealed class SerialPortService : IDisposable
{
    private SerialPort? _serialPort;
    private readonly DelimiterFramer _framer = new();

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
        byte[] delimiterBytes = string.IsNullOrEmpty(unescapedDelimiter)
            ? Array.Empty<byte>()
            : Encoding.ASCII.GetBytes(unescapedDelimiter);
        _framer.Reset(delimiterBytes);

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
            EmitLog("SYS", "0 ms", $"串口打开成功：{summary}", $"定界符={FormatHex(delimiterBytes)}");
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
            _framer.Clear();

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
            List<byte[]> completedFrames = _framer.Feed(chunk, out bool bufferReset);
            if (bufferReset)
                EmitLog("WARN", "-", $"接收缓冲区超过 {DelimiterFramer.MaxBufferBytes} 字节，已清空旧缓存。", "-");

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

    // 兼容旧调用方；新代码直接使用 ByteTextConverter。
    public static string UnescapeControlChars(string input) => ByteTextConverter.UnescapeControlChars(input);
    public static byte[] ParseHexString(string hexText) => ByteTextConverter.ParseHexString(hexText);
    public static string FormatHex(ReadOnlySpan<byte> bytes) => ByteTextConverter.FormatHex(bytes);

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
