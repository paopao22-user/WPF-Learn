using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using NModbus;

namespace CommunicationTool.App.Services;

/// <summary>Modbus TCP 驱动实现方式（供对比学习“第三方库”与“手写协议帧”的职责区别）。</summary>
public enum ModbusTcpDriverKind
{
    /// <summary>方式一：使用 NModbus 第三方库（开发快，底层组帧/解析/校验全托管）。</summary>
    NModbusLibrary,

    /// <summary>方式二：基于原生 TcpClient + NetworkStream 手写 MBAP(7B) + PDU 协议帧（可控性最高，面试必杀技！）。</summary>
    HandwrittenTcp
}
