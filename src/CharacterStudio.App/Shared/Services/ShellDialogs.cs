using System.Windows;
using Microsoft.Win32;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>The shell's dialogs as standard Windows dialogs owned by the asking window.</summary>
public sealed class ShellDialogs : IShellDialogs
{
    public string? PickDocument(Window? owner, string? initialFolder)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open", Filter = DocumentKinds.OpenFilter, CheckFileExists = true,
            InitialDirectory = DialogFolders.ForOpen(initialFolder, ProtectedLocations.Corpus),
        };
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FileName : null;
    }

    public void ShowError(Window? owner, string title, string message)
    {
        if (owner is null) MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void ShowAbout(Window? owner) => new AboutWindow { Owner = owner }.ShowDialog();

    public void ShowSettings(Window? owner) => new SettingsWindow(ProtectedLocations.SettingsFile, ProtectedLocations.Apply) { Owner = owner }.ShowDialog();
}

/// <summary>Dialogs that show nothing: Open is cancelled and messages are collected (tests).</summary>
public sealed class SilentDialogs : IShellDialogs
{
    public List<(string Title, string Message)> Errors { get; } = [];
    /// <summary>The path the next Open dialog returns (null: cancelled).</summary>
    public string? NextDocument { get; set; }
    public int AboutShown { get; private set; }
    public string? PickDocument(Window? owner, string? initialFolder) { var next = NextDocument; NextDocument = null; return next; }
    public void ShowError(Window? owner, string title, string message) => Errors.Add((title, message));
    public void ShowAbout(Window? owner) => AboutShown++;
    public void ShowSettings(Window? owner) { }
}
