using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using CharacterStudio.Imaging;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>Application settings: the persistent list of protected directories (<see cref="ProtectedLocations.SettingsFile"/>).
/// Save writes the list and hands it to <c>onSaved</c> (the application applies it to <see cref="ProtectedLocations.Roots"/>).
/// A list file that cannot be read is reported and never overwritten from here.</summary>
public partial class SettingsWindow : Window, INotifyPropertyChanged
{
    public static readonly IValueConverter NotNull = new NotNullConverter();
    readonly string file; readonly Action<IReadOnlyList<string>>? onSaved;
    string? error; bool loaded;
    public ObservableCollection<string> Directories { get; } = [];
    public string? Error { get => error; private set { error = value; Changed(nameof(Error)); } }
    public bool CanSave => loaded;
    public event PropertyChangedEventHandler? PropertyChanged;

    public SettingsWindow(string file, Action<IReadOnlyList<string>>? onSaved = null)
    {
        this.file = file; this.onSaved = onSaved;
        InitializeComponent(); DataContext = this;
        try { foreach (string directory in ProtectedLocations.LoadSettings(file)) Directories.Add(directory); loaded = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Error = ex.Message + " Fix or remove the file; nothing is changed from here."; }
        Changed(nameof(CanSave));
    }

    /// <summary>Adds a folder (normalized; duplicates ignored). False with <see cref="Error"/> set when the path is not a full path.</summary>
    public bool AddDirectory(string path)
    {
        string full;
        try { full = ProtectedLocations.NormalizeConfigured(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { Error = ex.Message; return false; }
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!Directories.Any(d => d.Equals(full, comparison))) Directories.Add(full);
        DirectoryList.SelectedItem = Directories.First(d => d.Equals(full, comparison)); Error = loaded ? null : Error; return true;
    }

    public void RemoveDirectory(string path) => Directories.Remove(path);

    /// <summary>Writes the list and applies it. False with <see cref="Error"/> set when the list cannot be written.</summary>
    public bool Save()
    {
        if (!loaded) return false;
        try { var stored = ProtectedLocations.SaveSettings(file, Directories); onSaved?.Invoke(stored); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Error = "The settings cannot be saved: " + ex.Message; return false; }
    }

    void AddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to protect", Multiselect = false };
        if (dialog.ShowDialog(this) == true) AddDirectory(dialog.FolderName);
    }
    void RemoveClick(object sender, RoutedEventArgs e) { if (DirectoryList.SelectedItem is string selected) RemoveDirectory(selected); }
    void SaveClick(object sender, RoutedEventArgs e) { if (Save()) DialogResult = true; }
    void Changed(string name) => PropertyChanged?.Invoke(this, new(name));

    sealed class NotNullConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value != null;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
