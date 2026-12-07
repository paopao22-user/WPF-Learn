using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CommunicationTool.Simulator;

/// <summary>
/// 阶段 03 配套本地模拟器：UDP 局域网设备发现应答器。
/// 监听本地 UDP 9501 端口，一旦收到上位机广播（或单播）发来的发现请求，
/// 自动模拟 2 台工业局域网设备（温控仪-01 与 扫码盒-02）依次回复 JSON 身份信息！
/// </summary>
internal static class UdpDiscoverySimulator
{
    public static async Task RunAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 03] UDP 局域网设备发现应答器 (UdpDiscoverySimulator)");
        Console.WriteLine("============================================================");

        Console.Write("请输入监听端口（直接回车默认 9501）：");
        string? portText = Console.ReadLine()?.Trim();
        int listenPort = int.TryParse(portText, out int p) ? p : 9501;

        using var udp = new UdpClient();
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, listenPort));

        Console.WriteLine($"已绑定 UDP 0.0.0.0:{listenPort}！请在 WPF【UDP 通信】绑定本地 9500 端口并点击【广播发现局域网设备】。");
        Console.WriteLine("按 [Q] 停止并退出（中英文输入法均可）。");
        Console.WriteLine("------------------------------------------------------------");

        using var cts = new CancellationTokenSource();

        Task rxTask = Task.Run(async () =>
        {
            try
            {
                while (!cts.Token.IsCancellationRequested)
                {
                    UdpReceiveResult result = await udp.ReceiveAsync(cts.Token);
                    string reqText = Encoding.UTF8.GetString(result.Buffer);
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [RX 来自 {result.RemoteEndPoint}] {reqText}");

                    // 模拟局域网内两台设备先后回复 JSON 身份卡片
                    var devices = new[]
                    {
                        new { name = "模拟温控仪-01", deviceId = "SN-TEMP-001", status = "READY (36.5C)", port = listenPort },
                        new { name = "模拟扫码盒-02", deviceId = "SN-SCAN-002", status = "ONLINE (IDLE)", port = listenPort }
                    };

                    foreach (var dev in devices)
                    {
                        await Task.Delay(25, cts.Token);
                        byte[] reply = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(dev));
                        await udp.SendAsync(reply, result.RemoteEndPoint, cts.Token);
                        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX 回复 {result.RemoteEndPoint}] {dev.name} ({dev.deviceId})");
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }, cts.Token);

        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Q)
            {
                cts.Cancel();
                udp.Close();
                try { await rxTask; } catch { }
                return;
            }
        }
    }
}
