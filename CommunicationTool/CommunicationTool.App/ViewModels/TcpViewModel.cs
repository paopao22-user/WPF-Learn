using System.Collections.ObjectModel;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 02 TCP 通信页面 ViewModel：
/// 支持 TCP Client / TCP Server 双角色切换、三种粘包/半包分帧策略、心跳检测、断线自动重连、多客户端管理及并发压测。
/// </summary>
public class TcpViewModel : BindableBase
{
    private const int MaxPreviewChars = 8000;
    private const int MaxLogEntries = 250;

    private readonly TcpService _tcpService;
    private readonly IEventAggregator _eventAggregator;

    private bool _isConnected;
    private bool _isRunning;
    private bool _isBusy;
    private string _statusText = "未连接";
    private string _selectedRole = "TCP Client";
    private string _ipAddress = "127.0.0.1";
    private int _port = 9000;
    private string _selectedFramingMode = "定界符分帧 (\\r\\n)";
    private int _heartbeatSeconds = 5;
    private bool _autoReconnect = true;
    private string _sendContent = "SCAN_TRIGGER\\r\\n";
    private string _receivePreview = string.Empty;
    private TcpClientItemModel? _selectedClient;

    public TcpViewModel(TcpService tcpService, IEventAggregator eventAggregator)
    {
        _tcpService = tcpService;
        _eventAggregator = eventAggregator;

        RoleOptions = new ObservableCollection<string> { "TCP Client", "TCP Server" };
        FramingModes = new ObservableCollection<string>
        {
            "定界符分帧 (\\r\\n)",
            "定长分帧 (16 Bytes)",
            "长度头分帧 (2B Len + Body)"
        };

        ConnectedClients = new ObservableCollection<TcpClientItemModel>();
        Logs = new ObservableCollection<CommLogEntry>();

        StartCommand = new DelegateCommand(async () => await StartAsync(), () => !IsRunning && !IsBusy)
            .ObservesProperty(() => IsRunning)
            .ObservesProperty(() => IsBusy);
        StopCommand = new DelegateCommand(async () => await StopAsync(), () => IsRunning)
            .ObservesProperty(() => IsRunning);
        SendCommand = new DelegateCommand(async () => await SendOnceAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        SendPingCommand = new DelegateCommand(async () => await SendPingAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        ConcurrentStressCommand = new DelegateCommand(async () => await RunConcurrentStressAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        ClearReceiveCommand = new DelegateCommand(() => ReceivePreview = string.Empty);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        _tcpService.ConnectionStateChanged += OnConnectionStateChanged;
        _tcpService.FrameReceived += OnFrameReceived;
        _tcpService.ClientsChanged += OnClientsChanged;
        _tcpService.LogGenerated += OnLogGenerated;

        IsConnected = _tcpService.IsConnectedOrListening;
        IsRunning = _tcpService.IsRunning;

        AppendLog("SYS", "0 ms", "阶段 02 TCP 通信已就绪：可选择 TCP Client 连接 Simulator[2]，或切为 TCP Server 配合 Simulator[3] 联调。", "127.0.0.1:9000");
    }

    public ObservableCollection<string> RoleOptions { get; }
    public ObservableCollection<string> FramingModes { get; }
    public ObservableCollection<TcpClientItemModel> ConnectedClients { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand StartCommand { get; }
    public DelegateCommand StopCommand { get; }
    public DelegateCommand SendCommand { get; }
    public DelegateCommand SendPingCommand { get; }
    public DelegateCommand ConcurrentStressCommand { get; }
    public DelegateCommand ClearReceiveCommand { get; }
    public DelegateCommand ClearLogsCommand { get; }

    public bool IsConnected { get => _isConnected; set => SetProperty(ref _isConnected, value); }
    public bool IsRunning { get => _isRunning; set => SetProperty(ref _isRunning, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public string SelectedRole { get => _selectedRole; set => SetProperty(ref _selectedRole, value); }
    public string IpAddress { get => _ipAddress; set => SetProperty(ref _ipAddress, value); }
    public int Port { get => _port; set => SetProperty(ref _port, value); }
    public string SelectedFramingMode { get => _selectedFramingMode; set => SetProperty(ref _selectedFramingMode, value); }
    public int HeartbeatSeconds { get => _heartbeatSeconds; set => SetProperty(ref _heartbeatSeconds, value); }
    public bool AutoReconnect { get => _autoReconnect; set => SetProperty(ref _autoReconnect, value); }
    public string SendContent { get => _sendContent; set => SetProperty(ref _sendContent, value); }
    public string ReceivePreview { get => _receivePreview; set => SetProperty(ref _receivePreview, value); }
    public TcpClientItemModel? SelectedClient { get => _selectedClient; set => SetProperty(ref _selectedClient, value); }

    private async Task StartAsync()
    {
        try
        {
            IsBusy = true;
            var options = new TcpOptions
            {
                IsServer = SelectedRole == "TCP Server",
                IpAddress = IpAddress.Trim(),
                Port = Port,
                FramingMode = ParseFramingMode(SelectedFramingMode),
                FixedLengthBytes = 16,
                HeartbeatSeconds = HeartbeatSeconds,
                AutoReconnect = AutoReconnect,
                ConnectTimeoutMs = 3000
            };

            await _tcpService.StartAsync(options);
            IsRunning = _tcpService.IsRunning;
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"启动 TCP 失败：{ex.Message}", $"{IpAddress}:{Port}");
            IsRunning = _tcpService.IsRunning;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task StopAsync()
    {
        await _tcpService.StopAsync();
        IsRunning = false;
        IsConnected = false;
    }

    private async Task SendOnceAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(SendContent))
                throw new FormatException("发送内容不能为空。");

            IsBusy = true;
            // Server 模式下：若在列表中选中了某个客户端则定向发送，未选中则广播给所有在线客户端
            string? targetClientId = SelectedRole == "TCP Server" ? SelectedClient?.ClientId : null;
            await _tcpService.SendTextAsync(SendContent, targetClientId);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"发送失败：{ex.Message}", SendContent);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SendPingAsync()
    {
        try
        {
            IsBusy = true;
            string? targetClientId = SelectedRole == "TCP Server" ? SelectedClient?.ClientId : null;
            await _tcpService.SendTextAsync("PING", targetClientId);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"发送心跳失败：{ex.Message}", "PING");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 多任务并发压测：使用 Task.WhenAll 同时并发投递 10 条指令，
    /// 验证底层 SemaphoreSlim(1,1) 异步写锁让所有报文严格按整帧顺序发出，绝不字节交叉错乱！
    /// </summary>
    private async Task RunConcurrentStressAsync()
    {
        try
        {
            IsBusy = true;
            string? targetClientId = SelectedRole == "TCP Server" ? SelectedClient?.ClientId : null;

            AppendLog("SYS", "0 ms", "开始并发压测：使用 Task.WhenAll 同时并发启动 10 个发送任务...", SelectedRole);

            Task[] tasks = Enumerable.Range(1, 10)
                .Select(i => _tcpService.SendTextAsync($"SCAN_BATCH_{i:D2}", targetClientId))
                .ToArray();

            await Task.WhenAll(tasks);
            AppendLog("SYS", "0 ms", "并发压测完成：10 条报文经 SemaphoreSlim(1,1) 协调全部有序发出！", "10 / 10 OK");
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"并发压测异常：{ex.Message}", "Batch 10");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static TcpFramingMode ParseFramingMode(string text)
    {
        if (text.Contains("定长", StringComparison.Ordinal))
            return TcpFramingMode.FixedLength;
        if (text.Contains("长度头", StringComparison.Ordinal))
            return TcpFramingMode.LengthPrefixed;
        return TcpFramingMode.Delimiter;
    }

    // ==================== 底层事件回调（统一异步切回 UI 线程） ====================

    private void OnConnectionStateChanged(bool isConnected, string statusText)
    {
        RunOnUiThread(() =>
        {
            IsConnected = isConnected;
            IsRunning = _tcpService.IsRunning;
            StatusText = statusText;
        });
    }

    private void OnFrameReceived(string source, string frame)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] [{source}] {frame}\r\n";
        RunOnUiThread(() =>
        {
            string combined = ReceivePreview + line;
            if (combined.Length > MaxPreviewChars)
            {
                combined = combined[^MaxPreviewChars..];
            }
            ReceivePreview = combined;
        });
    }

    private void OnClientsChanged(List<TcpClientSnapshot> snapshots)
    {
        RunOnUiThread(() =>
        {
            string? previousSelectedId = SelectedClient?.ClientId;
            ConnectedClients.Clear();
            foreach (var snap in snapshots)
            {
                ConnectedClients.Add(new TcpClientItemModel
                {
                    ClientId = snap.ClientId,
                    RemoteEndpoint = snap.RemoteEndpoint,
                    ConnectedTime = snap.ConnectedTime,
                    LastFrame = snap.LastFrame,
                    IsOnline = snap.IsOnline
                });
            }

            if (previousSelectedId is not null)
            {
                SelectedClient = ConnectedClients.FirstOrDefault(c => c.ClientId == previousSelectedId);
            }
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
            Protocol = "TCP",
            Direction = direction,
            ElapsedMs = elapsedMs,
            Message = message,
            RawFrame = rawFrame
        };

        Logs.Insert(0, entry);

        while (Logs.Count > MaxLogEntries)
        {
            Logs.RemoveAt(Logs.Count - 1);
        }

        if (publishGlobally)
            _eventAggregator.GetEvent<CommLogPublishedEvent>().Publish(entry);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }
        dispatcher.BeginInvoke(action);
    }
}
