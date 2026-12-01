using System.Globalization;
using System.Windows;
using System.Windows.Data;
using IPscout.Core.Net;
using IPscout.Dialogs;

namespace IPscout;

/// <summary>Verde = o PC já está na mesma rede; laranja = está noutra rede.</summary>
public sealed class ReachableBrush : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => Ui.Res(value is true ? "Ok" : "Warn");
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

public sealed class KindText : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is DeviceKind k ? Ui.KindLabel(k) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

public sealed class EmptyDash : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && s.Length > 0 ? s : "—";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}
