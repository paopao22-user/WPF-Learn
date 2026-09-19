
using EasyModbus;

ModbusServer server = new ModbusServer();

// 监听端口
server.Port = 1502;

// ==============================
// 模拟 PLC 数据
// ==============================

// Coil 1
// 模拟 Running
server.coils[1] = true;              // Running

// Coil 2
// 模拟 Alarm
server.coils[2] = false;             // Alarm

// Holding Register 1
// 模拟 Speed
server.holdingRegisters[1] = 1200;   // Speed

// 【补充装填浮点数】：在寄存器 2 和 3 塞入温度 36.5℃；在寄存器 4 和 5 塞入压力 1.23MPa
WriteFloatToRegisters(server, 2, 36.5f);
WriteFloatToRegisters(server, 4, 1.23f);


// ==============================
// 启动模拟 PLC
// ==============================
// 启动服务器
server.Listen();

Console.WriteLine("================================");
Console.WriteLine(" Fake PLC 已启动");
Console.WriteLine(" IP   : 127.0.0.1");
Console.WriteLine(" Port : 1502");
Console.WriteLine("================================");

Console.WriteLine();

Console.WriteLine($"Running = {server.coils[1]}");
Console.WriteLine($"Alarm   = {server.coils[2]}");
Console.WriteLine($"Speed   = {server.holdingRegisters[1]}");

Console.WriteLine();
Console.WriteLine("按 Enter 停止模拟 PLC...");

Console.ReadLine();

server.StopListening();


// ==============================
// float → 两个寄存器
// ==============================
static void WriteFloatToRegisters(ModbusServer server, int startIndex, float value)
{
    //SingleToInt32Bits(): 不要改变这 32 个 bit，只是暂时把这 32 个 bit 当作 int 来操作
    int bits = BitConverter.SingleToInt32Bits(value);

    int highWord = (bits >> 16) & 0xFFFF;
    int lowWord = bits & 0xFFFF;

    server.holdingRegisters[startIndex] = (short)highWord;
    server.holdingRegisters[startIndex + 1] = (short)lowWord;
}

