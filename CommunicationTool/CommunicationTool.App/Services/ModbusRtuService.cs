using System.Diagnostics;
using System.IO.Ports;
using NModbus;
using NModbus.IO;

namespace CommunicationTool.App.Services;

/// <summary>
/// NModbus 串口流适配器：把 .NET 的 System.IO.Ports.SerialPort 包装成 NModbus 认识的 IStreamResource。
/// 为什么自己写这 30 行适配器？
///   1. NModbus 3.x 核心包为了跨平台解耦，不直接强依赖 SerialPort，只认 IStreamResource 接口；
///   2. 自己实现一次后，你还能顺便理解工业库常见的“适配器模式（Adapter Pattern）”，而且零额外依赖！
/// </summary>
internal sealed class SerialPortStreamResource : IStreamResource
{
    private readonly SerialPort _serialPort;

    public SerialPortStreamResource(SerialPort serialPort)
    {
        _serialPort = serialPort;
    }

    public int InfiniteTimeout => SerialPort.InfiniteTimeout;

    public int ReadTimeout
    {
        get => _serialPort.ReadTimeout;
        set => _serialPort.ReadTimeout = value;
    }

    public int WriteTimeout
    {
        get => _serialPort.WriteTimeout;
        set => _serialPort.WriteTimeout = value;
    }

    public void DiscardInBuffer() => _serialPort.DiscardInBuffer();
    public int Read(byte[] buffer, int offset, int count) => _serialPort.Read(buffer, offset, count);
    public void Write(byte[] buffer, int offset, int count) => _serialPort.Write(buffer, offset, count);

    public void Dispose()
    {
        // SerialPort 生命周期由外层 ModbusRtuService 统一释放，这里不重复 Dispose
    }
}

/// <summary>
/// Modbus RTU 连接配置参数。
/// </summary>
public sealed class ModbusRtuOptions
{
    public string PortName { get; init; } = "COM1";
    public int BaudRate { get; init; } = 9600;
    public int DataBits { get; init; } = 8;
    public Parity Parity { get; init; } = Parity.None;
    public StopBits StopBits { get; init; } = StopBits.One;
    public int TimeoutMs { get; init; } = 1500;
}

/// <summary>
/// 阶段 04 核心通信服务：基于 NModbus 3.0.83 + System.IO.Ports.SerialPort 实现 Modbus RTU 主站。
///
/// 覆盖全部 8 种标准十六进制功能码：
///   - 01 (0x01): 读线圈 (Read Coils，可读可写布尔位)
///   - 02 (0x02): 读离散输入 (Read Discrete Inputs，只读布尔位)
///   - 03 (0x03): 读保持寄存器 (Read Holding Registers，可读可写 16 位寄存器，最常用！)
///   - 04 (0x04): 读输入寄存器 (Read Input Registers，只读 16 位模拟量输入)
///   - 05 (0x05): 写单个线圈 (Write Single Coil)
///   - 06 (0x06): 写单个保持寄存器 (Write Single Register)
///   - 0F (0x0F): 写多个线圈 (Write Multiple Coils)
///   - 10 (0x10): 写多个保持寄存器 (Write Multiple Registers)
///
/// RS-485 工业总线核心原则：
///   RS-485 是一主多从半双工总线（一根两芯线串联多个不同站号从站），同一时刻只能有一个设备说话！
///   因此必须用 SemaphoreSlim(1, 1) 严格串行化所有主站读写，并在多站轮询相邻请求间留出 30~50ms 总线切换间隔！
/// </summary>
public sealed class ModbusRtuService : IDisposable
{
    private SerialPort? _serialPort;
    private IModbusSerialMaster? _master;
    private readonly SemaphoreSlim _busLock = new(1, 1); // ★ RS-485 半双工总线互斥锁（一次只准发一笔 RTU 问答）
    private bool _disposed;

    public bool IsConnected => _serialPort is { IsOpen: true } && _master is not null;

    public event Action<bool, string>? ConnectionStateChanged;
    public event Action<string, string, string, string>? LogGenerated;

    /// <summary>打开串口并创建 NModbus RTU 主站。</summary>
    public void Connect(ModbusRtuOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Disconnect();

        var port = new SerialPort
        {
            PortName = options.PortName,
            BaudRate = options.BaudRate,
            DataBits = options.DataBits,
            Parity = options.Parity,
            StopBits = options.StopBits,
            ReadTimeout = options.TimeoutMs,
            WriteTimeout = options.TimeoutMs,
            DtrEnable = true,
            RtsEnable = true
        };

        try
        {
            port.Open();

            // 通过 NModbus 的 ModbusFactory 创建 RTU 主站（内部自动处理 CRC-16 校验与 3.5 字符静默帧间隔）
            var factory = new ModbusFactory();
            var adapter = new SerialPortStreamResource(port);
            IModbusSerialMaster master = factory.CreateRtuMaster(adapter);
            master.Transport.ReadTimeout = options.TimeoutMs;
            master.Transport.WriteTimeout = options.TimeoutMs;
            master.Transport.Retries = 1;

            _serialPort = port;
            _master = master;

            string info = $"{options.PortName} ({options.BaudRate}-{options.DataBits}-{options.Parity}-{options.StopBits})";
            EmitLog("SYS", "0 ms", $"Modbus RTU 主站已打开：{info}", options.PortName);
            ConnectionStateChanged?.Invoke(true, $"RTU已连 {options.PortName}");
        }
        catch
        {
            port.Dispose();
            throw;
        }
    }

    /// <summary>关闭 RTU 主站并释放串口。</summary>
    public void Disconnect()
    {
        var master = _master;
        var port = _serialPort;
        _master = null;
        _serialPort = null;

        try { master?.Dispose(); } catch { }
        if (port is not null)
        {
            string name = port.PortName;
            try { if (port.IsOpen) port.Close(); } catch { }
            port.Dispose();
            EmitLog("SYS", "0 ms", $"Modbus RTU 主站已关闭：{name}", name);
        }

        ConnectionStateChanged?.Invoke(false, "未连接");
    }

    // ==================== 4 个读功能码（01 / 02 / 03 / 04） ====================

    public Task<bool[]> ReadCoilsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken ct = default)
        => ExecuteBusAsync("01", slaveId, startAddress, count, m => m.ReadCoils(slaveId, startAddress, count), ct);

    public Task<bool[]> ReadInputsAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken ct = default)
        => ExecuteBusAsync("02", slaveId, startAddress, count, m => m.ReadInputs(slaveId, startAddress, count), ct);

    public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken ct = default)
        => ExecuteBusAsync("03", slaveId, startAddress, count, m => m.ReadHoldingRegisters(slaveId, startAddress, count), ct);

    public Task<ushort[]> ReadInputRegistersAsync(byte slaveId, ushort startAddress, ushort count, CancellationToken ct = default)
        => ExecuteBusAsync("04", slaveId, startAddress, count, m => m.ReadInputRegisters(slaveId, startAddress, count), ct);

    // ==================== 4 个写功能码（05 / 06 / 0F / 10） ====================

    public Task WriteSingleCoilAsync(byte slaveId, ushort address, bool value, CancellationToken ct = default)
        => ExecuteBusWriteAsync("05", slaveId, address, value ? "ON (0xFF00)" : "OFF (0x0000)",
            m => m.WriteSingleCoil(slaveId, address, value), ct);

    public Task WriteSingleRegisterAsync(byte slaveId, ushort address, ushort value, CancellationToken ct = default)
        => ExecuteBusWriteAsync("06", slaveId, address, value.ToString(),
            m => m.WriteSingleRegister(slaveId, address, value), ct);

    public Task WriteMultipleCoilsAsync(byte slaveId, ushort startAddress, bool[] values, CancellationToken ct = default)
        => ExecuteBusWriteAsync("0F", slaveId, startAddress, $"[{string.Join(",", values.Select(v => v ? "1" : "0"))}]",
            m => m.WriteMultipleCoils(slaveId, startAddress, values), ct);

    public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ushort[] values, CancellationToken ct = default)
        => ExecuteBusWriteAsync("10", slaveId, startAddress, $"[{string.Join(",", values)}]",
            m => m.WriteMultipleRegisters(slaveId, startAddress, values), ct);

    /// <summary>
    /// 统一串行执行 RTU 读请求：
    /// 用 SemaphoreSlim(1,1) 保证 RS-485 总线同一时刻只跑一笔请求，并用 Task.Run 避免同步串口 I/O 阻塞 WPF UI 线程！
    /// </summary>
    private async Task<T> ExecuteBusAsync<T>(
        string funcCodeHex, byte slaveId, ushort startAddr, ushort count,
        Func<IModbusSerialMaster, T> operation, CancellationToken ct)
    {
        EnsureConnected();

        // 构造教学用原始 RTU 请求帧（含低位在前的 CRC16 校验码），方便你在日志区直接对照标准报文！
        string txFrameHex = BuildReadRequestFrameHex(slaveId, Convert.ToByte(funcCodeHex, 16), startAddr, count);

        await _busLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var master = _master!;
            EmitLog("TX", "-", $"RTU 读请求：站号={slaveId}, 功能码=0x{funcCodeHex}, 起始={startAddr}, 数量={count}", txFrameHex);

            var sw = Stopwatch.StartNew();
            T result = await Task.Run(() => operation(master), ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"RTU 读成功：站号={slaveId}, 功能码=0x{funcCodeHex}, 返回 {count} 项", txFrameHex);
            return result;
        }
        finally
        {
            _busLock.Release();
        }
    }

    private async Task ExecuteBusWriteAsync(
        string funcCodeHex, byte slaveId, ushort startAddr, string valueSummary,
        Action<IModbusSerialMaster> operation, CancellationToken ct)
    {
        EnsureConnected();

        await _busLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            var master = _master!;
            EmitLog("TX", "-", $"RTU 写请求：站号={slaveId}, 功能码=0x{funcCodeHex}, 起始={startAddr}, 值={valueSummary}", $"Slave={slaveId} FC={funcCodeHex}");

            var sw = Stopwatch.StartNew();
            await Task.Run(() => operation(master), ct).ConfigureAwait(false);
            sw.Stop();

            EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"RTU 写成功：站号={slaveId}, 功能码=0x{funcCodeHex}, 起始={startAddr}", valueSummary);
        }
        finally
        {
            _busLock.Release();
        }
    }

    /// <summary>
    /// 标准 Modbus RTU 读请求报文拼装（教学对照用）：
    /// [1B 站号] + [1B 功能码] + [2B 大端起始地址] + [2B 大端数量] + [2B 小端 CRC-16] = 固定 8 字节！
    /// </summary>
    public static string BuildReadRequestFrameHex(byte slaveId, byte funcCode, ushort startAddress, ushort count)
    {
        byte[] frame = new byte[8];
        frame[0] = slaveId;
        frame[1] = funcCode;
        frame[2] = (byte)(startAddress >> 8);   // 地址高字节
        frame[3] = (byte)(startAddress & 0xFF); // 地址低字节
        frame[4] = (byte)(count >> 8);          // 数量高字节
        frame[5] = (byte)(count & 0xFF);        // 数量低字节

        ushort crc = ComputeModbusCrc16(frame.AsSpan(0, 6));
        // ★ Modbus RTU 经典细节：数据区是大端序，但末尾 2 字节 CRC-16 是【低字节在前，高字节在后（小端）】！
        frame[6] = (byte)(crc & 0xFF);
        frame[7] = (byte)(crc >> 8);

        return SerialPortService.FormatHex(frame);
    }

    /// <summary>经典 Modbus CRC-16 校验算法（初始值 0xFFFF，多项式 0xA001）。</summary>
    public static ushort ComputeModbusCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
            {
                if ((crc & 0x0001) != 0)
                {
                    crc >>= 1;
                    crc ^= 0xA001;
                }
                else
                {
                    crc >>= 1;
                }
            }
        }
        return crc;
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("Modbus RTU 主站尚未打开，请先打开串口连接。");
    }

    private void EmitLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        LogGenerated?.Invoke(direction, elapsedMs, message, rawFrame);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
        _busLock.Dispose();
    }
}
