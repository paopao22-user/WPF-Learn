# Services

- DeviceMonitorService.cs：综合监控调度（含模拟故障注入）。
- ManagedDeviceState.cs：监控内部状态。
- CommunicationLogService.cs：应用级驱动日志转发。

七种协议驱动已迁入 ../Communication/；分帧、编解码、设备业务解析位于 ../Protocols/。完整教学资料仍在 ../../docs/CommunicationTool-工业通信实战学习手册.md。
