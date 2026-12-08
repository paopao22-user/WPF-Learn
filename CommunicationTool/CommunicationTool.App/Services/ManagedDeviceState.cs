using CommunicationTool.App.Common.Events;
using CommunicationTool.App.Models;
using Prism.Events;

namespace CommunicationTool.App.Services;

internal sealed class ManagedDeviceState
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Protocol { get; init; }
    public required string Endpoint { get; init; }
    public required Func<CancellationToken, Task<(bool Ok, string Value, string Note)>> ProbeAsync { get; init; }

    public bool IsOnline { get; set; } = true;
    public int ConsecutiveFailures { get; set; }
    public int ReconnectAttempts { get; set; }
    public string CurrentValue { get; set; } = "--";
    public string Note { get; set; } = "待轮询";
    public string LastSuccessTime { get; set; } = "--:--:--";
    public bool FaultInjected { get; set; } // 用于界面【触发断线重连演示】按钮模拟某台设备掉线再自愈！
}
