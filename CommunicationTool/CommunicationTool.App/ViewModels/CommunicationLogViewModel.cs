using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;

namespace CommunicationTool.App.ViewModels;

/// <summary>
/// 全局通信日志总览页 ViewModel：
/// 通过 Prism IEventAggregator 订阅 CommLogPublishedEvent，实时汇集全部 7 种协议及综合监控中心的收发报文与异常，
/// 并支持按协议、方向/级别、关键词实时筛选，以及一键导出到本地 .log 文本文件！
/// </summary>
public class CommunicationLogViewModel : BindableBase
{
    private const int MaxStoredLogs = 600;

    private readonly List<CommLogEntry> _backingLogs = new();

    private string _selectedProtocolFilter = "全部协议";
    private string _selectedDirectionFilter = "全部级别";
    private string _searchKeyword = string.Empty;
    private string _exportStatus = "实时监听 Prism EventAggregator 总线中...";

    public CommunicationLogViewModel(IEventAggregator eventAggregator)
    {
        ProtocolFilters = new ObservableCollection<string>
        {
            "全部协议", "Serial", "TCP", "UDP", "ModbusRTU", "ModbusTCP", "SiemensS7", "MQTT", "Monitor"
        };

        DirectionFilters = new ObservableCollection<string>
        {
            "全部级别", "TX", "RX", "SYS", "WARN", "ERR"
        };

        AllLogs = new ObservableCollection<CommLogEntry>();

        ClearCommand = new DelegateCommand(() =>
        {
            _backingLogs.Clear();
            AllLogs.Clear();
            ExportStatus = "已清空全部内存日志。";
        });

        ExportCommand = new DelegateCommand(ExportLogsToFile);

        // 订阅全局日志总线（使用 ThreadOption.UIThread 自动在 UI 线程执行回调，避免跨线程修改 ObservableCollection！）
        eventAggregator.GetEvent<CommLogPublishedEvent>()
            .Subscribe(OnLogReceived, ThreadOption.UIThread, keepSubscriberReferenceAlive: true);
    }

    public ObservableCollection<string> ProtocolFilters { get; }
    public ObservableCollection<string> DirectionFilters { get; }
    public ObservableCollection<CommLogEntry> AllLogs { get; }

    public DelegateCommand ClearCommand { get; }
    public DelegateCommand ExportCommand { get; }

    public string SelectedProtocolFilter
    {
        get => _selectedProtocolFilter;
        set { if (SetProperty(ref _selectedProtocolFilter, value)) RefreshFilteredView(); }
    }

    public string SelectedDirectionFilter
    {
        get => _selectedDirectionFilter;
        set { if (SetProperty(ref _selectedDirectionFilter, value)) RefreshFilteredView(); }
    }

    public string SearchKeyword
    {
        get => _searchKeyword;
        set { if (SetProperty(ref _searchKeyword, value)) RefreshFilteredView(); }
    }

    public string ExportStatus
    {
        get => _exportStatus;
        set => SetProperty(ref _exportStatus, value);
    }

    private void OnLogReceived(CommLogEntry entry)
    {
        _backingLogs.Insert(0, entry);
        while (_backingLogs.Count > MaxStoredLogs)
        {
            _backingLogs.RemoveAt(_backingLogs.Count - 1);
        }

        if (MatchesFilter(entry))
        {
            AllLogs.Insert(0, entry);
            while (AllLogs.Count > MaxStoredLogs)
            {
                AllLogs.RemoveAt(AllLogs.Count - 1);
            }
        }
    }

    private void RefreshFilteredView()
    {
        AllLogs.Clear();
        foreach (var item in _backingLogs)
        {
            if (MatchesFilter(item))
            {
                AllLogs.Add(item);
            }
        }
    }

    private bool MatchesFilter(CommLogEntry item)
    {
        if (SelectedProtocolFilter != "全部协议" &&
            !string.Equals(item.Protocol, SelectedProtocolFilter, StringComparison.OrdinalIgnoreCase))
            return false;

        if (SelectedDirectionFilter != "全部级别" &&
            !string.Equals(item.Direction, SelectedDirectionFilter, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(SearchKeyword))
        {
            string kw = SearchKeyword.Trim();
            bool hit = item.Message.Contains(kw, StringComparison.OrdinalIgnoreCase)
                       || item.RawFrame.Contains(kw, StringComparison.OrdinalIgnoreCase)
                       || item.Protocol.Contains(kw, StringComparison.OrdinalIgnoreCase);
            if (!hit) return false;
        }

        return true;
    }

    private void ExportLogsToFile()
    {
        try
        {
            string logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
            Directory.CreateDirectory(logDir);
            string filePath = Path.Combine(logDir, $"CommLog_{DateTime.Now:yyyyMMdd_HHmmss}.log");

            var sb = new StringBuilder();
            foreach (var log in AllLogs)
            {
                sb.AppendLine($"[{log.Timestamp}] [{log.Protocol,-9}] [{log.Direction,-4}] ({log.ElapsedMs,-6}) {log.Message} | {log.RawFrame}");
            }

            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
            ExportStatus = $"已导出 {AllLogs.Count} 条日志到：{filePath}";
        }
        catch (Exception ex)
        {
            ExportStatus = $"导出日志失败：{ex.Message}";
        }
    }
}
