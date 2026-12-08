using System.Collections.ObjectModel;
using System.Net;
using System.Text.Json;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 03 UDP 通信页面 ViewModel：
/// 支持本地端口绑定/释放、单播发送、局域网广播发现设备（自动解析设备 JSON 应答并刷新发现列表）。
/// </summary>
public class UdpViewModel : BindableBase
{
    private const int MaxLogEntries = 200;

    private readonly UdpService _udpService;
    private readonly IEventAggregator _eventAggregator;

    private bool _isBound;
    private bool _isBusy;
    private string _statusText = "未绑定";
    private int _localPort = 9500;
    private string _remoteIp = "255.255.255.255";
    private int _remotePort = 9501;
    private bool _enableBroadcast = true;
    private string _sendPayload = "{\"cmd\":\"DISCOVER_DEVICES\"}";

    public UdpViewModel(UdpService udpService, IEventAggregator eventAggregator)
    {
        _udpService = udpService;
        _eventAggregator = eventAggregator;

        DiscoveredDevices = new ObservableCollection<DeviceCardModel>();
        Logs = new ObservableCollection<CommLogEntry>();

        BindCommand = new DelegateCommand(BindPort, () => !IsBound)
            .ObservesProperty(() => IsBound);
        UnbindCommand = new DelegateCommand(UnbindPort, () => IsBound)
            .ObservesProperty(() => IsBound);
        SendCommand = new DelegateCommand(async () => await SendOnceAsync(), () => IsBound && !IsBusy)
            .ObservesProperty(() => IsBound)
            .ObservesProperty(() => IsBusy);
        DiscoverCommand = new DelegateCommand(async () => await BroadcastDiscoverAsync(), () => IsBound && !IsBusy)
            .ObservesProperty(() => IsBound)
            .ObservesProperty(() => IsBusy);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        _udpService.BindingStateChanged += OnBindingStateChanged;
        _udpService.DatagramReceived += OnDatagramReceived;
        _udpService.LogGenerated += OnLogGenerated;

        IsBound = _udpService.IsBound;
        AppendLog("SYS", "0 ms", "阶段 03 UDP 通信已就绪：点击【绑定本地端口】后可配合 Simulator[4] 体验局域网广播发现。", "Local=9500 -> Remote=9501");
    }

    public ObservableCollection<DeviceCardModel> DiscoveredDevices { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand BindCommand { get; }
    public DelegateCommand UnbindCommand { get; }
    public DelegateCommand SendCommand { get; }
    public DelegateCommand DiscoverCommand { get; }
    public DelegateCommand ClearLogsCommand { get; }

    public bool IsBound { get => _isBound; set => SetProperty(ref _isBound, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public int LocalPort { get => _localPort; set => SetProperty(ref _localPort, value); }
    public string RemoteIp { get => _remoteIp; set => SetProperty(ref _remoteIp, value); }
    public int RemotePort { get => _remotePort; set => SetProperty(ref _remotePort, value); }
    public bool EnableBroadcast { get => _enableBroadcast; set => SetProperty(ref _enableBroadcast, value); }
    public string SendPayload { get => _sendPayload; set => SetProperty(ref _sendPayload, value); }

    private void BindPort()
    {
        try
        {
            _udpService.Bind(new UdpOptions
            {
                LocalPort = LocalPort,
                EnableBroadcast = EnableBroadcast
            });
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"绑定 UDP 端口失败：{ex.Message}", $"LocalPort={LocalPort}");
        }
    }

    private void UnbindPort()
    {
        _udpService.Unbind();
    }

    private async Task SendOnceAsync()
    {
        try
        {
            IsBusy = true;
            await _udpService.SendAsync(RemoteIp, RemotePort, SendPayload);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"发送 UDP 数据报失败：{ex.Message}", $"{RemoteIp}:{RemotePort}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task BroadcastDiscoverAsync()
    {
        try
        {
            IsBusy = true;
            DiscoveredDevices.Clear();
            await _udpService.BroadcastDiscoverAsync(RemotePort, SendPayload, collectWindowMs: 1200);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"广播发现异常：{ex.Message}", $"Port={RemotePort}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnBindingStateChanged(bool bound, string status)
    {
        RunOnUiThread(() =>
        {
            IsBound = bound;
            StatusText = status;
        });
    }

    private void OnDatagramReceived(IPEndPoint remoteEndPoint, string payload, byte[] raw)
    {
        // 尝试解析设备发现 JSON 应答（如 {"name":"温控仪-01","deviceId":"SN-TEMP-001","status":"READY"}）
        string deviceName = "未知 UDP 设备";
        string deviceId = payload.Length > 28 ? payload[..28] + "..." : payload;
        string note = $"收到 {raw.Length} 字节原始数据报";

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.TryGetProperty("name", out var nameProp))
                deviceName = nameProp.GetString() ?? deviceName;
            if (root.TryGetProperty("deviceId", out var idProp))
                deviceId = idProp.GetString() ?? deviceId;
            if (root.TryGetProperty("status", out var statusProp))
                note = $"状态: {statusProp.GetString()}";
        }
        catch
        {
            // 非 JSON 纯文本报文也正常展示
        }

        string endpointKey = remoteEndPoint.ToString();
        RunOnUiThread(() =>
        {
            var existing = DiscoveredDevices.FirstOrDefault(d => d.Endpoint == endpointKey && d.CurrentValue == deviceId);
            if (existing is not null)
            {
                DiscoveredDevices.Remove(existing);
            }

            DiscoveredDevices.Insert(0, new DeviceCardModel
            {
                DeviceName = deviceName,
                Protocol = "UDP",
                Endpoint = endpointKey,
                CurrentValue = deviceId,
                Note = note,
                IsOnline = true,
                LastHeartbeat = DateTime.Now.ToString("HH:mm:ss")
            });
        });
    }

    private void OnLogGenerated(string direction, string elapsedMs, string message, string rawFrame)
    {
        RunOnUiThread(() => AppendLog(direction, elapsedMs, message, rawFrame, publishGlobally: false));
    }

    private void AppendLog(string direction, string elapsedMs, string message, string rawFrame, bool publishGlobally = true)
    {
        var entry = new CommLogEntry
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Protocol = "UDP",
            Direction = direction,
            ElapsedMs = elapsedMs,
            Message = message,
            RawFrame = rawFrame
        };

        Logs.Insert(0, entry);
        while (Logs.Count > MaxLogEntries) Logs.RemoveAt(Logs.Count - 1);

        if (publishGlobally)
            _eventAggregator.GetEvent<CommLogPublishedEvent>().Publish(entry);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) { action(); return; }
        dispatcher.BeginInvoke(action);
    }
}
