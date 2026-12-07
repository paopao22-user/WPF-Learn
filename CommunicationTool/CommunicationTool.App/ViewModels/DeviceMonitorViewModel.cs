using System.Collections.ObjectModel;
using System.Windows;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using Prism.Commands;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 08 综合设备监控首页 ViewModel：
/// 接收 DeviceMonitorService 发布的不可变 MonitorDashboardSnapshot 快照，实时驱动 KPI 统计卡片与 6 台设备绿/红指示灯！
/// </summary>
public class DeviceMonitorViewModel : BindableBase
{
    private readonly DeviceMonitorService _monitorService;

    private bool _isRunning;
    private int _totalCount;
    private int _onlineCount;
    private int _offlineCount;
    private string _monitorHint = "就绪 · 点击【全部启动轮询】开启 6 台设备 Task.WhenAll 并行心跳监控，或点击【触发断线重连演示】观察完整绿->红->重连->绿状态机！";

    public DeviceMonitorViewModel(DeviceMonitorService monitorService)
    {
        _monitorService = monitorService;
        Devices = new ObservableCollection<DeviceCardModel>();

        StartAllCommand = new DelegateCommand(StartAll, () => !IsRunning)
            .ObservesProperty(() => IsRunning);
        StopAllCommand = new DelegateCommand(StopAll, () => IsRunning)
            .ObservesProperty(() => IsRunning);
        TriggerFaultDemoCommand = new DelegateCommand(TriggerFaultDemo);

        _monitorService.SnapshotPublished += OnSnapshotPublished;

        // 首次进入加载当前快照
        ApplySnapshot(_monitorService.GetCurrentSnapshot());
        IsRunning = _monitorService.IsRunning;
    }

    public ObservableCollection<DeviceCardModel> Devices { get; }

    public DelegateCommand StartAllCommand { get; }
    public DelegateCommand StopAllCommand { get; }
    public DelegateCommand TriggerFaultDemoCommand { get; }

    public bool IsRunning { get => _isRunning; set => SetProperty(ref _isRunning, value); }
    public int TotalCount { get => _totalCount; set => SetProperty(ref _totalCount, value); }
    public int OnlineCount { get => _onlineCount; set => SetProperty(ref _onlineCount, value); }
    public int OfflineCount { get => _offlineCount; set => SetProperty(ref _offlineCount, value); }
    public string MonitorHint { get => _monitorHint; set => SetProperty(ref _monitorHint, value); }

    private void StartAll()
    {
        _monitorService.StartMonitoring();
        IsRunning = true;
    }

    private void StopAll()
    {
        _monitorService.StopMonitoring();
        IsRunning = false;
    }

    private void TriggerFaultDemo()
    {
        _monitorService.TriggerDisconnectReconnectDemo();
        IsRunning = _monitorService.IsRunning;
    }

    private void OnSnapshotPublished(MonitorDashboardSnapshot snapshot)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            ApplySnapshot(snapshot);
            return;
        }
        dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(MonitorDashboardSnapshot snapshot)
    {
        Devices.Clear();
        foreach (var d in snapshot.Devices)
        {
            Devices.Add(d);
        }

        TotalCount = snapshot.TotalCount;
        OnlineCount = snapshot.OnlineCount;
        OfflineCount = snapshot.OfflineCount;
        MonitorHint = snapshot.LastCycleSummary;
    }
}
