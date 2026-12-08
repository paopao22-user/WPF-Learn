# CommunicationTool · WPF 工业通信实战学习手册

> **结构重构说明（2026-12-08）**：七种驱动按协议归入 `Communication/`，配置对象独立成文件；分帧、字节转换、CRC、电子秤解析归入 `Protocols/`；`Services/CommunicationLogService.cs` 在应用启动时集中订阅各驱动日志，页面只保存本地驱动日志，页面自产生日志仍发布至全局。已有公开类型的命名空间和方法保持兼容。下文保留原教学流程，部分历史目录树、行号和旧方法名需按新源码位置理解。综合监控仍为真机/模拟混合演示；本轮没有改变重连、轮询和设备控制策略。


> **唯一复习总文档**：本项目从规划、工具配置、第三方 UI 专题，到 **阶段 00 ~ 阶段 08** 的全部核心精讲、ASCII 全链路流程图、逐行代码拆解、避坑指南与联调清单，全部统一沉淀在本文档中。在 **Typora** 左侧打开「大纲」即可一键折叠/跳转，无需在多个文件间来回切换。

---

## 一、总体规划与学习进度

### 1.1 项目定位与技术栈

`CommunicationTool` 是一个专注 **工业上位机通信实战能力训练与代码模板沉淀** 的 WPF 综合调试助手项目：

- **技术栈**：`.NET 8` + `WPF` + `MVVM` + `Prism.DryIoc (8.1.97)` + `MaterialDesignThemes (5.3.2)` + 原生通信 API / 第三方通信库（`System.IO.Ports` / `NModbus` / `S7.NetPlus` / `MQTTnet`）
- **范围约束**：不引入 WebAPI、数据库、权限管理、AI 中台等无关模块；前期不做过度抽象设计。
- **核心目标**：把上位机开发中最常用的 7 种通信方式 + 1 个综合多设备监控页集中到同一个 WPF 应用里，逐模块实现、联调、打断点、模拟异常，最终沉淀出工作中可直接复用的代码模板。

### 1.2 解决方案目录与演进原则

- **独立解决方案**：`C:\Visual studio\c#\WPF\WPF\CommunicationTool\CommunicationTool.sln`
- **总解决方案挂载**：同步挂载在 `C:\Visual studio\c#\WPF\WPF\WPF.slnx` 的 `/练习wpf/CommunicationTool/` 目录下。

```text
CommunicationTool/
├── CommunicationTool.sln
├── docs/
│   └── CommunicationTool-工业通信实战学习手册.md  # 本唯一复习总文档
├── CommunicationTool.App/                          # .NET 8 WPF 主工程
│   ├── App.xaml / App.xaml.cs                      # PrismApplication 容器注册、主题挂载与退出释放
│   ├── Common/
│   │   ├── RegionNames.cs                          # Prism 区域名常量（ContentRegion）
│   │   ├── ViewNames.cs                            # 9 个页面的导航名称常量
│   │   └── Converters/StatusConverters.cs          # 在线绿/红状态色与日志方向着色转换器
│   ├── Models/DisplayModels.cs                     # 轻量界面展示模型（设备卡、寄存器、点位、日志）
│   ├── Resources/
│   │   ├── Styles/Colors.xaml                      # 工业深蓝侧边栏 + 浅灰画布统一色板
│   │   ├── Styles/AppStyles.xaml                   # 卡片、按钮、输入框、DataGrid、导航统一样式
│   │   └── Templates/ControlTemplates.xaml         # 状态指示灯胶囊与区域徽章模板
│   ├── Services/                                   # 阶段 01~07 逐一落地真实通信服务
│   │   └── SerialPortService.cs                    # [阶段 01 已完成]
│   ├── ViewModels/                                 # 1 个 Shell ViewModel + 9 个页面 ViewModel
│   └── Views/                                      # MainWindow + 9 个通信/监控/日志 UserControl
└── CommunicationTool.Simulator/                    # .NET 8 本地设备模拟器控制台项目
    ├── Program.cs
    └── SerialScaleSimulator.cs                     # [阶段 01 已完成]
```

**演进原则（防过度设计）**：
- 前期先分别把每种通信方式跑通，绝不提前堆砌二三十个接口；
- 等完成 3~4 个通信模块、真实看到连接状态/日志回调/心跳轮询存在明显重复时，再按实际需要提炼最小公共接口。

### 1.3 总体学习进度清单（9 / 9 · 全部代码已落地，进入逐模块实测与复盘阶段！）

- [x] **阶段 00**：项目骨架、Prism 配置、Material Design 统一样式、主界面区域导航与 9 个静态页面
- [x] **阶段 01**：串口通信（`SerialPort` + VSPD 虚拟串口 + 电子秤分帧 + 请求应答超时）
- [x] **阶段 02**：TCP 通信（`TcpClient` / `TcpListener` + 多客户端 + 三种粘包/半包分帧 + 心跳重连 + 并发写锁）
- [x] **阶段 03**：UDP 通信（`UdpClient` + 端口绑定 + 局域网广播发现设备）
- [x] **阶段 04**：Modbus RTU（`NModbus` + `SerialPortStreamResource` 适配器 + 8 种功能码 + CRC16 + RS-485 多站轮询）
- [x] **阶段 05**：Modbus TCP（`NModbus` 库 vs 手写 `TcpClient` MBAP+PDU 双实现 + 4 种字节序 + 工程值正反算 + 轮询重连）
- [x] **阶段 06**：西门子 S7 通信（`S7.NetPlus` + DB/M/I/Q 寻址 + 连续 DB 块批量读取 + 非优化块/PUT-GET 避坑）
- [x] **阶段 07**：MQTT 通信（`MQTTnet 5.0` + LWT 遗嘱 + 通配符订阅自动恢复 + QoS/Retain + `commandId` 回执闭环）
- [x] **阶段 08**：综合设备监控与全局日志中心（6 设备 `Task.WhenAll` 并行轮询 + 在线绿灯状态机 + 不可变快照 + Prism `EventAggregator` 日志聚合）

### 1.4 统一四区界面规范与基本调用链

7 个协议调试页面遵循统一的工业调试台四区结构，便于复用与迁移：
1. **区域 1 · 连接配置区（Top Card）**：IP/端口、串口参数、站号、PLC 槽位、Broker/ClientId + 连接/断开按钮 + 红绿状态胶囊。
2. **区域 2 · 功能操作区（Middle Left）**：发送、接收、单次/批量读写、功能码、字节序、工程值、轮询启停。
3. **区域 3 · 数据展示区（Middle Right）**：原始报文控制台、解析高亮卡、寄存器/点位/订阅列表。
4. **区域 4 · 日志展示区（Bottom Card）**：时间戳、方向（`TX/RX/SYS/WARN/ERR`）、通信耗时、原始帧摘要与异常/重连记录。

```text
[View (XAML)]
  │  DataContext 自动绑定 (Prism ViewModelLocator) + Binding / ICommand
  ▼
[ViewModel (BindableBase)]
  │  界面状态维护、参数校验、触发命令、通过 Dispatcher.BeginInvoke 切回 UI 线程刷新
  ▼
[Communication Service]  (阶段 01~07 逐一落地)
  │  连接生命周期、组帧/分帧、超时控制(CancellationTokenSource)、互斥(SemaphoreSlim)、重连
  ▼
[原生通信 API / 第三方通信库]  (SerialPort / TcpClient / UdpClient / NModbus / S7.NetPlus / MQTTnet)
  │
  ▼
[本地模拟器 / 虚拟硬件]  (VSPD / Serial Port Utility / MThings / Modbus Slave / Snap7 / Mosquitto / MQTTX)
```

---

## 二、本机仿真与联调工具配置指南

### 2.1 本机已就绪工具盘点

| 类别 | 本机已检测到工具 / 环境 | 适用阶段 | 说明 |
| :--- | :--- | :--- | :--- |
| **.NET SDK** | `.NET 6 / 8 / 9 / 10 SDK` | 全部阶段 | 本项目统一锁定 `net8.0-windows` / `net8.0` |
| **本地 NuGet 缓存** | `Prism.DryIoc 8.1.97`、`MaterialDesignThemes 5.3.2`、`System.IO.Ports 8.0.0`、`NModbus 3.0.83`、`S7netplus 0.20.0`、`MQTTnet 5.0.1.1416` | 全部阶段 | 核心通信库均已在本地缓存中 |
| **虚拟串口** | `Configure Virtual Serial Port Driver (VSPD)` | 阶段 01 / 04 | 干净可用配对：**`COM1 <-> COM2`**、**`COM11 <-> COM12`**（避开与蓝牙撞号的 `COM3/COM4`） |
| **串口调试工具** | `Serial Port Utility` | 阶段 01 | 可直接充当电子秤/扫码枪手动发送测试帧 |
| **Modbus 仿真工具** | `MThings`、`Modbus Slave`、`Modbus Poll` | 阶段 04 / 05 | 可直接模拟 RTU/TCP 从站并实时抓看报文 |
| **MQTT 调试工具** | `MQTTX` | 阶段 07 | 充当 MQTT 设备端或观察端，测试订阅/发布/回执 |
| **容器环境** | `Docker Desktop` | 阶段 06 / 07 | 可一键拉起 `eclipse-mosquitto` 与 Snap7 模拟服务 |

### 2.2 各协议本地联调推荐组合

- **阶段 01（串口）**：VSPD 的 **`COM1 <-> COM2`** + `CommunicationTool.Simulator`（虚拟电子秤）或 `Serial Port Utility`。
- **阶段 02 / 03（TCP / UDP）**：`CommunicationTool.Simulator`（本机 `127.0.0.1` 启动 TCP Server / UDP 发现应答器）。
- **阶段 04（Modbus RTU）**：VSPD 虚拟串口对 + **MThings** 或 **Modbus Slave**（RTU 从站模式）。
- **阶段 05（Modbus TCP）**：**MThings** 或 **Modbus Slave**（TCP Server，监听 `127.0.0.1:502`，站号 `1`）。
- **阶段 06（西门子 S7）**：本地 Snap7 Server（或 Docker Snap7 服务，监听 `127.0.0.1:102`）。
- **阶段 07（MQTT）**：Docker 启动 `eclipse-mosquitto`（`127.0.0.1:1883`）+ **MQTTX** 双向联调。

---

## 三、专题精讲：彻底搞懂 MaterialDesignThemes（第三方 UI 库）

### 3.1 本质与项目一对比

> **核心本质**：WPF 控件天生是 **Lookless Control（无外观控件）**——行为逻辑与外观模板（`ControlTemplate`）彻底分离。`MaterialDesignThemes` 并不是重写了一堆新按钮类，而是 **提前写好了几万行精美的 `ResourceDictionary（资源字典）`、`Style（样式）`、`ControlTemplate（控件模板）`，配上一批 `Assist` 附加属性开关和少量扩展组件（`PackIcon`、`Card`、`DialogHost`、`Snackbar`）**。

| 对比维度 | 项目一（`WpfIotLearningPrism`） | 本项目（`CommunicationTool.App`） |
| :--- | :--- | :--- |
| **第三方 UI 包** | `MaterialDesignThemes 5.3.2` + `HandyControl 3.5.1` | **仅用** `MaterialDesignThemes 5.3.2`（避免双 UI 库隐式样式冲突） |
| **主题色配置** | `Light` + `Teal`（青绿）+ `Amber`（琥珀黄） | `Light` + `Blue`（工业蓝）+ `Teal`（青绿） |
| **自定义样式层** | 仅一个 `Styles/AppStyles.xaml` | 拆分为 **色板（`Colors.xaml`）+ 样式（`AppStyles.xaml`）+ 模板（`ControlTemplates.xaml`）** |

### 3.2 App.xaml 两行配置与 `pack://` 路径

```xml
<!-- 映射 MaterialDesignThemes.Wpf 程序集到前缀 md: -->
xmlns:md="http://materialdesigninxaml.net/winfx/xaml/themes"

<ResourceDictionary.MergedDictionaries>
    <!-- ① 颜料层：动态往全局资源池注入 Primary / Secondary / Background 等画刷键 -->
    <md:BundledTheme BaseTheme="Light" PrimaryColor="Blue" SecondaryColor="Teal" />

    <!-- ② 模具层：为原生 Button/TextBox/ComboBox 等挂载现代外观 ControlTemplate -->
    <ResourceDictionary Source="pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign2.Defaults.xaml" />

    <!-- ③ 项目自定义三层字典（必须写在后面，保证依赖满足且可覆盖基样式） -->
    <ResourceDictionary Source="Resources/Styles/Colors.xaml" />
    <ResourceDictionary Source="Resources/Styles/AppStyles.xaml" />
    <ResourceDictionary Source="Resources/Templates/ControlTemplates.xaml" />
</ResourceDictionary.MergedDictionaries>
```

**`pack://` URI 四段式解剖**：

```text
pack://application:,,, / MaterialDesignThemes.Wpf ;component / Themes/MaterialDesign2.Defaults.xaml
│                        │                         │           │
│                        │                         │           └─ ④ 该 DLL 内嵌入的 XAML 相对路径
│                        │                         └─ ③ 固定关键字：从外部程序集内部读取资源
│                        └─ ② 外部程序集（NuGet 引用的 DLL 名称，不含 .dll）
└─ ① WPF 协议头：在当前应用加载的程序集里查找资源（三个逗号为转义斜杠 ///）
```

### 3.3 资源查找与覆盖全链路

```text
[页面控件] 例如：<TextBox Style="{StaticResource CompactInputBoxStyle}" />
   │
   ▼ Step 1：先查控件自身 (TextBox.Resources) ──► 未命中
   ▼ Step 2：沿逻辑树向上查 (Grid -> UserControl -> MainWindow.Resources) ──► 未命中
   ▼ Step 3：查全局 Application.Resources (App.xaml)，按 MergedDictionaries 【倒序】查找！
             ┌──────────────────────────────────────────────────────────────────┐
             │ [第 5 层] Resources/Templates/ControlTemplates.xaml  (最先查找)  │
             │ [第 4 层] Resources/Styles/AppStyles.xaml        ──► 命中样式!   │
             │             └─► BasedOn="{StaticResource MaterialDesignOutlinedTextBox}"
             │ [第 3 层] Resources/Styles/Colors.xaml           (提供色板画刷)  │
             │ [第 2 层] MaterialDesign2.Defaults.xaml          ──► 命中基样式! │
             │ [第 1 层] md:BundledTheme                        ──► 提供主题色  │
             └──────────────────────────────────────────────────────────────────┘
   ▼ Step 4：若仍未命中，回退到系统默认主题 (Generic.xaml / Aero2)
```

> **两大铁律**：
> 1. **`StaticResource` 在 XAML 加载瞬间立刻解析**，被依赖的资源必须写在前面；
> 2. **同名 Key 覆盖后来者居上**（运行时按 `MergedDictionaries` 倒序查找）。

### 3.4 三层样式逐行解剖（`Colors` / `BasedOn` / `Assist`）

#### ① 为什么 `Colors.xaml` 先写 `<Color>` 再包 `<SolidColorBrush>`？
- `Color` 是颜色结构体，用于渐变（`GradientStop`）、阴影（`DropShadowEffect`）和动画（`ColorAnimation`）；
- `SolidColorBrush` 是画刷对象，控件的 `Background`/`Foreground`/`BorderBrush` 只能接受 `Brush`；
- 先定义 `<Color>` 再让 `<SolidColorBrush>` 引用它，保证 **单源真值**，改一处全套同步变色。

#### ② `BasedOn` 继承机制（对比有/无 `BasedOn`）
```xml
<!-- 有 BasedOn：完整保留 MaterialDesign 轮廓框与聚焦动画，仅覆盖紧凑内边距和 6px 圆角 -->
<Style x:Key="CompactInputBoxStyle" TargetType="TextBox" BasedOn="{StaticResource MaterialDesignOutlinedTextBox}">
    <Setter Property="Padding" Value="10,7" />
    <Setter Property="FontSize" Value="13" />
    <Setter Property="md:TextFieldAssist.TextFieldCornerRadius" Value="6" />
</Style>

<!-- 无 BasedOn：暗色报文控制台不需要外框动画，直接自定义暗黑等宽样式 -->
<Style x:Key="ConsoleTextBoxStyle" TargetType="TextBox">
    <Setter Property="Background" Value="{StaticResource ConsoleBgBrush}" />
    <Setter Property="Foreground" Value="{StaticResource ConsoleTextBrush}" />
    <Setter Property="FontFamily" Value="Consolas, Cascadia Mono, Courier New" />
</Style>
```

#### ③ `md:TextFieldAssist.TextFieldCornerRadius` 附加属性黑魔法
原生 `TextBox` 没有 `CornerRadius` 属性，能生效靠的是 **Attached Property（附加属性） + ControlTemplate 联动**：
1. 静态类 `TextFieldAssist` 注册了附加依赖属性，可以“贴”在任何 `DependencyObject` 控件上；
2. MaterialDesign 为 `MaterialDesignOutlinedTextBox` 写的内部模板里，外框 `<Border>` 通过 `RelativeSource={RelativeSource TemplatedParent}` 读取宿主 `TextBox` 身上贴的这个值；
3. `md:ButtonAssist.CornerRadius` 与 `md:ElevationAssist.Elevation="Dp0"`（去重阴影呈扁平工业风）原理完全相同。

### 3.5 四大核心武器与运行时换肤

- **常用内置样式**：`MaterialDesignRaisedButton` / `OutlinedButton` / `FlatButton`、`MaterialDesignOutlinedTextBox` / `FilledTextBox` / `FloatingHintTextBox`、`MaterialDesignOutlinedComboBox`、`MaterialDesignSwitchToggleButton`。
- **高频 Assist 属性**：`md:HintAssist.Hint`（水印）、`md:TextFieldAssist.HasClearButton="True"`（清空小叉号）、`PrefixText` / `SuffixText`（前后缀）、`ButtonAssist.CornerRadius`、`ElevationAssist.Elevation`。
- **高频内置组件**：`md:PackIcon`（7000+ 矢量图标）、`md:Card`、`md:Snackbar`（底部轻量提示条）、`md:DialogHost`（非阻塞弹窗）。
- **C# 运行时动态切换暗黑主题（`PaletteHelper`）**：

```csharp
using MaterialDesignThemes.Wpf;

public void ToggleDarkTheme(bool isDark)
{
    var paletteHelper = new PaletteHelper();
    Theme theme = paletteHelper.GetTheme();
    theme.SetBaseTheme(isDark ? BaseTheme.Dark : BaseTheme.Light);
    paletteHelper.SetTheme(theme); // 修改全局字典，DynamicResource 立即重绘
}
```

### 3.6 常见坑点与动手实验

1. **v4 与 v5 路径变化**：v5.3.2 必须用 `MaterialDesign2.Defaults.xaml`（或 `MaterialDesign3.Defaults.xaml`），照搬旧教程写 `MaterialDesignTheme.Defaults.xaml` 会直接报错。
2. **避免双 UI 库冲突**：切忌同时装 `MaterialDesignThemes` + `HandyControl`，两者都会抢注原生控件隐式样式导致错位。
3. **别忘写 `BasedOn`**：给第三方美化过的控件写自定义样式却漏掉 `BasedOn`，会瞬间清空模板退化成丑陋的原生控件。
4. **3 个 1 分钟热重载小实验**：删掉 `CompactInputBoxStyle` 的 `BasedOn` 看退化 ➜ 改 `TextFieldCornerRadius="16"` 看全局变胶囊圆角 ➜ 改 `PrimaryBlueColor` 看全局一键换色。

---

## 四、阶段 00：项目骨架、Prism 区域导航与四区界面精讲

### 4.1 解决的问题与本阶段目标

解决多页面工业调试工具的 **页面强耦合、风格割裂、过度设计** 三大痛点。阶段 00 严格只完成：
- `CommunicationTool.App` + `CommunicationTool.Simulator` 双工程骨架；
- Prism 8（DryIoc）依赖注入容器与 `ContentRegion` 区域导航；
- 三层统一资源字典与 9 个完整静态页面（综合监控首页 + 7 协议四区调试页 + 全局日志页），**0 错 0 警告编译通过且启动验证正常**。

### 4.2 Prism 启动引导与区域导航全链路

```text
[程序启动 App.xaml]
   │  加载 MergedDictionaries: MaterialDesign主题 -> Colors -> AppStyles -> ControlTemplates
   ▼
[App.xaml.cs : PrismApplication]
   ├── 1. RegisterTypes()   ──► 向 DryIoc 容器注册通信服务与 9 组 <View, ViewModel> 导航映射
   ├── 2. CreateShell()     ──► Container.Resolve<MainWindow>()
   │                              └─► ViewModelLocator 自动创建并注入 MainWindowViewModel
   └── 3. OnInitialized()   ──► IRegionManager.RequestNavigate("ContentRegion", "DeviceMonitorView")
                                  │
                                  ▼
[MainWindow.xaml 主窗口]
   ├── 左侧 ListBox (ItemsSource = MenuItems, SelectedItem = SelectedMenuItem)
   │        │ 用户点击菜单项 (TwoWay Binding)
   │        ▼
   │   [MainWindowViewModel.SelectedMenuItem setter]
   │        │ 更新顶栏标题、底栏状态，并调用 _regionManager.RequestNavigate("ContentRegion", item.ViewName)
   │        ▼
   └── 右侧 <ContentControl prism:RegionManager.RegionName="ContentRegion" />
            │
            ▼
       [目标 UserControl (如 SerialPortView)] ◄── AutoWireViewModel ──► [SerialPortViewModel]
```

### 4.3 关键代码逐行讲解

```csharp
// CommunicationTool.App/App.xaml.cs
protected override Window CreateShell() => Container.Resolve<MainWindow>();

protected override void RegisterTypes(IContainerRegistry containerRegistry)
{
    // 按阶段累加服务注册（阶段 01 注册 SerialPortService 单例）
    containerRegistry.RegisterSingleton<SerialPortService>();

    // 用 ViewNames 常量注册全部 9 个导航视图，避免魔法字符串拼错
    containerRegistry.RegisterForNavigation<DeviceMonitorView, DeviceMonitorViewModel>(ViewNames.DeviceMonitorView);
    containerRegistry.RegisterForNavigation<SerialPortView, SerialPortViewModel>(ViewNames.SerialPortView);
    // ... 其余 7 个视图
}

protected override void OnInitialized()
{
    base.OnInitialized();
    // 窗口视觉树就绪后，默认导航进入综合设备监控首页
    Container.Resolve<IRegionManager>()
        .RequestNavigate(RegionNames.ContentRegion, ViewNames.DeviceMonitorView);
}
```

### 4.4 常见错误、避坑与面试速记

1. **漏注册导航视图**：`RegisterForNavigation` 漏写某页面编译不会报错，只在运行时点击切换失效；统一通过 `Common/ViewNames.cs` 和 `Common/RegionNames.cs` 常量表防范。
2. **静态画刷调用 `Freeze()`**：在 `StatusConverters.cs` 中对在线绿/离线红 `SolidColorBrush` 调用 `brush.Freeze()`，既减少 GC 分配又支持跨线程安全访问。
3. **VS 启动项提醒**：在总解决方案 `WPF.slnx` 里调试前，记得右键把 `CommunicationTool.App` 设为启动项目。

---

## 五、阶段 01：串口通信（SerialPort）实战精讲

### 5.1 核心痛点与本阶段 8 项能力

工业串口（RS-232 / RS-485）实战面临 **5 大核心痛点**：
1. **COM 口脏乱**：Windows 注册表可能返回重复端口（如蓝牙与 VSPD 撞号 `COM3/COM4`），普通字符串排序会把 `COM11` 排在 `COM2` 前面。
2. **字节流半包与粘包**：串口无消息边界，一条 `WEIGHT:12.56kg\r\n` 可能拆成多次到达，或两条报文粘在一起到达。
3. **回调与异步请求割裂**：底层接收是 `DataReceived` 事件，上层业务却需要 `await SendAndWaitResponseAsync(cmd, timeoutMs)`。
4. **并发写串包**：多线程同时 `Write` 会导致串口字节交叉、应答张冠李戴。
5. **关闭串口经典 UI 死锁**：后台接收线程若用同步 `Dispatcher.Invoke` 刷 UI，而 UI 线程同时调用 `SerialPort.Close()` 等回调退出，软件会瞬间假死。

**本阶段完整落地 8 项能力**：COM 口去重自然排序 ➜ 参数配置与开/关/释放 ➜ ASCII（`\r\n` 转义）与 HEX 双向收发 ➜ `DataReceived` + `Dispatcher.BeginInvoke` ➜ 缓冲区定界符循环分帧（64KB 溢出保护）➜ `SemaphoreSlim` + `TaskCompletionSource` + `CancellationTokenSource` 请求-应答超时闭环 ➜ 电子秤重量正则解析 ➜ 配套 `SerialScaleSimulator` 模拟器。

### 5.2 涉及文件与架构分层

| 所属层次 | 文件路径 | 核心职责 |
| :--- | :--- | :--- |
| **底层服务层** | `CommunicationTool.App/Communication/Serial/SerialPortService.cs` | 串口生命周期、互斥锁、定界符分帧、请求-应答超时闭环、HEX/ASCII 编解码（**可整文件复用模板**） |
| **容器与生命周期** | `CommunicationTool.App/App.xaml.cs` | 注册 `SerialPortService` 单例，并在 `OnExit` 优雅 `Dispose()` 释放 COM 口句柄 |
| **ViewModel 层** | `CommunicationTool.App/ViewModels/SerialPortViewModel.cs` | 订阅服务事件、`Dispatcher.BeginInvoke` 刷新 UI、正则解析电子秤重量、`ObservesProperty` 联动按钮禁用态 |
| **View 界面层** | `CommunicationTool.App/Views/SerialPortView.xaml` | 四区真实命令绑定、超时配置、已分帧数显示与清空接收区 |
| **本地模拟器** | `CommunicationTool.Simulator/SerialScaleSimulator.cs` | 虚拟电子秤：定时上报、指令应答、故意半包+粘包压测、静默超时演练 |

### 5.3 UI 线程与后台接收线程全链路流程

```text
=========================== 【UI 线程 (Dispatcher)】 ===========================
[SerialPortView.xaml]
   │ 用户点击 “打开串口” / “单次发送” / “请求并等待应答” (DelegateCommand)
   ▼
[SerialPortViewModel]
   │ 1. 编码 ASCII / HEX 字节
   │ 2. await _serialService.SendAndWaitResponseAsync(payload, timeoutMs)
   │    (异步挂起，释放 UI 线程，界面完全不卡顿)
   ▼
======================= 【通信服务层 SerialPortService】 =======================
   │ 3. await _ioLock.WaitAsync() ──► 独占串口互斥锁 (SemaphoreSlim)
   │ 4. 先登记 _pendingResponse = new TaskCompletionSource<string>(...)
   │ 5. BaseStream.WriteAsync(payload) ──► 写入 COM1 驱动
   ▼
========================== 【VSPD 虚拟串口对驱动】 =============================
      COM1 (上位机)  ================== 数据线 ==================  COM2 (模拟器)
                                                                     │
                                            [SerialScaleSimulator]   ▼
                                            收到 READ_WEIGHT\r\n
                                            延时 35ms 回复 WEIGHT:12.56kg\r\n
                                                                     │
      COM1 (上位机)  ◄================= 数据线 ==================  COM2 (模拟器)
   │
   ▼
======================= 【后台线程池线程 (DataReceived)】 =======================
[SerialPortService.OnDataReceived]
   │ 6. port.Read(chunk) 读取到达字节块（可能是半包或粘包）
   │ 7. RawDataReceived?.Invoke(chunk) ──► 界面观察原始碎块
   │ 8. lock(_bufferLock) 追加到 _receiveBuffer 并 while 循环按 \r\n 切出完整帧
   │ 9. 若有 _pendingResponse ──► 调用 tcs.TrySetResult(frame) 唤醒第 2 步的 await！
   │10. FrameReceived?.Invoke(frameText, frameBytes)
   ▼
========================= 【切回 UI 线程 (BeginInvoke)】 ========================
[SerialPortViewModel.OnFrameReceived]
   │11. Dispatcher.BeginInvoke(...) 异步投递回 UI 线程（严禁同步 Invoke，防死锁！）
   │12. WeightRegex 正则提取重量 ──► 更新 ParsedWeight / ReceivedFrameCount / Logs
   ▼
[SerialPortView.xaml] ──► 绿色高亮卡刷新 "12.56 kg"，日志表新增 RX 记录
```

### 5.4 核心代码逐行精讲（反例对比 + 底层原理）

#### ① COM 口去重与自然数字排序（为什么不能直接用 `SerialPort.GetPortNames()`）

**新手踩坑写法**：
```csharp
// ❌ 坑点 1：Windows 注册表经常出现虚拟串口与蓝牙调制解调器撞号，返回重复项（如两个 COM3、两个 COM4）
// ❌ 坑点 2：普通字符串排序是字典序，"COM11" 会排在 "COM2" 前面！
var ports = SerialPort.GetPortNames().OrderBy(x => x).ToList();
```

**本项目工业级写法（`SerialPortService.GetAvailablePorts`）**：
```csharp
public static List<string> GetAvailablePorts()
{
    return SerialPort.GetPortNames()
        .Where(name => !string.IsNullOrWhiteSpace(name))   // ① 过滤 Windows 注册表偶发的空字符串脏项
        .Distinct(StringComparer.OrdinalIgnoreCase)        // ② 忽略大小写去重，消除 COM3/COM4 重复
        .OrderBy(ExtractComNumber)                         // ③ 用正则 \d+ 提取数字，按 1, 2, ..., 11, 12 自然排序
        .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToList();
}
```

---

#### ② 为什么串口一定会发生“半包”与“粘包”？缓冲区定界符分帧彻底剖析

**底层硬件原因**：
串口按比特一位一位在物理线上传输（9600 波特率下，传输 1 个字节大约需要 `1.04 ms`），而操作系统的串口驱动和 `.NET` 的 `DataReceived` 事件只要看到硬件接收 FIFO 里有字节到达（哪怕只到了 4 个字节）就可能触发一次回调！因此：
- **半包（Fragmentation）**：电子秤发送 `WEIGHT:18.88kg\r\n`（16 字节），第 1 次回调只收到 `"WEIG"`（4 字节），后 12 字节还在路上。
- **粘包（Coalescing）**：CPU 忙了 5ms 才来读驱动缓冲，结果两条完整帧 `"WEIGHT:18.88kg\r\nWEIGHT:19.25kg\r\n"` 挤在一次回调里一起被 `port.Read` 读了出来。

**新手错误写法 vs 工业级正确写法**：
```csharp
// ❌ 新手灾难写法：把一次 ReadExisting() 当成一条完整帧，只要发生半包或粘包，正则立刻解析失败！
private void BadOnDataReceived(object sender, SerialDataReceivedEventArgs e)
{
    string text = _serialPort.ReadExisting(); // 可能只读到 "WEIG"！
    ParseWeight(text);                        // 直接报错或丢失数据！
}
```

**本项目正确实现（`SerialPortService.ExtractFrames`）逐行精讲**：
```csharp
private List<byte[]> ExtractFrames(byte[] incomingChunk)
{
    var frames = new List<byte[]>();

    // ① 为什么用 lock (_bufferLock) 而不是 SemaphoreSlim？
    //    因为这里面全是纯内存字节拷贝和切片（耗时微秒级、不含任何 await），用 lock 性能最高！
    lock (_bufferLock)
    {
        // ② 内存熔断防护（工业现场必备！）：
        //    如果现场 RS-485 线缆受变频器干扰，疯狂涌入没有 \r\n 的乱码噪声字节，
        //    不设上限的话 _receiveBuffer 会一路膨胀直到程序 OOM 崩溃！超过 64KB 果断清空自保。
        if (_receiveBuffer.Count + incomingChunk.Length > MaxBufferBytes)
            _receiveBuffer.Clear();

        // ③ 把本次收到的字节碎块追加到累积缓冲区的末尾（永远在尾部拼接）
        _receiveBuffer.AddRange(incomingChunk);

        // ④ 为什么必须是 while (true) 而不是 if？
        //    如果一次 incomingChunk 里“粘”着 3 条完整帧，if 只切出第 1 条，剩下 2 条会被滞留延迟！
        //    while 循环能一口气把当前缓冲里所有完整帧全部切干净！
        while (true)
        {
            // 在累积缓冲区里从头搜索定界符序列（如 0x0D 0x0A）
            int delimiterIndex = FindSubSequence(_receiveBuffer, _delimiterBytes);
            if (delimiterIndex < 0)
                break; // 没找到说明剩下的是“半包”，原样留在 _receiveBuffer 里等下一次回调拼齐！

            // 切出 [0 .. delimiterIndex-1] 的纯业务负载字节（不含 \r\n）
            byte[] frameBytes = _receiveBuffer.GetRange(0, delimiterIndex).ToArray();
            // 从缓冲区头部移除“业务负载 + 定界符本身”，把下一帧的字节推到下标 0
            _receiveBuffer.RemoveRange(0, delimiterIndex + _delimiterBytes.Length);

            if (frameBytes.Length > 0)
                frames.Add(frameBytes);
        }
    }

    // ⑤ 极其重要的锁设计习惯：在【锁外】返回切好的完整帧再去触发 FrameReceived 事件！
    //    绝不能在 lock (_bufferLock) 内部触发外部事件，否则订阅方万一回调了 Close() 去抢同一把锁就会死锁！
    return frames;
}
```

---

#### ③ 为什么用 `BaseStream.WriteAsync` 而不是同步 `SerialPort.Write`？

- 同步 `_serialPort.Write(bytes, 0, len)` 会阻塞当前线程等待操作系统驱动写完，且**不支持 `CancellationToken`**；
- 异步 `await _serialPort.BaseStream.WriteAsync(payload, ct)` 可以把发送过程融入完整的 `async/await` 管道，支持外部取消与超时令牌联动，绝不卡死 WPF UI 线程。

---

#### ④ 请求-应答超时闭环（`SendAndWaitResponseAsync` 逐行拆解）

```csharp
// ① SemaphoreSlim(1,1)：把同一串口的请求-应答串行化，防止线程 A 和线程 B 同时发请求导致回包张冠李戴
await _ioLock.WaitAsync(ct).ConfigureAwait(false);
try
{
    EnsureOpen();

    // ② RunContinuationsAsynchronously：强制 await 后的代码在线程池续跑，
    //    防止 OnDataReceived 后台线程调用 TrySetResult 时被“劫持”去跑调用方业务代码！
    var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

    // ③ 黄金顺序：必须在 WriteAsync 发送【之前】挂好 _pendingResponse！
    //    反例推演：若先 WriteAsync 再赋值，本地虚拟串口或高速硬件 0.2ms 就回包了，
    //    可能 WriteAsync 还没返回，OnDataReceived 就已执行完并发现 _pendingResponse == null -> 丢包超时！
    lock (_pendingLock) { _pendingResponse = tcs; }

    // ④ 链接外部取消令牌 (ct) 与超时取消令牌 (CancelAfter)，两者任一触发都能立刻唤醒 await
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeoutCts.CancelAfter(timeoutMs);
    using var registration = timeoutCts.Token.Register(() =>
    {
        if (ct.IsCancellationRequested)
            tcs.TrySetCanceled(ct);
        else
            tcs.TrySetException(new TimeoutException($"等待串口应答超时（超过 {timeoutMs} ms）。"));
    });

    await _serialPort!.BaseStream.WriteAsync(payload, timeoutCts.Token).ConfigureAwait(false);
    await _serialPort.BaseStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);

    // ⑤ 异步挂起等待：DataReceived 切出完整帧后按绿键 tcs.TrySetResult(frame) 唤醒此处
    return await tcs.Task.ConfigureAwait(false);
}
finally
{
    // ⑥ 无论成功/超时/取消，必须清理挂起槽位并归还异步互斥锁
    lock (_pendingLock)
    {
        if (ReferenceEquals(_pendingResponse, tcs))
            _pendingResponse = null;
    }
    _ioLock.Release();
}
```

---

#### ⑤ 经典串口关闭 UI 死锁底层还原（面试必考原题）

> **为什么串口回调切回 UI 线程必须用 `Dispatcher.BeginInvoke`，严禁用同步 `Dispatcher.Invoke`？**
>
> 我们把两个线程的调用栈并排画出来，死锁瞬间一目了然：
> ```text
> [UI 主线程]                                  [后台线程池线程 (SerialPort.DataReceived)]
>   │                                            │ 正在执行 OnFrameReceived()
>   │ 用户点击【关闭串口】按钮                    │ 调用同步 Dispatcher.Invoke(() => { 更新UI; })
>   │ 调用 _serialPort.Close()                   │ ──► 把任务丢进 UI 消息队列
>   │ .NET 底层 Close() 内部加锁并【阻塞等待】    │ ──► 【同步阻塞死等】UI 线程把任务执行完！
>   │ 所有正在运行的 DataReceived 回调线程退出！  │
>   ▼                                            ▼
>  死等后台线程退出 ◄──────── 互相锁死 ────────► 死等 UI 线程处理消息队列！
>                      【结果：软件界面永久假死】
> ```
> **根治方案（两条同时做）**：
> 1. `SerialPortViewModel.RunOnUiThread` 中一律使用 **异步投递 `dispatcher.BeginInvoke(action)`**——后台线程把刷新动作放进 UI 消息队列后**立刻返回退出回调**，绝不等 UI 线程！
> 2. `SerialPortService.Close()` 中先退订事件 `port.DataReceived -= OnDataReceived`，并先调用 `CancelPendingResponse` 唤醒所有等待者，再关闭并 `Dispose()`。

### 5.5 本地 VSPD 联调实操与 3 个黄金断点

#### 实测端口与 5 大测试场景
- **本机推荐串口对**：上位机选 **`COM1`**，模拟器（或 `Serial Port Utility`）选 **`COM2`**（9600-8-N-1）；避开与蓝牙撞号的 `COM3/COM4`。
- **测试 1（定时上报）**：在 `CommunicationTool.Simulator` 选 `[1]` 打开 `COM2` 后按 **`A`** 键，观察上位机每 1.5s 刷新重量。
- **测试 2（半包 + 粘包压测）**：模拟器按 **`F`** 键，分 3 段间隔 80ms 发送 `"WEIG"`、`"HT:18.88kg\r\nWEIGHT:19."`、`"25kg\r\n"`；观察原始接收区收到 3 段碎块，但已分帧数精确 `+2` 且日志干净切出 `18.88 kg` 和 `19.25 kg`。
- **测试 3（请求-应答与耗时）**：上位机发送 `READ_WEIGHT\r\n` 点【请求并等待应答】，观察往返耗时（~35ms）。
- **测试 4（超时异常与中途关闭中断）**：模拟器按 **`T`** 键开启静默装死模式，上位机点【请求并等待应答】，观察界面不卡顿并在 `2000 ms` 后准确触发 `TimeoutException`；再把超时改 `8000` 点发送后立刻点【关闭串口】，验证 `CancelPendingResponse` 毫秒级取消等待！
- **测试 5（HEX 互发与第三方软件互连）**：勾选 HEX 发送与显示，发 `52 45 41 44 5F 57 45 49 47 48 54 0D 0A` 验证 ASCII 与 HEX 字节等价；关掉模拟器用桌面 `Serial Port Utility` 打开 `COM2` 体验第三方工具互通。

#### 精准断点坐标（建议分两轮打，防止超时干扰）
- **第 1 轮（专看分帧）**：只打在 `SerialPortService.cs` 第 **404 行**（`FindSubSequence`），按模拟器 `F` 键，在「监视 1」加入 `_receiveBuffer.Count`、`System.Text.Encoding.ASCII.GetString(_receiveBuffer.ToArray())`、`delimiterIndex`，看缓冲从 `4 -> 26 -> 10 -> 16 -> 0`！
- **第 2 轮（专看跨线程接力）**：先将界面 `超时 (ms)` 临时改为 `60000` 防调试超时，再同时打在 `SerialPortService.cs` 第 **278 行**（`await tcs.Task`）、第 **354 行**（`pending?.TrySetResult`）和 `SerialPortViewModel.cs` 第 **273 行**（`WeightRegex.Match`），配合「调试 -> 窗口 -> 线程」观看三棒跨线程接力！

### 5.6 阶段 01 面试高频连环追问（Q&A 复盘）

1. **Q：串口接收数据为什么不能直接 `ReadExisting()` 就去解析业务？**
   - **A**：串口是面向字节流的设备，驱动收到少量字节就可能触发 `DataReceived`，很容易出现一次回调只收到半条报文（半包）或两条报文挤在一起（粘包）。必须维护接收累积缓冲区（带最大字节熔断上限防止噪声 OOM），在短 `lock` 内用 `while` 循环按协议规则（定界符、定长或长度头+CRC）把所有完整帧切出，再在锁外派发给业务层解析。
2. **Q：你们上位机关闭串口时有没有遇到过程序卡死？怎么解决的？**
   - **A**：这是 WPF/WinForm 串口开发的经典 UI 死锁。原因是 `DataReceived` 跑在后台线程池线程，如果里面用同步 `Dispatcher.Invoke` 更新界面，同时 UI 线程调用 `SerialPort.Close()` 阻塞等待 `DataReceived` 退出，就会双向互等卡死。解决办法是接收回调更新 UI 一律用异步 `Dispatcher.BeginInvoke`，关闭时先退订事件、取消挂起请求再释放串口句柄。
3. **Q：串口通信如何把 `DataReceived` 事件封装成支持超时的 `async/await` 请求-应答方法？**
   - **A**：用三大并发原语组合：`SemaphoreSlim(1,1)` 保证同一串口同一时刻只飞一条请求防串包；`TaskCompletionSource<string>(RunContinuationsAsynchronously)` 在发送前先挂载到待应答槽位，`DataReceived` 切出完整帧后调用 `TrySetResult` 唤醒；再配合 `CancellationTokenSource.CreateLinkedTokenSource` + `CancelAfter(timeoutMs)` 注册回调调用 `TrySetException(new TimeoutException(...))` 完成超时控制。

### 5.7 真实工业项目中的串口场景与工程化差异（工作实战全景）

1. **真实工作中确实直接用这套 C# `SerialPort` 代码和设备通信**：
   - 常见原生 `SerialPort` 场景：工业扫码枪（基恩士/康耐视/得利捷）、精密电子秤/检重秤（梅特勒-托利多）、视觉光源控制器（OPT/康视达）、激光测距/位移传感器、条码打印机（斑马 ZPL）、自研 STM32 单片机控制板、以及通过 USB-转-RS485 挂载的温控表/电表/压力变送器（Modbus RTU）。
   - 物理链路：`工控机原生 DB9 串口 或 USB-转-RS232/RS485 转换线` ──► Windows 识别为 `COM3/COM4` ──► C# `System.IO.Ports.SerialPort` 直接收发字节。
2. **与本阶段 `SerialPortService` 的 90% 复用点 + 10% 产线工程加料**：
   - **直接复用的 90%**：打开/关闭/释放、`SemaphoreSlim` 串行保护、`DataReceived` + 缓冲区分帧、`TaskCompletionSource` + `CancellationTokenSource` 请求应答超时、`Dispatcher.BeginInvoke` 防死锁。
   - **真实产线补齐的 10%**：
     1. **自动配置与开机自连**：COM 口和波特率存放在 JSON/数据库配置中，软件启动时后台自动打开，操作员不需要手工点「打开串口」。
     2. **界面角色分离**：今天做的调试页在公司项目里属于「工程维护/设备调试页」（供工程师调参排错）；产线工人看到的是「自动生产看板」（如“扫码 ➜ 称重 ➜ OK/NG 判定 ➜ 上传 MES”）。
     3. **二进制协议帧与校验**：除 ASCII `\r\n` 文本协议外，光源控制器/自研单片机常采用 `帧头(AA 55) + 长度 + 命令 + 数据 + CRC16/异或校验` 的二进制分帧。
     4. **RS-485 一主多从半双工节拍**：一根 485 总线挂多台传感器时，必须串行轮询并在相邻请求间留 `20~50ms` 总线方向切换间隙。
     5. **原始报文落盘日志**：所有 `TX/RX` 原始 HEX/ASCII 必须按天写入本地文件日志（如 Serilog/NLog），便于现场扯皮时拿出证据复盘“设备当时到底回了什么字节”。

---

## 六、专题精讲：异步互斥锁 `SemaphoreSlim(1,1)` 与 `TaskCompletionSource (TCS)`

> **跨项目融会贯通**：这对并发搭档不仅是本项目（串口 / TCP / Modbus / MQTT）的核心底座，也和你的 **项目二（`DispensingMachine` 点胶机上位机）** 完全一脉相承：
> - 项目二 `ModbusTcpDriver.cs` 第 35 行：用 `SemaphoreSlim(1, 1)` 锁住同一条 TCP 长连接，防止后台轮询与手动命令同时写流导致串包；
> - 项目二 `WorkstationController.cs` 第 590 行：用 `TaskCompletionSource<bool>`（`_resumeGate` / `_nextStepGate`）实现暂停/单步异步闸门；
> - 本项目 `SerialPortService.cs` 则把两者合体，打造出工业通信最通用的“串行请求-应答超时闭环”。

### 6.1 `SemaphoreSlim(1, 1)` 深度原理剖析

#### ① 参数 `(1, 1)` 的底层含义
`SemaphoreSlim` 本质是一个轻量级的“通行证计数器”：
- 第 1 个参数 `initialCount = 1`：初始有 **1 张通行证**；`await WaitAsync()` 拿到通行证后计数 `1 -> 0`，后续请求看到 `0` 就进入异步等待队列；
- 第 2 个参数 `maxCount = 1`：通行证上限为 **1 张**；如果逻辑写错在没拿锁的情况下多调一次 `Release()`，计数试图变成 `2` 会立刻抛出 `SemaphoreFullException`，帮你第一时间暴露并发 Bug！
- 因此 `new SemaphoreSlim(1, 1)` 就是一个 **支持 `async/await` 的独占互斥锁**。

#### ② 为什么绝对不能用 `lock (obj)` 替代它？（底层机制对比）

| 对比维度 | 原生 `lock (obj)`（底层 `Monitor`） | 异步锁 `SemaphoreSlim(1, 1)` |
| :--- | :--- | :--- |
| **能否在锁内写 `await`** | **编译直接报错（CS1996）！** 因为 `Monitor` 绑定在进入锁的操作系统线程上，`await` 恢复后可能换了另一个线程，无法解开前一个线程的锁 | **完全支持！** 它只认通行证计数，不认线程归属，线程 A `WaitAsync()`、线程 B `Release()` 完全合法 |
| **抢不到锁时的行为** | **同步阻塞挂死当前线程**（如果在 UI 线程抢锁，窗口直接无响应） | **异步挂起并立刻归还线程**（UI 线程保持流畅，线程池线程回去服务其他任务） |
| **是否支持超时/取消排队** | 不支持（除非改用 `Monitor.TryEnter` 且仍是同步阻塞） | 天然支持 `WaitAsync(timeoutMs, cancellationToken)` |
| **最佳实践分工** | 纯内存极短临界区（无 `await`，如 `_receiveBuffer` 切片、字典读写） | 所有跨 `await` 的 I/O 通信事务（串口收发、TCP 写流、Modbus 事务） |

#### ③ 反例踩坑对比与三大铁律
```csharp
// ❌ 致命反例：没包 try/finally，一旦 WriteAsync 断线抛异常，_ioLock 永远不 Release()，整条链路永久死锁！
await _ioLock.WaitAsync();
await _stream.WriteAsync(packet); // 若这里抛 IOException，下一行永远执行不到！
_ioLock.Release();

// ✅ 工业标准写法：WaitAsync 放在 try 外面（防止 WaitAsync 自己被取消时误进 finally 多调一次 Release 炸掉！）
await _ioLock.WaitAsync(ct).ConfigureAwait(false);
try
{
    await _stream.WriteAsync(packet, ct).ConfigureAwait(false);
}
finally
{
    _ioLock.Release(); // 只要前面 WaitAsync 成功拿到通行证，无论中间怎么抛异常，出门必定归还！
}
```
> **极容易被忽略的细节**：**`await _ioLock.WaitAsync(ct)` 必须写在 `try` 块外面！** 如果你把它写进 `try` 块里面，一旦排队等待时 `ct` 取消抛出 `OperationCanceledException`，你压根没拿到通行证，却会跳进 `finally` 多执行一次 `_ioLock.Release()`，瞬间引爆 `SemaphoreFullException`！

### 6.2 `TaskCompletionSource<T>`（TCS）深度原理剖析

#### ① “取餐牌 + 三键遥控器”模型
普通 `async` 方法返回的 `Task<T>` 由 C# 状态机自动管理完成时机；而 `TaskCompletionSource<T>` 允许你**手动造一个 `Task<T>`，并在另一个完全不相干的线程/事件里手动决定它何时结束、返回什么结果**：
- **`tcs.Task`（取餐牌）**：交给调用方执行 `await tcs.Task`，调用方线程立刻释放去干别的事，0% CPU 空转；
- **遥控器三键**：
  - 🟢 **绿键 `TrySetResult(value)`**：唤醒 `await` 并正常返回 `value`；
  - 🔴 **红键 `TrySetException(ex)`**：唤醒 `await` 并抛出指定异常（如 `TimeoutException`）；
  - 🟡 **黄键 `TrySetCanceled(ct)`**：唤醒 `await` 并抛出 `OperationCanceledException`。

#### ② 为什么不加 `TaskCreationOptions.RunContinuationsAsynchronously` 会引发灾难？

这是中高级 C# 面试的**王炸加分点**，必须彻底理解底层发生了什么：
```text
【反例：new TaskCompletionSource<string>() —— 不传 RunContinuationsAsynchronously】
1. 后台 DataReceived 线程收到一帧，调用 pending.TrySetResult("WEIGHT:12.56kg")；
2. .NET 为了省一次线程调度，默认选择【内联延续（Inline Continuation）】——直接借用当前这条 DataReceived 线程，
   同步把调用方 await tcs.Task 下面的所有业务代码（甚至数据库写入、下一次同步锁抢占）全跑完！
3. 后果：
   - 轻则：串口底层接收线程被业务代码卡住几百毫秒，后续串口帧全部积压丢包；
   - 重则：若调用方后续代码在释放 _ioLock 之前又去操作串口或等待同一把锁，瞬间发生【重入死锁】！

【正解：new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)】
1. 后台 DataReceived 线程调用 pending.TrySetResult(...) 后，【立刻返回继续收下一包】；
2. await 后面的业务代码被强制投递到 .NET 线程池异步执行，绝不劫持串口/TCP/UI 触发线程！
```

#### ③ 四大工业铁律与常见撞车场景推导
1. **必须传 `TaskCreationOptions.RunContinuationsAsynchronously`**（原理见上）。
2. **必须“先挂槽位，再发报文”**：在 `WriteAsync` 之前执行 `_pendingResponse = tcs`，彻底消灭“发完还没来得及挂槽位、对端极速回包已经掠过”的毫秒级竞态丢包。
3. **一律用 `TrySet*` 而不是 `Set*`**：假设 `timeoutMs = 2000`，恰巧第 `2000.0 ms` 时设备回包（调用 `TrySetResult`）和超时回调（调用 `TrySetException`）同时到达——`TCS` 内部是原子状态机，只允许从“未完成”转态一次！用 `SetResult` 会导致后到的线程直接抛出 `InvalidOperationException` 炸毁回调线程；用 `TrySet*` 则只有赢家生效、输家安静返回 `false`。
4. **一次性消耗品**：每个 `TCS` 一旦进入完成态就无法重置复用了，每次请求或每次暂停都必须 `new` 一把全新的，并在 `finally` 中核对引用相等（`ReferenceEquals(_pendingResponse, tcs)`）后清空。

### 6.3 双剑合璧全景交互流程

```text
[线程 A: 点击请求应答]                     [线程 B: 后台轮询也要发指令]
        │                                             │
        ▼                                             ▼
  await _ioLock.WaitAsync() ──► 拿到唯一通行证(1→0)     await _ioLock.WaitAsync() ──► 异步排队(不占线程)
        │                                             ┆ (安静挂起等待)
        ▼                                             ┆
  ① 造新遥控器 tcs = new TCS(RunContinuationsAsynchronously)
  ② 先登记 _pendingResponse = tcs（防极速回包漏接！）
  ③ 挂超时线 timeoutCts.CancelAfter(2000) ──► 超时按红键 TrySetException(TimeoutException)
  ④ WriteAsync("READ_WEIGHT\r\n") 发出报文
  ⑤ await tcs.Task ──► 挂起睡觉，释放当前线程
        │
        │  35ms 后，后台 DataReceived 线程切出完整帧 "WEIGHT:12.56kg"
        ├──► 后台线程按绿键：pending.TrySetResult("WEIGHT:12.56kg")！
        ▼
  ⑥ 线程 A 在线程池被异步唤醒，拿到结果 "WEIGHT:12.56kg"
  ⑦ finally 清空 _pendingResponse，调用 _ioLock.Release() 归还通行证(0→1)
                                                      │
                                                      ▼
                                              [线程 B 立刻拿到通行证，开始下一笔请求！]
```

### 6.4 专题面试连环追问（Q&A 复盘）

1. **Q：为什么在你的项目二（点胶机）和通信工具里都用了 `SemaphoreSlim(1, 1)`，而不用 `lock`？**
   - **A**：第一，`lock` 底层是 `Monitor`，强绑定操作系统线程，C# 禁止在 `lock` 内写 `await`；第二，`lock` 抢不到锁会同步阻塞线程，在 WPF UI 线程极易假死，而 `SemaphoreSlim.WaitAsync(ct)` 是异步排队不占线程且支持取消令牌。写法上我会把 `WaitAsync` 放 `try` 外、`Release` 放 `finally` 内，并只在跨 `await` 的 I/O 事务用它，纯内存短临界区仍用 `lock`。
2. **Q：`TaskCompletionSource` 创建时为什么经常传 `RunContinuationsAsynchronously`？**
   - **A**：如果不传，调用 `TrySetResult` 时 .NET 默认可能在触发线程上同步内联执行 `await` 之后的延续代码，从而劫持串口 `DataReceived` 线程、网络接收线程或 UI 线程，造成接收阻塞甚至死锁。传入该选项后，延续逻辑会被强制调度到线程池异步运行，确保触发线程毫秒级返回。
3. **Q：如果 `TaskCompletionSource` 的正常回包和超时回调同时触发会怎么样？**
   - **A**：`TCS` 是一次性状态机，只能完成一次。所以必须统一用线程安全的 `TrySetResult` / `TrySetException` / `TrySetCanceled`，谁先抢到原子状态切换谁生效，后到的安全返回 `false` 不会抛异常。

---

## 七、阶段 02：TCP 通信（Client / Server、三种分帧、心跳与自动重连）实战精讲

### 7.0 先打通认知桥梁：裸 TCP 与你熟悉的 Modbus TCP（MBAP + PDU）是什么关系？

> **一句话秒懂**：**TCP 是一根“裸水管”（传输层），本身没有任何格式；而 Modbus TCP 只是跑在这根水管里的其中一种“说话规矩”（应用层协议）！**
>
> 你在项目二（`ModbusTcpDriver.cs` 第 265~280 行）里彻底搞懂的 **“先读 7 字节 MBAP 头 ➜ 读第 5~6 字节大端 `length` ➜ 再按 `length - 1` 精准读 PDU”**，**本质上就是本阶段讲的「长度头分帧（LengthPrefixed）」的豪华版！**

```text
===================== 【应用层：你和设备约定的“说话规矩”】 =====================
│ 规矩 1: Modbus TCP         │ 规矩 2: 网络扫码枪       │ 规矩 3: 精简长度头      │ 规矩 4: 西门子 S7 / MQTT
│ [7B MBAP(含2B长度)] + PDU  │ "SCAN:SN001\r\n"         │ [2B大端长度] + Body     │ 各自的应用层协议格式
================================================================================
                                     │  全部装进下面同一根裸水管里运送字节流！
                                     ▼
===================== 【传输层：TCP (TcpClient / NetworkStream)】 ==============
│ TCP 根本不懂什么是 MBAP、什么是寄存器、什么是扫码枪！                        │
│ 它只负责把连续的 byte[] 可靠地从一端 IP:Port 运送到另一端 IP:Port！          │
================================================================================
```

**两套读法为什么形式略有不同？**
- **项目二（`ReadExactAsync(7)` + `ReadExactAsync(pduLen)`）**：适合 **严格一问一答（Request-Response）** 的主从协议（如 Modbus PLC——你不问它绝不主动说话）。
- **阶段 02（后台循环 `ReadAsync` + `_buffer` 分帧）**：适合 **双向随时推送** 的通用 TCP 场景（如网络扫码枪工人一扫就主动推过来、或者 TCP Server 同时守着多台设备随时发消息）。

### 7.1 为什么 TCP 长连接远不止 `Connect / Send / Receive`？

很多初学者写 Demo 时，觉得 TCP 通信不就是 `new TcpClient()` ➜ `Connect()` ➜ `Write()` ➜ `Read()` 吗？但只要把这种 Demo 放到工业产线上跑 2 小时，对接网络扫码枪（基恩士/康耐视）、视觉相机、AGV 调度系统或 MES 网关，立刻就会暴露 **五大致命痛点**：

1. **TCP 本质是“无边界字节流”，必然发生粘包与半包**：
   - 发送端调用两次 `WriteAsync("SCAN1")` 和 `WriteAsync("SCAN2")`，操作系统内核的 **Nagle 算法（攒小包合并发送）** 和 **TCP 发送缓冲** 很可能把它们合并成 1 个 IP 包发出，接收端一次 `ReadAsync` 读到 `"SCAN1SCAN2"`（**粘包**）；
   - 发送端发一条 2000 字节的大 JSON，超过以太网 **MTU（1500 字节）** 被拆成两段，接收端第 1 次 `ReadAsync` 只读到前 1460 字节（**半包**）。
   - **因此我们代码中特意设置了 `new TcpClient { NoDelay = true }`**（关闭 Nagle 攒包算法，让工业短控制指令立刻发出，降低往返延迟！），同时必须在应用层写严谨的 `TcpStreamFramer` 分帧器。
2. **`TcpClient.Connected` 一定会骗你**：
   - 它只记录“上一次 Socket I/O 操作时的状态”！网线被叉车压断、交换机重启、或者对端工控机直接断电，`TcpClient.Connected` 依然可能长时间返回 `true`！
   - 真正判断 TCP 是否存活必须靠三大机制：**`ReadAsync == 0`（对端优雅关闭 FIN）** + **读写 `IOException/SocketException`（RST/链路中断）** + **应用层 `PeriodicTimer` 定时心跳（探出静默半开连接 Half-Open）**。
3. **多客户端会话隔离（TCP Server 常见灾难）**：
   - 做服务端同时接 5 台网络扫码枪时，如果 5 台设备共用一个 `List<byte> _buffer`，A 设备发来半包 `"BARC"`、B 设备插队发来 `"PING\r\n"`，缓冲区立刻拼成垃圾 `"BARCPING\r\n"` 全盘崩溃！
   - 必须用 `ConcurrentDictionary<string, ClientSession>` 为**每一台连入的客户端**分配自己专属的 `TcpStreamFramer` 与 `SemaphoreSlim WriteLock`。
4. **断线必须能自动恢复（无人值守产线刚需）**：
   - 现场 PLC 或视觉相机偶尔重启，上位机不能断一次就永远离线等人工重启软件，必须完整实现 **检测断线 ➜ 取消本轮心跳 ➜ 释放旧 Socket 句柄 ➜ 退避等待 2 秒 ➜ 自动重连 ➜ 恢复绿灯** 的自愈状态机。
5. **多任务并发写同一个 `NetworkStream` 会字节交叉**：
   - 如果“后台 5 秒心跳任务”和“业务线程发送控制指令”恰好在同一毫秒调用 `stream.WriteAsync`，不加锁的话两帧字节会互相穿插破坏长度头和内容，必须用 `SemaphoreSlim(1, 1)` 严格串行化每一帧的写出。

---

### 7.2 涉及文件与系统架构分层

| 所属层次 | 文件路径 | 核心职责 |
| :--- | :--- | :--- |
| **底层协议与服务层** | `CommunicationTool.App/Communication/Tcp/TcpService.cs` | 包含两大核心类：`TcpStreamFramer`（3 种经典分帧编解码器）与 `TcpService`（Client 长连接/心跳/自动重连 + Server 多客户端 `ConcurrentDictionary` 管理） |
| **DI 注册与释放层** | `CommunicationTool.App/App.xaml.cs` | 注册 `TcpService` 全局单例（切页不掉线），并在 `OnExit` 主动 `Dispose()` 关闭所有监听端口与 Socket 句柄 |
| **ViewModel 层** | `CommunicationTool.App/ViewModels/TcpViewModel.cs` | 管理 Client/Server 角色、分帧策略、心跳秒数、自动重连开关、在线客户端 `ObservableCollection`、`Task.WhenAll` 10 并发压测命令与 `Dispatcher.BeginInvoke` UI 刷新 |
| **View 界面层** | `CommunicationTool.App/Views/TcpView.xaml` | 四区调试台：支持客户端表格点击选中（定向单播）或不选（全员广播）、实时状态胶囊（已连接/监听中/自动重连中） |
| **双模式本地模拟器** | `CommunicationTool.Simulator/TcpSimulator.cs` | `[2]` 模拟网络扫码枪 TCP Server（适配 3 种分帧、`[F]` 撕碎发半包粘包、`[K]` 踢掉客户端测自动重连）+ `[3]` 模拟多客户端设备群（2 台并发连 WPF Server） |

---

### 7.3 三种工业经典粘包/半包分帧策略彻底解剖（`TcpStreamFramer`）

#### ① 三种策略全景对比与线上真实字节图

| 分帧策略 | 线上真实字节（以发送 `"PING"` 为例） | 优点 | 缺点 / 边界坑 | 典型工业场景 |
| :--- | :--- | :--- | :--- | :--- |
| **1. 定界符分帧（`\r\n`）** | `50 49 4E 47 0D 0A`（6 字节） | 人类肉眼可读、串口/网络调试助手一眼看懂 | 如果业务负载里本身出现 `0x0D 0x0A` 会被误切（除非做转义） | 网络扫码枪、ASCII 文本仪器 |
| **2. 定长分帧（`16 Bytes`）** | `50 49 4E 47 20 20 ... 20`（凑满 16 字节） | 解码极简单，只要 `_buffer.Count >= 16` 就切 | 报文短时浪费带宽；超过 16 字节会被截断 | 固定结构体上报传感器、老式定长 PLC 协议 |
| **3. 长度头分帧（`2B 大端 Len + Body`）** | `00 04 50 49 4E 47`（2B 长度头 `0x0004` + 4B Body） | **工业二进制协议黄金标准！** 负载支持任意二进制数据（图片/JSON/含 `\r\n` 均绝不误切） | 调试时肉眼需换算前两字节大端长度；须防范恶意超大长度头 OOM | 工业二进制自定义协议、视觉结果回传、RPC 框架 |

#### ② 编码器逐行精讲（`TcpStreamFramer.EncodeFrame`）

```csharp
public static byte[] EncodeFrame(string text, TcpFramingMode mode, int fixedLength = 16)
{
    string clean = SerialPortService.UnescapeControlChars(text);

    // 策略 1：定界符分帧 —— 确保尾部以 \r\n 结尾
    if (mode == TcpFramingMode.Delimiter)
    {
        if (!clean.EndsWith("\r\n", StringComparison.Ordinal))
            clean += "\r\n";
        return Encoding.UTF8.GetBytes(clean);
    }

    // 策略 2 & 3：先剥离纯展示用的尾随换行，保留纯净业务负载
    clean = clean.TrimEnd('\r', '\n');
    byte[] body = Encoding.UTF8.GetBytes(clean);

    // 策略 2：定长分帧 —— 固定分配 16 字节，右侧用空格 0x20 补齐，超长截断
    if (mode == TcpFramingMode.FixedLength)
    {
        byte[] frame = new byte[fixedLength];
        Array.Fill(frame, (byte)' ');
        Array.Copy(body, 0, frame, 0, Math.Min(body.Length, fixedLength));
        return frame;
    }

    // 策略 3：2 字节大端长度头 + Body
    // BinaryPrimitives.WriteUInt16BigEndian 把整数按【网络字节序（高位在前、低位在后）】写入前 2 字节：
    // 例如 body.Length = 260 (0x0104) ➜ packet[0] = 0x01（高字节），packet[1] = 0x04（低字节）
    byte[] packet = new byte[2 + body.Length];
    BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), (ushort)body.Length);
    body.CopyTo(packet, 2);
    return packet;
}
```

#### ③ 长度头解码器两阶段半包判定（`ExtractByLengthPrefix` 字节级推导）

假设发送端连续发了两条帧（共 32 字节），但网络把它们撕成了 3 个碎块：`1 字节` ➜ `18 字节` ➜ `13 字节`，看看这段代码怎么滴水不漏地处理：

```csharp
private void ExtractByLengthPrefix(List<string> frames)
{
    while (true)
    {
        // ① 阶段一半包判定：连 2 字节长度头都没凑齐（比如第 1 次只收到 1 字节 0x00）
        //    绝对不能强读 _buffer[1]，否则直接 IndexOutOfRangeException！必须 break 等下一次！
        if (_buffer.Count < 2)
            break;

        // ② 还原大端无符号 16 位长度（Big-Endian）：
        //    例如 _buffer[0] = 0x00, _buffer[1] = 0x0E (14)
        //    (_buffer[0] << 8) | _buffer[1] = (0 << 8) | 14 = 14
        //    为什么必须转 (ushort)？因为 C# 的位运算会把 byte 提升为 int，显式强转保证无符号语义清晰！
        ushort bodyLen = (ushort)((_buffer[0] << 8) | _buffer[1]);
        int totalFrameLen = 2 + bodyLen; // 整帧总字节 = 2 字节头 + bodyLen 字节负载

        // ③ 阶段二半包判定：长度头凑齐了（知道要等 16 字节），但当前缓冲只有 10 字节
        //    说明 Body 还没收齐（半包），原样保留这 10 字节（含 2 字节长度头！）跳出循环等待下一次！
        if (_buffer.Count < totalFrameLen)
            break;

        // ④ 终于凑齐整帧！跳过下标 0..1 的长度头，从下标 2 开始切出精确 bodyLen 字节的业务负载
        byte[] body = _buffer.GetRange(2, bodyLen).ToArray();
        // 从缓冲头部移除整帧（2B 长度头 + bodyLen），while 继续下一轮处理可能粘在后面的第 2 帧！
        _buffer.RemoveRange(0, totalFrameLen);
        frames.Add(Encoding.UTF8.GetString(body));
    }
}
```

---

### 7.4 TCP Client 长连接生命周期、心跳与自动重连深度剖析

#### ① 双层 `CancellationTokenSource` 架构设计（关键工程技巧！）

在 `TcpService` 的客户端实现里，我们刻意设计了 **两层生命周期令牌**，千万别混成一个：
- **外层总开关 `_runCts`（生命周期 = 用户点「建立连接」到用户点「断开/停止」）**：只要用户没点断开，`_runCts` 就不取消，外层重连 `while (!runToken.IsCancellationRequested)` 就会一直守在后台负责断线自愈！
- **内层单次会话开关 `sessionCts = CancellationTokenSource.CreateLinkedTokenSource(runToken)`（生命周期 = 单次 TCP 连接存活期）**：
  - 每次连上后创建一把新的 `sessionCts`，同时传给 **接收循环 `RunClientReceiveLoopAsync`** 和 **心跳循环 `RunClientHeartbeatAsync`**；
  - 一旦这次连接断了（比如服务端按 `K` 踢线导致 `ReadAsync == 0`），`finally` 块立刻调用 `await sessionCts.CancelAsync()` **只杀掉本轮心跳任务** 并释放旧 `TcpClient`，而外层 `runToken` 依然活着，于是自动无缝进入下一轮 2 秒后重连！
  - 一旦用户主动点了【断开】，外层 `_runCts` 取消，由于 `sessionCts` 与 `runToken` 是 Linked（父子联动），**父一取消、子自动跟着取消**，接收、心跳、重连延时全部毫秒级优雅退出！

#### ② 为什么心跳用 `.NET 6+` 的 `PeriodicTimer` 而不是 `System.Timers.Timer` 或 `Task.Delay`？

| 定时器方案 | 缺点 / 工业坑点 |
| :--- | :--- |
| `System.Timers.Timer` | 基于 `async void` 事件回调，异常容易把进程直接崩掉；如果一次发送卡了 6 秒超过 5 秒周期，会**重入叠罗汉**同时触发多个心跳！ |
| `while (true) { 发心跳; await Task.Delay(5000); }` | 容易漂移，且每次发完才开始算 5 秒，代码语义不如专门周期定时器清晰 |
| **`PeriodicTimer`（本项目采用）** | **原生 `async/await` 友好、天然防重入（上一个 Tick 没跑完绝不会并发触发下一个）、取消时直接响应 `CancellationToken` 零残留线程！** |

#### ③ Client 自愈全链路 ASCII 流程图

```text
[用户点击“建立连接”] ──► TcpService.StartAsync(IsServer = false)
   │  创建外层总开关 _runCts
   ▼
[RunClientLifecycleLoopAsync 后台生命周期主循环]
   │
   ├──► TryConnectClientOnceAsync()
   │        ├── new TcpClient { NoDelay = true } (关 Nagle 降延迟)
   │        ├── ConnectAsync(ip, port, timeoutCts.Token) (3秒连接超时)
   │        ├── 失败且 AutoReconnect=true ──► UI变红“等待重连” ──► Task.Delay(2000) ──► 重试
   │        └── 成功 ──► UI变绿“已连接”，创建本轮子开关 sessionCts = Link(runToken)
   │
   ├──► 并行运行本轮会话两条协程（同生共死，共享 sessionCts）：
   │        ├── 协程 1: RunClientHeartbeatAsync()
   │        │     └── PeriodicTimer 每 5s 走 SemaphoreSlim 发送 "PING"
   │        │         └── 发送抛异常 ──► 主动 CloseClientSocket() 逼迫接收协程立刻退出！
   │        └── 协程 2: RunClientReceiveLoopAsync()
   │              └── await stream.ReadAsync(readBuf, sessionCts.Token)
   │                   ├── bytesRead > 0  ──► framer.Feed() 切帧 ──► FrameReceived -> UI
   │                   ├── bytesRead == 0 ──► 对端优雅关闭 (TCP FIN) ──► break 退出！
   │                   └── IOException / SocketException ──► 链路异常 ──► break 退出！
   │
   └──► finally：
            ├── await sessionCts.CancelAsync() ──► 立刻停掉本轮心跳协程
            ├── CloseClientSocket() ──► 彻底 Dispose 旧 Stream & TcpClient（绝不复用断掉的 Socket！）
            ├── 若 runToken 已取消（用户点断开） ──► 退出整个主循环
            └── 若 AutoReconnect=true ──► UI 变红“自动重连中...” ──► 回到顶部 2 秒后重连变绿！
```

---

### 7.5 TCP Server 多客户端高并发管理深度剖析

#### ① 服务端架构：`1 个 Accept 接待员 + N 个独立客户端服务员`

看 `TcpService.cs` 的 Server 模式实现，它完美复刻了高并发网络服务的经典模型：
1. **主接待循环 `AcceptClientsLoopAsync`**：
   - `TcpListener` 绑定 IP 与端口后，循环 `await listener.AcceptTcpClientAsync(ct)` 等待新设备敲门；
   - 每连入一台新设备，用线程安全原子递增 `Interlocked.Increment(ref _clientSequence)` 分配唯一 ID（`Client-01`, `Client-02`...）；
   - 封装为一个 `ClientSession` 存入 **`ConcurrentDictionary<string, ClientSession>`**（线程安全字典，多个客户端同时上线/下线/广播遍历都不会抛集合修改异常！）；
   - **立刻** `Task.Run(() => HandleServerClientLoopAsync(session, ...))` 派出一名独立后台服务员去专职服务这台设备，接待员马上回头 `Accept` 下一台，**绝不阻塞新设备接入！**
2. **每个 `ClientSession` 独享三大隔离资源**：
   - 独享 `NetworkStream`（收发管道）；
   - 独享 `TcpStreamFramer`（**绝对禁止多客户端共享分帧缓冲区！**）；
   - 独享 `SemaphoreSlim WriteLock = new(1, 1)`（只锁发往这台设备的写操作，发给 `Client-01` 慢了绝不拖慢发给 `Client-02`！）。
3. **单播 vs 并行广播（`SendFromServerAsync`）**：
   - 在 WPF 表格里点击选中了 `Client-01` ➜ 按 ID 精确查找并单播给 `Client-01`；
   - 未选中任何客户端 ➜ `await Task.WhenAll(_sessions.Values.Select(s => WriteToSessionAsync(s, packet, ...)))` 并行广播给所有在线客户端！
4. **离线零泄漏清理（`finally` 兜底）**：
   - 只要某台客户端 `ReadAsync == 0` 或异常断开，`HandleServerClientLoopAsync` 的 `finally` 块必定执行 `_sessions.TryRemove(session.ClientId, out var removed)` + `removed.Dispose()`，并触发 `NotifyClientsChanged()` 刷新 WPF 客户端表格！

---

### 7.6 10 任务并发压测：不加锁 vs 加 `SemaphoreSlim(1, 1)` 现场对比

当你点击 WPF 界面的 **【并发压测(10条)】** 时，`TcpViewModel` 会用 `Task.WhenAll` 在同一微秒同时发起 10 个发送任务（`SCAN_BATCH_01` ~ `SCAN_BATCH_10`）：
- **如果不加 `SemaphoreSlim(1, 1)` 写锁**：10 个线程同时往同一个 `NetworkStream` 写数据，轻则抛出 `NotSupportedException` 或帧内字节交叉（如把 `00 0D SCAN_BATCH_01` 和 `00 0D SCAN_BATCH_02` 混写成 `00 0D SCAN_00 0D SCAN_BATCH_02BATCH_01`），导致对端长度头彻底错乱、整条长连接报废！
- **加上 `SemaphoreSlim(1, 1)` 后**：10 个任务自动排队过单人闸机，每条完整帧原子级写完并 `FlushAsync` 后才放行下一条，对端 100% 收到 10 条干干净净的完整业务帧！

---

### 7.7 本地实操联调 7 大场景、3 个精准断点与面试 Q&A

#### 场景组 A：WPF 作 `TCP Client` ◄──► Simulator `[2]` 作网络扫码枪 Server
1. 启动 `CommunicationTool.Simulator` 选 **`[2]`**，端口默认 `9000`，分帧模式先选 **`[1]`（定界符）**；
2. WPF 切到 **TCP 通信**，选 **`TCP Client`**、`127.0.0.1`、`9000`、`定界符分帧`、`心跳 5 秒`、勾选 `断线自动重连`，点 **【建立连接 / 启动监听】**；
3. **测试心跳保活**：静等 5 秒，观察自动发 `PING`、对端自动回 `PONG`；
4. **测试半包 + 粘包压测**：在模拟器按 **`F`** 键（已升级为物理键码 `ConsoleKey`，中英文输入法都能直接按！），观察 3 段碎包还原为 `SCAN:BATCH_A01` 和 `SCAN:BATCH_A02`；
5. **测试断线自动重连**：在模拟器按 **`K`** 键踢掉上位机，亲眼看日志报 `ReadAsync 返回 0 字节` ➜ 右上角变红「自动重连中...」➜ 2 秒后自动重连变绿！
6. **测试 10 并发压测**：点 WPF **【并发压测(10条)】**，观察 10 条报文经 `SemaphoreSlim(1,1)` 协调有序发出且全部收到 `OK:SCAN_BATCH_xx`；
7. **切换测试定长 & 长度头分帧**：断开后两边同时切换为 **`[2] 定长 (16B)`** 与 **`[3] 长度头 (2B Len + Body)`**，观察 HEX 日志开头的 `00 04` 大端长度头，并按 **`F`** 验证碎包还原！

#### 场景组 B：WPF 作 `TCP Server` ◄──► Simulator `[3]` 作多客户端群
1. 两边停止后，WPF 切为 **`TCP Server`** 点 **【建立连接 / 启动监听】**；
2. Simulator 选 **`[3]`（TCP 多客户端群）** 回车连向 `9000`；
3. 观察 WPF 多客户端表格瞬间上线 `Client-01` 和 `Client-02`；选中某行发单播、取消选中发全员广播；按模拟器 **`D`** 键断开一台，观察表格实时移除！

#### 3 个推荐精准断点坐标
1. `TcpService.cs` 第 **181 行**（`ExtractByLengthPrefix` 读 `bodyLen`）：两边切长度头分帧后按模拟器 `F`，在「监视 1」看 `_buffer.Count`、`bodyLen`、`totalFrameLen` 的两阶段半包判定；
2. `TcpService.cs` 第 **471 行**（`if (bytesRead == 0)`）：按模拟器 `K` 踢线，单步 `F10` 看接收循环如何退出、取消心跳并回到外层重连循环；
3. `TcpService.cs` 第 **526 行**（`await _clientWriteLock.WaitAsync(ct)`）：点【并发压测(10条)】看 10 个并发任务排队过异步锁。

#### 阶段 02 面试高频连环追问（Q&A 复盘）

1. **Q：TCP 为什么会出现粘包和半包？你在项目中是怎么解决的？**
   - **A**：TCP 是面向字节流的协议，内核 Nagle 算法合并小包、发送/接收缓冲区缓冲以及 MTU 分片都会打破应用层单次 `Write` 的边界，因此不能把一次 `ReadAsync` 当成一条完整消息。解决方法是在应用层定义帧边界并维护每个连接独立的累积缓冲区分帧器：我实现了三种工业常见方案——定界符（`\r\n`）、定长（16B）以及最通用的 **2 字节大端长度头（Len + Body）**，并开启 `TcpClient.NoDelay = true` 降低短包延迟。
2. **Q：`TcpClient.Connected` 返回 `true` 就能说明设备一定在线吗？你怎么做断线检测和自动重连？**
   - **A**：不能！`Connected` 只反映上一次 I/O 操作时的缓存状态，拔网线后它仍可能为 `true`。真实断线检测必须三管齐下：① 接收循环捕获 `ReadAsync == 0`（对端优雅关闭 FIN）；② 捕获 `IOException/SocketException`（连接重置或链路故障）；③ 后台用 `PeriodicTimer` 定期发送应用层心跳 `PING` 探测半开僵死连接。一旦判定断线，先取消本轮会话子令牌 `sessionCts` 停掉心跳、彻底 `Dispose` 旧 Socket 句柄，再由外层生命周期循环退避 2 秒自动重连。
3. **Q：写 TCP Server 管理几十台工业扫码枪客户端时，需要注意哪些并发与内存问题？**
   - **A**：第一，用 `ConcurrentDictionary` 维护客户端会话表，避免上下线和遍历广播产生并发冲突；第二，**每台客户端必须独享自己的分帧缓冲区和写锁 `SemaphoreSlim(1,1)`**，绝不能共用缓冲区导致跨设备串包，也不能共用全局写锁导致一台慢设备拖垮全厂广播；第三，任何客户端断开时必须在 `finally` 中 `TryRemove` 并 `Dispose` 释放 `NetworkStream`、`TcpClient` 和 `SemaphoreSlim`，杜绝 Socket 句柄和内存泄漏。
4. **Q：为什么不直接复用断开的 `TcpClient` 重新调用 `ConnectAsync`，而要 `Close/Dispose` 后 `new` 一个新的？**
   - **A**：.NET 底层的 `TcpClient`（及其包装的操作系统 `Socket`）一旦进入关闭或故障态就不能可靠复用，再次调用 `ConnectAsync` 会直接抛出 `ObjectDisposedException` 或 `InvalidOperationException`。每次重连必须销毁旧实例并重新 `new TcpClient()`。
5. **Q：多个线程同时往一条 TCP 长连接发送指令怎么办？**
   - **A**：同一个 `NetworkStream` 不支持并发写，多线程同时写会导致帧内字节交错破坏协议头。必须给每条连接配一把 `SemaphoreSlim(1, 1)` 异步互斥锁，把 `WaitAsync` 放在 `try` 外、`Release` 放在 `finally` 内，保证每次写完一整帧并 `FlushAsync` 后再放行下一个并发任务。

---

## 八、阶段 03：UDP 通信（数据报、广播发现与来源识别）实战精讲

### 8.1 UDP 与 TCP 的四大本质差异（为什么工业上位机还要学 UDP？）

| 对比维度 | TCP（阶段 02） | UDP（阶段 03） |
| :--- | :--- | :--- |
| **是否需要连接** | 必须三次握手建立连接，维护长连接生命周期 | **无连接（Connectionless）**：只需 `Bind` 本地端口即可立刻收发 |
| **粘包 / 半包** | 面向字节流，必然有粘包/半包，必须写分帧器 | **面向数据报（Datagram）**：发一包 50B，收一次必然完整 50B，**无粘包半包！** |
| **广播能力** | 点对点，**不支持**局域网广播 | **原生支持子网广播（`255.255.255.255`）**：工业现场“一键搜索局域网内未知 IP 的相机/控制器”的唯一标配！ |
| **可靠性** | 内置 ACK、重传、保序 | 不保证送达与顺序，**必须由应用层自己做收集窗口（Timeout）与重发** |

### 8.2 核心代码精讲（`UdpService.cs`）

```csharp
// ① 绑定本地端口 + 开启广播权限（不设 EnableBroadcast = true 发往 255.255.255.255 会直接抛 Access Denied！）
var client = new UdpClient();
client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
client.Client.Bind(new IPEndPoint(IPAddress.Any, options.LocalPort));
client.EnableBroadcast = options.EnableBroadcast;

// ② 后台收包：每次 ReceiveAsync 返回的 UdpReceiveResult 天然带着【完整负载 Buffer】和【发送方来源 RemoteEndPoint】！
UdpReceiveResult result = await client.ReceiveAsync(ct).ConfigureAwait(false);
string text = Encoding.UTF8.GetString(result.Buffer);
// result.RemoteEndPoint 告诉你具体是哪台局域网 IP:Port 回复的你！
```

**局域网设备发现实战原理（`BroadcastDiscoverAsync`）**：
1. 上位机绑定本地 `9500` 端口；
2. 向 `255.255.255.255:9501`（及本机单机演练兜底 `127.0.0.1:9501`）发出 `{"cmd":"DISCOVER_DEVICES"}`；
3. 开启一个 **1200ms 应用层收集窗口**，局域网内所有监听 `9501` 的设备收到后纷纷向发送方回传 JSON 身份卡片（名称、设备号、状态），上位机根据 `RemoteEndPoint` 自动识别设备真实 IP 并填入列表！

### 8.3 本地联调与面试 Q&A
- **实操联调**：启动 `CommunicationTool.Simulator` 选 **`[4]`（UDP 设备发现应答器，默认监听 9501）** ➜ WPF 切到「UDP 通信」点 **【绑定本地端口】**（9500）➜ 点 **【广播发现局域网设备】** ➜ 观察表格自动刷出 `模拟温控仪-01` 和 `模拟扫码盒-02` 两台设备！
- **面试 Q&A**：
  - **Q：UDP 既然不可靠，工业上位机什么场景下用它？**
  - **A**：两类典型场景：① **局域网设备自动发现（广播探测未知 IP 的视觉相机、网关、PLC）**；② **高频低延迟实时状态/视频流上报**（丢一帧无所谓，下一帧 10ms 后就来了，不能像 TCP 那样因为重传卡住队头阻塞）。

---

## 九、阶段 04：Modbus RTU（NModbus、8 种功能码、CRC16 与 RS-485 总线）实战精讲

### 9.1 Modbus RTU 协议帧结构与 CRC-16 核心细节

Modbus RTU 跑在串口（RS-232 / RS-485）上，每一帧没有 `\r\n`，而是依靠 **3.5 个字符时间的静默间隔（Silent Interval）** 划分帧边界，帧尾附带 **2 字节 CRC-16 校验**：

```text
标准读保持寄存器 (03) 请求帧（固定 8 字节）：
┌─────────┬─────────┬───────────────┬───────────────┬───────────────────┐
│ 站号 1B │ 功能码1B │ 起始地址 2B   │ 读取数量 2B   │ CRC-16 校验 2B    │
│   01    │   03    │   00 00 (大端) │   00 06 (大端) │  C5 C8 (★小端!)  │
└─────────┴─────────┴───────────────┴───────────────┴───────────────────┘
注意高频坑点：地址和数量都是【大端（高字节在前）】，但末尾 CRC-16 却是【小端（低字节在前）】！
```

### 9.2 全部 8 种标准十六进制功能码速查表

| 十六进制功能码 | 英文名称 | 操作区域 | 典型 5 位地址惯例 | 读写权限 |
| :--- | :--- | :--- | :--- | :--- |
| **`01`** | Read Coils | 线圈（Bool） | `00001 ~ 09999` | 可读可写 |
| **`02`** | Read Discrete Inputs | 离散输入（Bool） | `10001 ~ 19999` | 只读（传感器输入） |
| **`03`** | Read Holding Registers | 保持寄存器（16位） | `40001 ~ 49999` | 可读可写（**工业最常用！**） |
| **`04`** | Read Input Registers | 输入寄存器（16位） | `30001 ~ 39999` | 只读（模拟量采集） |
| **`05`** | Write Single Coil | 写单个线圈 | `0xxxx` | 写（ON=`FF 00`, OFF=`00 00`） |
| **`06`** | Write Single Register | 写单个保持寄存器 | `4xxxx` | 写单寄存器 |
| **`0F`** | Write Multiple Coils | 写多个线圈 | `0xxxx` | 批量写线圈 |
| **`10`** | Write Multiple Registers | 写多个保持寄存器 | `4xxxx` | 批量写（**写 32 位 Float/Int32 必用！**） |

### 9.3 适配器模式与 RS-485 半双工总线的工程要点（`ModbusRtuService.cs`）
1. **为什么手写 `SerialPortStreamResource : IStreamResource`？**：`NModbus 3.x` 为了跨平台解耦，核心库不直接依赖 `SerialPort`，只认 `IStreamResource` 接口；写一个 30 行的适配器即可零额外依赖地把 `SerialPort` 接进 `ModbusFactory().CreateRtuMaster(adapter)`。
2. **RS-485 一主多从半双工铁律**：一根 RS-485 两芯总线挂载多台传感器（站号 1、2、3...）时，同一时刻只能有一个设备发言！因此必须用 `SemaphoreSlim(1, 1)` 严格串行化总线请求，并在切换下一台从站前 `await Task.Delay(50)` 留出硬件收发电平稳定时间。

### 9.4 本地联调实操
- **方案 A（一键零配置）**：启动 `Simulator` 选 **`[5]`（内置 Modbus RTU 串口从站，默认 `COM2`，站号 1）** ➜ WPF「Modbus RTU」打开 `COM1`（9600-None，站号 1）➜ 逐一测试 `01/02/03/04/05/06/0F/10` 全部 8 种功能码与【RS485 多站轮询】！
- **方案 B（专业工具联调）**：打开你桌面的 **MThings** 或 **Modbus Slave**，建立 RTU 从站绑在 `COM2`（9600-8-N-1，站号 1），与 WPF 双向改值观察！

---

## 十、阶段 05：Modbus TCP（NModbus 库 vs 手写协议帧、字节序与工程值）核心重点精讲

### 10.1 第三方库（NModbus）vs 手写协议（TcpClient）职责全面对比

| 对比维度 | 方式一：`NModbus` 第三方库 | 方式二：手写 `TcpClient` + `NetworkStream` |
| :--- | :--- | :--- |
| **代码量** | 极短，一行 `master.ReadHoldingRegisters(...)` | 约 100 行，自己组 12B 请求帧 + 两段 `ReadExactAsync` + 校验事务号 |
| **报文掌控力** | 黑盒封装，抓原始 HEX 报文较麻烦 | **100% 透明！** 每一字节的 MBAP 事务号、异常响应位 `0x83` 尽在掌控 |
| **并发与超时** | `NModbus` 同步 API 超时依赖底层 Socket 超时 | 原生 `async/await` + `CancellationTokenSource.CancelAfter` + `SemaphoreSlim(1,1)` 精准可控 |
| **适用场景** | 快速交付标准 Modbus 设备项目 | 面试深挖、非标定制网关、极高稳定性/低延迟运动控制（如你的项目二点胶机） |

### 10.2 四种 32 位字节序（ABCD / BADC / CDAB / DCBA）彻底搞懂

Modbus 单个寄存器只有 **16 位（2 字节）**，要表示一个 **32 位浮点数（`Float32`）或 32 位整数（`Int32`）**，必须把 **连续 2 个寄存器（4 字节）** 拼起来！假设一个浮点数标准大端 4 字节是 `[A, B, C, D]`（例如 `36.5f` = `42 12 00 00`），不同厂家 PLC 放进 `reg0` 和 `reg1` 的顺序截然不同：

```text
标准大端 4 字节（36.5f）:  A=0x42, B=0x12, C=0x00, D=0x00

1. ABCD (大端，西门子/标准):    reg0 = 0x4212 [A B],  reg1 = 0x0000 [C D]
2. BADC (大端字节交换):        reg0 = 0x1242 [B A],  reg1 = 0x0000 [D C]
3. CDAB (小端字交换，汇川常见): reg0 = 0x0000 [C D],  reg1 = 0x4212 [A B]
4. DCBA (纯小端):              reg0 = 0x0000 [D C],  reg1 = 0x1242 [B A]
```

查看 `ModbusDataConverter.ReorderToBigEndian4Bytes`：无论设备是哪一种，我们都统一先把它重排回标准大端 `[A, B, C, D]`，再用 `BinaryPrimitives.ReadSingleBigEndian` 解码；写入时则执行完全对称的逆向映射 `FromBigEndian4Bytes`！

### 10.3 工程值正算与写入反算（工业模拟量标配）
很多 PLC 不直接存浮点数，而是存整数（比如温度 `36.5 ℃` 存成整数 `365`，或液位传感器原始 AD 值 `1000`）：
- **读取正算**：$\text{Engineering} = \text{Raw} \times \text{Scale} + \text{Offset}$（例：`1000 * 0.1 + (-10) = 90.0 mm`）
- **写入反算**：$\text{Raw} = (\text{Engineering} - \text{Offset}) / \text{Scale}$（例：写 `90.0 mm` ➜ 反算写回 `1000`！）

### 10.4 本地联调实操与面试 Q&A
- **实操联调**：启动 `Simulator` 选 **`[6]`（内置 Modbus TCP 从站，默认 `127.0.0.1:502`，已预置 `40001~40002 = Float32(36.5)`、`40003 = 1500`）**，或用你桌面的 **MThings / Modbus Slave** 开 502 端口 ➜ 在 WPF「Modbus TCP」先用 **NModbus 第三方库** 读取，再断开切换为 **手写 TcpClient 协议帧** 读取，亲眼对比日志里的真实 MBAP+PDU 十六进制帧；试试把字节序从 `ABCD` 改成 `CDAB` 观察数值立刻错乱；再测试【反算并写入】与【启动后台轮询】+ 关掉模拟器测断线重连！
- **面试 Q&A**：
  - **Q：Modbus TCP 读回来的 Float32 数值不对（比如变成 `1.2E-42`），怎么排查？**
  - **A**：99% 是两个原因：① **字节序不匹配**（把 `ABCD` 和 `CDAB` 搞反了，最常见）；② **起始地址差 1（0-based vs 1-based）**，例如设备文档写 `40001`，协议里实际发的是 `0x0000` 而不是 `0x0001`！

---

## 十一、阶段 06：西门子 S7 通信（S7.NetPlus、DB/M/I/Q 寻址与真机避坑）实战精讲

### 11.1 西门子 S7 协议 vs Modbus TCP 核心区别（面试高频必答）

| 对比维度 | Modbus TCP（端口 502） | 西门子 S7 协议（端口 102，ISO-on-TCP） |
| :--- | :--- | :--- |
| **定位** | 跨厂商通用开源工业协议，PLC 侧通常需要写通信程序做寄存器映射 | 西门子 PLC 原生私有协议，**PLC 侧无需写任何梯形图通信代码，上位机直读内存！** |
| **连接参数** | IP + Port(502) + 站号(SlaveId) | IP + Port(102) + **CPU 型号 + Rack(机架号) + Slot(槽位号)** |
| **寻址方式** | 4 个数字表（0/1/3/4 开头寄存器号） | 直接按 PLC 内存区：`DB` 数据块、`M` 中间标志区、`I` 输入映像、`Q` 输出映像 |
| **效率优化** | 批量读连续寄存器（单次最多 125 个） | 一次 `ReadBytesAsync(DataType.DataBlock, db, offset, count)` 整块拉取字节再本地解包 |

### 11.2 西门子经典地址与 Rack/Slot 速查（务必背熟）

| 地址示例 | 含义解析 | 字节宽度 | `S7.NetPlus` 读取注意点 |
| :--- | :--- | :--- | :--- |
| **`DB1.DBX0.0`** | DB1 第 0 字节的第 0 位（`X` = Bit） | 1 Bit | 返回 `bool` |
| **`DB1.DBW2`** | DB1 从第 2 字节开始的 Word（`W` = 2 字节） | 2 Bytes | 默认返回 `ushort`，读有符号 `Int` 需 `.ConvertToShort()` |
| **`DB1.DBD4`** | DB1 从第 4 字节开始的 DWord（`D` = 4 字节） | 4 Bytes | **高频坑！默认返回 `uint`，读 `Real(Float32)` 必须 `.ConvertToFloat()`！** |
| **`M0.0` / `I0.0` / `Q0.0`** | M 标志区 / I 输入区 / Q 输出区第 0 字节第 0 位 | 1 Bit | 常见于急停信号、心跳位、状态输出灯 |

> **Rack / Slot 面试必记**：
> - **S7-1200 / S7-1500**：`Rack = 0, Slot = 1`（或 `Slot = 0`）
> - **S7-300**：`Rack = 0, Slot = 2`（经典必考！）
> - **S7-400**：按实际硬件组态槽位（常见 `Slot = 2` 或 `3`）

### 11.3 真机 S7-1200 / 1500 两大现场避坑（面试官必追问！）
在真实工厂对接 S7-1200/1500 时，哪怕 IP 能 ping 通，S7.NetPlus 依然连不上或读报错，99% 是电气工程师漏改了博途（TIA Portal）里的这两项配置：
1. **CPU 属性 -> 保护与安全 -> 连接机制**：必须勾选 **“允许来自远程对象的 PUT/GET 通信访问”**；
2. **DB 块属性 -> 常规 -> 属性**：必须 **取消勾选“优化的块访问（Optimized block access）”**，取消后重新编译下载，DB 块才会暴露出绝对偏移地址（`0.0`、`2.0`、`4.0`）供传统 S7 协议读写！

### 11.4 本地联调方案
- 在本地启动 **Snap7 Server**（监听 `127.0.0.1:102`，暴露 DB1/M/I/Q 内存区），或在公司现场直接填入真实 S7-1200/1500 IP；
- 在 WPF「西门子 S7」点击 **【连接 S7 PLC】**，体验单点读写 `DB1.DBD4`、`DB1 连续批量读`（一次 8 字节同时解出 `DBX0.0 + DBW2 + DBD4`）以及后台轮询！

---

## 十二、阶段 07：MQTT 通信（MQTTnet 5.0、LWT、QoS 与指令回执闭环）实战精讲

### 12.1 MQTT 发布/订阅架构与四大核心特性

不同于串口/TCP/Modbus 的点对点直连，MQTT 引入了一个中间消息代理 **Broker（如 Mosquitto / EMQX）**，实现设备与上位机的完全解耦（特别适合物联网/跨车间/弱网环境）：

1. **Topic 通配符**：
   - `+`（单层通配符）：`factory/devices/+/telemetry` 匹配所有设备的遥测主题；
   - `#`（多层通配符，只能放末尾）：`factory/#` 匹配 `factory/` 下所有子主题。
2. **三种 QoS（服务质量等级）**：
   - **QoS 0（最多一次）**：发完不管，可能丢包（适合高频温湿度上报）；
   - **QoS 1（至少一次）**：通过 `PUBACK` 确认送达，可能重复，业务需幂等（**工业最常用！**）；
   - **QoS 2（恰好一次）**：四步握手绝不丢不重，开销最大（适合关键计费/控制指令）。
3. **Retain（保留消息）**：Broker 会记住该主题的最后一条 Retain 消息，新客户端一订阅立刻就能收到设备最新状态，不用干等下次上报。
4. **LWT（Last Will and Testament，遗嘱消息）**：客户端连接 Broker 时预先留好“遗书”（例如主题 `factory/devices/temp01/status`，内容 `{"online":false}`）。一旦设备断电/网线被拔、超过 KeepAlive 没发心跳，Broker 自动替死掉的设备广播这条遗嘱，上位机秒知设备掉线！

### 12.2 指令回执闭环核心原理（`ConcurrentDictionary` + `TaskCompletionSource`）

MQTT 天生是异步发布/订阅的，怎么实现“上位机发一条修改温度指令 ➜ 等待设备执行完回传 OK/失败回执”的同步感闭环？看 `MqttService.PublishCommandAndWaitAckAsync`：

```text
[WPF 上位机]
  1. 生成唯一 commandId = "CMD-183001-528"
  2. 在 _pendingAcks[commandId] 先登记一把新的 TaskCompletionSource<string>(RunContinuationsAsynchronously)
  3. 往 factory/devices/temp01/cmd 发布 JSON: {"commandId":"CMD-183001-528","targetTemp":38.5}
  4. await tcs.Task (配 4000ms 超时令牌)
         │
         ▼ (经由 Mosquitto Broker 转发给设备)
[设备端 Simulator[7] / MQTTX]
  5. 收到 cmd，执行调温，往 factory/devices/temp01/ack 发布回执:
     {"commandId":"CMD-183001-528","result":"OK"}
         │
         ▼ (经由 Broker 推回上位机 OnApplicationMessageReceivedAsync)
[WPF 上位机回调]
  6. 解析 JSON 取出 commandId -> 在 _pendingAcks.TryRemove(commandId, out tcs) 命中！
  7. 调用 tcs.TrySetResult(ackJson) -> 第 4 步 await 瞬间唤醒，界面绿条提示闭环成功！
```

> **工业必备细节**：`CleanSession = true` 时，断线重连后 Broker 不会记得你之前订阅过哪些 Topic！所以我们在 `MqttService._subscribedTopics` 里记住了所有订阅清单，在 `OnDisconnectedAsync` 重连成功后**自动循环恢复全部历史订阅**！

### 12.3 本地 Docker Mosquitto + Simulator / MQTTX 联调步骤
1. 打开你桌面的 **Docker Desktop**，在终端一行命令秒起本地免密 Mosquitto Broker：
   ```powershell
   docker run -it --rm -p 1883:1883 eclipse-mosquitto:2 mosquitto -c /mosquitto-no-auth.conf
   ```
2. 启动 `CommunicationTool.Simulator` 选 **`[7]`（MQTT 温湿度设备终端模拟器）**（或者打开你桌面的 **MQTTX** 连上 `127.0.0.1:1883` 一起旁观）；
3. 在 WPF「MQTT 通信」点 **【连接 Broker】**，立刻能看到温湿度遥测每 2 秒自动刷进表格；再点 **【下发指令并等回执】**，亲眼看到 `commandId` 毫秒级回执闭环成功！

---

## 十三、阶段 08：综合设备监控、在线指示灯状态机与全项目并发复盘

### 13.1 面试官最爱问的终极问题：如何保持 PLC 在线并准确驱动绿色指示灯？

> **核心真相**：界面的在线绿灯**绝不是点击「连接」后就永久设为 `true`**，而是一个由后台通信结果驱动的动态状态机！同时要分清三个易混概念：
> - **长连接**：保持 Socket 会话对象不每次重连；
> - **轮询**：用 `PeriodicTimer` 周期采集设备数据并顺带探活；
> - **心跳**：双方约定心跳寄存器或 `PING/PONG` 验证对端程序没有卡死。

```text
建立长连接 ──► PeriodicTimer 启动后台轮询（6台设备 Task.WhenAll 并行）
                   │
                   ▼
             读取状态 / 心跳探活
              ├── 成功 ──► 清零失败次数(0) ──► 更新最后成功时间 ──► 保持/恢复【绿灯在线】
              └── 失败 ──► 失败次数 +1
                            ├── 未达离线阈值(<3次) ──► 暂保原状（防单次网络抖动误报红灯！）
                            └── 达到离线阈值(=3次) ──► 标记【红灯离线】
                                                        ──► 释放旧连接句柄
                                                        ──► 退避延时后尝试重连 ──► 成功则恢复绿灯！
```

### 13.2 本项目落地的 10 大异步多线程与 WPF 并发技术全景复盘表

这一张表直接帮你把整套上位机开发 + 面试多线程八股文全部串成真实项目实战经验：

| 实际工业业务场景 | 对应核心技术 | 本项目真实落地源码位置 |
| :--- | :--- | :--- |
| 1. 后台持续周期采集设备数据 | `Task` + `PeriodicTimer` | `DeviceMonitorService.cs` / `TcpService.cs` / `ModbusTcpViewModel.cs` |
| 2. 停止采集 / 通信超时兜底 | `CancellationTokenSource` + `CreateLinkedTokenSource` | 全 7 个 Service 均落地（如 `SerialPortService` / `ModbusTcpService`） |
| 3. 6 台工业设备并行采集互不拖累 | `Task.WhenAll` | `DeviceMonitorService.RunOneParallelCycleAsync` & `TcpService` 广播 |
| 4. 同一条串口/TCP/PLC 连接读写互斥 | `SemaphoreSlim(1, 1)` | `SerialPortService` / `TcpService` / `ModbusRtuService` / `ModbusTcpService` / `SiemensS7Service` |
| 5. 共享内存缓冲/状态短临界区保护 | `lock` | `SerialPortService._bufferLock` / `DeviceMonitorService._stateLock` |
| 6. 把事件回调桥接成带超时的 `await` | `TaskCompletionSource<T>` | `SerialPortService`（串口请求应答）& `MqttService`（`commandId` 回执闭环） |
| 7. 底层通信服务通知 ViewModel 解耦 | `event Action<...>` | 全部 7 个通信服务的 `FrameReceived` / `LogGenerated` / `ConnectionStateChanged` |
| 8. 跨页面全局汇总通信日志 | Prism `IEventAggregator` (`PubSubEvent`) | `Common/Events/AppEvents.cs` -> `CommunicationLogViewModel` |
| 9. 后台线程安全刷新 WPF 界面（防死锁） | `Dispatcher.BeginInvoke` | 所有 ViewModel 的 `RunOnUiThread` |
| 10. 发布强一致的多设备监控截面 | 不可变 `record` 快照 (`MonitorDashboardSnapshot`) | `DeviceMonitorService.cs` -> `DeviceMonitorViewModel.cs` |

### 13.3 阶段 08 动手实测步骤
1. 打开 WPF 默认首页 **「综合设备监控」**，点击绿色 **【全部启动轮询】**，观察 6 张设备卡片每 1.5 秒并行刷新；
2. 点击 **【触发断线重连演示】**，紧盯 **「网络扫码枪 (TCP)」** 卡片和顶部 KPI 统计卡：
   - 亲眼看它经历：`心跳超时 1/3` ➜ `2/3` ➜ `3/3 变红灯离线（在线设备 6->5，离线 0->1）` ➜ `释放旧连接退避重连 1 次` ➜ `重连成功恢复绿灯（在线 5->6）`！
3. 切到左侧最底部的 **「通信日志」**，你会看到刚才全部 7 种协议和监控状态机的每一条 `TX / RX / SYS / WARN / ERR` 都已经通过 Prism `EventAggregator` 实时汇总在那里，还能按协议、级别、关键词秒级筛选并一键 **【导出 .log 文件】**！
