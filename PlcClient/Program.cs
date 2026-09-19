using EasyModbus;


// ==============================
// 1. 创建 Modbus 客户端
// ==============================

// 第 8 行：实例化客户端，传入目标 IP 和端口
ModbusClient client = new ModbusClient("127.0.0.1", 1502);

// ==============================
// 2. 连接模拟 PLC
// ==============================
Console.WriteLine("正在连接 PLC...");

client.Connect();

Console.WriteLine("PLC 连接成功");

// ==============================
// 3. 读取 Running
// ==============================

bool[] runningResult = client.ReadCoils(0, 1);

bool running = runningResult[0];

// ==============================
// 4. 读取 Alarm
// ==============================
bool[] alarmResult = client.ReadCoils(1, 1);

bool alarm = alarmResult[0];

// ==============================
// 5. 读取 Speed
// ==============================
int[] speedResult = client.ReadHoldingRegisters(0, 1);

int speed = speedResult[0];


// ==============================
// Temperature
// ==============================
// 一次性读取 2 个连续的寄存器
int[] temperatureRegisters = client.ReadHoldingRegisters(1, 2);

// 调用你自己写的 RegistersToFloat 拼装函数，把两块积木合体！
float temperature = RegistersToFloat(temperatureRegisters[0], temperatureRegisters[1]);

// ==============================
// Pressure
// ==============================

int[] pressureRegisters = client.ReadHoldingRegisters(3, 2);

float pressure = RegistersToFloat(pressureRegisters[0], pressureRegisters[1]);

// ==============================
// 6. 显示数据
// ==============================

Console.WriteLine();

Console.WriteLine($"Running = {running}");
Console.WriteLine($"Alarm   = {alarm}");
Console.WriteLine($"Speed   = {speed}");


// ==============================
// 7. 断开连接
// ==============================

client.Disconnect();

Console.WriteLine();
Console.WriteLine("PLC 已断开");

Console.ReadLine();


static float RegistersToFloat(int highWord, int lowWord)
{
    // 1. highWord 挪到高 16 位，lowWord 填入低 16 位，拼成一个完整的 32 位二进制
    int bits = ((highWord & 0xFFFF) << 16) | (lowWord & 0xFFFF);

    // 2. 告诉电脑：请把这 32 位 0101 翻译成浮点数！
    return BitConverter.Int32BitsToSingle(bits);
}
