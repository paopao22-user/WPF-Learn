using System.Collections.ObjectModel;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 01 串口通信页面 ViewModel：
/// 连接 SerialPortView（界面）与 SerialPortService（底层串口通信），
/// 重点实践：事件订阅、Dispatcher 异步切回 UI 线程（防死锁）、命令可执行状态联动与电子秤业务分帧提取。
/// </summary>
public class SerialPortViewModel : BindableBase
{
    private const int MaxRawBufferChars = 8000;
    private const int MaxLogEntries = 200;

    // 电子秤业务帧正则：匹配如 "WEIGHT:12.56kg" 或 "WEIGHT: 12.56 kg"
    private static readonly Regex WeightRegex = new(
        @"WEIGHT\s*:\s*([+-]?\d+(?:\.\d+)?)\s*(kg|g)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly SerialPortService _serialService;
    private readonly IEventAggregator _eventAggregator;

    private bool _isConnected;
    private bool _isBusy;
    private string _selectedPort = string.Empty;
    private int _selectedBaudRate = 9600;
    private int _selectedDataBits = 8;
    private string _selectedParity = "None";
    private string _selectedStopBits = "One";
    private string _delimiterText = "\\r\\n";
    private int _timeoutMs = 2000;
    private bool _isHexSend;
    private bool _isHexDisplay;
    private string _sendPayload = "READ_WEIGHT\\r\\n";
    private string _parsedWeight = "-- kg";
    private string _lastFrameSummary = "等待串口接收完整定界帧...";
    private int _receivedFrameCount;
    private string _rawReceiveBuffer = string.Empty;

    public SerialPortViewModel(SerialPortService serialService, IEventAggregator eventAggregator)
    {
        _serialService = serialService;
        _eventAggregator = eventAggregator;

        PortNames = new ObservableCollection<string>();
        BaudRates = new ObservableCollection<int> { 4800, 9600, 19200, 38400, 57600, 115200 };
        DataBitsOptions = new ObservableCollection<int> { 7, 8 };
        ParityOptions = new ObservableCollection<string> { "None", "Odd", "Even" };
        StopBitsOptions = new ObservableCollection<string> { "One", "OnePointFive", "Two" };
        Logs = new ObservableCollection<CommLogEntry>();

        // 绑定 Prism DelegateCommand，并用 ObservesProperty 自动联动按钮启用/禁用态
        RefreshPortsCommand = new DelegateCommand(RefreshPorts);
        OpenPortCommand = new DelegateCommand(OpenPort, () => !IsConnected)
            .ObservesProperty(() => IsConnected);
        ClosePortCommand = new DelegateCommand(ClosePort, () => IsConnected)
            .ObservesProperty(() => IsConnected);
        SendCommand = new DelegateCommand(async () => await SendOnceAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        SendAndWaitCommand = new DelegateCommand(async () => await SendAndWaitAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        ClearReceiveCommand = new DelegateCommand(ClearReceive);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        // 订阅底层串口服务事件（注意：这些事件大多在后台线程触发！）
        _serialService.RawDataReceived += OnRawDataReceived;
        _serialService.FrameReceived += OnFrameReceived;
        _serialService.ConnectionStateChanged += OnConnectionStateChanged;
        _serialService.LogGenerated += OnLogGenerated;

        // 同步已有单例状态，并枚举真实本机 COM 口
        IsConnected = _serialService.IsOpen;
        RefreshPorts();

        AppendLog("SYS", "0 ms", "阶段 01 串口通信已就绪：请选择配对的虚拟串口（如 COM1）并点击【打开串口】。", SelectedPort);
    }

    public ObservableCollection<string> PortNames { get; }
    public ObservableCollection<int> BaudRates { get; }
    public ObservableCollection<int> DataBitsOptions { get; }
    public ObservableCollection<string> ParityOptions { get; }
    public ObservableCollection<string> StopBitsOptions { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand RefreshPortsCommand { get; }
    public DelegateCommand OpenPortCommand { get; }
    public DelegateCommand ClosePortCommand { get; }
    public DelegateCommand SendCommand { get; }
    public DelegateCommand SendAndWaitCommand { get; }
    public DelegateCommand ClearReceiveCommand { get; }
    public DelegateCommand ClearLogsCommand { get; }

    public bool IsConnected { get => _isConnected; set => SetProperty(ref _isConnected, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string SelectedPort { get => _selectedPort; set => SetProperty(ref _selectedPort, value); }
    public int SelectedBaudRate { get => _selectedBaudRate; set => SetProperty(ref _selectedBaudRate, value); }
    public int SelectedDataBits { get => _selectedDataBits; set => SetProperty(ref _selectedDataBits, value); }
    public string SelectedParity { get => _selectedParity; set => SetProperty(ref _selectedParity, value); }
    public string SelectedStopBits { get => _selectedStopBits; set => SetProperty(ref _selectedStopBits, value); }
    public string DelimiterText { get => _delimiterText; set => SetProperty(ref _delimiterText, value); }
    public int TimeoutMs { get => _timeoutMs; set => SetProperty(ref _timeoutMs, value); }
    public bool IsHexSend { get => _isHexSend; set => SetProperty(ref _isHexSend, value); }
    public bool IsHexDisplay { get => _isHexDisplay; set => SetProperty(ref _isHexDisplay, value); }
    public string SendPayload { get => _sendPayload; set => SetProperty(ref _sendPayload, value); }
    public string ParsedWeight { get => _parsedWeight; set => SetProperty(ref _parsedWeight, value); }
    public string LastFrameSummary { get => _lastFrameSummary; set => SetProperty(ref _lastFrameSummary, value); }
    public int ReceivedFrameCount { get => _receivedFrameCount; set => SetProperty(ref _receivedFrameCount, value); }
    public string RawReceiveBuffer { get => _rawReceiveBuffer; set => SetProperty(ref _rawReceiveBuffer, value); }

    /// <summary>刷新本机所有 COM 口（自动去重 + 自然数字排序）。</summary>
    private void RefreshPorts()
    {
        string previous = SelectedPort;
        List<string> ports = SerialPortService.GetAvailablePorts();

        PortNames.Clear();
        foreach (string p in ports)
        {
            PortNames.Add(p);
        }

        if (!string.IsNullOrEmpty(previous) && PortNames.Contains(previous))
        {
            SelectedPort = previous;
        }
        else if (PortNames.Count > 0)
        {
            SelectedPort = PortNames[0];
        }
        else
        {
            SelectedPort = string.Empty;
        }

        AppendLog("SYS", "0 ms", $"枚举本机串口完成，共发现 {PortNames.Count} 个可用端口。", string.Join(", ", PortNames));
    }

    private void OpenPort()
    {
        try
        {
            var options = new SerialPortOptions
            {
                PortName = SelectedPort,
                BaudRate = SelectedBaudRate,
                DataBits = SelectedDataBits,
                Parity = Enum.Parse<Parity>(SelectedParity),
                StopBits = Enum.Parse<StopBits>(SelectedStopBits),
                Delimiter = DelimiterText,
                ReadTimeoutMs = TimeoutMs,
                WriteTimeoutMs = TimeoutMs
            };

            _serialService.Open(options);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"打开串口失败：{ex.Message}", SelectedPort);
        }
    }

    private void ClosePort()
    {
        _serialService.Close();
    }

    /// <summary>单向发送 ASCII 或 HEX 数据。</summary>
    private async Task SendOnceAsync()
    {
        try
        {
            byte[] payload = BuildPayloadBytes();
            IsBusy = true;
            await _serialService.SendBytesAsync(payload);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"发送失败：{ex.Message}", SendPayload);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>发送请求并挂起等待下一条完整定界帧（验证 TaskCompletionSource + 超时控制）。</summary>
    private async Task SendAndWaitAsync()
    {
        try
        {
            byte[] payload = BuildPayloadBytes();
            int effectiveTimeout = TimeoutMs > 0 ? TimeoutMs : 2000;

            IsBusy = true;
            string reply = await _serialService.SendAndWaitResponseAsync(payload, effectiveTimeout);
            LastFrameSummary = $"[{DateTime.Now:HH:mm:ss.fff}] 请求-应答收到：{reply}";
        }
        catch (TimeoutException)
        {
            LastFrameSummary = $"[{DateTime.Now:HH:mm:ss.fff}] 请求超时（{TimeoutMs} ms 未收到应答帧）";
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"请求应答异常：{ex.Message}", SendPayload);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>根据 HEX/ASCII 勾选状态把文本框内容编码为待发送字节数组。</summary>
    private byte[] BuildPayloadBytes()
    {
        if (IsHexSend)
        {
            return SerialPortService.ParseHexString(SendPayload);
        }

        string text = SerialPortService.UnescapeControlChars(SendPayload);
        if (string.IsNullOrEmpty(text))
            throw new FormatException("ASCII 发送内容不能为空。");

        return Encoding.ASCII.GetBytes(text);
    }

    private void ClearReceive()
    {
        RawReceiveBuffer = string.Empty;
        ReceivedFrameCount = 0;
        ParsedWeight = "-- kg";
        LastFrameSummary = "已清空接收区，等待新数据...";
    }

    // ==================== 底层事件回调（统一用 BeginInvoke 安全切回 UI 线程） ====================

    private void OnRawDataReceived(byte[] chunk)
    {
        // 注意：必须用 Dispatcher.BeginInvoke（异步投递），切勿用同步 Dispatcher.Invoke！
        // 原因：UI 线程调用 SerialPort.Close() 时会等待 DataReceived 回调线程退出；
        // 若回调线程正用同步 Invoke 等待 UI 线程，则会瞬间发生经典“串口关闭 UI 死锁”！
        string displaySegment = IsHexDisplay
            ? $"[{DateTime.Now:HH:mm:ss.fff} HEX({chunk.Length}B)] {SerialPortService.FormatHex(chunk)}\r\n"
            : $"[{DateTime.Now:HH:mm:ss.fff} RAW({chunk.Length}B)] {EscapeVisibleControlChars(Encoding.ASCII.GetString(chunk))}\r\n";

        RunOnUiThread(() =>
        {
            string combined = RawReceiveBuffer + displaySegment;
            if (combined.Length > MaxRawBufferChars)
            {
                combined = combined[^MaxRawBufferChars..];
            }
            RawReceiveBuffer = combined;
        });
    }

    private void OnFrameReceived(string frameText, byte[] frameBytes)
    {
        RunOnUiThread(() =>
        {
            ReceivedFrameCount++;
            LastFrameSummary = $"[{DateTime.Now:HH:mm:ss.fff}] 第 {ReceivedFrameCount} 帧：{frameText}";

            // 电子秤业务解析：提取 WEIGHT:12.56kg 中的数值与单位
            var match = WeightRegex.Match(frameText);
            if (match.Success)
            {
                string numeric = match.Groups[1].Value;
                string unit = string.IsNullOrWhiteSpace(match.Groups[2].Value) ? "kg" : match.Groups[2].Value;
                ParsedWeight = $"{numeric} {unit}";
                AppendLog("RX", "-", $"分帧并解析电子秤重量成功 = {ParsedWeight}", frameText);
            }
            else
            {
                AppendLog("RX", "-", $"收到完整定界帧（非电子秤格式，原样保留）", frameText);
            }
        });
    }

    private void OnConnectionStateChanged(bool isOpen, string message)
    {
        RunOnUiThread(() =>
        {
            IsConnected = isOpen;
            LastFrameSummary = $"[{DateTime.Now:HH:mm:ss}] {message}";
        });
    }

    private void OnLogGenerated(string direction, string elapsedMs, string message, string rawFrame)
    {
        RunOnUiThread(() => AppendLog(direction, elapsedMs, message, rawFrame));
    }

    private void AppendLog(string direction, string elapsedMs, string message, string rawFrame)
    {
        var entry = new CommLogEntry
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Protocol = "Serial",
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

    private static string EscapeVisibleControlChars(string text)
    {
        return text
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }
}
