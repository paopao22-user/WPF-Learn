

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace PlcCommunicationPractice  
{
    class Program
    {
        // 1. 内存虚拟寄存器池：开辟 100 个保持寄存器 (Holding Registers, 4x 区)
        private static readonly ushort[] Registers = new ushort[100];

        static async Task Main(string[] args)
        {
            Console.Title = "C# 原生 Mock Modbus TCP 从站";
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("==================================================");
            Console.WriteLine("   自建原生 Socket Modbus TCP 从站 (Mock Server)  ");
            Console.WriteLine("==================================================");
            Console.ResetColor();

            // 预装填模拟测试数据：地址 0 填入 256 (模拟 25.6 ℃)，地址 1 填入 123
            Registers[0] = 256;
            Registers[1] = 123;
            Console.WriteLine($"[数据就绪] 寄存器[0] = {Registers[0]} (25.6 ℃), 寄存器[1] = {Registers[1]}");

            // 2. 绑定端口并启动监听 (使用 502 端口，若权限受限可修改为 1502)
            int port = 502;
            TcpListener listener;
            try
            {
                listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
                Console.WriteLine($"[服务启动] 正在监听 0.0.0.0:{port}，等待上位机连接...\n");
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[端口绑定失败] {ex.Message}");
                Console.WriteLine("提示：502 端口可能被占用，或者需要以管理员身份运行 Visual Studio！");
                Console.ResetColor();
                return;
            }

            // 3. 循环接收上位机客户端连接
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                string remoteIp = client.Client.RemoteEndPoint?.ToString() ?? "未知客户端";
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"\n[客户端上线] 来自: {remoteIp}");
                Console.ResetColor();

                // 为每个客户端开辟独立异步任务处理通信，支持长连接
                _ = Task.Run(() => HandleClientAsync(client));
            }
        }

        // 客户端报文处理核心循环
        private static async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            {
                byte[] buffer = new byte[1024];

                while (true)
                {
                    int bytesRead;
                    try
                    {
                        bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                        if (bytesRead == 0) break; // 客户端主动断开
                    }
                    catch
                    {
                        break; // 通信网络异常
                    }

                    // 4. 解析报文并生成响应
                    byte[]? response = ProcessModbusMessage(buffer, bytesRead);
                    if (response != null && response.Length > 0)
                    {
                        await stream.WriteAsync(response, 0, response.Length);
                    }
                }
            }
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[客户端下线] 连接已安全释放。");
            Console.ResetColor();
        }

        // 报文解析与响应组包核心函数
        private static byte[]? ProcessModbusMessage(byte[] request, int length)
        {
            if (length < 12) return null; // 基础 Modbus TCP 报文至少 12 字节

            // 打印接收到的原始 16 进制报文
            string reqHex = BitConverter.ToString(request, 0, length).Replace("-", " ");
            Console.WriteLine($"[RX 接收] {reqHex}");

            // 提取 MBAP 报文头要素
            ushort transactionId = (ushort)((request[0] << 8) | request[1]);
            byte unitId = request[6];
            byte functionCode = request[7];

            // 提取目标寄存器起始地址 (Big-Endian 大端序拼接)
            ushort startAddress = (ushort)((request[8] << 8) | request[9]);

            // 分支 1: 处理 03 (0x03) 读保持寄存器
            if (functionCode == 0x03)
            {
                ushort count = (ushort)((request[10] << 8) | request[11]);
                byte byteCount = (byte)(count * 2);

                // 组装响应报文: MBAP(7字节) + 功能码(1) + 字节数(1) + 数据(count*2)
                byte[] response = new byte[9 + byteCount];

                // 回显 Transaction ID 与 Protocol ID
                response[0] = request[0];
                response[1] = request[1];
                response[2] = 0x00;
                response[3] = 0x00;

                // 计算并填入后续长度: 1(UnitId) + 1(FC) + 1(ByteCount) + 数据长度
                ushort respLength = (ushort)(3 + byteCount);
                response[4] = (byte)(respLength >> 8);
                response[5] = (byte)(respLength & 0xFF);

                response[6] = unitId;
                response[7] = functionCode;
                response[8] = byteCount;

                // 填入从内存 Registers 取出的数据 (高位在前，大端序)
                for (int i = 0; i < count; i++)
                {
                    ushort val = (startAddress + i < Registers.Length) ? Registers[startAddress + i] : (ushort)0;
                    response[9 + i * 2] = (byte)(val >> 8);     // 高位字节
                    response[10 + i * 2] = (byte)(val & 0xFF);  // 低位字节
                }

                string respHex = BitConverter.ToString(response).Replace("-", " ");
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine($"[TX 回复 03] {respHex} (返回寄存器数据: {Registers[startAddress]})");
                Console.ResetColor();
                return response;
            }
            // 分支 2: 处理 06 (0x06) 写单个保持寄存器
            else if (functionCode == 0x06)
            {
                ushort writeValue = (ushort)((request[10] << 8) | request[11]);
                if (startAddress < Registers.Length)
                {
                    Registers[startAddress] = writeValue; // 刷新内存
                }

                Console.ForegroundColor = ConsoleColor.Magenta;
                Console.WriteLine($"[TX 写入成功 06] 寄存器[{startAddress}] 数值已改写为: {writeValue}");
                Console.ResetColor();

                // 06 功能码响应按规定直接回显请求报文
                byte[] response = new byte[12];
                Array.Copy(request, response, 12);
                return response;
            }

            return null; // 其他暂不支持的功能码忽略
        }
    }
}
