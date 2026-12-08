using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using NModbus;

namespace CommunicationTool.App.Services;

/// <summary>Modbus TCP 连接参数。</summary>
public sealed class ModbusTcpOptions
{
    public ModbusTcpDriverKind DriverKind { get; init; } = ModbusTcpDriverKind.NModbusLibrary;
    public string IpAddress { get; init; } = "127.0.0.1";
    public int Port { get; init; } = 502;
    public byte SlaveId { get; init; } = 1;
    public int TimeoutMs { get; init; } = 2000;
}
