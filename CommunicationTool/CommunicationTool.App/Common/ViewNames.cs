namespace CommunicationTool.App.Common;

/// <summary>
/// Prism 导航视图名称常量定义（对应 9 个业务页面）。
/// 注册视图（RegisterForNavigation）与发起导航（RequestNavigate）统一引用这里的常量。
/// </summary>
public static class ViewNames
{
    public const string DeviceMonitorView = nameof(DeviceMonitorView);
    public const string SerialPortView = nameof(SerialPortView);
    public const string TcpView = nameof(TcpView);
    public const string UdpView = nameof(UdpView);
    public const string ModbusRtuView = nameof(ModbusRtuView);
    public const string ModbusTcpView = nameof(ModbusTcpView);
    public const string SiemensS7View = nameof(SiemensS7View);
    public const string MqttView = nameof(MqttView);
    public const string CommunicationLogView = nameof(CommunicationLogView);
}
