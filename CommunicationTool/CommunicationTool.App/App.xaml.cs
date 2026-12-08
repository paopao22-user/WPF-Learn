using System.Windows;
using CommunicationTool.App.Common;
using CommunicationTool.App.Services;
using CommunicationTool.App.ViewModels;
using CommunicationTool.App.Views;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Regions;

namespace CommunicationTool.App;

/// <summary>
/// Prism 8 应用启动入口（阶段 00 ~ 阶段 08 全部通信模块注册完毕）。
/// 负责四件事：
///   1. CreateShell() —— 从 DryIoc 容器解析主窗口 MainWindow
///   2. RegisterTypes() —— 登记 7 种协议通信服务 + 综合监控调度器 + 9 个导航页面
///   3. OnInitialized() —— 窗口就绪后，通过 IRegionManager 导航到默认首页
///   4. OnExit() —— 程序退出时统一释放全部串口/Socket/PLC/MQTT 句柄，杜绝系统端口残留占用
/// </summary>
public partial class App : PrismApplication
{
    protected override Window CreateShell()
    {
        return Container.Resolve<MainWindow>();
    }

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        // ============================================================
        // 全部 8 个核心业务通信服务（全局单例：切页不掉线、综合监控可直接复用！）
        // ============================================================
        containerRegistry.RegisterSingleton<SerialPortService>();    // 阶段 01：串口通信
        containerRegistry.RegisterSingleton<TcpService>();           // 阶段 02：TCP Client/Server
        containerRegistry.RegisterSingleton<UdpService>();           // 阶段 03：UDP 数据报与广播发现
        containerRegistry.RegisterSingleton<ModbusRtuService>();     // 阶段 04：Modbus RTU
        containerRegistry.RegisterSingleton<ModbusTcpService>();     // 阶段 05：Modbus TCP (库+手写双模式)
        containerRegistry.RegisterSingleton<SiemensS7Service>();     // 阶段 06：西门子 S7
        containerRegistry.RegisterSingleton<MqttService>();          // 阶段 07：MQTT
        containerRegistry.RegisterSingleton<DeviceMonitorService>(); // 阶段 08：多设备并行监控与在线状态机

        // 全局通信日志页保持单例 ViewModel，确保从启动第一秒就开始接收 EventAggregator 汇聚的全部协议日志
        containerRegistry.RegisterSingleton<CommunicationLogViewModel>();
        containerRegistry.RegisterSingleton<CommunicationLogService>();

        // ============================================================
        // 9 个页面注册用于 Prism Region 区域导航
        // ============================================================
        containerRegistry.RegisterForNavigation<DeviceMonitorView, DeviceMonitorViewModel>(ViewNames.DeviceMonitorView);
        containerRegistry.RegisterForNavigation<SerialPortView, SerialPortViewModel>(ViewNames.SerialPortView);
        containerRegistry.RegisterForNavigation<TcpView, TcpViewModel>(ViewNames.TcpView);
        containerRegistry.RegisterForNavigation<UdpView, UdpViewModel>(ViewNames.UdpView);
        containerRegistry.RegisterForNavigation<ModbusRtuView, ModbusRtuViewModel>(ViewNames.ModbusRtuView);
        containerRegistry.RegisterForNavigation<ModbusTcpView, ModbusTcpViewModel>(ViewNames.ModbusTcpView);
        containerRegistry.RegisterForNavigation<SiemensS7View, SiemensS7ViewModel>(ViewNames.SiemensS7View);
        containerRegistry.RegisterForNavigation<MqttView, MqttViewModel>(ViewNames.MqttView);
        containerRegistry.RegisterForNavigation<CommunicationLogView, CommunicationLogViewModel>(ViewNames.CommunicationLogView);
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();

        // 提前解析全局通信日志 ViewModel，让它在切进日志页之前就开始监听全局 EventAggregator 总线！
        _ = Container.Resolve<CommunicationLogViewModel>();
        _ = Container.Resolve<CommunicationLogService>();

        // 启动后默认进入“综合设备监控首页”
        var regionManager = Container.Resolve<IRegionManager>();
        regionManager.RequestNavigate(RegionNames.ContentRegion, ViewNames.DeviceMonitorView);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DisposeSingletonIfRegistered<DeviceMonitorService>();
        DisposeSingletonIfRegistered<SerialPortService>();
        DisposeSingletonIfRegistered<TcpService>();
        DisposeSingletonIfRegistered<UdpService>();
        DisposeSingletonIfRegistered<ModbusRtuService>();
        DisposeSingletonIfRegistered<ModbusTcpService>();
        DisposeSingletonIfRegistered<SiemensS7Service>();
        DisposeSingletonIfRegistered<MqttService>();
        DisposeSingletonIfRegistered<CommunicationLogService>();

        base.OnExit(e);
    }

    private void DisposeSingletonIfRegistered<T>() where T : class, IDisposable
    {
        try
        {
            if (Container.IsRegistered<T>())
            {
                Container.Resolve<T>().Dispose();
            }
        }
        catch
        {
            // 退出阶段兜底忽略清理异常
        }
    }
}
