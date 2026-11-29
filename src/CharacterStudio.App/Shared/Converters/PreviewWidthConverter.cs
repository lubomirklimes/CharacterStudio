using System.Globalization;
using System.Windows.Data;

namespace CharacterStudio.App;

// Only changes placement of preview settings; it owns no playback state.
public sealed class PreviewWidthConverter : IValueConverter
{
    /// <summary>Below this transport width the preview settings and the zoom control move under the transport buttons.</summary>
    public const double NarrowWidth = 520;
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture) => value is double width && width < NarrowWidth;
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture) => Binding.DoNothing;
}
