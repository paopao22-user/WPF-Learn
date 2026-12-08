using System.Collections.ObjectModel;
using System.IO.Ports;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using CommunicationTool.App.Services;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 阶段 04 Modbus RTU 页面 ViewModel：
/// 支持 01/02/03/04/05/06/0F/10 全部 8 种功能码读写 + RS-485 多从站周期轮询。
/// </summary>
public class ModbusRtuViewModel : BindableBase
{
    private const int MaxLogEntries = 200;

    private readonly ModbusRtuService _rtuService;
    private readonly IEventAggregator _eventAggregator;
    private CancellationTokenSource? _pollCts;

    private bool _isConnected;
    private bool _isPolling;
    private bool _isBusy;
    private string _statusText = "未连接";
    private string _selectedPort = "COM1";
    private int _selectedBaudRate = 9600;
    private string _selectedParity = "None";
    private byte _slaveId = 1;
    private string _selectedFunctionCode = "03 - 读保持寄存器 (Read Holding Registers)";
    private ushort _startAddress = 0;
    private ushort _quantity = 6;
    private string _writeValues = "62, 251";

    public ModbusRtuViewModel(ModbusRtuService rtuService, IEventAggregator eventAggregator)
    {
        _rtuService = rtuService;
        _eventAggregator = eventAggregator;

        PortNames = new ObservableCollection<string>(SerialPortService.GetAvailablePorts());
        if (PortNames.Count > 0) _selectedPort = PortNames[0];

        BaudRates = new ObservableCollection<int> { 9600, 19200, 38400, 115200 };
        ParityOptions = new ObservableCollection<string> { "None", "Even", "Odd" };
        FunctionCodes = new ObservableCollection<string>
        {
            "01 - 读线圈 (Read Coils)",
            "02 - 读离散输入 (Read Discrete Inputs)",
            "03 - 读保持寄存器 (Read Holding Registers)",
            "04 - 读输入寄存器 (Read Input Registers)",
            "05 - 写单个线圈 (Write Single Coil)",
            "06 - 写单个保持寄存器 (Write Single Register)",
            "0F - 写多个线圈 (Write Multiple Coils)",
            "10 - 写多个保持寄存器 (Write Multiple Registers)"
        };

        Registers = new ObservableCollection<RegisterItemModel>();
        Logs = new ObservableCollection<CommLogEntry>();

        ConnectCommand = new DelegateCommand(Connect, () => !IsConnected)
            .ObservesProperty(() => IsConnected);
        DisconnectCommand = new DelegateCommand(Disconnect, () => IsConnected)
            .ObservesProperty(() => IsConnected);
        ReadCommand = new DelegateCommand(async () => await ExecuteReadAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        WriteCommand = new DelegateCommand(async () => await ExecuteWriteAsync(), () => IsConnected && !IsBusy)
            .ObservesProperty(() => IsConnected)
            .ObservesProperty(() => IsBusy);
        TogglePollingCommand = new DelegateCommand(ToggleMultiSlavePolling, () => IsConnected)
            .ObservesProperty(() => IsConnected);
        ClearLogsCommand = new DelegateCommand(() => Logs.Clear());

        _rtuService.ConnectionStateChanged += OnConnectionStateChanged;
        _rtuService.LogGenerated += OnLogGenerated;

        IsConnected = _rtuService.IsConnected;
        AppendLog("SYS", "0 ms", "阶段 04 Modbus RTU 已就绪：配合 VSPD (COM1<->COM2) + MThings / Modbus Slave / Simulator[5] 实测 8 种功能码。", SelectedPort);
    }

    public ObservableCollection<string> PortNames { get; }
    public ObservableCollection<int> BaudRates { get; }
    public ObservableCollection<string> ParityOptions { get; }
    public ObservableCollection<string> FunctionCodes { get; }
    public ObservableCollection<RegisterItemModel> Registers { get; }
    public ObservableCollection<CommLogEntry> Logs { get; }

    public DelegateCommand ConnectCommand { get; }
    public DelegateCommand DisconnectCommand { get; }
    public DelegateCommand ReadCommand { get; }
    public DelegateCommand WriteCommand { get; }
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
    public string PollingButtonText => IsPolling ? "停止多站轮询" : "RS485 多站轮询";
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public string SelectedPort { get => _selectedPort; set => SetProperty(ref _selectedPort, value); }
    public int SelectedBaudRate { get => _selectedBaudRate; set => SetProperty(ref _selectedBaudRate, value); }
    public string SelectedParity { get => _selectedParity; set => SetProperty(ref _selectedParity, value); }
    public byte SlaveId { get => _slaveId; set => SetProperty(ref _slaveId, value); }
    public string SelectedFunctionCode { get => _selectedFunctionCode; set => SetProperty(ref _selectedFunctionCode, value); }
    public ushort StartAddress { get => _startAddress; set => SetProperty(ref _startAddress, value); }
    public ushort Quantity { get => _quantity; set => SetProperty(ref _quantity, value); }
    public string WriteValues { get => _writeValues; set => SetProperty(ref _writeValues, value); }

    private void Connect()
    {
        try
        {
            _rtuService.Connect(new ModbusRtuOptions
            {
                PortName = SelectedPort,
                BaudRate = SelectedBaudRate,
                DataBits = 8,
                Parity = Enum.Parse<Parity>(SelectedParity),
                StopBits = StopBits.One,
                TimeoutMs = 1500
            });
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"打开 RTU 主站失败：{ex.Message}", SelectedPort);
        }
    }

    private void Disconnect()
    {
        StopPolling();
        _rtuService.Disconnect();
    }

    private async Task ExecuteReadAsync()
    {
        string fc = GetFunctionCodePrefix();
        try
        {
            IsBusy = true;
            var rows = new List<RegisterItemModel>();

            switch (fc)
            {
                case "01":
                    bool[] coils = await _rtuService.ReadCoilsAsync(SlaveId, StartAddress, Quantity);
                    for (int i = 0; i < coils.Length; i++)
                    {
                        rows.Add(new RegisterItemModel
                        {
                            Address = $"{1 + StartAddress + i:D5} ({StartAddress + i})",
                            PointName = $"线圈 #{StartAddress + i}",
                            FunctionCode = "01",
                            DataType = "Bool",
                            RawHex = coils[i] ? "0x01" : "0x00",
                            RawValue = coils[i].ToString(),
                            EngineeringValue = coils[i] ? "ON" : "OFF",
                            Unit = "-"
                        });
                    }
                    break;

                case "02":
                    bool[] inputs = await _rtuService.ReadInputsAsync(SlaveId, StartAddress, Quantity);
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        rows.Add(new RegisterItemModel
                        {
                            Address = $"{10001 + StartAddress + i:D5} ({StartAddress + i})",
                            PointName = $"离散输入 #{StartAddress + i}",
                            FunctionCode = "02",
                            DataType = "Bool",
                            RawHex = inputs[i] ? "0x01" : "0x00",
                            RawValue = inputs[i].ToString(),
                            EngineeringValue = inputs[i] ? "高电平" : "低电平",
                            Unit = "-"
                        });
                    }
                    break;

                case "04":
                    ushort[] inputRegs = await _rtuService.ReadInputRegistersAsync(SlaveId, StartAddress, Quantity);
                    for (int i = 0; i < inputRegs.Length; i++)
                    {
                        rows.Add(new RegisterItemModel
                        {
                            Address = $"{30001 + StartAddress + i:D5} ({StartAddress + i})",
                            PointName = $"输入寄存器 #{StartAddress + i}",
                            FunctionCode = "04",
                            DataType = "UInt16",
                            RawHex = $"0x{inputRegs[i]:X4}",
                            RawValue = inputRegs[i].ToString(),
                            EngineeringValue = (inputRegs[i] * 0.1).ToString("F1"),
                            Unit = "raw*0.1"
                        });
                    }
                    break;

                default: // "03" 及其他默认读保持寄存器
                    ushort[] holdingRegs = await _rtuService.ReadHoldingRegistersAsync(SlaveId, StartAddress, Quantity);
                    for (int i = 0; i < holdingRegs.Length; i++)
                    {
                        rows.Add(new RegisterItemModel
                        {
                            Address = $"{40001 + StartAddress + i:D5} ({StartAddress + i})",
                            PointName = $"保持寄存器 #{StartAddress + i}",
                            FunctionCode = "03",
                            DataType = "UInt16",
                            RawHex = $"0x{holdingRegs[i]:X4}",
                            RawValue = holdingRegs[i].ToString(),
                            EngineeringValue = (holdingRegs[i] * 0.01).ToString("F2"),
                            Unit = "raw*0.01"
                        });
                    }
                    break;
            }

            Registers.Clear();
            foreach (var r in rows) Registers.Add(r);
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"RTU 读取失败 (FC=0x{fc})：{ex.Message}", $"Slave={SlaveId}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecuteWriteAsync()
    {
        string fc = GetFunctionCodePrefix();
        try
        {
            IsBusy = true;
            string[] tokens = WriteValues.Split([',', ' ', '，'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
                throw new FormatException("写入值不能为空（多个值用英文逗号分隔，如 62, 251 或 1, 0, 1）。");

            switch (fc)
            {
                case "05":
                    await _rtuService.WriteSingleCoilAsync(SlaveId, StartAddress, ParseBool(tokens[0]));
                    break;

                case "06":
                    await _rtuService.WriteSingleRegisterAsync(SlaveId, StartAddress, ushort.Parse(tokens[0]));
                    break;

                case "0F":
                    bool[] bools = tokens.Select(ParseBool).ToArray();
                    await _rtuService.WriteMultipleCoilsAsync(SlaveId, StartAddress, bools);
                    break;

                case "10":
                    ushort[] regs = tokens.Select(ushort.Parse).ToArray();
                    await _rtuService.WriteMultipleRegistersAsync(SlaveId, StartAddress, regs);
                    break;

                default:
                    // 若下拉选在读功能码上但用户点了写入，默认按 06 写单个保持寄存器提示并执行
                    await _rtuService.WriteSingleRegisterAsync(SlaveId, StartAddress, ushort.Parse(tokens[0]));
                    break;
            }
        }
        catch (Exception ex)
        {
            AppendLog("ERR", "-", $"RTU 写入失败 (FC=0x{fc})：{ex.Message}", WriteValues);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// RS-485 多从站轮询演练：演示一条 485 总线上按周期依次轮询当前站号，每帧后留 50ms 总线切换间隔。
    /// </summary>
    private void ToggleMultiSlavePolling()
    {
        if (IsPolling)
        {
            StopPolling();
            return;
        }

        _pollCts = new CancellationTokenSource();
        IsPolling = true;
        var token = _pollCts.Token;

        AppendLog("SYS", "0 ms", $"已启动 RS-485 后台周期轮询（每 1000ms 读站号 {SlaveId} 保持寄存器，帧间留 50ms 保护间隙）。", SelectedPort);

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000));
            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    if (!_rtuService.IsConnected) break;

                    try
                    {
                        ushort[] regs = await _rtuService.ReadHoldingRegistersAsync(SlaveId, StartAddress, Quantity, token);
                        // RS-485 半双工关键：切换下一台从站前留 50ms 总线电平稳定时间
                        await Task.Delay(50, token);

                        RunOnUiThread(() =>
                        {
                            Registers.Clear();
                            for (int i = 0; i < regs.Length; i++)
                            {
                                Registers.Add(new RegisterItemModel
                                {
                                    Address = $"{40001 + StartAddress + i:D5} ({StartAddress + i})",
                                    PointName = $"轮询点位 #{StartAddress + i}",
                                    FunctionCode = "03",
                                    DataType = "UInt16",
                                    RawHex = $"0x{regs[i]:X4}",
                                    RawValue = regs[i].ToString(),
                                    EngineeringValue = (regs[i] * 0.01).ToString("F2"),
                                    Unit = "MPa/工程值"
                                });
                            }
                        });
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        RunOnUiThread(() => AppendLog("WARN", "-", $"RS-485 轮询本轮超时/失败：{ex.Message}", $"Slave={SlaveId}"));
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

    private string GetFunctionCodePrefix() =>
        SelectedFunctionCode.Length >= 2 ? SelectedFunctionCode[..2].ToUpperInvariant() : "03";

    private static bool ParseBool(string text) =>
        text.Trim().ToLowerInvariant() is "1" or "true" or "on";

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
            Protocol = "ModbusRTU",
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
