using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Protocol;

namespace CommunicationTool.App.Services;

/// <summary>MQTT 客户端连接配置（含 LWT 遗嘱消息）。</summary>
public sealed class MqttConnectOptionsDto
{
    public string BrokerHost { get; init; } = "127.0.0.1";
    public int BrokerPort { get; init; } = 1883;
    public string ClientId { get; init; } = "CommTool_Wpf_Client01";
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    /// <summary>LWT（Last Will and Testament，遗嘱主题）：本客户端异常掉线时 Broker 会自动向此主题发布离线通知。</summary>
    public string WillTopic { get; init; } = "factory/client/status";
    public string WillPayload { get; init; } = "{\"client\":\"CommTool\",\"online\":false,\"reason\":\"LWT\"}";
}
