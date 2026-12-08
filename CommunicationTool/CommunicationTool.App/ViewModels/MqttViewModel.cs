using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using MQTTnet.Protocol;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 07 MQTT 通信页面 ViewModel：
/// 支持 Broker 连接（含 LWT 遗嘱）、通配符订阅（+/ #）、QoS/Retain JSON 发布、以及 commandId 指令回执闭环。
/// </summary>
public class MqttViewModel : BindableBase
{
    private const int MaxLogEntries = 220;

    private readonly MqttService _mqttService;
    private readonly IEventAggregator _eventAggregator;

    private bool _isConnected;
    private bool _isBusy;
    private string _statusText = "未连接";
    private string _brokerHost = "127.0.0.1";
    private int _brokerPort = 1883;
    private string _clientId = "CommTool_Wpf_Client01";
    private string _username = string.Empty;
    private string _lwtTopic = "factory/client/status";
    private string _subscribeTopic = "factory/devices/+/telemetry";
    private string _publishTopic = "factory/devices/temp01/cmd";
    private string _selectedQos = "QoS 1 (至少一次)";
    private bool _retainFlag;
    private string _publishPayload = "{\n  \"commandId\": \"CMD-20261207-01\",\n  \"targetTemp\": 38.5\n}";
    private string _lastAckStatus = "尚未下发闭环控制指令（提示：连上 Broker 后系统会自动订阅 factory/devices/+/ack 接收回执）";

    public MqttViewModel(MqttService mqttService, IEventAggregator eventAggregator)
    {
        _mqttService = mqttService;
        _eventAggregator = eventAggregator;

        QosOptions = new ObservableCollection<string>
        {
            "QoS 0 (最多一次)",
            "QoS 1 (至少一次)",
            "QoS 2 (恰好一次)"
        };

        SubscribedTopics = new ObservableCollection<MqttTopicItemModel>();
        Logs = new ObservableCollection<CommLogEntry>();

        ConnectCommand = new DelegateCommand(async () => await ConnectAsync(), () => !IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        DisconnectCommand = new DelegateCommand(async () => await DisconnectAsync(), () => IsConnected)
            .ObservesProperty(() => IsConnected);
        SubscribeCommand = new DelegateCommand(async () => await SubscribeAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        PublishCommand = new DelegateCommand(async () => await PublishAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        SendCommandWaitAckCommand = new DelegateCommand(async () => await SendCommandAndWaitAckAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        _mqttService.ConnectionStateChanged += OnConnectionStateChanged;
        _mqttService.MessageReceived += OnMessageReceived;
        _mqttService.LogGenerated += OnLogGenerated;

        IsConnected = _mqttService.IsConnected;
        AppendLog("SYS", "0 ms", "阶段 07 MQTT 已就绪（MQTTnet 5.0）：可连接本地 Mosquitto (127.0.0.1:1883)，配合 MQTTX 或 Simulator[6] 联调。", "127.0.0.1:1883");
    }

    public ObservableCollection<string> QosOptions { get; }
    public ObservableCollection<MqttTopicItemModel> SubscribedTopics { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand ConnectCommand { get; }
    public DelegateCommand DisconnectCommand { get; }
    public DelegateCommand SubscribeCommand { get; }
    public DelegateCommand PublishCommand { get; }
    public DelegateCommand SendCommandWaitAckCommand { get; }
    public DelegateCommand ClearLogsCommand { get; }

    public bool IsConnected { get => _isConnected; set => SetProperty(ref _isConnected, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public string BrokerHost { get => _brokerHost; set => SetProperty(ref _brokerHost, value); }
    public int BrokerPort { get => _brokerPort; set => SetProperty(ref _brokerPort, value); }
    public string ClientId { get => _clientId; set => SetProperty(ref _clientId, value); }
    public string Username { get => _username; set => SetProperty(ref _username, value); }
    public string LwtTopic { get => _lwtTopic; set => SetProperty(ref _lwtTopic, value); }
    public string SubscribeTopic { get => _subscribeTopic; set => SetProperty(ref _subscribeTopic, value); }
    public string PublishTopic { get => _publishTopic; set => SetProperty(ref _publishTopic, value); }
    public string SelectedQos { get => _selectedQos; set => SetProperty(ref _selectedQos, value); }
    public bool RetainFlag { get => _retainFlag; set => SetProperty(ref _retainFlag, value); }
    public string PublishPayload { get => _publishPayload; set => SetProperty(ref _publishPayload, value); }
    public string LastAckStatus { get => _lastAckStatus; set => SetProperty(ref _lastAckStatus, value); }

    private async Task ConnectAsync()
    {
        try
        {
            IsBusy = true;
            await _mqttService.ConnectAsync(new MqttConnectOptionsDto
            {
                BrokerHost = BrokerHost.Trim(),
                BrokerPort = BrokerPort,
                ClientId = ClientId.Trim(),
                Username = Username.Trim(),
                WillTopic = LwtTopic.Trim()
            });

            // 连接成功后自动订阅默认遥测主题和指令回执主题，开箱即用！
            await SubscribeInternalAsync("factory/devices/+/telemetry", MqttQualityOfServiceLevel.AtLeastOnce);
            await SubscribeInternalAsync("factory/devices/+/ack", MqttQualityOfServiceLevel.AtLeastOnce);
            await SubscribeInternalAsync("factory/devices/+/status", MqttQualityOfServiceLevel.AtLeastOnce);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"连接 MQTT Broker 失败：{ex.Message}（提示：请确认本地 Mosquitto 已启动在 1883 端口）", $"{BrokerHost}:{BrokerPort}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DisconnectAsync()
    {
        await _mqttService.DisconnectAsync();
    }

    private async Task SubscribeAsync()
    {
        try
        {
            IsBusy = true;
            await SubscribeInternalAsync(SubscribeTopic.Trim(), ParseQos(SelectedQos));
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"订阅主题失败：{ex.Message}", SubscribeTopic);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SubscribeInternalAsync(string topic, MqttQualityOfServiceLevel qos)
    {
        await _mqttService.SubscribeAsync(topic, qos);
        RunOnUiThread(() =>
        {
            if (SubscribedTopics.All(t => !string.Equals(t.Topic, topic, StringComparison.Ordinal)))
            {
                SubscribedTopics.Add(new MqttTopicItemModel
                {
                    Topic = topic,
                    QoS = $"QoS {(int)qos}",
                    ReceivedCount = 0,
                    LastPayload = "(已订阅，等待消息...)",
                    LastUpdated = DateTime.Now.ToString("HH:mm:ss")
                });
            }
        });
    }

    private async Task PublishAsync()
    {
        try
        {
            IsBusy = true;
            await _mqttService.PublishAsync(PublishTopic, PublishPayload, ParseQos(SelectedQos), RetainFlag);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"发布消息失败：{ex.Message}", PublishTopic);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SendCommandAndWaitAckAsync()
    {
        try
        {
            IsBusy = true;
            // 自动生成唯一 commandId 并注入 JSON（若用户原 JSON 中已有则自动刷新成新的唯一 ID 便于反复点测）
            string cmdId = $"CMD-{DateTime.Now:HHmmss}-{Random.Shared.Next(100, 999)}";
            string jsonToSend = BuildCommandJsonWithId(PublishPayload, cmdId);
            PublishPayload = jsonToSend;

            LastAckStatus = $"[{DateTime.Now:HH:mm:ss}] 已下发 {cmdId}，等待设备回执中（超时 4000ms）...";

            string ack = await _mqttService.PublishCommandAndWaitAckAsync(
                PublishTopic, cmdId, jsonToSend, ParseQos(SelectedQos), timeoutMs: 4000);

            LastAckStatus = $"[{DateTime.Now:HH:mm:ss}] 回执闭环成功！{cmdId} -> {ack}";
        }
        catch (TimeoutException ex)
        {
            LastAckStatus = $"[{DateTime.Now:HH:mm:ss}] 超时：{ex.Message}";
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"下发指令等待回执异常：{ex.Message}", PublishTopic);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string BuildCommandJsonWithId(string rawPayload, string cmdId)
    {
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(rawPayload) ?? new Dictionary<string, object>();
            dict["commandId"] = cmdId;
            return JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return JsonSerializer.Serialize(new { commandId = cmdId, raw = rawPayload }, new JsonSerializerOptions { WriteIndented = true });
        }
    }

    private static MqttQualityOfServiceLevel ParseQos(string text)
    {
        if (text.Contains("0", StringComparison.Ordinal)) return MqttQualityOfServiceLevel.AtMostOnce;
        if (text.Contains("2", StringComparison.Ordinal)) return MqttQualityOfServiceLevel.ExactlyOnce;
        return MqttQualityOfServiceLevel.AtLeastOnce;
    }

    private void OnConnectionStateChanged(bool connected, string status)
    {
        RunOnUiThread(() =>
        {
            IsConnected = connected;
            StatusText = status;
        });
    }

    private void OnMessageReceived(string topic, string payload, MqttQualityOfServiceLevel qos)
    {
        RunOnUiThread(() =>
        {
            // 优先匹配精确主题，否则匹配通配符主题，若都没有则新增一行展示
            int idx = -1;
            for (int i = 0; i < SubscribedTopics.Count; i++)
            {
                if (TopicMatches(SubscribedTopics[i].Topic, topic))
                {
                    idx = i;
                    break;
                }
            }

            if (idx >= 0)
            {
                var old = SubscribedTopics[idx];
                SubscribedTopics[idx] = new MqttTopicItemModel
                {
                    Topic = old.Topic,
                    QoS = $"QoS {(int)qos}",
                    ReceivedCount = old.ReceivedCount + 1,
                    LastPayload = $"[{topic}] {payload}",
                    LastUpdated = DateTime.Now.ToString("HH:mm:ss")
                };
            }
            else
            {
                SubscribedTopics.Insert(0, new MqttTopicItemModel
                {
                    Topic = topic,
                    QoS = $"QoS {(int)qos}",
                    ReceivedCount = 1,
                    LastPayload = payload,
                    LastUpdated = DateTime.Now.ToString("HH:mm:ss")
                });
            }
        });
    }

    /// <summary>简单 MQTT 主题通配符匹配（支持 + 单层与 # 多层）。</summary>
    private static bool TopicMatches(string filter, string topic)
    {
        if (filter == topic || filter == "#") return true;
        string[] fParts = filter.Split('/');
        string[] tParts = topic.Split('/');
        for (int i = 0; i < fParts.Length; i++)
        {
            if (fParts[i] == "#") return true;
            if (i >= tParts.Length) return false;
            if (fParts[i] != "+" && fParts[i] != tParts[i]) return false;
        }
        return fParts.Length == tParts.Length;
    }

    private void OnLogGenerated(string direction, string elapsedMs, string message, string rawFrame)
    {
        RunOnUiThread(() => AppendLog(direction, elapsedMs, message, rawFrame, publishGlobally: false));
    }

    private void AppendLog(string direction, string elapsedMs, string message, string rawFrame, bool publishGlobally = true)
    {
        var entry = new CommLogEntry
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Protocol = "MQTT",
            Direction = direction,
            ElapsedMs = elapsedMs,
            Message = message,
            RawFrame = rawFrame
        };
        Logs.Insert(0, entry);
        while (Logs.Count > MaxLogEntries) Logs.RemoveAt(Logs.Count - 1);
        if (publishGlobally)
            _eventAggregator.GetEvent<CommLogPublishedEvent>().Publish(entry);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) { action(); return; }
        dispatcher.BeginInvoke(action);
    }
}
