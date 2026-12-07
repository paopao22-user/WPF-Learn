using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace CommunicationTool.App.Common.Converters;

/// <summary>
/// 将布尔在线/连接状态转换为工业标准状态色：true = 在线绿，false = 离线红。
/// </summary>
public class BoolToStatusBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OnlineBrush = CreateFrozenBrush("#16A34A");
    private static readonly SolidColorBrush OfflineBrush = CreateFrozenBrush("#DC2626");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true ? OnlineBrush : OfflineBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// 将布尔在线/连接状态转换为淡底色胶囊背景。
/// </summary>
public class BoolToStatusBgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OnlineBg = CreateFrozenBrush("#DCFCE7");
    private static readonly SolidColorBrush OfflineBg = CreateFrozenBrush("#FEE2E2");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true ? OnlineBg : OfflineBg;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// 将布尔状态转换为可读中文标签（默认：在线/离线，也可通过 ConverterParameter 传入 "已连接|未连接"）。
/// </summary>
public class BoolToStatusTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var trueText = "在线";
        var falseText = "离线";

        if (parameter is string param && param.Contains('|'))
        {
            var parts = param.Split('|');
            if (parts.Length == 2)
            {
                trueText = parts[0];
                falseText = parts[1];
            }
        }

        return value is true ? trueText : falseText;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>
/// 根据通信日志方向/级别（TX/RX/WARN/ERR/SYS）返回高亮前景色。
/// </summary>
public class LogDirectionToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush TxBrush = CreateFrozenBrush("#2563EB");
    private static readonly SolidColorBrush RxBrush = CreateFrozenBrush("#059669");
    private static readonly SolidColorBrush WarnBrush = CreateFrozenBrush("#D97706");
    private static readonly SolidColorBrush ErrBrush = CreateFrozenBrush("#DC2626");
    private static readonly SolidColorBrush SysBrush = CreateFrozenBrush("#475569");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value?.ToString()?.ToUpperInvariant() switch
        {
            "TX" => TxBrush,
            "RX" => RxBrush,
            "WARN" => WarnBrush,
            "ERR" or "ERROR" => ErrBrush,
            _ => SysBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
