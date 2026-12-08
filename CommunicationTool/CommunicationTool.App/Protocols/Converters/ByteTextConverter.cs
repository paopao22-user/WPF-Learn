using System.Text.RegularExpressions;

namespace CommunicationTool.App.Protocols.Converters;

public static class ByteTextConverter
{
    /// <summary>
    /// 将用户输入的文本中的转义符（\r、\n、\t）还原为真实控制字符。
    /// </summary>
    public static string UnescapeControlChars(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        return input
            .Replace("\\r", "\r", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\t", "\t", StringComparison.Ordinal);
    }

    /// <summary>
    /// 将空格或短横线分隔的 HEX 字符串解析为字节数组（如 "01 03 00 00" -> [0x01, 0x03, 0x00, 0x00]）。
    /// </summary>
    public static byte[] ParseHexString(string hexText)
    {
        if (string.IsNullOrWhiteSpace(hexText))
            throw new FormatException("HEX 发送内容不能为空。");

        string cleaned = Regex.Replace(hexText, @"[\s\-:,]+", string.Empty);
        if (cleaned.Length % 2 != 0)
            throw new FormatException($"HEX 字符串长度必须为偶数（当前有效字符数：{cleaned.Length}）。");

        byte[] result = new byte[cleaned.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            string byteHex = cleaned.Substring(i * 2, 2);
            if (!byte.TryParse(byteHex, System.Globalization.NumberStyles.HexNumber, null, out result[i]))
                throw new FormatException($"包含非法十六进制字节：\"{byteHex}\"。");
        }

        return result;
    }

    /// <summary>将字节数组格式化为大写空格分隔 HEX 字符串（如 "57 45 49 47 48 54"）。</summary>
    public static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return "(空)";

        return Convert.ToHexString(bytes)
            .Chunk(2)
            .Select(chars => new string(chars))
            .Aggregate((a, b) => $"{a} {b}");
    }
}
