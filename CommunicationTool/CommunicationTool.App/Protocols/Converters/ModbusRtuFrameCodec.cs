using CommunicationTool.App.Protocols.Converters;
using System.Diagnostics;
using System.IO.Ports;
using NModbus;
using NModbus.IO;

namespace CommunicationTool.App.Services;

public static class ModbusRtuFrameCodec
{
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

        return ByteTextConverter.FormatHex(frame);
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
}
