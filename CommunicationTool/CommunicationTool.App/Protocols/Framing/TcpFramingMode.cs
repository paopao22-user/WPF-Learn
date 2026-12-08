using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// TCP 粘包/半包三种经典工业分帧策略。
/// 记住核心概念：TCP 是一根“无边界的裸水管”，它只运送连续字节流，
/// 所以应用层必须约定一种“切分消息边界的规矩”，下面就是工业现场最常用的 3 种规矩。
/// </summary>
public enum TcpFramingMode
{
    /// <summary>1. 定界符分帧（默认以 \r\n 结尾），常见于网络扫码枪、ASCII 文本仪器。</summary>
    Delimiter,

    /// <summary>2. 定长分帧（默认严格每 16 字节一帧），常见于固定结构体传感器或老式 PLC 自定义包。</summary>
    FixedLength,

    /// <summary>3. 长度头分帧（前 2 字节大端无符号长度 + 后面负载 Body），相当于简化版 Modbus MBAP，工业二进制协议最常用。</summary>
    LengthPrefixed
}
