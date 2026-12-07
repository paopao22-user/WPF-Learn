using System.Collections.ObjectModel;
using CommunicationTool.App.Common;
using CommunicationTool.App.Models;
using MaterialDesignThemes.Wpf;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 主窗口 ViewModel：管理左侧 9 个通信模块导航项，并通过 Prism 的 IRegionManager 驱动右侧内容区切换。
/// </summary>
public class MainWindowViewModel : BindableBase
{
    private readonly IRegionManager _regionManager;

    private NavMenuItem? _selectedMenuItem;
    private string _currentPageTitle = "综合设备监控";
    private string _currentPageSubtitle = "阶段 08 综合实战 · 6 台设备并行轮询、在线状态机与自动重连";
    private string _statusMessage = "就绪 · 阶段 00~08 全部 7 种协议驱动、多设备监控与全局日志中心已接入！";

    public MainWindowViewModel(IRegionManager regionManager)
    {
        _regionManager = regionManager;

        MenuItems = new ObservableCollection<NavMenuItem>
        {
            new() { Title = "综合设备监控", Subtitle = "多设备在线状态 / 心跳 / 轮询总览", ViewName = ViewNames.DeviceMonitorView, Icon = PackIconKind.MonitorDashboard, StageTag = "S08" },
            new() { Title = "串口通信", Subtitle = "SerialPort · ASCII / HEX / 分帧", ViewName = ViewNames.SerialPortView, Icon = PackIconKind.SerialPort, StageTag = "S01" },
            new() { Title = "TCP 通信", Subtitle = "Client / Server · 长连接与分帧", ViewName = ViewNames.TcpView, Icon = PackIconKind.LanConnect, StageTag = "S02" },
            new() { Title = "UDP 通信", Subtitle = "数据报收发 · 局域网广播发现", ViewName = ViewNames.UdpView, Icon = PackIconKind.Broadcast, StageTag = "S03" },
            new() { Title = "Modbus RTU", Subtitle = "NModbus · 串口主从站与功能码", ViewName = ViewNames.ModbusRtuView, Icon = PackIconKind.Chip, StageTag = "S04" },
            new() { Title = "Modbus TCP", Subtitle = "库/手写对比 · 字节序与工程值", ViewName = ViewNames.ModbusTcpView, Icon = PackIconKind.EthernetCable, StageTag = "S05" },
            new() { Title = "西门子 S7", Subtitle = "S7.NetPlus · DB / M / I / Q 区", ViewName = ViewNames.SiemensS7View, Icon = PackIconKind.Memory, StageTag = "S06" },
            new() { Title = "MQTT 通信", Subtitle = "MQTTnet · 订阅发布与回执闭环", ViewName = ViewNames.MqttView, Icon = PackIconKind.CloudSyncOutline, StageTag = "S07" },
            new() { Title = "通信日志", Subtitle = "全局收发报文 / 耗时 / 异常追踪", ViewName = ViewNames.CommunicationLogView, Icon = PackIconKind.TextBoxSearchOutline, StageTag = "LOG" },
        };

        NavigateCommand = new DelegateCommand<NavMenuItem>(NavigateToItem);

        // 初始化选中第一项（实际首次导航由 App.OnInitialized 触发）
        _selectedMenuItem = MenuItems[0];
    }

    public ObservableCollection<NavMenuItem> MenuItems { get; }

    public DelegateCommand<NavMenuItem> NavigateCommand { get; }

    public NavMenuItem? SelectedMenuItem
    {
        get => _selectedMenuItem;
        set
        {
            if (SetProperty(ref _selectedMenuItem, value) && value is not null)
            {
                NavigateToItem(value);
            }
        }
    }

    public string CurrentPageTitle
    {
        get => _currentPageTitle;
        set => SetProperty(ref _currentPageTitle, value);
    }

    public string CurrentPageSubtitle
    {
        get => _currentPageSubtitle;
        set => SetProperty(ref _currentPageSubtitle, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private void NavigateToItem(NavMenuItem? item)
    {
        if (item is null) return;

        CurrentPageTitle = item.Title;
        CurrentPageSubtitle = item.Subtitle;
        StatusMessage = $"已切换到【{item.Title}】（{item.StageTag}）· 真实通信模块已就绪";

        _regionManager.RequestNavigate(RegionNames.ContentRegion, item.ViewName);
    }
}
