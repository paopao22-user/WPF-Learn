# Services 目录规划说明

> 当前处于 **阶段 00（项目骨架与全部静态界面）**，本目录刻意保持为空，不提前实现任何通信业务代码，也不提前堆砌二三十个过度抽象的接口。

后续将按照以下顺序逐阶段落地各协议服务，并在完成 3~4 个模块、看清真实重复代码后再抽取公共接口：

| 阶段 | 计划文件 | 底层技术 / 第三方库 |
| --- | --- | --- |
| 阶段 01 | `SerialPortService.cs` | `System.IO.Ports.SerialPort` |
| 阶段 02 | `TcpService.cs` | `TcpClient` / `TcpListener` / `NetworkStream` |
| 阶段 03 | `UdpService.cs` | `UdpClient` |
| 阶段 04 | `ModbusRtuService.cs` | `NModbus` + `SerialPort` |
| 阶段 05 | `ModbusTcpService.cs` | `NModbus` 与手写 `TcpClient` 双实现对比 |
| 阶段 06 | `SiemensS7Service.cs` | `S7.NetPlus` |
| 阶段 07 | `MqttService.cs` | `MQTTnet` |
| 阶段 08 | `DeviceMonitorCoordinator.cs` | 复用上述服务，落地轮询、心跳、状态机与并发控制 |
