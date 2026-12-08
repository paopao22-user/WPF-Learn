using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace CommunicationTool.App.Services;

/// <summary>
/// 串口打开参数配置对象（集中封装连接参数，避免 Open 方法出现七八个散乱参数）。
/// </summary>
public sealed class SerialPortOptions
{
    public string PortName { get; init; } = "COM1";
    public int BaudRate { get; init; } = 9600;
    public int DataBits { get; init; } = 8;
    public Parity Parity { get; init; } = Parity.None;
    public StopBits StopBits { get; init; } = StopBits.One;

    /// <summary>
    /// 分帧定界符，默认回车换行 "\r\n"（对应字节 0x0D 0x0A）。
    /// 支持在界面上以转义文本输入 "\\r\\n"，服务内部会自动还原为真实控制字符。
    /// </summary>
    public string Delimiter { get; init; } = "\r\n";

    public int ReadTimeoutMs { get; init; } = 1500;
    public int WriteTimeoutMs { get; init; } = 1500;
}
