using CommunicationTool.App.Protocols.Converters;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// 通用 TCP 字节流分帧器：
///   - 发前调用静态方法 EncodeFrame(...) 给业务文本“穿外壳”（加 \r\n、补齐 16 字节、或加 2 字节大端长度头）
///   - 收后调用实例方法 Feed(...) 把从网线读到的碎字节攒进 _buffer，按规矩循环“剥外壳”切出完整帧
///
/// 重要原则：每一条独立的 TCP 连接必须 new 一个自己专属的 TcpStreamFramer，绝对禁止多客户端共用同一个 _buffer！
/// </summary>
public sealed class TcpStreamFramer
{
    private const int MaxBufferBytes = 128 * 1024;               // 128KB 内存熔断上限，防异常脏数据撑爆内存(OOM)
    private static readonly byte[] CrLf = "\r\n"u8.ToArray();    // 定界符 \r\n 对应的两个字节：[0x0D, 0x0A]

    private readonly TcpFramingMode _mode;                       // 当前使用的分帧模式
    private readonly int _fixedLength;                           // 定长模式下的每帧字节数（默认 16）
    private readonly List<byte> _buffer = new(1024);             // 累积字节缓冲区：专门用来拼合“半包”数据

    public TcpStreamFramer(TcpFramingMode mode, int fixedLength = 16)
    {
        _mode = mode;
        _fixedLength = Math.Max(1, fixedLength);
    }

    /// <summary>
    /// 【发前封包】按当前分帧策略，把业务文本编码成可直接写入 NetworkStream 的字节数组。
    /// </summary>
    public static byte[] EncodeFrame(string text, TcpFramingMode mode, int fixedLength = 16)
    {
        // ① 先把用户在界面输入的转义字符 "\\r\\n" 还原成真正的回车换行控制符
        string clean = ByteTextConverter.UnescapeControlChars(text);

        // ② 模式 1（定界符分帧）：确保尾部一定以 \r\n 结尾，直接转 UTF-8 字节发出
        if (mode == TcpFramingMode.Delimiter)
        {
            if (!clean.EndsWith("\r\n", StringComparison.Ordinal))
            {
                clean += "\r\n";
            }
            return Encoding.UTF8.GetBytes(clean);
        }

        // ③ 模式 2 & 3（定长 / 长度头）：先去掉界面输入框里可能多带的尾随换行，保留纯净业务正文
        clean = clean.TrimEnd('\r', '\n');
        byte[] body = Encoding.UTF8.GetBytes(clean);

        // ④ 模式 2（定长分帧）：分配固定 16 字节，先全填空格(0x20)，再把正文拷进去（不足右补空格，超长截断）
        if (mode == TcpFramingMode.FixedLength)
        {
            byte[] frame = new byte[fixedLength];
            Array.Fill(frame, (byte)' ');
            int copyLen = Math.Min(body.Length, fixedLength);
            Array.Copy(body, 0, frame, 0, copyLen);
            return frame;
        }

        // ⑤ 模式 3（2 字节大端长度头 + Body）：
        //    例如发送 "PING"(4字节) -> packet = [0x00, 0x04, 0x50, 0x49, 0x4E, 0x47]
        //    原理和你项目二 Modbus TCP 的 MBAP 长度字段完全一致，只是剥掉了事务号/协议号/站号，只留最精简的 2 字节大端长度！
        if (body.Length > ushort.MaxValue)
            throw new ArgumentException($"长度头分帧单帧最大支持 {ushort.MaxValue} 字节。");

        byte[] packet = new byte[2 + body.Length];
        // WriteUInt16BigEndian：把长度写成“大端网络字节序”（高字节放下标 0，低字节放下标 1）
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), (ushort)body.Length);
        body.CopyTo(packet, 2);
        return packet;
    }

    /// <summary>
    /// 【收后解包】把刚从 NetworkStream.ReadAsync 读到的一段原始字节喂进缓冲区，循环切出 0~N 条完整业务帧。
    /// 注意：参数用 ReadOnlySpan<byte>（只读内存切片），避免每次收包都重新 new byte[] 造成内存分配和 GC 压力！
    /// </summary>
    public List<string> Feed(ReadOnlySpan<byte> incoming)
    {
        var frames = new List<string>();

        // 熔断保护：如果对方协议选错导致缓冲区攒了 128KB 还没切出一帧，果断清空重来，防止内存泄漏
        if (_buffer.Count + incoming.Length > MaxBufferBytes)
        {
            _buffer.Clear();
        }

        // 把本次到达的新碎块逐字节追加到缓冲区末尾
        for (int i = 0; i < incoming.Length; i++)
        {
            _buffer.Add(incoming[i]);
        }

        // 按选定的分帧策略循环切帧
        switch (_mode)
        {
            case TcpFramingMode.Delimiter:
                ExtractByDelimiter(frames);
                break;

            case TcpFramingMode.FixedLength:
                ExtractByFixedLength(frames);
                break;

            case TcpFramingMode.LengthPrefixed:
                ExtractByLengthPrefix(frames);
                break;
        }

        return frames;
    }

    public void Clear() => _buffer.Clear();

    /// <summary>策略 1 解码：循环查找 \r\n，只要找到就切出一帧（while 保证一次收到多条粘包能全切净）。</summary>
    private void ExtractByDelimiter(List<string> frames)
    {
        while (true)
        {
            int idx = FindCrLf(_buffer);
            if (idx < 0) break; // 找不到 \r\n 说明剩下的是“半包”，原样留在 _buffer 等下一次收包拼齐

            byte[] payload = _buffer.GetRange(0, idx).ToArray();     // 切出 \r\n 之前的纯业务负载
            _buffer.RemoveRange(0, idx + CrLf.Length);               // 从头部移走“负载 + \r\n”，后面的粘包自动顶到下标 0

            if (payload.Length > 0)
            {
                frames.Add(Encoding.UTF8.GetString(payload));
            }
        }
    }

    /// <summary>策略 2 解码：只要缓冲区凑够 16 字节，就切出 1 帧并去掉右侧补齐的空格。</summary>
    private void ExtractByFixedLength(List<string> frames)
    {
        while (_buffer.Count >= _fixedLength)
        {
            byte[] payload = _buffer.GetRange(0, _fixedLength).ToArray();
            _buffer.RemoveRange(0, _fixedLength);
            frames.Add(Encoding.UTF8.GetString(payload).TrimEnd(' '));
        }
    }

    /// <summary>
    /// 策略 3 解码（2 字节大端长度头 + Body）：
    /// 两阶段半包判定：先确认凑够 2 字节头 -> 读出 bodyLen -> 再确认凑够 2 + bodyLen 整帧！
    /// </summary>
    private void ExtractByLengthPrefix(List<string> frames)
    {
        while (true)
        {
            // ① 阶段一半包判定：连 2 字节长度头都没凑齐（比如只来了 1 字节），立刻 break 等下一包
            if (_buffer.Count < 2)
                break;

            // ② 拼出大端无符号 16 位长度：高字节左移 8 位 或 低字节（例如 [0x00, 0x04] -> 4）
            ushort bodyLen = (ushort)((_buffer[0] << 8) | _buffer[1]);
            int totalFrameLen = 2 + bodyLen; // 整帧应有总字节数 = 2B 长度头 + bodyLen 字节正文

            // ③ 阶段二半包判定：长度头凑齐了，但正文 Body 还没收齐，原样保留（含前 2 字节头）等下一包！
            if (_buffer.Count < totalFrameLen)
                break;

            // ④ 凑齐整帧！跳过前 2 字节长度头，精确切出 bodyLen 字节正文，并从缓冲区移走整帧
            byte[] body = _buffer.GetRange(2, bodyLen).ToArray();
            _buffer.RemoveRange(0, totalFrameLen);
            frames.Add(Encoding.UTF8.GetString(body));
        }
    }

    /// <summary>在字节列表中查找 0x0D 0x0A (\r\n) 首次出现的位置，找不到返回 -1。</summary>
    private static int FindCrLf(List<byte> src)
    {
        for (int i = 0; i <= src.Count - 2; i++)
        {
            if (src[i] == CrLf[0] && src[i + 1] == CrLf[1])
                return i;
        }
        return -1;
    }
}
