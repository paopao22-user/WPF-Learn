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

/// <summary>
/// 阶段 06 核心通信服务：基于 S7.NetPlus (0.20.0) 实现西门子 S7 PLC 通信。
///
/// 西门子 S7 协议 vs Modbus TCP 核心区别（面试必答）：
///   1. 寻址方式：Modbus 只有 4 个数字区（0/1/3/4 开头寄存器号）；
///      西门子 S7 直接按 PLC 内存区寻址：DB 数据块（DB1.DBX0.0 / DB1.DBW2 / DB1.DBD4）、M 标志区（M0.0）、I 输入区（I0.0）、Q 输出区（Q0.0）；
///   2. 批量读取优化：S7 协议把多个连续地址合并成一次 ReadBytesAsync(DataType.DataBlock, db, startByte, count) 读出整块字节再本地解包，
///      比循环单点读取快 5~10 倍！
///   3. 现场避坑：真机 S7-1200/1500 必须在 TIA Portal 里允许 PUT/GET 访问，并取消勾选 DB 块的“优化的块访问”才能看到绝对偏移地址！
/// </summary>
public sealed class SiemensS7Service : IDisposable
{
    private Plc? _plc;
    private SiemensS7Options? _options;
    private readonly SemaphoreSlim _ioLock = new(1, 1); // ★ 单条 S7 连接必须用 SemaphoreSlim 串行化读写，防止 PDU 交错
    private bool _disposed;

    public bool IsConnected => _plc is { IsConnected: true };

    public event Action<bool, string>? ConnectionStateChanged;
    public event Action<string, string, string, string>? LogGenerated;

    /// <summary>建立西门子 S7 连接（底层走 TCP 102 端口 + COTP 握手 + S7 Setup Communication 协商 PDU 大小）。</summary>
    public async Task ConnectAsync(SiemensS7Options options, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            DisconnectInternal();

            var plc = new Plc(options.CpuType, options.IpAddress, options.Rack, options.Slot)
            {
                ReadTimeout = options.TimeoutMs,
                WriteTimeout = options.TimeoutMs
            };

            var sw = Stopwatch.StartNew();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(options.TimeoutMs);

            await plc.OpenAsync(timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            _plc = plc;
            _options = options;

            string info = $"{options.CpuType} @ {options.IpAddress} (Rack={options.Rack}, Slot={options.Slot})";
            EmitLog("SYS", $"{sw.ElapsedMilliseconds} ms", $"西门子 S7 PLC 连接成功：{info}", info);
            ConnectionStateChanged?.Invoke(true, $"PLC已连 {options.IpAddress}");
        }
        catch
        {
            DisconnectInternal();
            throw;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Disconnect()
    {
        DisconnectInternal();
        EmitLog("SYS", "0 ms", "西门子 S7 PLC 连接已断开。", "-");
        ConnectionStateChanged?.Invoke(false, "未连接");
    }

    /// <summary>
    /// 按西门子标准地址字符串单点读取（如 DB1.DBX0.0 / DB1.DBW2 / DB1.DBD4 / M0.0 / I0.0 / Q0.0）。
    /// 注意：S7.NetPlus 读取 DBD 默认返回 uint，如果要当 Real（Float32）解释，需调用 ConvertToFloat()！
    /// </summary>
    public async Task<object?> ReadVariableAsync(string address, string dataTypeHint, CancellationToken ct = default)
    {
        EnsureConnected();

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var sw = Stopwatch.StartNew();
            object? rawObj = await _plc!.ReadAsync(address.Trim(), ct).ConfigureAwait(false);
            sw.Stop();

            // S7 经典坑点处理：读 DB1.DBD4 默认返回 uint，按 IEEE 754 转为 float；读 DB1.DBW2 返回 ushort，可转为有符号 short
            object? typedValue = ConvertReadResult(rawObj, dataTypeHint);

            EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"S7 单点读取成功：{address} = {typedValue} ({dataTypeHint})", address);
            return typedValue;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// 按地址与数据类型单点写入（Bool / Int / DInt / Real / Word）。
    /// 注意：S7.NetPlus 写入对象类型必须与 PLC 地址宽度严格匹配（例如写 DBW 传 short/ushort，写 DBD 传 int/float）。
    /// </summary>
    public async Task WriteVariableAsync(string address, string dataTypeHint, string valueText, CancellationToken ct = default)
    {
        EnsureConnected();

        object typedValue = ParseWriteValue(dataTypeHint, valueText);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var sw = Stopwatch.StartNew();
            await _plc!.WriteAsync(address.Trim(), typedValue, ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"S7 单点写入成功：{address} <= {typedValue} ({dataTypeHint})", address);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// 【工业高性能最佳实践】连续地址批量块读取：
    /// 一次性读取 DB1 从偏移 0 开始连续 8 个字节（同时覆盖 DB1.DBX0.0 Bool、DB1.DBW2 Int、DB1.DBD4 Real），
    /// 只需 1 次网络往返即可解出全部点位，大幅降低 PLC 通信负担！
    /// </summary>
    public async Task<byte[]> ReadDbBlockBytesAsync(int dbNumber, int startByteAddress, int byteCount, CancellationToken ct = default)
    {
        EnsureConnected();

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var sw = Stopwatch.StartNew();
            byte[] bytes = await _plc!.ReadBytesAsync(DataType.DataBlock, dbNumber, startByteAddress, byteCount, ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"S7 批量块读取成功：DB{dbNumber}[{startByteAddress}..{startByteAddress + byteCount - 1}]（{bytes.Length}B）", SerialPortService.FormatHex(bytes));
            return bytes;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static object? ConvertReadResult(object? raw, string dataTypeHint)
    {
        if (raw is null) return null;

        if (dataTypeHint.StartsWith("Real", StringComparison.OrdinalIgnoreCase) && raw is uint u32)
            return u32.ConvertToFloat();
        if (dataTypeHint.StartsWith("DInt", StringComparison.OrdinalIgnoreCase) && raw is uint u32Int)
            return u32Int.ConvertToInt();
        if (dataTypeHint.StartsWith("Int", StringComparison.OrdinalIgnoreCase) && raw is ushort u16)
            return u16.ConvertToShort();

        return raw;
    }

    private static object ParseWriteValue(string dataTypeHint, string text)
    {
        string trimmed = text.Trim();
        if (dataTypeHint.StartsWith("Bool", StringComparison.OrdinalIgnoreCase))
            return trimmed.ToLowerInvariant() is "1" or "true" or "on";
        if (dataTypeHint.StartsWith("Real", StringComparison.OrdinalIgnoreCase))
            return float.Parse(trimmed);
        if (dataTypeHint.StartsWith("DInt", StringComparison.OrdinalIgnoreCase))
            return int.Parse(trimmed);
        if (dataTypeHint.StartsWith("Int", StringComparison.OrdinalIgnoreCase))
            return short.Parse(trimmed);
        return ushort.Parse(trimmed);
    }

    private void DisconnectInternal()
    {
        var plc = _plc;
        _plc = null;
        if (plc is not null)
        {
            try { if (plc.IsConnected) plc.Close(); } catch { }
        }
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("西门子 S7 PLC 尚未连接，请先点击【连接 S7 PLC】。");
    }

    private void EmitLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        LogGenerated?.Invoke(direction, elapsedMs, message, rawFrame);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisconnectInternal();
        _ioLock.Dispose();
    }
}
