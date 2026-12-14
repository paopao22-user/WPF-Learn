##### LayoutLab：工业监控布局实验

.NET 8 原生 WPF；仅静态模拟界面，无真实设备、无第三方依赖。

###### 运行

在 Windows 仓库根目录执行：

```powershell
dotnet run --project LayoutLab/LayoutLab.csproj
```

也可以在 WPF.slnx 的「练习wpf」中将 LayoutLab 设为启动项目。

###### 实验

1. 缩放窗口：观察 DockPanel 固定标题/状态栏、Grid 内容区变化。
2. 拖动 GridSplitter：观察导航宽度和右侧空间变化。
3. 比较 UniformGrid 的等宽统计卡片与 WrapPanel 的固定宽度、自动换行卡片。
4. 修改 Canvas.Left、Canvas.Top，观察蓝点移动。
5. 修改 Grid 列定义的 180、*，观察不同宽度分配方式。

代码用于布局学习，未在 Windows 环境编译运行验证。
