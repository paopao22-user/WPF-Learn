##### ViewControlsLab：WPF 界面修饰与辅助控件

独立的 .NET 8 WPF 教学项目，无第三方 NuGet 包、真实设备或网络依赖。原有 CommunicationTool 不变。本项目专门学习 View，因此少量模拟交互使用 code-behind；后续再复习 MVVM。

###### 运行方式

在 Windows 安装 .NET 8 SDK（或 Visual Studio 的 .NET 桌面开发工作负载）。在仓库根目录运行：

```powershell
git pull --ff-only
dotnet run --project ViewControlsLab/ViewControlsLab.csproj
```

也可以使用 Rider 或 Visual Studio 单独打开 ViewControlsLab.csproj。

###### 阅读顺序

1. MainWindow.xaml：先看外层 Grid，然后看 ScrollViewer 和 StackPanel。
2. 设备信息卡：Border、Image、Ellipse。
3. 运行指标：GroupBox、Rectangle、Separator。
4. 日志区：GroupBox、固定高度 ScrollViewer。
5. MainWindow.xaml.cs：观察模拟连接如何更新视觉状态。

###### 动手实验

- Border：CornerRadius 从 12 改成 0，再改成 24。
- Image：Stretch 在 Uniform、Fill、UniformToFill 间切换，观察效果。
- Ellipse：改变 Width 和 Height，使圆变为椭圆。
- Rectangle：修改 Width、Fill、RadiusX/RadiusY；观察负载条。
- Separator：修改 Margin，观察区域间隔。
- GroupBox：修改 Header，尝试增加配置控件。
- ScrollViewer：缩小窗口高度，反复切换模拟连接；观察内外滚动区域。

所有数据均为演示值，连接按钮仅改变界面状态。代码尚需在 Windows WPF 环境编译与运行验证。
