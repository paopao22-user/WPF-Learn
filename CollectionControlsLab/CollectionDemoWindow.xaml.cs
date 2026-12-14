using System.Collections.ObjectModel;
using System.Windows;

namespace CollectionControlsLab;

public partial class CollectionDemoWindow : Window
{
    public ObservableCollection<Device> Devices { get; } = new();
    public ObservableCollection<DeviceGroup> Groups { get; } = new();

    private readonly DeviceGroup _lineA = new("生产线 A");
    private readonly DeviceGroup _lineB = new("生产线 B");
    private int _nextId = 105;

    public CollectionDemoWindow()
    {
        Groups.Add(_lineA);
        Groups.Add(_lineB);
        AddDevice(_lineA, new Device(101, "PLC-01", "Modbus TCP", "在线"));
        AddDevice(_lineA, new Device(102, "温度传感器", "串口", "在线"));
        AddDevice(_lineB, new Device(103, "PLC-02", "S7", "离线"));
        AddDevice(_lineB, new Device(104, "压力传感器", "Modbus RTU", "在线"));

        InitializeComponent();
        DataContext = this; // 仅用于 View 实验，后续再迁移至 ViewModel。
    }

    private void AddDevice(DeviceGroup group, Device device)
    {
        Devices.Add(device);
        group.Devices.Add(device);
    }

    private void AddDevice_Click(object sender, RoutedEventArgs e)
    {
        var id = _nextId++;
        AddDevice(_lineA, new Device(id, $"模拟设备-{id}", "Modbus TCP", "在线"));
    }
}
