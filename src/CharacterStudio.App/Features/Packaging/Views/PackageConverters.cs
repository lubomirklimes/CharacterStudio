using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CharacterStudio.App;

/// <summary>True → false and anything else → true (one-way), e.g. <c>IsEnabled</c> from <c>IsReadOnly</c>.</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public static InverseBooleanConverter Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the bound <see cref="PackageCentreKind"/> equals the parameter (its name): selects the Package editor's centre panel.</summary>
public sealed class PackageCentreVisibilityConverter : IValueConverter
{
    public static PackageCentreVisibilityConverter Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is PackageCentreKind kind && parameter is string name && Enum.TryParse(name, out PackageCentreKind wanted) && kind == wanted ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>One part of a file path: parameter "name" → the file name (null without a path, for <c>TargetNullValue</c>), "folder" → its folder.</summary>
public sealed class PathPartConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => parameter as string == "folder"
        ? value is string { Length: > 0 } folderOf ? System.IO.Path.GetDirectoryName(folderOf) ?? "" : ""
        : value is string { Length: > 0 } path ? System.IO.Path.GetFileName(path) : null;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
