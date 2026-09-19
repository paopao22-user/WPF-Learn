

using S7.Net;

//第一个参数：CPU 类型 ; 第二个参数：IP;  第三个参数：Rack 机架号  第四个参数：Slot 槽位
Plc plc = new Plc(CpuType.S71200, "192.168.1.10", 0, 1);

try
{
    Console.WriteLine("正在连接plc...");

    plc.Open();

    Console.WriteLine($"连接状态:{plc.IsConnected}");

    if (plc.IsConnected)
    {
        var running = plc.Read("DB1.DBX0.0");

        var speed = plc.Read("DB1.DBW2");

        var temperature = plc.Read("DB1.DBD4");

        Console.WriteLine($"Running = {running}");
        Console.WriteLine($"Speed = {speed}");
        Console.WriteLine($"Temperature = {temperature}");
    }
}

catch(Exception ex)
{
    Console.WriteLine($"连接失败：{ex.Message}");
}


finally
{
    if (plc.IsConnected)
    {
        plc.Close();
    }
}
