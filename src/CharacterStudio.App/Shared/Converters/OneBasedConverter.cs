using System.Globalization;
using System.Windows.Data;

namespace CharacterStudio.App;

/// <summary>Shows a zero-based position (for example ItemsControl.AlternationIndex) as a one-based number.</summary>
public sealed class OneBasedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int index ? (index + 1).ToString(culture) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
