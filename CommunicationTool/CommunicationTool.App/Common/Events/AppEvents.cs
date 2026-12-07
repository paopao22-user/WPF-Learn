using CommunicationTool.App.Models;
using Prism.Events;

namespace CommunicationTool.App.Common.Events;

/// <summary>
/// 全局通信日志聚合事件（Prism EventAggregator 发布/订阅总线）：
/// 7 个通信页面的 ViewModel 各自只管往总线 Publish 日志，
/// 全局「通信日志」页面（CommunicationLogViewModel）只需 Subscribe 即可实时汇总全部协议报文，彻底解耦！
/// </summary>
public sealed class CommLogPublishedEvent : PubSubEvent<CommLogEntry>
{
}
