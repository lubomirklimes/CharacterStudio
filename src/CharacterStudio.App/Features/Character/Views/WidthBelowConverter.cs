using System.Globalization;
using System.Windows.Data;

namespace CharacterStudio.App;

/// <summary>True when a width (DIPs) is below the threshold given as the converter parameter: responsive layouts of the Character
/// editor switch to their compact arrangement with a data trigger on it.</summary>
public sealed class WidthBelowConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double width && width > 0 && double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out double threshold) && width < threshold;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
