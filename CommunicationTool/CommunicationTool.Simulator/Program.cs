namespace CommunicationTool.Simulator;

/// <summary>
/// 工业设备本地模拟器控制台总入口（覆盖阶段 01 ~ 阶段 07 全部本地联调场景）。
/// </summary>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        Console.Title = "CommunicationTool.Simulator - 工业设备本地模拟台";

        while (true)
        {
            Console.WriteLine("============================================================");
            Console.WriteLine("  CommunicationTool.Simulator - 工业通信本地设备模拟控制台");
            Console.WriteLine("============================================================");
            Console.WriteLine("  [1] 阶段 01 - 虚拟串口电子秤模拟器（VSPD COM2 · 半包/粘包/超时）");
            Console.WriteLine("  [2] 阶段 02 - TCP 服务端模拟器（配合 WPF TCP Client · 3种分帧/踢线重连）");
            Console.WriteLine("  [3] 阶段 02 - TCP 多客户端群模拟器（配合 WPF TCP Server · 多客户端管理）");
            Console.WriteLine("  [4] 阶段 03 - UDP 局域网设备发现应答器（监听 9501 · 模拟 2 台设备应答）");
            Console.WriteLine("  [5] 阶段 04 - 内置 Modbus RTU 串口从站（COM2 · 也可改用 MThings/Modbus Slave）");
            Console.WriteLine("  [6] 阶段 05 - 内置 Modbus TCP 网络从站（:502 · 也可改用 MThings/Modbus Slave）");
            Console.WriteLine("  [7] 阶段 07 - MQTT 温湿度采集与回执终端（需本地 Mosquitto :1883）");
            Console.WriteLine("  [0] 退出程序");
            Console.WriteLine("------------------------------------------------------------");
            Console.Write("请选择要启动的模拟器编号：");

            string? choice = Console.ReadLine()?.Trim();
            switch (choice)
            {
                case "1":
                    await SerialScaleSimulator.RunAsync();
                    Console.WriteLine();
                    break;
                case "2":
                    await TcpSimulator.RunServerAsync();
                    Console.WriteLine();
                    break;
                case "3":
                    await TcpSimulator.RunMultiClientAsync();
                    Console.WriteLine();
                    break;
                case "4":
                    await UdpDiscoverySimulator.RunAsync();
                    Console.WriteLine();
                    break;
                case "5":
                    await ModbusSlaveSimulator.RunRtuSlaveAsync();
                    Console.WriteLine();
                    break;
                case "6":
                    await ModbusSlaveSimulator.RunTcpSlaveAsync();
                    Console.WriteLine();
                    break;
                case "7":
                    await MqttDeviceSimulator.RunAsync();
                    Console.WriteLine();
                    break;
                case "0":
                case null:
                    return;
                default:
                    Console.WriteLine("请输入 0 ~ 7 之间的有效编号。\n");
                    break;
            }
        }
    }
}
