using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.Simulator;

/// <summary>
/// 阶段 02 配套本地 TCP 模拟器：
///   - 模式 2：模拟网络扫码枪 TCP Server（配合 WPF 的 TCP Client 模式，测试长连接、三种分帧、半包粘包、心跳与自动重连）
///   - 模式 3：模拟多台 TCP 设备客户端群（配合 WPF 的 TCP Server 模式，测试多客户端上线、单播/广播与离线清理）
/// </summary>
internal static class TcpSimulator
{
    private enum SimFraming
    {
        Delimiter = 1,
        FixedLength = 2,
        LengthPrefixed = 3
    }

    private const int FixedLen = 16;

    // ==================== 模式 [2]：TCP 服务端模拟器 ====================

    public static async Task RunServerAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 02-A] TCP 服务端模拟器（模拟网络扫码枪 / 检测仪）");
        Console.WriteLine("============================================================");

        Console.Write("请输入监听端口（直接回车默认 9000）：");
        string? portText = Console.ReadLine()?.Trim();
        int port = int.TryParse(portText, out int p) ? p : 9000;

        SimFraming framing = PromptFramingMode();

        var listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            listener.Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[错误] 监听 127.0.0.1:{port} 失败：{ex.Message}");
            Console.WriteLine("按任意键返回...");
            Console.ReadKey(intercept: true);
            return;
        }

        var clients = new ConcurrentDictionary<string, (TcpClient Client, NetworkStream Stream, SemaphoreSlim Lock)>();
        using var cts = new CancellationTokenSource();
        int seq = 0;

        Console.WriteLine();
        Console.WriteLine($"已启动 TCP Server：127.0.0.1:{port}（分帧模式：{FramingName(framing)}）");
        Console.WriteLine("请在 WPF 上位机【TCP 通信】中选择「TCP Client」并点击【建立连接 / 启动监听】。");
        PrintServerHelp();

        // 后台接收客户端接入循环
        Task acceptTask = Task.Run(async () =>
        {
            try
            {
                while (!cts.Token.IsCancellationRequested)
                {
                    TcpClient client = await listener.AcceptTcpClientAsync(cts.Token);
                    client.NoDelay = true;
                    string id = $"Peer-{Interlocked.Increment(ref seq):D2}";
                    var stream = client.GetStream();
                    var writeLock = new SemaphoreSlim(1, 1);
                    clients[id] = (client, stream, writeLock);

                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [上线] 上位机已连入：{id} ({client.Client.RemoteEndPoint})");

                    _ = Task.Run(async () =>
                    {
                        var buffer = new List<byte>(1024);
                        byte[] readBuf = new byte[4096];
                        try
                        {
                            while (!cts.Token.IsCancellationRequested)
                            {
                                int n = await stream.ReadAsync(readBuf, cts.Token);
                                if (n == 0) break;

                                foreach (string frame in FeedAndExtract(buffer, readBuf.AsSpan(0, n), framing))
                                {
                                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [RX {id}] {frame}");

                                    string reply = frame.Equals("PING", StringComparison.OrdinalIgnoreCase)
                                        ? "PONG"
                                        : $"OK:{frame}";

                                    byte[] packet = Encode(reply, framing);
                                    await writeLock.WaitAsync(cts.Token);
                                    try
                                    {
                                        await stream.WriteAsync(packet, cts.Token);
                                        await stream.FlushAsync(cts.Token);
                                    }
                                    finally { writeLock.Release(); }

                                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX {id}] {reply} ({packet.Length}B)");
                                }
                            }
                        }
                        catch (Exception ex) when (!cts.Token.IsCancellationRequested)
                        {
                            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [断开] {id}：{ex.Message}");
                        }
                        finally
                        {
                            if (clients.TryRemove(id, out var removed))
                            {
                                try { removed.Stream.Dispose(); } catch { }
                                try { removed.Client.Close(); } catch { }
                                removed.Lock.Dispose();
                                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [下线] {id} 已断开连接。");
                            }
                        }
                    }, cts.Token);
                }
            }
            catch (OperationCanceledException) { }
        }, cts.Token);

        try
        {
            while (true)
            {
                // 使用物理键码 ConsoleKey，即使开着中文输入法也能秒响应！
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                switch (key.Key)
                {
                    case ConsoleKey.S:
                        string code = $"SCAN:SN{DateTime.Now:HHmmss}{Random.Shared.Next(10, 99)}";
                        byte[] pkt = Encode(code, framing);
                        await BroadcastRawAsync(clients, pkt, $"主动推送 {code}");
                        break;

                    case ConsoleKey.F:
                        await SendFragmentedStickyAsync(clients, framing);
                        break;

                    case ConsoleKey.K:
                        Console.WriteLine(">>> 主动踢掉全部已连接客户端（模拟设备断网/重启，请观察上位机自动重连！）");
                        foreach (var kv in clients)
                        {
                            if (clients.TryRemove(kv.Key, out var item))
                            {
                                try { item.Client.Close(); } catch { }
                            }
                        }
                        break;

                    case ConsoleKey.H:
                        PrintServerHelp();
                        break;

                    case ConsoleKey.Q:
                        cts.Cancel();
                        listener.Stop();
                        foreach (var kv in clients)
                        {
                            try { kv.Value.Client.Close(); } catch { }
                        }
                        try { await acceptTask; } catch { }
                        return;
                }
            }
        }
        finally
        {
            cts.Cancel();
            try { listener.Stop(); } catch { }
        }
    }

    // ==================== 模式 [3]：TCP 多客户端群模拟器 ====================

    public static async Task RunMultiClientAsync()
    {
        Console.Clear();
        Console.WriteLine("============================================================");
        Console.WriteLine("  [阶段 02-B] TCP 多客户端群模拟器（配合 WPF TCP Server）");
        Console.WriteLine("============================================================");

        Console.Write("请输入 WPF 服务端端口（直接回车默认 9000）：");
        string? portText = Console.ReadLine()?.Trim();
        int port = int.TryParse(portText, out int p) ? p : 9000;

        SimFraming framing = PromptFramingMode();

        var fleet = new List<(string Name, TcpClient Client, NetworkStream Stream)>();
        using var cts = new CancellationTokenSource();

        try
        {
            for (int i = 1; i <= 2; i++)
            {
                var client = new TcpClient { NoDelay = true };
                await client.ConnectAsync("127.0.0.1", port);
                var stream = client.GetStream();
                string name = $"Scanner-0{i}";
                fleet.Add((name, client, stream));

                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {name} 已连入 WPF TCP Server (127.0.0.1:{port})！");

                // 后台打印 WPF 服务端下发的单播/广播消息
                _ = Task.Run(async () =>
                {
                    var buf = new List<byte>(512);
                    byte[] raw = new byte[2048];
                    try
                    {
                        while (!cts.Token.IsCancellationRequested)
                        {
                            int n = await stream.ReadAsync(raw, cts.Token);
                            if (n == 0) break;
                            foreach (string f in FeedAndExtract(buf, raw.AsSpan(0, n), framing))
                            {
                                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [{name} 收到服务端下发] {f}");
                            }
                        }
                    }
                    catch { }
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [{name}] 连接已结束。");
                }, cts.Token);

                // 上线后自动报一条欢迎帧，方便 WPF 表格立即显示
                byte[] hello = Encode($"HELLO:{name}", framing);
                await stream.WriteAsync(hello);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[错误] 连接 WPF TCP Server 失败：{ex.Message}");
            Console.WriteLine("提示：请先在 WPF【TCP 通信】里切换为「TCP Server」并点击【建立连接 / 启动监听】！");
            foreach (var item in fleet) item.Client.Close();
            Console.WriteLine("按任意键返回...");
            Console.ReadKey(intercept: true);
            return;
        }

        Console.WriteLine("------------------------------------------------------------");
        Console.WriteLine("  按键操作菜单（不区分中英文输入法）：");
        Console.WriteLine("    [S] 2 台模拟设备同时向 WPF Server 各发一条扫码数据");
        Console.WriteLine("    [D] 断开最后一台模拟设备（观察 WPF 在线列表实时移除）");
        Console.WriteLine("    [Q] 全部断开并返回主菜单");
        Console.WriteLine("------------------------------------------------------------");

        try
        {
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                switch (key.Key)
                {
                    case ConsoleKey.S:
                        foreach (var item in fleet.Where(x => x.Client.Connected))
                        {
                            string msg = $"SCAN:{item.Name}_OK";
                            byte[] pkt = Encode(msg, framing);
                            await item.Stream.WriteAsync(pkt);
                            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [{item.Name} 发送] {msg}");
                        }
                        break;

                    case ConsoleKey.D:
                        var last = fleet.LastOrDefault(x => x.Client.Connected);
                        if (last.Client is not null)
                        {
                            last.Client.Close();
                            Console.WriteLine($">>> 已主动断开 {last.Name}，请看 WPF 客户端列表变化！");
                        }
                        break;

                    case ConsoleKey.Q:
                        cts.Cancel();
                        foreach (var item in fleet) item.Client.Close();
                        return;
                }
            }
        }
        finally
        {
            cts.Cancel();
            foreach (var item in fleet) item.Client.Close();
        }
    }

    // ==================== 辅助编解码与半包/粘包构造 ====================

    private static async Task SendFragmentedStickyAsync(
        ConcurrentDictionary<string, (TcpClient Client, NetworkStream Stream, SemaphoreSlim Lock)> clients,
        SimFraming framing)
    {
        if (clients.IsEmpty)
        {
            Console.WriteLine("[提示] 当前没有已连接的 WPF 客户端，请先在 WPF 点击【建立连接】。");
            return;
        }

        // 构造两条完整合法帧并拼在一起，然后人为撕碎成 3 段间隔 80ms 发送！
        byte[] frame1 = Encode("SCAN:BATCH_A01", framing);
        byte[] frame2 = Encode("SCAN:BATCH_A02", framing);
        byte[] combined = [.. frame1, .. frame2];

        int cut1 = Math.Min(4, combined.Length - 2);
        int cut2 = Math.Min(frame1.Length + 5, combined.Length - 1);

        byte[][] chunks =
        [
            combined[..cut1],
            combined[cut1..cut2],
            combined[cut2..]
        ];

        Console.WriteLine($">>> 发起【{FramingName(framing)}】半包 + 粘包复合压测（2 帧共 {combined.Length}B，故意撕碎成 3 段）：");
        for (int i = 0; i < chunks.Length; i++)
        {
            await BroadcastRawAsync(clients, chunks[i], $"碎块 {i + 1}/3 ({chunks[i].Length}B)");
            if (i < chunks.Length - 1)
                await Task.Delay(80);
        }
        Console.WriteLine(">>> 发送完成！请观察 WPF 右侧接收区干净还原出 SCAN:BATCH_A01 和 SCAN:BATCH_A02 两条完整帧！");
    }

    private static async Task BroadcastRawAsync(
        ConcurrentDictionary<string, (TcpClient Client, NetworkStream Stream, SemaphoreSlim Lock)> clients,
        byte[] raw,
        string desc)
    {
        if (clients.IsEmpty)
        {
            Console.WriteLine("[提示] 当前没有在线客户端。");
            return;
        }

        foreach (var kv in clients)
        {
            await kv.Value.Lock.WaitAsync();
            try
            {
                await kv.Value.Stream.WriteAsync(raw);
                await kv.Value.Stream.FlushAsync();
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [TX -> {kv.Key}] {desc}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] 发往 {kv.Key} 失败：{ex.Message}");
            }
            finally
            {
                kv.Value.Lock.Release();
            }
        }
    }

    private static byte[] Encode(string text, SimFraming mode)
    {
        byte[] body = Encoding.UTF8.GetBytes(text);
        return mode switch
        {
            SimFraming.Delimiter => Encoding.UTF8.GetBytes(text + "\r\n"),
            SimFraming.FixedLength => BuildFixedLength(body),
            SimFraming.LengthPrefixed => BuildLengthPrefixed(body),
            _ => Encoding.UTF8.GetBytes(text + "\r\n")
        };
    }

    private static byte[] BuildFixedLength(byte[] body)
    {
        byte[] frame = new byte[FixedLen];
        Array.Fill(frame, (byte)' ');
        Array.Copy(body, 0, frame, 0, Math.Min(body.Length, FixedLen));
        return frame;
    }

    private static byte[] BuildLengthPrefixed(byte[] body)
    {
        byte[] packet = new byte[2 + body.Length];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), (ushort)body.Length);
        body.CopyTo(packet, 2);
        return packet;
    }

    private static List<string> FeedAndExtract(List<byte> buffer, ReadOnlySpan<byte> incoming, SimFraming mode)
    {
        var result = new List<string>();
        foreach (byte b in incoming) buffer.Add(b);

        if (mode == SimFraming.Delimiter)
        {
            while (true)
            {
                int idx = -1;
                for (int i = 0; i <= buffer.Count - 2; i++)
                {
                    if (buffer[i] == (byte)'\r' && buffer[i + 1] == (byte)'\n') { idx = i; break; }
                }
                if (idx < 0) break;
                byte[] payload = buffer.GetRange(0, idx).ToArray();
                buffer.RemoveRange(0, idx + 2);
                if (payload.Length > 0) result.Add(Encoding.UTF8.GetString(payload));
            }
        }
        else if (mode == SimFraming.FixedLength)
        {
            while (buffer.Count >= FixedLen)
            {
                byte[] payload = buffer.GetRange(0, FixedLen).ToArray();
                buffer.RemoveRange(0, FixedLen);
                result.Add(Encoding.UTF8.GetString(payload).TrimEnd(' '));
            }
        }
        else
        {
            while (buffer.Count >= 2)
            {
                ushort len = (ushort)((buffer[0] << 8) | buffer[1]);
                if (buffer.Count < 2 + len) break;
                byte[] payload = buffer.GetRange(2, len).ToArray();
                buffer.RemoveRange(0, 2 + len);
                result.Add(Encoding.UTF8.GetString(payload));
            }
        }

        return result;
    }

    private static SimFraming PromptFramingMode()
    {
        Console.WriteLine("请选择分帧策略（须与 WPF 界面下拉框保持一致）：");
        Console.WriteLine("  [1] 定界符分帧 (\\r\\n)  —— 默认");
        Console.WriteLine("  [2] 定长分帧 (16 Bytes)");
        Console.WriteLine("  [3] 长度头分帧 (2B Big-Endian Len + Body)");
        Console.Write("请输入编号（直接回车默认 1）：");
        string? input = Console.ReadLine()?.Trim();
        return input switch
        {
            "2" => SimFraming.FixedLength,
            "3" => SimFraming.LengthPrefixed,
            _ => SimFraming.Delimiter
        };
    }

    private static string FramingName(SimFraming mode) => mode switch
    {
        SimFraming.FixedLength => "定长分帧 (16B)",
        SimFraming.LengthPrefixed => "长度头分帧 (2B Len + Body)",
        _ => "定界符分帧 (\\r\\n)"
    };

    private static void PrintServerHelp()
    {
        Console.WriteLine("------------------------------------------------------------");
        Console.WriteLine("  按键操作菜单（已使用 ConsoleKey 物理键码，中英文输入法均可按）：");
        Console.WriteLine("    [S] 主动推送一条扫码结果帧到 WPF 上位机");
        Console.WriteLine("    [F] 故意发送【半包 + 粘包】测试序列（适配当前三种分帧模式！）");
        Console.WriteLine("    [K] 强制踢掉上位机连接（模拟断网，观察 WPF 自动重连恢复！）");
        Console.WriteLine("    [H] 重显帮助菜单    [Q] 停止服务端并返回主菜单");
        Console.WriteLine("------------------------------------------------------------");
    }
}
