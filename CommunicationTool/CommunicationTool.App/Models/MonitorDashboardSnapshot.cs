using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using Prism.Events;

namespace CommunicationTool.App.Services;

/// <summary>
/// 多设备监控展示快照（内部展示模型仍可变）：
/// 后台并行采集完 6 台设备状态后，打包成一份只读快照整体发布给 ViewModel，
/// 确保界面上“设备总数 / 在线数 / 离线数”与 6 张设备卡片永远处于同一时间截面的状态汇总。
/// </summary>
public sealed record MonitorDashboardSnapshot(
    IReadOnlyList<DeviceCardModel> Devices,
    int TotalCount,
    int OnlineCount,
    int OfflineCount,
    string LastCycleSummary);
