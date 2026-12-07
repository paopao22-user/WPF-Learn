using MaterialDesignThemes.Wpf;

namespace CommunicationTool.App.Models;

/// <summary>左侧导航菜单项模型。</summary>
public class NavMenuItem
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string ViewName { get; set; } = string.Empty;
    public PackIconKind Icon { get; set; } = PackIconKind.CircleOutline;
    public string StageTag { get; set; } = string.Empty;
}

/// <summary>通信收发与状态日志条目模型（用于底部日志区与全局通信日志页）。</summary>
public class CommLogEntry
{
    public string Timestamp { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    /// <summary>TX / RX / SYS / WARN / ERR</summary>
    public string Direction { get; set; } = "SYS";
    public string ElapsedMs { get; set; } = "-";
    public string Message { get; set; } = string.Empty;
    public string RawFrame { get; set; } = string.Empty;
}

/// <summary>综合设备监控首页的工业设备卡片模型。</summary>
public class DeviceCardModel
{
    public string DeviceName { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string CurrentValue { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public bool IsOnline { get; set; }
    public string LastHeartbeat { get; set; } = string.Empty;
    public int RetryCount { get; set; }
}

/// <summary>Modbus 寄存器 / 线圈数据展示行模型。</summary>
public class RegisterItemModel
{
    public string Address { get; set; } = string.Empty;
    public string PointName { get; set; } = string.Empty;
    public string FunctionCode { get; set; } = string.Empty;
    public string DataType { get; set; } = "UInt16";
    public string ByteOrder { get; set; } = "ABCD";
    public string RawHex { get; set; } = string.Empty;
    public string RawValue { get; set; } = string.Empty;
    public double Scale { get; set; } = 1.0;
    public double Offset { get; set; } = 0.0;
    public string EngineeringValue { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
}

/// <summary>西门子 S7 点位监控展示模型。</summary>
public class S7TagItemModel
{
    public string Address { get; set; } = string.Empty;
    public string Area { get; set; } = "DB";
    public string DataType { get; set; } = "Real";
    public string Description { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Quality { get; set; } = "Good (演示)";
}

/// <summary>MQTT 订阅主题条目模型。</summary>
public class MqttTopicItemModel
{
    public string Topic { get; set; } = string.Empty;
    public string QoS { get; set; } = "QoS 1";
    public int ReceivedCount { get; set; }
    public string LastPayload { get; set; } = string.Empty;
    public string LastUpdated { get; set; } = string.Empty;
}

/// <summary>TCP 服务端在线客户端列表模型。</summary>
public class TcpClientItemModel
{
    public string ClientId { get; set; } = string.Empty;
    public string RemoteEndpoint { get; set; } = string.Empty;
    public string ConnectedTime { get; set; } = string.Empty;
    public string LastFrame { get; set; } = string.Empty;
    public bool IsOnline { get; set; } = true;
}
