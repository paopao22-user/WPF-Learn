##### CollectionControlsLab 集合控件实验

.NET 8 原生 WPF；没有第三方依赖或真实设备。五个页签共用设备集合，树形页使用分组集合。按钮新增模拟设备时，同时更新平面集合和生产线 A 的子集合。

###### 运行

在仓库根目录执行：

```powershell
dotnet run --project CollectionControlsLab/CollectionControlsLab.csproj
```

或打开 WPF.slnx，在「练习wpf」中设为启动项目。窗口文件为 CollectionDemoWindow.xaml，避免与旧项目同名。

###### 实验

1. 点击新增模拟设备，切换五个页签观察自动更新。
2. 缩放窗口，观察 ItemsControl 中 WrapPanel 的换行。
3. 在 ListBox 选择设备，观察右侧详情。
4. 在 DataGrid 点击列标题，观察排序。
5. 在 TreeView 展开或折叠生产线节点。

代码未在 Windows 环境编译运行验证；仅为教学示例。
