using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;
using S7.Net;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 06 西门子 S7 通信页面 ViewModel：
/// 支持 CPU 型号/IP/Rack/Slot 连接、DB/M/I/Q 单点读写、DB1 连续块批量读取与后台 PeriodicTimer 轮询。
/// </summary>
public class SiemensS7ViewModel : BindableBase
{
    private const int MaxLogEntries = 200;

    private readonly SiemensS7Service _s7Service;
    private readonly IEventAggregator _eventAggregator;
    private CancellationTokenSource? _pollCts;

    private bool _isConnected;
    private bool _isPolling;
    private bool _isBusy;
    private string _statusText = "未连接";
    private string _selectedCpuType = "S7-1200";
    private string _ipAddress = "127.0.0.1";
    private short _rack = 0;
    private short _slot = 1;
    private string _addressExpression = "DB1.DBD4";
    private string _selectedDataType = "Real (Float32)";
    private string _writeValue = "125.4";

    public SiemensS7ViewModel(SiemensS7Service s7Service, IEventAggregator eventAggregator)
    {
        _s7Service = s7Service;
        _eventAggregator = eventAggregator;

        CpuTypes = new ObservableCollection<string> { "S7-1200", "S7-1500", "S7-300", "S7-400", "S7-200Smart" };
        DataTypes = new ObservableCollection<string> { "Bool", "Int (Int16)", "DInt (Int32)", "Real (Float32)", "Word" };

        Tags = new ObservableCollection<S7TagItemModel>
        {
            new() { Address = "DB1.DBX0.0", Area = "DB1", DataType = "Bool", Description = "产线运行使能位（偏移0.0）", Value = "--", Quality = "待读取" },
            new() { Address = "DB1.DBW2", Area = "DB1", DataType = "Int", Description = "当前工步编号（偏移2）", Value = "--", Quality = "待读取" },
            new() { Address = "DB1.DBD4", Area = "DB1", DataType = "Real", Description = "主轴设定位置 mm（偏移4）", Value = "--", Quality = "待读取" },
            new() { Address = "M0.0", Area = "M 区", DataType = "Bool", Description = "心跳标志位", Value = "--", Quality = "待读取" },
            new() { Address = "I0.0", Area = "I 区", DataType = "Bool", Description = "急停按钮输入", Value = "--", Quality = "待读取" },
            new() { Address = "Q0.0", Area = "Q 区", DataType = "Bool", Description = "绿色运行指示灯输出", Value = "--", Quality = "待读取" },
        };

        Logs = new ObservableCollection<CommLogEntry>();

        ConnectCommand = new DelegateCommand(async () => await ConnectAsync(), () => !IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        DisconnectCommand = new DelegateCommand(Disconnect, () => IsConnected || IsPolling)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsPolling);
        ReadSingleCommand = new DelegateCommand(async () => await ReadSingleAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        WriteSingleCommand = new DelegateCommand(async () => await WriteSingleAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        BatchReadDbCommand = new DelegateCommand(async () => await BatchReadDb1Async(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        TogglePollingCommand = new DelegateCommand(TogglePolling, () => IsConnected)
            .ObservesProperty(() => IsConnected);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        _s7Service.ConnectionStateChanged += OnConnectionStateChanged;
        _s7Service.LogGenerated += OnLogGenerated;

        IsConnected = _s7Service.IsConnected;
        AppendLog("SYS", "0 ms", "阶段 06 西门子 S7 已就绪（S7.NetPlus 0.20.0）：可对接本地 Snap7 Server (127.0.0.1:102) 或真实 S7-1200/1500。", "Port=102");
    }

    public ObservableCollection<string> CpuTypes { get; }
    public ObservableCollection<string> DataTypes { get; }
    public ObservableCollection<S7TagItemModel> Tags { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand ConnectCommand { get; }
    public DelegateCommand DisconnectCommand { get; }
    public DelegateCommand ReadSingleCommand { get; }
    public DelegateCommand WriteSingleCommand { get; }
    public DelegateCommand BatchReadDbCommand { get; }
    public DelegateCommand TogglePollingCommand { get; }
    public DelegateCommand ClearLogsCommand { get; }

    public bool IsConnected { get => _isConnected; set => SetProperty(ref _isConnected, value); }
    public bool IsPolling
    {
        get => _isPolling;
        set
        {
            if (SetProperty(ref _isPolling, value))
                RaisePropertyChanged(nameof(PollingButtonText));
        }
    }
    public string PollingButtonText => IsPolling ? "停止后台轮询" : "后台轮询";
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public string SelectedCpuType { get => _selectedCpuType; set => SetProperty(ref _selectedCpuType, value); }
    public string IpAddress { get => _ipAddress; set => SetProperty(ref _ipAddress, value); }
    public short Rack { get => _rack; set => SetProperty(ref _rack, value); }
    public short Slot { get => _slot; set => SetProperty(ref _slot, value); }
    public string AddressExpression { get => _addressExpression; set => SetProperty(ref _addressExpression, value); }
    public string SelectedDataType { get => _selectedDataType; set => SetProperty(ref _selectedDataType, value); }
    public string WriteValue { get => _writeValue; set => SetProperty(ref _writeValue, value); }

    private async Task ConnectAsync()
    {
        try
        {
            IsBusy = true;
            await _s7Service.ConnectAsync(new SiemensS7Options
            {
                CpuType = MapCpuType(SelectedCpuType),
                IpAddress = IpAddress.Trim(),
                Rack = Rack,
                Slot = Slot,
                TimeoutMs = 2500
            });
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"连接 S7 PLC 失败：{ex.Message}（提示：若无真机请先启动 Snap7 Server 监听 102 端口）", $"{IpAddress}:102");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Disconnect()
    {
        StopPolling();
        _s7Service.Disconnect();
    }

    private async Task ReadSingleAsync()
    {
        try
        {
            IsBusy = true;
            object? val = await _s7Service.ReadVariableAsync(AddressExpression, SelectedDataType);
            UpdateTagRow(AddressExpression.Trim().ToUpperInvariant(), val?.ToString() ?? "null", "Good");
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"S7 单点读取失败：{ex.Message}", AddressExpression);
            UpdateTagRow(AddressExpression.Trim().ToUpperInvariant(), "ERR", "Bad");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task WriteSingleAsync()
    {
        try
        {
            IsBusy = true;
            await _s7Service.WriteVariableAsync(AddressExpression, SelectedDataType, WriteValue);
            UpdateTagRow(AddressExpression.Trim().ToUpperInvariant(), WriteValue, "Written");
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"S7 单点写入失败：{ex.Message}", $"{AddressExpression}={WriteValue}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 连续地址批量块读取演示：一次读取 DB1[0..7] 共 8 字节，本地拆解出 DBX0.0 + DBW2 + DBD4！
    /// </summary>
    private async Task BatchReadDb1Async()
    {
        try
        {
            IsBusy = true;
            byte[] block = await _s7Service.ReadDbBlockBytesAsync(dbNumber: 1, startByteAddress: 0, byteCount: 8);
            if (block.Length >= 8)
            {
                bool bit0 = (block[0] & 0x01) != 0;
                short word2 = BinaryPrimitives.ReadInt16BigEndian(block.AsSpan(2, 2));
                float real4 = BinaryPrimitives.ReadSingleBigEndian(block.AsSpan(4, 4));

                UpdateTagRow("DB1.DBX0.0", bit0.ToString(), "Good (批量)");
                UpdateTagRow("DB1.DBW2", word2.ToString(), "Good (批量)");
                UpdateTagRow("DB1.DBD4", real4.ToString("F2"), "Good (批量)");
            }
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"DB1 批量读取失败：{ex.Message}", "DB1[0..7]");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void TogglePolling()
    {
        if (IsPolling)
        {
            StopPolling();
            return;
        }

        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        IsPolling = true;
        AppendLog("SYS", "0 ms", "已启动西门子 S7 后台轮询（每 1000ms 批量采集 DB1[0..7]）。", $"{IpAddress}:102");

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000));
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    if (!_s7Service.IsConnected) break;
                    try
                    {
                        byte[] block = await _s7Service.ReadDbBlockBytesAsync(1, 0, 8, token);
                        if (block.Length >= 8)
                        {
                            bool bit0 = (block[0] & 0x01) != 0;
                            short word2 = BinaryPrimitives.ReadInt16BigEndian(block.AsSpan(2, 2));
                            float real4 = BinaryPrimitives.ReadSingleBigEndian(block.AsSpan(4, 4));

                            RunOnUiThread(() =>
                            {
                                UpdateTagRow("DB1.DBX0.0", bit0.ToString(), "Good (轮询)");
                                UpdateTagRow("DB1.DBW2", word2.ToString(), "Good (轮询)");
                                UpdateTagRow("DB1.DBD4", real4.ToString("F2"), "Good (轮询)");
                            });
                        }
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        RunOnUiThread(() => AppendLog("WARN", "-", $"S7 轮询异常：{ex.Message}", "DB1"));
                    }
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                RunOnUiThread(() => IsPolling = false);
            }
        }, token);
    }

    private void StopPolling()
    {
        if (_pollCts is not null)
        {
            try { _pollCts.Cancel(); } catch { }
            _pollCts.Dispose();
            _pollCts = null;
        }
        IsPolling = false;
    }

    private void UpdateTagRow(string address, string value, string quality)
    {
        int idx = -1;
        for (int i = 0; i < Tags.Count; i++)
        {
            if (string.Equals(Tags[i].Address, address, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        if (idx >= 0)
        {
            var old = Tags[idx];
            Tags[idx] = new S7TagItemModel
            {
                Address = old.Address,
                Area = old.Area,
                DataType = old.DataType,
                Description = old.Description,
                Value = value,
                Quality = quality
            };
        }
        else
        {
            Tags.Insert(0, new S7TagItemModel
            {
                Address = address,
                Area = address.StartsWith("DB", StringComparison.OrdinalIgnoreCase) ? "DB" : address[..1],
                DataType = SelectedDataType,
                Description = "自定义读取点位",
                Value = value,
                Quality = quality
            });
        }
    }

    private static CpuType MapCpuType(string name) => name switch
    {
        "S7-1500" => CpuType.S71500,
        "S7-300" => CpuType.S7300,
        "S7-400" => CpuType.S7400,
        "S7-200Smart" => CpuType.S7200Smart,
        _ => CpuType.S71200
    };

    private void OnConnectionStateChanged(bool connected, string status)
    {
        RunOnUiThread(() =>
        {
            IsConnected = connected;
            StatusText = status;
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
            Protocol = "SiemensS7",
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
