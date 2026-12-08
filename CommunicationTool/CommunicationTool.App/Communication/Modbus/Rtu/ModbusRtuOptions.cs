using System.Diagnostics;
using System.IO.Ports;
using NModbus;
using NModbus.IO;

namespace CommunicationTool.App.Services;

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
