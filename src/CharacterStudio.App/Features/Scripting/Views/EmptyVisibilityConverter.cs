using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CharacterStudio.App;

/// <summary>Shows an empty-state line while its list has no items: <c>HasItems</c> false → Visible, true → Collapsed.</summary>
public sealed class EmptyVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
