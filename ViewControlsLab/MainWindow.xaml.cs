using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ViewControlsLab;

public partial class MainWindow : Window
{
    private bool _isConnected;

    public MainWindow()
    {
        InitializeComponent();
    }

    // 仅用于演示视觉状态变化，不建立任何网络或串口连接。
    private void ToggleConnection_Click(object sender, RoutedEventArgs e)
    {
        _isConnected = !_isConnected;
        StatusLamp.Fill = _isConnected ? Brushes.SeaGreen : Brushes.SlateGray;
        StatusText.Text = _isConnected ? "模拟在线" : "未连接";
        ToggleButton.Content = _isConnected ? "模拟断开" : "模拟连接";
        TemperatureText.Text = _isConnected ? "36.5 °C" : "-- °C";
        LoadBar.Width = _isConnected ? 136 : 0; // 200 × 68%
        LoadText.Text = _isConnected ? "68%" : "--";
        LogPanel.Children.Add(new TextBlock
        {
            Text = $"{DateTime.Now:HH:mm:ss}  {StatusText.Text}",
            Margin = new Thickness(0, 3, 0, 3),
            TextWrapping = TextWrapping.Wrap
        });
    }
}
