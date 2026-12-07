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

/// <summary>
/// 阶段 07 核心通信服务：基于 MQTTnet 5.0.1.1416 实现工业 MQTT 客户端。
///
/// 核心实战能力：
///   1. Broker 连接、ClientId、账号密码认证、LWT（遗嘱消息）配置；
///   2. Topic 订阅（支持 + 单层通配符 / # 多层通配符）+ 记住订阅清单，断线重连后自动恢复所有订阅！
///   3. JSON 发布（QoS 0 最多一次 / QoS 1 至少一次 / QoS 2 恰好一次 + Retain 保留消息）；
///   4. ★【指令回执闭环】：下发含 commandId 的控制指令，用 ConcurrentDictionary<string, TaskCompletionSource<string>>
///      挂起等待设备回执主题中匹配的 commandId，并支持超时控制！
///   5. 断线自动重连（DisconnectedAsync 事件触发 3 秒退避重连 + 自动恢复订阅）。
/// </summary>
public sealed class MqttService : IDisposable
{
    private readonly MqttClientFactory _factory = new();
    private IMqttClient? _client;
    private MqttConnectOptionsDto? _lastOptions;
    private MqttClientOptions? _builtOptions;
    private CancellationTokenSource? _reconnectCts;

    // 记住所有用户订阅过的 Topic 及 QoS，断线重连成功后自动重新订阅（工业必做细节！）
    private readonly ConcurrentDictionary<string, MqttQualityOfServiceLevel> _subscribedTopics = new();

    // ★ 指令回执匹配表：Key = commandId，Value = 等待该回执的 TaskCompletionSource 遥控器！
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _pendingAcks = new();

    private volatile bool _manualDisconnect;
    private bool _disposed;

    public bool IsConnected => _client is { IsConnected: true };

    public event Action<bool, string>? ConnectionStateChanged;
    public event Action<string, string, MqttQualityOfServiceLevel>? MessageReceived;
    public event Action<string, string, string, string>? LogGenerated;

    /// <summary>连接到 MQTT Broker（支持配合本地 Docker Mosquitto + MQTTX / Simulator[6] 联调）。</summary>
    public async Task ConnectAsync(MqttConnectOptionsDto options, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await DisconnectAsync().ConfigureAwait(false);

        _manualDisconnect = false;
        _lastOptions = options;
        _reconnectCts = new CancellationTokenSource();

        IMqttClient client = _factory.CreateMqttClient();

        // 挂载消息到达回调（后台线程触发）
        client.ApplicationMessageReceivedAsync += OnApplicationMessageReceivedAsync;
        // 挂载断线回调（自动触发退避重连与恢复订阅）
        client.DisconnectedAsync += OnDisconnectedAsync;

        var builder = _factory.CreateClientOptionsBuilder()
            .WithTcpServer(options.BrokerHost, options.BrokerPort)
            .WithClientId(string.IsNullOrWhiteSpace(options.ClientId) ? $"CommTool_{Guid.NewGuid():N}" : options.ClientId.Trim())
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(15))
            .WithCleanSession();

        if (!string.IsNullOrWhiteSpace(options.Username))
        {
            builder.WithCredentials(options.Username.Trim(), options.Password ?? string.Empty);
        }

        // 配置 LWT 遗嘱消息：一旦本客户端断电/进程崩溃未正常发 DISCONNECT，Broker 会代发此消息告知全网“上位机离线”
        if (!string.IsNullOrWhiteSpace(options.WillTopic))
        {
            builder
                .WithWillTopic(options.WillTopic.Trim())
                .WithWillPayload(options.WillPayload)
                .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .WithWillRetain(true);
        }

        MqttClientOptions mqttOptions = builder.Build();
        _builtOptions = mqttOptions;

        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(5000);

        var result = await client.ConnectAsync(mqttOptions, timeoutCts.Token).ConfigureAwait(false);
        sw.Stop();

        if (result.ResultCode != MqttClientConnectResultCode.Success)
        {
            client.Dispose();
            throw new InvalidOperationException($"Broker 拒绝连接，ResultCode={result.ResultCode}");
        }

        _client = client;
        EmitLog("SYS", $"{sw.ElapsedMilliseconds} ms", $"MQTT Broker 连接成功：{options.BrokerHost}:{options.BrokerPort} (ClientId={options.ClientId})", $"LWT={options.WillTopic}");
        ConnectionStateChanged?.Invoke(true, $"已连 {options.BrokerHost}:{options.BrokerPort}");

        // 上线后主动发一条 Retain 在线声明（与 LWT 离线遗嘱形成完整在线状态闭环！）
        if (!string.IsNullOrWhiteSpace(options.WillTopic))
        {
            await PublishAsync(options.WillTopic.Trim(), "{\"client\":\"CommTool\",\"online\":true}", MqttQualityOfServiceLevel.AtLeastOnce, retain: true, ct).ConfigureAwait(false);
        }
    }

    /// <summary>主动断开 MQTT Broker 连接（不触发自动重连）。</summary>
    public async Task DisconnectAsync()
    {
        _manualDisconnect = true;

        if (_reconnectCts is not null)
        {
            try { await _reconnectCts.CancelAsync().ConfigureAwait(false); } catch { }
            _reconnectCts.Dispose();
            _reconnectCts = null;
        }

        // 取消所有挂起的指令回执等待
        foreach (var kv in _pendingAcks)
        {
            if (_pendingAcks.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetException(new InvalidOperationException("MQTT 已断开连接，取消等待回执。"));
            }
        }

        var client = _client;
        _client = null;
        if (client is not null)
        {
            client.ApplicationMessageReceivedAsync -= OnApplicationMessageReceivedAsync;
            client.DisconnectedAsync -= OnDisconnectedAsync;
            try
            {
                if (client.IsConnected)
                {
                    await client.DisconnectAsync().ConfigureAwait(false);
                }
            }
            catch { }
            client.Dispose();
            EmitLog("SYS", "0 ms", "MQTT 客户端已断开连接。", "-");
        }

        ConnectionStateChanged?.Invoke(false, "未连接");
    }

    /// <summary>订阅 Topic（支持 + 单级通配符与 # 多级通配符），并记入恢复清单。</summary>
    public async Task SubscribeAsync(string topic, MqttQualityOfServiceLevel qos = MqttQualityOfServiceLevel.AtLeastOnce, CancellationToken ct = default)
    {
        EnsureConnected();
        string cleanTopic = topic.Trim();

        var subOptions = _factory.CreateSubscribeOptionsBuilder()
            .WithTopicFilter(f => f.WithTopic(cleanTopic).WithQualityOfServiceLevel(qos))
            .Build();

        var sw = Stopwatch.StartNew();
        await _client!.SubscribeAsync(subOptions, ct).ConfigureAwait(false);
        sw.Stop();

        _subscribedTopics[cleanTopic] = qos;
        EmitLog("SYS", $"{sw.ElapsedMilliseconds} ms", $"订阅主题成功：{cleanTopic} ({qos})", cleanTopic);
    }

    /// <summary>发布 MQTT 消息（支持指定 QoS 0/1/2 与 Retain 保留标志）。</summary>
    public async Task PublishAsync(string topic, string payload, MqttQualityOfServiceLevel qos, bool retain, CancellationToken ct = default)
    {
        EnsureConnected();
        string cleanTopic = topic.Trim();

        var message = _factory.CreateApplicationMessageBuilder()
            .WithTopic(cleanTopic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(qos)
            .WithRetainFlag(retain)
            .Build();

        var sw = Stopwatch.StartNew();
        await _client!.PublishAsync(message, ct).ConfigureAwait(false);
        sw.Stop();

        EmitLog("TX", $"{sw.ElapsedMilliseconds} ms", $"发布成功 -> {cleanTopic} (QoS={(int)qos}, Retain={retain})", payload);
    }

    /// <summary>
    /// ★【工业 MQTT 指令闭环实战】：
    /// 下发一条携带 commandId 的 JSON 控制指令，并通过 ConcurrentDictionary + TaskCompletionSource
    /// 异步挂起等待设备在回执主题（如 factory/devices/+/ack）返回包含相同 commandId 的回执 JSON！
    /// </summary>
    public async Task<string> PublishCommandAndWaitAckAsync(
        string cmdTopic, string commandId, string jsonPayload,
        MqttQualityOfServiceLevel qos, int timeoutMs = 4000, CancellationToken ct = default)
    {
        EnsureConnected();

        // ① 创建 RunContinuationsAsynchronously 遥控器并在【发布之前】登记到 _pendingAcks！
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pendingAcks.TryAdd(commandId, tcs))
            throw new InvalidOperationException($"commandId={commandId} 已在等待中，请勿重复下发。");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
        using var reg = timeoutCts.Token.Register(() =>
        {
            tcs.TrySetException(new TimeoutException($"等待指令回执超时（commandId={commandId}，超过 {timeoutMs} ms 未收到匹配 ack）。"));
        });

        var sw = Stopwatch.StartNew();
        try
        {
            await PublishAsync(cmdTopic, jsonPayload, qos, retain: false, timeoutCts.Token).ConfigureAwait(false);

            // ② 挂起等待 OnApplicationMessageReceivedAsync 提取到相同 commandId 后调用 TrySetResult！
            string ackPayload = await tcs.Task.ConfigureAwait(false);
            sw.Stop();

            EmitLog("RX", $"{sw.ElapsedMilliseconds} ms", $"指令回执闭环匹配成功！commandId={commandId}", ackPayload);
            return ackPayload;
        }
        catch (TimeoutException ex)
        {
            sw.Stop();
            EmitLog("WARN", $"{sw.ElapsedMilliseconds} ms", ex.Message, commandId);
            throw;
        }
        finally
        {
            _pendingAcks.TryRemove(commandId, out _);
        }
    }

    /// <summary>MQTT 消息到达后台回调：既向界面广播消息，又自动检查 JSON 里是否带有正在等待的 commandId 回执！</summary>
    private Task OnApplicationMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        string topic = e.ApplicationMessage.Topic;
        string payload = e.ApplicationMessage.Payload.IsEmpty
            ? string.Empty
            : Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray());
        var qos = e.ApplicationMessage.QualityOfServiceLevel;

        EmitLog("RX", "-", $"收到主题消息 [{topic}] (QoS={(int)qos})", payload);

        // 尝试从 JSON Payload 中提取 commandId，若命中 _pendingAcks 则立刻按绿键唤醒等待中的指令任务！
        TryMatchPendingCommandAck(payload);

        MessageReceived?.Invoke(topic, payload, qos);
        return Task.CompletedTask;
    }

    private void TryMatchPendingCommandAck(string payload)
    {
        if (_pendingAcks.IsEmpty || string.IsNullOrWhiteSpace(payload))
            return;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.TryGetProperty("commandId", out var idProp))
            {
                string? cmdId = idProp.GetString();
                if (!string.IsNullOrWhiteSpace(cmdId) && _pendingAcks.TryRemove(cmdId, out var tcs))
                {
                    tcs.TrySetResult(payload);
                }
            }
        }
        catch
        {
            // 非 JSON 消息直接忽略回执匹配
        }
    }

    /// <summary>断线自动重连 + 自动恢复订阅清单（工业 MQTT 必备能力）。</summary>
    private async Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        if (_manualDisconnect || _disposed || _builtOptions is null || _client is null)
            return;

        EmitLog("WARN", "-", $"MQTT 与 Broker 意外断开（{e.Reason}），3 秒后自动重连并恢复订阅...", _lastOptions?.BrokerHost ?? "-");
        ConnectionStateChanged?.Invoke(false, "已断线，自动重连中...");

        var token = _reconnectCts?.Token ?? CancellationToken.None;
        while (!token.IsCancellationRequested && !_manualDisconnect && !_disposed)
        {
            try
            {
                await Task.Delay(3000, token).ConfigureAwait(false);
                if (_client is null || _client.IsConnected) break;

                var result = await _client.ConnectAsync(_builtOptions, token).ConfigureAwait(false);
                if (result.ResultCode == MqttClientConnectResultCode.Success)
                {
                    EmitLog("SYS", "0 ms", "MQTT 自动重连成功！开始自动恢复所有历史订阅主题...", _lastOptions?.BrokerHost ?? "-");
                    ConnectionStateChanged?.Invoke(true, $"已连 {_lastOptions?.BrokerHost}:{_lastOptions?.BrokerPort}");

                    // 断线重连后逐一恢复订阅（CleanSession=true 时 Broker 不会帮你记住旧订阅！）
                    foreach (var kv in _subscribedTopics)
                    {
                        await SubscribeAsync(kv.Key, kv.Value, token).ConfigureAwait(false);
                    }
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                EmitLog("WARN", "-", $"MQTT 自动重连失败，3 秒后重试：{ex.Message}", _lastOptions?.BrokerHost ?? "-");
            }
        }
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("MQTT 尚未连接 Broker，请先点击【连接 Broker】。");
    }

    private void EmitLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        LogGenerated?.Invoke(direction, elapsedMs, message, rawFrame);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { DisconnectAsync().GetAwaiter().GetResult(); } catch { }
    }
}
