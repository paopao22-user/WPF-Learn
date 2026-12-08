namespace CommunicationTool.App.Protocols.Framing;

// 只负责定界符分帧，不依赖串口、Socket 或 WPF。
public sealed class DelimiterFramer
{
    public const int MaxBufferBytes = 64 * 1024;
    private byte[] _delimiterBytes = "\r\n"u8.ToArray();
    private readonly List<byte> _receiveBuffer = new(1024);
    private readonly object _bufferLock = new();

    public void Reset(byte[] delimiterBytes)
    {
        lock (_bufferLock)
        {
            _delimiterBytes = delimiterBytes.ToArray();
            _receiveBuffer.Clear();
        }
    }

    public void Clear()
    {
        lock (_bufferLock) { _receiveBuffer.Clear(); }
    }

    public List<byte[]> Feed(byte[] incomingChunk, out bool bufferReset)
    {
        var frames = new List<byte[]>();
        bufferReset = false;

        lock (_bufferLock)
        {
            // 防护：若长时间收到无定界符的噪声字节导致缓冲溢出，则清空重来
            if (_receiveBuffer.Count + incomingChunk.Length > MaxBufferBytes)
            {
                _receiveBuffer.Clear();
                bufferReset = true;
            }

            _receiveBuffer.AddRange(incomingChunk);

            // 如果用户刻意清空了定界符，则将本次收到的直接视作一帧
            if (_delimiterBytes.Length == 0)
            {
                frames.Add(_receiveBuffer.ToArray());
                _receiveBuffer.Clear();
                return frames;
            }

            // while 循环很关键：一次 chunk 里可能“粘”着多条完整帧，必须一口气全部切完！
            while (true)
            {
                int delimiterIndex = FindSubSequence(_receiveBuffer, _delimiterBytes);
                if (delimiterIndex < 0)
                    break; // 剩余数据不足一帧（半包），留待下一次 DataReceived 拼齐

                // 提取定界符之前的纯业务负载字节
                byte[] frameBytes = _receiveBuffer.GetRange(0, delimiterIndex).ToArray();
                // 从缓冲区移除“业务负载 + 定界符”
                _receiveBuffer.RemoveRange(0, delimiterIndex + _delimiterBytes.Length);

                if (frameBytes.Length > 0)
                {
                    frames.Add(frameBytes);
                }
            }
        }

        return frames;
    }

    /// <summary>
    /// 在字节列表中查找指定子序列（如 0x0D 0x0A）首次出现的索引，找不到返回 -1。
    /// </summary>
    private static int FindSubSequence(List<byte> source, byte[] pattern)
    {
        if (pattern.Length == 0 || source.Count < pattern.Length)
            return -1;

        int limit = source.Count - pattern.Length;
        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (source[i + j] != pattern[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
                return i;
        }

        return -1;
    }
}
