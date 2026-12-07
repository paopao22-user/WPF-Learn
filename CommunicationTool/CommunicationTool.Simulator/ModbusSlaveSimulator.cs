using System.Buffers.Binary;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using NModbus;
using NModbus.IO;

namespace CommunicationTool.Simulator;

/// <summary>
/// 阶段 04 / 05 配套内置 Modbus 从站模拟器（除 MThings / Modbus Slave 之外的零配置一键替代方案！）：
///   - RunTcpSlaveAsync：监听 127.0.0.1:502，预置 Float32=36.5 (ABCD @ 40001~40002)、UInt16=1500 (@40003)、Int16=1000 (@40004)
///   - RunRtuSlaveAsync：绑定虚拟串口 COM2 (9600-8-N-1)，站号 1，预置线圈和保持寄存器！
/// </summary>
internal static class ModbusSlaveSimulator
{
    private sealed class SimSerialResource(SerialPort port) : IStreamResource
    {
        public int InfiniteTimeout => SerialPort.InfiniteTimeout;
        public int ReadTimeout { get => port.ReadTimeout; set => port.ReadTimeout = value; }
        public int WriteTimeout { get => port.WriteTimeout; set => port.WriteTimeout = value; }
        public void DiscardInBuffer() => port.DiscardInBuffer();
        public int Read(byte[] buffer, int offset, int count) => port.Read(buffer, offset, count);
        public void Write(byte[] buffer, int offset, int count) => port.Write(buffer, offset, count);
        public void Dispose() { }
    }

    public static async Task RunTcpSlaveAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 05] 内置 Modbus TCP 从站模拟器 (NModbus Slave)");
        Console.WriteLine("============================================================");

        Console.Write("请输入监听端口（直接回车默认 502）：");
        string? portText = Console.ReadLine()?.Trim();
        int port = int.TryParse(portText, out int p) ? p : 502;

        var listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            listener.Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[错误] 监听 127.0.0.1:{port} 失败（可能已被 MThings/Modbus Slave 占用）：{ex.Message}");
            Console.WriteLine("按任意键返回...");
            Console.ReadKey(intercept: true);
            return;
        }

        var factory = new ModbusFactory();
        IModbusSlaveNetwork network = factory.CreateSlaveNetwork(listener);
        IModbusSlave slave = factory.CreateSlave(unitId: 1);
        SeedInitialRegisters(slave);
        network.AddSlave(slave);

        Console.WriteLine($"Modbus TCP 从站已启动：127.0.0.1:{port} (站号=1)");
        Console.WriteLine("预置寄存器数据（0-based 地址）：");
        Console.WriteLine("  地址 0~1 (40001~40002): Float32 (ABCD) = 36.50 ℃ (HEX: 42 12 00 00)");
        Console.WriteLine("  地址 2   (40003)      : UInt16         = 1500 RPM");
        Console.WriteLine("  地址 3   (40004)      : Int16          = 1000");
        Console.WriteLine("  地址 4~5 (40005~40006): Int32 (ABCD)   = 123456");
        Console.WriteLine("按 [U] 随机微调温度值，按 [Q] 停止并退出。");
        Console.WriteLine("------------------------------------------------------------");

        using var cts = new CancellationTokenSource();
        Task listenTask = network.ListenAsync(cts.Token);

        try
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.U)
                {
                    float newTemp = (float)Math.Round(35.0 + Random.Shared.NextDouble() * 4.0, 2);
                    WriteFloatAbcd(slave, 0, newTemp);
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] 已更新 40001~40002 模拟温度为 {newTemp:F2} ℃");
                }
                else if (key.Key == ConsoleKey.Q)
                {
                    cts.Cancel();
                    listener.Stop();
                    try { await listenTask; } catch { }
                    return;
                }
            }
        }
        finally
        {
            cts.Cancel();
            try { listener.Stop(); } catch { }
            network.Dispose();
        }
    }

    public static async Task RunRtuSlaveAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 04] 内置 Modbus RTU 串口从站模拟器 (NModbus Slave)");
        Console.WriteLine("============================================================");

        Console.Write("请输入从站串口号（直接回车默认 COM2，配对 WPF 的 COM1）：");
        string? portInput = Console.ReadLine()?.Trim();
        string portName = string.IsNullOrEmpty(portInput) ? "COM2" : portInput.ToUpperInvariant();

        using var serial = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One)
        {
            ReadTimeout = 1000,
            WriteTimeout = 1000,
            DtrEnable = true,
            RtsEnable = true
        };

        try
        {
            serial.Open();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[错误] 打开 {portName} 失败：{ex.Message}");
            Console.WriteLine("按任意键返回...");
            Console.ReadKey(intercept: true);
            return;
        }

        var factory = new ModbusFactory();
        IModbusSlaveNetwork network = factory.CreateRtuSlaveNetwork(new SimSerialResource(serial));
        IModbusSlave slave = factory.CreateSlave(unitId: 1);
        SeedInitialRegisters(slave);
        network.AddSlave(slave);

        Console.WriteLine($"Modbus RTU 从站已启动：{portName} (9600-8-N-1，站号=1)");
        Console.WriteLine("支持 01/02/03/04/05/06/0F/10 全部 8 种功能码！按 [Q] 退出并释放串口。");
        Console.WriteLine("------------------------------------------------------------");

        using var cts = new CancellationTokenSource();
        Task listenTask = network.ListenAsync(cts.Token);

        try
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Q)
                {
                    cts.Cancel();
                    serial.Close();
                    try { await listenTask; } catch { }
                    return;
                }
            }
        }
        finally
        {
            cts.Cancel();
            network.Dispose();
        }
    }

    private static void SeedInitialRegisters(IModbusSlave slave)
    {
        // 线圈 0..3: true, false, true, false
        slave.DataStore.CoilDiscretes.WritePoints(0, [true, false, true, false, true, false]);
        slave.DataStore.CoilInputs.WritePoints(0, [true, true, false, false, true, false]);

        // 保持寄存器：0~1 = Float32(36.5), 2 = 1500, 3 = 1000, 4~5 = Int32(123456)
        WriteFloatAbcd(slave, 0, 36.5f);
        slave.DataStore.HoldingRegisters.WritePoints(2, [1500, 1000, 0x0001, 0xE240]);
        slave.DataStore.InputRegisters.WritePoints(0, [62, 251, 365, 580, 1024, 2048]);
    }

    private static void WriteFloatAbcd(IModbusSlave slave, ushort startAddr, float value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteSingleBigEndian(bytes, value);
        ushort r0 = (ushort)((bytes[0] << 8) | bytes[1]);
        ushort r1 = (ushort)((bytes[2] << 8) | bytes[3]);
        slave.DataStore.HoldingRegisters.WritePoints(startAddr, [r0, r1]);
    }
}
