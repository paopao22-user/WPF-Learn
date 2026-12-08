using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using NModbus;

namespace CommunicationTool.App.Services;

/// <summary>Modbus TCP 32 位数据（Int32 / Float32）的四种工业常见字节序。</summary>
public enum ModbusByteOrder
{
    /// <summary>大端（高字在前，高字节在前）：最标准，常见于西门子 / 欧姆龙。</summary>
    ABCD,

    /// <summary>大端字内字节交换。</summary>
    BADC,

    /// <summary>小端字交换（低字在前，字内高字节在前）：最常见于汇川 / 三菱 / 施耐德部分模块。</summary>
    CDAB,

    /// <summary>纯小端（低字在前，低字节在前）。</summary>
    DCBA
}
