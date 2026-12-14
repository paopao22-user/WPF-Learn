using System.Collections.ObjectModel;

namespace CollectionControlsLab;

// 同一份设备数据供卡片、列表、表格和树形节点使用。
public record Device(int Id, string Name, string Protocol, string Status);

public class DeviceGroup
{
    public string Name { get; }
    public ObservableCollection<Device> Devices { get; } = new();

    public DeviceGroup(string name) => Name = name;
}
