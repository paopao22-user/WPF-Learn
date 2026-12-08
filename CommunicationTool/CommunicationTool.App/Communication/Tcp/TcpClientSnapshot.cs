using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CommunicationTool.App.Services;

/// <summary>
/// 服务端在线客户端的“不可变快照”（record）。
/// 为什么不直接把内部 ClientSession 对象抛给 WPF 界面？
/// 因为后台线程随时会修改或删除 ClientSession，抛一个只读快照给 UI 线程，彻底杜绝多线程并发修改集合报错！
/// </summary>
public sealed record TcpClientSnapshot(
    string ClientId,
    string RemoteEndpoint,
    string ConnectedTime,
    string LastFrame,
    bool IsOnline);
