using System.Buffers;
using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Protocol;

namespace CommunicationTool.Simulator;

/// <summary>
/// 阶段 07 配套本地模拟器：MQTT 温湿度采集终端模拟器。
/// 连接本地 Mosquitto Broker (127.0.0.1:1883)：
///   1. 每 2 秒向 factory/devices/temp01/telemetry 上报温湿度 JSON；
///   2. 订阅 factory/devices/temp01/cmd，收到上位机带 commandId 的控制指令后，自动向 factory/devices/temp01/ack 回复回执，完成指令闭环！
/// </summary>
internal static class MqttDeviceSimulator
{
    public static async Task RunAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 07] MQTT 温湿度设备终端模拟器 (MqttDeviceSimulator)");
        Console.WriteLine("============================================================");

        Console.Write("请输入 Mosquitto Broker 地址（直接回车默认 127.0.0.1）：");
        string? hostInput = Console.ReadLine()?.Trim();
        string host = string.IsNullOrEmpty(hostInput) ? "127.0.0.1" : hostInput;

        var factory = new MqttClientFactory();
        using IMqttClient client = factory.CreateMqttClient();

        double targetTemp = 36.5;

        client.ApplicationMessageReceivedAsync += async e =>
        {
            string topic = e.ApplicationMessage.Topic;
            string payload = e.ApplicationMessage.Payload.IsEmpty
                ? string.Empty
                : Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray());

            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [RX 收到控制指令 {topic}] {payload}");

            // 提取 commandId 并回复 ack 回执，触发 WPF 上位机的 TaskCompletionSource 闭环唤醒！
            string cmdId = "UNKNOWN";
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.TryGetProperty("commandId", out var idProp))
                    cmdId = idProp.GetString() ?? cmdId;
                if (doc.RootElement.TryGetProperty("targetTemp", out var tempProp) && tempProp.TryGetDouble(out double t))
                    targetTemp = t;
            }
            catch { }

            await Task.Delay(40);
            string ackJson = JsonSerializer.Serialize(new
            {
                commandId = cmdId,
                device = "temp01",
                appliedTargetTemp = targetTemp,
                result = "OK"
            });

            var ackMsg = factory.CreateApplicationMessageBuilder()
                .WithTopic("factory/devices/temp01/ack")
                .WithPayload(ackJson)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build();

            await client.PublishAsync(ackMsg);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX 回复回执 factory/devices/temp01/ack] {ackJson}");
        };

        var options = factory.CreateClientOptionsBuilder()
            .WithTcpServer(host, 1883)
            .WithClientId("Sim_TempDevice_01")
            .WithWillTopic("factory/devices/temp01/status")
            .WithWillPayload("{\"device\":\"temp01\",\"online\":false,\"source\":\"LWT\"}")
            .WithWillRetain(true)
            .Build();

        try
        {
            await client.ConnectAsync(options);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[错误] 连接 Broker ({host}:1883) 失败：{ex.Message}");
            Console.WriteLine("提示：可用 Docker 一键启动 Mosquitto：docker run -it --rm -p 1883:1883 eclipse-mosquitto:2 mosquitto -c /mosquitto-no-auth.conf");
            Console.WriteLine("按任意键返回...");
            Console.ReadKey(intercept: true);
            return;
        }

        // 订阅控制指令主题
        var sub = factory.CreateSubscribeOptionsBuilder()
            .WithTopicFilter("factory/devices/temp01/cmd", MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
        await client.SubscribeAsync(sub);

        // 发布上线 Retain 消息
        await client.PublishAsync(factory.CreateApplicationMessageBuilder()
            .WithTopic("factory/devices/temp01/status")
            .WithPayload("{\"device\":\"temp01\",\"online\":true}")
            .WithRetainFlag(true)
            .Build());

        Console.WriteLine($"模拟终端已连上 {host}:1883，每 2 秒自动发布温湿度，并自动回复 commandId 控制回执！按 [Q] 退出。");
        Console.WriteLine("------------------------------------------------------------");

        using var cts = new CancellationTokenSource();
        Task telemetryTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    double currentTemp = Math.Round(targetTemp + (Random.Shared.NextDouble() - 0.5) * 0.8, 2);
                    int humidity = 55 + Random.Shared.Next(0, 8);
                    string json = JsonSerializer.Serialize(new { device = "temp01", temp = currentTemp, humidity, ts = DateTime.Now.ToString("HH:mm:ss") });

                    await client.PublishAsync(factory.CreateApplicationMessageBuilder()
                        .WithTopic("factory/devices/temp01/telemetry")
                        .WithPayload(json)
                        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                        .Build(), cts.Token);

                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [TX 遥测] {json}");
                }
            }
            catch (OperationCanceledException) { }
        }, cts.Token);

        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Q)
            {
                cts.Cancel();
                try { await telemetryTask; } catch { }
                await client.DisconnectAsync();
                return;
            }
        }
    }
}
