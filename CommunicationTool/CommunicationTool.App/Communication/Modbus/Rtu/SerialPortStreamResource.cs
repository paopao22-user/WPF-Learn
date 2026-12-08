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
