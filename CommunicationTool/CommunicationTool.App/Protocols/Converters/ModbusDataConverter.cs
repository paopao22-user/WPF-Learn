using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using NModbus;

namespace CommunicationTool.App.Services;

/// <summary>
/// 工业寄存器数据转换工具（Int16 / UInt16 / Int32 / Float32 + 四种字节序 + 工程值正反算）。
/// 工程值换算公式：
///   - 读取正算：EngineeringValue = RawValue * Scale + Offset
///   - 写入反算：RawValue = (EngineeringValue - Offset) / Scale
/// </summary>
public static class ModbusDataConverter
{
    /// <summary>
    /// 将两个 16 位寄存器 (reg0, reg1) 按指定字节序（ABCD/BADC/CDAB/DCBA）重排为标准大端 4 字节 [A, B, C, D]。
    /// 说明：单个寄存器 reg0 在 Modbus 线上天然是大端 [A, B]，reg1 是 [C, D]。
    /// </summary>
    public static byte[] ReorderToBigEndian4Bytes(ushort reg0, ushort reg1, ModbusByteOrder order)
    {
        byte a = (byte)(reg0 >> 8);
        byte b = (byte)(reg0 & 0xFF);
        byte c = (byte)(reg1 >> 8);
        byte d = (byte)(reg1 & 0xFF);

        return order switch
        {
            ModbusByteOrder.ABCD => [a, b, c, d],
            ModbusByteOrder.BADC => [b, a, d, c],
            ModbusByteOrder.CDAB => [c, d, a, b],
            ModbusByteOrder.DCBA => [d, c, b, a],
            _ => [a, b, c, d]
        };
    }

    /// <summary>逆向操作：将标准大端 4 字节 [A, B, C, D] 按目标设备字节序还原成待写入的两个寄存器 (reg0, reg1)。</summary>
    public static ushort[] FromBigEndian4Bytes(ReadOnlySpan<byte> abcd, ModbusByteOrder order)
    {
        byte a = abcd[0], b = abcd[1], c = abcd[2], d = abcd[3];

        byte[] wire = order switch
        {
            ModbusByteOrder.ABCD => [a, b, c, d],
            ModbusByteOrder.BADC => [b, a, d, c],
            ModbusByteOrder.CDAB => [c, d, a, b],
            ModbusByteOrder.DCBA => [d, c, b, a],
            _ => [a, b, c, d]
        };

        return
        [
            (ushort)((wire[0] << 8) | wire[1]),
            (ushort)((wire[2] << 8) | wire[3])
        ];
    }

    public static float DecodeFloat32(ushort reg0, ushort reg1, ModbusByteOrder order)
        => BinaryPrimitives.ReadSingleBigEndian(ReorderToBigEndian4Bytes(reg0, reg1, order));

    public static int DecodeInt32(ushort reg0, ushort reg1, ModbusByteOrder order)
        => BinaryPrimitives.ReadInt32BigEndian(ReorderToBigEndian4Bytes(reg0, reg1, order));

    public static ushort[] EncodeFloat32(float value, ModbusByteOrder order)
    {
        byte[] abcd = new byte[4];
        BinaryPrimitives.WriteSingleBigEndian(abcd, value);
        return FromBigEndian4Bytes(abcd, order);
    }

    public static ushort[] EncodeInt32(int value, ModbusByteOrder order)
    {
        byte[] abcd = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(abcd, value);
        return FromBigEndian4Bytes(abcd, order);
    }

    /// <summary>读取工程值正算：Raw * Scale + Offset。</summary>
    public static double ToEngineering(double raw, double scale, double offset) => raw * scale + offset;

    /// <summary>写入工程值反算：(Engineering - Offset) / Scale。</summary>
    public static double ToRaw(double engineering, double scale, double offset)
    {
        if (Math.Abs(scale) < 1e-12)
            throw new ArgumentException("工程值缩放系数 Scale 不能为 0。");
        return (engineering - offset) / scale;
    }
}
