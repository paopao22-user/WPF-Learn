using CommunicationTool.App.Protocols.Converters;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using NModbus;

namespace CommunicationTool.App.Services;

/// <summary>
/// 阶段 05 核心通信服务（重点实战模块）：
/// 同一个服务内支持【方式一：NModbus 第三方库】与【方式二：原生 TcpClient 手写 MBAP+PDU 协议帧】自由切换对比！
///
/// 并发与生命周期规范：
///   - SemaphoreSlim(1, 1) 异步互斥锁：确保后台轮询和手动写入在同一条 TCP 长连接上严格串行，绝不串包；
///   - CancellationTokenSource.CreateLinkedTokenSource + CancelAfter：精准控制单次通信超时；
///   - ReadExactAsync 精准读取：先读 7 字节 MBAP 头 -> 取大端 Length -> 再精准读 Length - 1 字节 PDU！
/// </summary>
public sealed class ModbusTcpService : IDisposable
{
    private ModbusTcpOptions? _options;
    private TcpClient? _tcpClient;
    private NetworkStream? _stream;        // 方式二（手写协议）使用
    private IModbusMaster? _nmodbusMaster; // 方式一（NModbus 库）使用

    private readonly SemaphoreSlim _ioLock = new(1, 1); // ★ 长连接独占异步事务锁
    private int _transactionId;                         // 手写 MBAP 递增事务号（校验防串包）
    private volatile bool _isConnected;
    private bool _disposed;

    public bool IsConnected => _isConnected && _tcpClient is { Connected: true };
    public ModbusTcpOptions? CurrentOptions => _options;

    public event Action<bool, string>? ConnectionStateChanged;
    public event Action<string, string, string, string>? LogGenerated;

    /// <summary>建立 Modbus TCP 长连接（支持自动切换 NModbus 库模式或手写 TcpClient 模式）。</summary>
    public async Task ConnectAsync(ModbusTcpOptions options, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            DisconnectInternal();

            var client = new TcpClient { NoDelay = true }; // 关闭 Nagle 算法，12 字节短帧即发
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(options.TimeoutMs);

            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(options.IpAddress, options.Port, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            _tcpClient = client;
            _options = options;

            if (options.DriverKind == ModbusTcpDriverKind.NModbusLibrary)
            {
                // 【方式一：NModbus 第三方库】一行代码把 TcpClient 托管给 NModbus
                var factory = new ModbusFactory();
                _nmodbusMaster = factory.CreateMaster(client);
                _nmodbusMaster.Transport.ReadTimeout = options.TimeoutMs;
                _nmodbusMaster.Transport.WriteTimeout = options.TimeoutMs;
                _nmodbusMaster.Transport.Retries = 0;
            }
            else
            {
                // 【方式二：手写协议帧】直接持有 NetworkStream，自行组帧/收帧/校验事务号
                _stream = client.GetStream();
            }

            _isConnected = true;
            string modeLabel = options.DriverKind == ModbusTcpDriverKind.NModbusLibrary ? "NModbus库" : "手写MBAP帧";
            EmitLog("SYS", $"{sw.ElapsedMilliseconds} ms", $"Modbus TCP 连接成功（{modeLabel}）-> {options.IpAddress}:{options.Port} (ID={options.SlaveId})", $"{options.IpAddress}:{options.Port}");
            ConnectionStateChanged?.Invoke(true, $"已连 {options.IpAddress}:{options.Port}");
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

    /// <summary>主动断开连接（不抢 _ioLock，避免正在超时卡死的请求阻塞断开操作）。</summary>
    public void Disconnect()
    {
        DisconnectInternal();
        EmitLog("SYS", "0 ms", "Modbus TCP 连接已断开并释放 Socket。", "-");
        ConnectionStateChanged?.Invoke(false, "未连接");
    }

    /// <summary>
    /// 读保持寄存器（功能码 0x03）：内部根据当前驱动模式自动路由到 NModbus 库或手写 MBAP+PDU 协议！
    /// </summary>
    public async Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken ct = default)
    {
        EnsureConnected();
        var options = _options!;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            return options.DriverKind == ModbusTcpDriverKind.NModbusLibrary
                ? await ReadViaNModbusAsync(slaveId, startAddress, count, ct).ConfigureAwait(false)
                : await ReadViaHandwrittenProtocolAsync(slaveId, startAddress, count, options.TimeoutMs, ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// 批量写保持寄存器（功能码 0x10，若写 1 个则走 0x06）：同时支持 NModbus 与手写协议双实现！
    /// </summary>
    public async Task WriteHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort[] values, CancellationToken ct = default)
    {
        EnsureConnected();
        if (values.Length == 0)
            throw new ArgumentException("写入寄存器数组不能为空。", nameof(values));

        var options = _options!;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            if (options.DriverKind == ModbusTcpDriverKind.NModbusLibrary)
            {
                await WriteViaNModbusAsync(slaveId, startAddress, values, ct).ConfigureAwait(false);
            }
            else
            {
                await WriteViaHandwrittenProtocolAsync(slaveId, startAddress, values, options.TimeoutMs, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    // ==================== 方式一：NModbus 第三方库实现 ====================

    private async Task<ushort[]> ReadViaNModbusAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        // NModbus 一行即可完成组帧、发送、读响应和异常码解析
        ushort[] regs = await Task.Run(() => _nmodbusMaster!.ReadHoldingRegisters(slaveId, startAddress, count), ct).ConfigureAwait(false);
        sw.Stop();

        EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"[NModbus] 读保持寄存器 0x03 成功（起始={startAddress}，数量={count}）", $"[{string.Join(", ", regs)}]");
        return regs;
    }

    private async Task WriteViaNModbusAsync(byte slaveId, ushort startAddress, ushort[] values, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        if (values.Length == 1)
        {
            await Task.Run(() => _nmodbusMaster!.WriteSingleRegister(slaveId, startAddress, values[0]), ct).ConfigureAwait(false);
        }
        else
        {
            await Task.Run(() => _nmodbusMaster!.WriteMultipleRegisters(slaveId, startAddress, values), ct).ConfigureAwait(false);
        }
        sw.Stop();

        EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"[NModbus] 写寄存器成功（起始={startAddress}，数量={values.Length}）", $"[{string.Join(", ", values)}]");
    }

    // ==================== 方式二：原生 TcpClient 手写 MBAP + PDU 协议实现 ====================

    /// <summary>
    /// 【手写 Modbus TCP 读 0x03 全链路】
    /// 请求帧结构（固定 12 字节）：
    ///   [0..1] TransactionId (2B 大端事务号)
    ///   [2..3] ProtocolId    (2B 固定 0x0000 表示 Modbus)
    ///   [4..5] Length        (2B 后续字节数 = 1B 站号 + 5B PDU = 0x0006)
    ///   [6]    UnitId        (1B 站号)
    ///   [7]    FunctionCode  (1B 0x03)
    ///   [8..9] StartAddress  (2B 大端起始地址)
    ///   [10..11] Quantity    (2B 大端寄存器数量)
    /// </summary>
    private async Task<ushort[]> ReadViaHandwrittenProtocolAsync(byte slaveId, ushort startAddress, ushort count, int timeoutMs, CancellationToken ct)
    {
        ushort transId = (ushort)(Interlocked.Increment(ref _transactionId) & 0xFFFF);

        // ① 组帧（12 字节 MBAP + PDU）
        byte[] req = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(0, 2), transId);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(2, 2), 0); // ProtocolId = 0
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(4, 2), 6); // 后续长度 = UnitId(1) + PDU(5)
        req[6] = slaveId;
        req[7] = 0x03; // 功能码 0x03：读保持寄存器
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(8, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(10, 2), count);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        var sw = Stopwatch.StartNew();
        EmitLog("TX", "-", $"[手写MBAP] 发 0x03 请求（事务号={transId:X4}，起始={startAddress}，数量={count}）", ByteTextConverter.FormatHex(req));

        // ② 发送 12 字节请求帧
        await _stream!.WriteAsync(req, timeoutCts.Token).ConfigureAwait(false);
        await _stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);

        // ③ 第一段精准读取：先读固定 7 字节 MBAP 头！
        byte[] mbap = new byte[7];
        await ReadExactAsync(_stream, mbap, timeoutCts.Token).ConfigureAwait(false);

        ushort respTransId = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(0, 2));
        ushort protocolId = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(2, 2));
        ushort length = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(4, 2));
        byte respUnitId = mbap[6];

        // ④ 校验 MBAP 头（核对事务号防串包，核对协议号和合法长度防脏帧）
        if (respTransId != transId || protocolId != 0 || respUnitId != slaveId || length < 2 || length > 256)
            throw new IOException($"MBAP 头校验失败：期望 TransId={transId:X4}/Unit={slaveId}，实际 TransId={respTransId:X4}/Proto={protocolId}/Unit={respUnitId}/Len={length}");

        // ⑤ 第二段精准读取：MBAP 的 length 包含 1 字节 UnitId，所以纯 PDU 长度 = length - 1！
        byte[] pdu = new byte[length - 1];
        await ReadExactAsync(_stream, pdu, timeoutCts.Token).ConfigureAwait(false);
        sw.Stop();

        // ⑥ 先检查异常响应位（功能码最高位为 1，例如 0x03 变成 0x83，pdu[1] 是异常码）
        if ((pdu[0] & 0x80) != 0)
            throw new IOException($"PLC 返回 Modbus 异常响应：功能码=0x{pdu[0]:X2}，异常码=0x{(pdu.Length > 1 ? pdu[1] : 0):X2}");

        byte byteCount = pdu[1];
        if (byteCount != count * 2 || pdu.Length < 2 + byteCount)
            throw new IOException($"PDU 数据长度不匹配：期望 {count * 2} 字节，实际 byteCount={byteCount}");

        // ⑦ 按大端序每 2 字节还原为一个 ushort 寄存器值
        ushort[] result = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(2 + i * 2, 2));
        }

        byte[] fullResp = [.. mbap, .. pdu];
        EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"[手写MBAP] 解码 0x03 成功（事务号={respTransId:X4}，共 {count} 个寄存器）", ByteTextConverter.FormatHex(fullResp));
        return result;
    }

    /// <summary>【手写 Modbus TCP 写 0x10（批量写多个保持寄存器）全链路】</summary>
    private async Task WriteViaHandwrittenProtocolAsync(byte slaveId, ushort startAddress, ushort[] values, int timeoutMs, CancellationToken ct)
    {
        ushort transId = (ushort)(Interlocked.Increment(ref _transactionId) & 0xFFFF);
        byte byteCount = (byte)(values.Length * 2);

        // 请求帧：MBAP(7B) + FC(1B=0x10) + StartAddr(2B) + Qty(2B) + ByteCount(1B) + Data(N*2B)
        int pduLen = 6 + byteCount;
        byte[] req = new byte[7 + pduLen];
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(0, 2), transId);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(4, 2), (ushort)(1 + pduLen));
        req[6] = slaveId;
        req[7] = 0x10; // 功能码 0x10：写多个保持寄存器
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(8, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(10, 2), (ushort)values.Length);
        req[12] = byteCount;
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(13 + i * 2, 2), values[i]);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        var sw = Stopwatch.StartNew();
        EmitLog("TX", "-", $"[手写MBAP] 发 0x10 写请求（起始={startAddress}，数量={values.Length}）", ByteTextConverter.FormatHex(req));

        await _stream!.WriteAsync(req, timeoutCts.Token).ConfigureAwait(false);
        await _stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);

        byte[] mbap = new byte[7];
        await ReadExactAsync(_stream, mbap, timeoutCts.Token).ConfigureAwait(false);
        ushort respTransId = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(0, 2));
        ushort length = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(4, 2));
        if (respTransId != transId || length < 2)
            throw new IOException($"写响应 MBAP 校验失败：TransId={respTransId:X4} != {transId:X4}");

        byte[] pdu = new byte[length - 1];
        await ReadExactAsync(_stream, pdu, timeoutCts.Token).ConfigureAwait(false);
        sw.Stop();

        if ((pdu[0] & 0x80) != 0)
            throw new IOException($"PLC 拒绝写入：功能码=0x{pdu[0]:X2}，异常码=0x{(pdu.Length > 1 ? pdu[1] : 0):X2}");

        EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"[手写MBAP] 写 0x10 应答确认成功（事务号={respTransId:X4}）", ByteTextConverter.FormatHex([.. mbap, .. pdu]));
    }

    /// <summary>循环精确读满 buffer.Length 字节（解决 TCP 半包，若对端断开返回 0 则立刻抛 IOException）。</summary>
    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (n == 0)
                throw new IOException("对端 Modbus TCP 服务器主动断开了连接（ReadAsync 返回 0）。");
            offset += n;
        }
    }

    private void DisconnectInternal()
    {
        _isConnected = false;
        try { _nmodbusMaster?.Dispose(); } catch { }
        try { _stream?.Dispose(); } catch { }
        try { _tcpClient?.Close(); } catch { }
        _nmodbusMaster = null;
        _stream = null;
        _tcpClient = null;
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("Modbus TCP 尚未连接，请先点击【连接】。");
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
