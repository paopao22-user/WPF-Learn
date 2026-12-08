using CommunicationTool.App.Protocols.Converters;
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
/// 阶段 05 Modbus TCP 页面 ViewModel：
/// 支持 NModbus 库 / 手写 TcpClient 双实现对比、Int16/UInt16/Int32/Float32 解码、
/// 四种字节序（ABCD/BADC/CDAB/DCBA）、工程值 Scale/Offset 正反算，以及带自动重连的 PeriodicTimer 后台轮询！
/// </summary>
public class ModbusTcpViewModel : BindableBase
{
    private const int MaxLogEntries = 220;

    private readonly ModbusTcpService _modbusService;
    private readonly IEventAggregator _eventAggregator;
    private CancellationTokenSource? _pollCts;

    private bool _isConnected;
    private bool _isPolling;
    private bool _isBusy;
    private string _statusText = "未连接";
    private string _driverMode = "NModbus 第三方库";
    private string _ipAddress = "127.0.0.1";
    private int _port = 502;
    private byte _slaveId = 1;
    private int _timeoutMs = 2000;
    private int _pollIntervalMs = 1000;
    private ushort _startAddress = 0;
    private ushort _registerCount = 6;
    private string _selectedDataType = "Float32";
    private string _selectedByteOrder = "ABCD";
    private double _scale = 1.0;
    private double _offset = 0.0;
    private string _writeValue = "36.5";

    public ModbusTcpViewModel(ModbusTcpService modbusService, IEventAggregator eventAggregator)
    {
        _modbusService = modbusService;
        _eventAggregator = eventAggregator;

        DriverModes = new ObservableCollection<string> { "NModbus 第三方库", "手写 TcpClient 协议帧" };
        DataTypes = new ObservableCollection<string> { "Int16", "UInt16", "Int32", "Float32" };
        ByteOrders = new ObservableCollection<string> { "ABCD", "BADC", "CDAB", "DCBA" };
        Registers = new ObservableCollection<RegisterItemModel>();
        Logs = new ObservableCollection<CommLogEntry>();

        ConnectCommand = new DelegateCommand(async () => await ConnectAsync(), () => !IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        DisconnectCommand = new DelegateCommand(Disconnect, () => IsConnected || IsPolling)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsPolling);
        ReadOnceCommand = new DelegateCommand(async () => await ReadOnceAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        WriteConvertedCommand = new DelegateCommand(async () => await WriteConvertedAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        StartPollingCommand = new DelegateCommand(StartPolling, () => IsConnected && !IsPolling)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsPolling);
        StopPollingCommand = new DelegateCommand(StopPolling, () => IsPolling)
            .ObservesProperty(() => IsPolling);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        _modbusService.ConnectionStateChanged += OnConnectionStateChanged;
        _modbusService.LogGenerated += OnLogGenerated;

        IsConnected = _modbusService.IsConnected;
        AppendLog("SYS", "0 ms", "阶段 05 Modbus TCP 已就绪：可对接 MThings / Modbus Slave / Simulator[5] (127.0.0.1:502) 对比两种驱动模式。", "127.0.0.1:502");
    }

    public ObservableCollection<string> DriverModes { get; }
    public ObservableCollection<string> DataTypes { get; }
    public ObservableCollection<string> ByteOrders { get; }
    public ObservableCollection<RegisterItemModel> Registers { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand ConnectCommand { get; }
    public DelegateCommand DisconnectCommand { get; }
    public DelegateCommand ReadOnceCommand { get; }
    public DelegateCommand WriteConvertedCommand { get; }
    public DelegateCommand StartPollingCommand { get; }
    public DelegateCommand StopPollingCommand { get; }
    public DelegateCommand ClearLogsCommand { get; }

    public bool IsConnected { get => _isConnected; set => SetProperty(ref _isConnected, value); }
    public bool IsPolling { get => _isPolling; set => SetProperty(ref _isPolling, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public string DriverMode { get => _driverMode; set => SetProperty(ref _driverMode, value); }
    public string IpAddress { get => _ipAddress; set => SetProperty(ref _ipAddress, value); }
    public int Port { get => _port; set => SetProperty(ref _port, value); }
    public byte SlaveId { get => _slaveId; set => SetProperty(ref _slaveId, value); }
    public int TimeoutMs { get => _timeoutMs; set => SetProperty(ref _timeoutMs, value); }
    public int PollIntervalMs { get => _pollIntervalMs; set => SetProperty(ref _pollIntervalMs, value); }
    public ushort StartAddress { get => _startAddress; set => SetProperty(ref _startAddress, value); }
    public ushort RegisterCount { get => _registerCount; set => SetProperty(ref _registerCount, value); }
    public string SelectedDataType { get => _selectedDataType; set => SetProperty(ref _selectedDataType, value); }
    public string SelectedByteOrder { get => _selectedByteOrder; set => SetProperty(ref _selectedByteOrder, value); }
    public double Scale { get => _scale; set => SetProperty(ref _scale, value); }
    public double Offset { get => _offset; set => SetProperty(ref _offset, value); }
    public string WriteValue { get => _writeValue; set => SetProperty(ref _writeValue, value); }

    private ModbusTcpOptions BuildOptions() => new()
    {
        DriverKind = DriverMode.Contains("手写", StringComparison.Ordinal)
            ? ModbusTcpDriverKind.HandwrittenTcp
            : ModbusTcpDriverKind.NModbusLibrary,
        IpAddress = IpAddress.Trim(),
        Port = Port,
        SlaveId = SlaveId,
        TimeoutMs = Math.Max(300, TimeoutMs)
    };

    private async Task ConnectAsync()
    {
        try
        {
            IsBusy = true;
            await _modbusService.ConnectAsync(BuildOptions());
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"连接 Modbus TCP 失败：{ex.Message}", $"{IpAddress}:{Port}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Disconnect()
    {
        StopPolling();
        _modbusService.Disconnect();
    }

    private async Task ReadOnceAsync()
    {
        try
        {
            IsBusy = true;
            ushort[] regs = await _modbusService.ReadHoldingRegistersAsync(SlaveId, StartAddress, RegisterCount);
            UpdateRegistersTable(regs);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"Modbus TCP 读取失败：{ex.Message}", $"{IpAddress}:{Port}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 写入工程值反算实战：
    /// 先把用户输入的工程值按 Raw = (Engineering - Offset) / Scale 反算，
    /// 再按选定数据类型（Int16/UInt16/Int32/Float32）与字节序（ABCD/BADC/CDAB/DCBA）编码为 1~2 个寄存器写入！
    /// </summary>
    private async Task WriteConvertedAsync()
    {
        try
        {
            IsBusy = true;
            double eng = double.Parse(WriteValue.Trim());
            double raw = ModbusDataConverter.ToRaw(eng, Scale, Offset);
            ModbusByteOrder order = Enum.Parse<ModbusByteOrder>(SelectedByteOrder);

            ushort[] regsToWrite = SelectedDataType switch
            {
                "Int16" => [unchecked((ushort)(short)Math.Round(raw))],
                "UInt16" => [(ushort)Math.Clamp(Math.Round(raw), 0, ushort.MaxValue)],
                "Int32" => ModbusDataConverter.EncodeInt32((int)Math.Round(raw), order),
                "Float32" => ModbusDataConverter.EncodeFloat32((float)raw, order),
                _ => [(ushort)Math.Round(raw)]
            };

            await _modbusService.WriteHoldingRegistersAsync(SlaveId, StartAddress, regsToWrite);
            AppendLog("SYS", "0 ms", $"工程值反算写入完成：工程值={eng} -> 原始值={raw:F3} ({SelectedDataType}/{SelectedByteOrder})", $"[{string.Join(", ", regsToWrite.Select(r => $"0x{r:X4}"))}]");

            // 写完顺手回读一次验证写入生效
            ushort[] verify = await _modbusService.ReadHoldingRegistersAsync(SlaveId, StartAddress, RegisterCount);
            UpdateRegistersTable(verify);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"反算并写入失败：{ex.Message}", WriteValue);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 后台 PeriodicTimer 轮询（带断线自动重连示范）：
    /// 连续失败自动释放旧连接并尝试重连，恢复后继续无缝采集！
    /// </summary>
    private void StartPolling()
    {
        if (IsPolling) return;

        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        IsPolling = true;
        int interval = Math.Max(200, PollIntervalMs);

        AppendLog("SYS", "0 ms", $"已启动 PeriodicTimer 后台轮询（周期 {interval} ms，支持断线自动重连）。", $"{IpAddress}:{Port}");

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
            int consecutiveErrors = 0;

            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    try
                    {
                        if (!_modbusService.IsConnected)
                        {
                            await _modbusService.ConnectAsync(BuildOptions(), token);
                        }

                        ushort[] regs = await _modbusService.ReadHoldingRegistersAsync(SlaveId, StartAddress, RegisterCount, token);
                        consecutiveErrors = 0;
                        RunOnUiThread(() => UpdateRegistersTable(regs));
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        consecutiveErrors++;
                        RunOnUiThread(() => AppendLog("WARN", "-", $"轮询异常（连续第 {consecutiveErrors} 次）：{ex.Message}", $"{IpAddress}:{Port}"));

                        if (consecutiveErrors >= 2)
                        {
                            _modbusService.Disconnect();
                            RunOnUiThread(() => StatusText = "轮询断线，重连中...");
                        }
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

    /// <summary>按用户选定的数据类型与 32 位字节序，把读回来的原始寄存器数组解码并计算工程值！</summary>
    private void UpdateRegistersTable(ushort[] regs)
    {
        ModbusByteOrder order = Enum.Parse<ModbusByteOrder>(SelectedByteOrder);
        bool is32Bit = SelectedDataType is "Int32" or "Float32";
        int step = is32Bit ? 2 : 1;

        Registers.Clear();
        for (int i = 0; i + step <= regs.Length; i += step)
        {
            int addrDisplay = 40001 + StartAddress + i;
            if (is32Bit)
            {
                byte[] abcd = ModbusDataConverter.ReorderToBigEndian4Bytes(regs[i], regs[i + 1], order);
                double rawVal = SelectedDataType == "Float32"
                    ? ModbusDataConverter.DecodeFloat32(regs[i], regs[i + 1], order)
                    : ModbusDataConverter.DecodeInt32(regs[i], regs[i + 1], order);
                double engVal = ModbusDataConverter.ToEngineering(rawVal, Scale, Offset);

                Registers.Add(new RegisterItemModel
                {
                    Address = $"{addrDisplay}~{addrDisplay + 1}",
                    PointName = $"32位点位 #{i / 2 + 1}",
                    FunctionCode = "03",
                    DataType = SelectedDataType,
                    ByteOrder = SelectedByteOrder,
                    RawHex = ByteTextConverter.FormatHex(abcd),
                    RawValue = SelectedDataType == "Float32" ? rawVal.ToString("F3") : rawVal.ToString("F0"),
                    Scale = Scale,
                    Offset = Offset,
                    EngineeringValue = engVal.ToString("F3"),
                    Unit = "工程值"
                });
            }
            else
            {
                double rawVal = SelectedDataType == "Int16" ? unchecked((short)regs[i]) : regs[i];
                double engVal = ModbusDataConverter.ToEngineering(rawVal, Scale, Offset);

                Registers.Add(new RegisterItemModel
                {
                    Address = addrDisplay.ToString(),
                    PointName = $"16位寄存器 #{i + 1}",
                    FunctionCode = "03",
                    DataType = SelectedDataType,
                    ByteOrder = "AB",
                    RawHex = $"0x{regs[i]:X4}",
                    RawValue = rawVal.ToString("F0"),
                    Scale = Scale,
                    Offset = Offset,
                    EngineeringValue = engVal.ToString("F2"),
                    Unit = "工程值"
                });
            }
        }
    }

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
            Protocol = "ModbusTCP",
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
