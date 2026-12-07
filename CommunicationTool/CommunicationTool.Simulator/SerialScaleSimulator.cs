using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace CommunicationTool.Simulator;

/// <summary>
/// 阶段 01 配套本地设备模拟器：虚拟工业电子秤（通过 VSPD 虚拟串口对与 WPF 上位机联调）。
///
/// 支持四种真实工业现场联调场景：
///   1. 收到上位机 "READ_WEIGHT\r\n" 自动回复 "WEIGHT:xx.xxkg\r\n"（验证请求-应答与耗时）
///   2. 定时主动上报重量（验证 DataReceived 持续接收与 Dispatcher UI 刷新）
///   3. 故意拆包 + 粘包发送（验证上位机缓冲区定界符分帧算法的抗碎包能力）
///   4. 静默装死模式（验证上位机 TaskCompletionSource + CancellationTokenSource 超时异常处理）
/// </summary>
internal static class SerialScaleSimulator
{
    private static readonly Random Rng = new();
    private static volatile bool _autoPushEnabled;
    private static volatile bool _silentTimeoutMode;

    public static async Task RunAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 01] 虚拟串口电子秤模拟器 (SerialScaleSimulator)");
        Console.WriteLine("============================================================");

        string[] ports = SerialPort.GetPortNames()
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p =>
            {
                var m = Regex.Match(p, @"\d+");
                return m.Success && int.TryParse(m.Value, out int n) ? n : int.MaxValue;
            })
            .ToArray();

        Console.WriteLine("本机检测到的可用 COM 口：" + (ports.Length > 0 ? string.Join(", ", ports) : "(未检测到)"));
        Console.Write("请输入模拟器要打开的 COM 口（例如 COM2，直接回车默认 COM2）：");
        string? portInput = Console.ReadLine()?.Trim();
        string portName = string.IsNullOrEmpty(portInput) ? "COM2" : portInput.ToUpperInvariant();

        Console.Write("请输入波特率（直接回车默认 9600）：");
        string? baudInput = Console.ReadLine()?.Trim();
        int baudRate = int.TryParse(baudInput, out int parsedBaud) ? parsedBaud : 9600;

        using var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Encoding = Encoding.ASCII,
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 1000,
            WriteTimeout = 1000
        };

        var rxLineBuffer = new StringBuilder();
        object rxLock = new();

        port.DataReceived += (_, _) =>
        {
            try
            {
                string incoming = port.ReadExisting();
                if (string.IsNullOrEmpty(incoming)) return;

                string escaped = incoming.Replace("\r", "\\r").Replace("\n", "\\n");
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [RX 收到上位机] {escaped}");

                List<string> commands = new();
                lock (rxLock)
                {
                    rxLineBuffer.Append(incoming);
                    string all = rxLineBuffer.ToString();
                    int idx;
                    while ((idx = all.IndexOf("\r\n", StringComparison.Ordinal)) >= 0)
                    {
                        commands.Add(all[..idx]);
                        all = all[(idx + 2)..];
                    }
                    rxLineBuffer.Clear();
                    rxLineBuffer.Append(all);
                }

                foreach (string cmd in commands)
                {
                    if (string.IsNullOrWhiteSpace(cmd))
                        continue; // 忽略多余空行

                    if (_silentTimeoutMode)
                    {
                        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [静默模式] 已忽略指令 \"{cmd}\"，故意不回复以触发上位机超时！");
                        continue;
                    }

                    // 模拟真实设备 ~35ms 采集响应延迟
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(35);
                        string reply = cmd.Contains("READ", StringComparison.OrdinalIgnoreCase)
                            ? BuildWeightFrame()
                            : $"ACK:{cmd}\r\n";

                        if (port.IsOpen)
                        {
                            port.Write(reply);
                            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX 回复上位机] {reply.Replace("\r\n", "\\r\\n")}");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERR] 读取串口异常：{ex.Message}");
            }
        };

        try
        {
            port.Open();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[错误] 打开 {portName} 失败：{ex.Message}");
            Console.WriteLine("提示：请确认该端口未被 Serial Port Utility 或上位机自身占用，且已在 VSPD 中与上位机端口配对。");
            Console.WriteLine("按任意键返回主菜单...");
            Console.ReadKey(intercept: true);
            return;
        }

        Console.WriteLine();
        Console.WriteLine($"已成功打开 {portName} ({baudRate}-8-N-1)！请在上一个窗口（WPF 上位机）打开与它配对的 COM 口。");
        PrintHelp();

        using var cts = new CancellationTokenSource();

        // 后台定时上报循环（按 [A] 切换开关）
        Task pushLoop = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
            while (await timer.WaitForNextTickAsync(cts.Token))
            {
                if (_autoPushEnabled && port.IsOpen)
                {
                    string frame = BuildWeightFrame();
                    port.Write(frame);
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX 定时上报] {frame.Replace("\r\n", "\\r\\n")}");
                }
            }
        }, cts.Token);

        try
        {
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                switch (key.Key)
                {
                    case ConsoleKey.A:
                        _autoPushEnabled = !_autoPushEnabled;
                        Console.WriteLine($">>> 自动定时上报已 {(_autoPushEnabled ? "【开启】(每 1.5 秒发一帧)" : "【暂停】")}");
                        break;

                    case ConsoleKey.S:
                        string single = BuildWeightFrame();
                        port.Write(single);
                        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX 单次正常帧] {single.Replace("\r\n", "\\r\\n")}");
                        break;

                    case ConsoleKey.F:
                        await SendFragmentedAndStickyDemoAsync(port);
                        break;

                    case ConsoleKey.T:
                        _silentTimeoutMode = !_silentTimeoutMode;
                        Console.WriteLine($">>> 静默超时测试模式已 {(_silentTimeoutMode ? "【开启】(故意不回包)" : "【关闭】(正常回复)")}");
                        break;

                    case ConsoleKey.H:
                        PrintHelp();
                        break;

                    case ConsoleKey.Q:
                        cts.Cancel();
                        return;
                }
            }
        }
        finally
        {
            cts.Cancel();
            try { await pushLoop; } catch (OperationCanceledException) { }
            if (port.IsOpen) port.Close();
        }
    }

    /// <summary>
    /// 故意制造【半包 + 粘包】复合场景：
    /// 真实内容是两条完整帧："WEIGHT:18.88kg\r\n" + "WEIGHT:19.25kg\r\n"
    /// 拆成 3 次间隔 80ms 发送，测试上位机的定界符分帧缓冲区能否完美还原两条帧！
    /// </summary>
    private static async Task SendFragmentedAndStickyDemoAsync(SerialPort port)
    {
        string[] chunks =
        [
            "WEIG",                         // 第 1 段：半包（无定界符）
            "HT:18.88kg\r\nWEIGHT:19.",     // 第 2 段：补齐第 1 帧 + 粘着第 2 帧的前半截！
            "25kg\r\n"                      // 第 3 段：补齐第 2 帧
        ];

        Console.WriteLine(">>> 开始发送【半包 + 粘包】测试序列（共分 3 段，每段间隔 80ms）：");
        for (int i = 0; i < chunks.Length; i++)
        {
            port.Write(chunks[i]);
            Console.WriteLine($"    段 {i + 1}/3 -> \"{chunks[i].Replace("\r", "\\r").Replace("\n", "\\n")}\"");
            if (i < chunks.Length - 1)
                await Task.Delay(80);
        }
        Console.WriteLine(">>> 发送完毕！请观察上位机【原始接收区】看到 3 个碎块，但【已分帧数】精确 +2 且解析为 19.25 kg！");
    }

    private static string BuildWeightFrame()
    {
        double weight = Math.Round(10.0 + Rng.NextDouble() * 15.0, 2);
        return $"WEIGHT:{weight:F2}kg\r\n";
    }

    private static void PrintHelp()
    {
        Console.WriteLine("------------------------------------------------------------");
        Console.WriteLine("  按键操作菜单：");
        Console.WriteLine("    [A] 开启 / 暂停 自动定时上报（每 1.5s 发送 WEIGHT:xx.xxkg\\r\\n）");
        Console.WriteLine("    [S] 手动单次发送一条正常电子秤重量帧");
        Console.WriteLine("    [F] 故意发送【半包 + 粘包】测试帧（强烈推荐体验分帧算法！）");
        Console.WriteLine("    [T] 开启 / 关闭【静默不回复】模式（测试上位机请求超时异常）");
        Console.WriteLine("    [H] 重新显示帮助菜单    [Q] 退出模拟器并释放串口");
        Console.WriteLine("------------------------------------------------------------");
    }
}
