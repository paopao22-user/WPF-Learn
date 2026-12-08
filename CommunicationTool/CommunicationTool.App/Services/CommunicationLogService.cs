using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using Prism.Events;

namespace CommunicationTool.App.Services;

// 应用级通信日志桥接器，不依赖任何页面是否创建。
public sealed class CommunicationLogService : IDisposable
{
    private readonly IEventAggregator _eventAggregator;
    private readonly List<Action> _unsubscribe = new();

    public CommunicationLogService(
        IEventAggregator eventAggregator,
        SerialPortService serialPort,
        TcpService tcp,
        UdpService udp,
        ModbusRtuService modbusRtu,
        ModbusTcpService modbusTcp,
        SiemensS7Service siemensS7,
        MqttService mqtt)
    {
        _eventAggregator = eventAggregator;
        Action<string, string, string, string> serialPortHandler = (direction, elapsed, message, raw) => Publish("Serial", direction, elapsed, message, raw);
        serialPort.LogGenerated += serialPortHandler;
        _unsubscribe.Add(() => serialPort.LogGenerated -= serialPortHandler);

        Action<string, string, string, string> tcpHandler = (direction, elapsed, message, raw) => Publish("TCP", direction, elapsed, message, raw);
        tcp.LogGenerated += tcpHandler;
        _unsubscribe.Add(() => tcp.LogGenerated -= tcpHandler);

        Action<string, string, string, string> udpHandler = (direction, elapsed, message, raw) => Publish("UDP", direction, elapsed, message, raw);
        udp.LogGenerated += udpHandler;
        _unsubscribe.Add(() => udp.LogGenerated -= udpHandler);

        Action<string, string, string, string> modbusRtuHandler = (direction, elapsed, message, raw) => Publish("ModbusRTU", direction, elapsed, message, raw);
        modbusRtu.LogGenerated += modbusRtuHandler;
        _unsubscribe.Add(() => modbusRtu.LogGenerated -= modbusRtuHandler);

        Action<string, string, string, string> modbusTcpHandler = (direction, elapsed, message, raw) => Publish("ModbusTCP", direction, elapsed, message, raw);
        modbusTcp.LogGenerated += modbusTcpHandler;
        _unsubscribe.Add(() => modbusTcp.LogGenerated -= modbusTcpHandler);

        Action<string, string, string, string> siemensS7Handler = (direction, elapsed, message, raw) => Publish("SiemensS7", direction, elapsed, message, raw);
        siemensS7.LogGenerated += siemensS7Handler;
        _unsubscribe.Add(() => siemensS7.LogGenerated -= siemensS7Handler);

        Action<string, string, string, string> mqttHandler = (direction, elapsed, message, raw) => Publish("MQTT", direction, elapsed, message, raw);
        mqtt.LogGenerated += mqttHandler;
        _unsubscribe.Add(() => mqtt.LogGenerated -= mqttHandler);
    }

    private void Publish(string protocol, string direction, string elapsed, string message, string raw)
    {
        var entry = new CommLogEntry
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Protocol = protocol,
            Direction = direction,
            ElapsedMs = elapsed,
            Message = message,
            RawFrame = raw
        };
        _eventAggregator.GetEvent<CommLogPublishedEvent>().Publish(entry);
    }

    public void Dispose()
    {
        foreach (var unsubscribe in _unsubscribe) unsubscribe();
        _unsubscribe.Clear();
    }
}
