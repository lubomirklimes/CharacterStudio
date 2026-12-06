using System.IO;
using System.Windows;

namespace CharacterStudio.App;

/// <summary>Application startup: loads the per-user settings, creates the shell and lets it show the Start window (or the documents named
/// on the command line). The application ends when the shell's last window closes.</summary>
public partial class App : Application
{
    internal AppShell? Shell { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AccessKeyPolicy.Register();
        Shell = CreateShell(() => Shutdown());
        // A damaged protected-directory list is reported, never treated as "nothing protected" without notice.
        if (CharacterStudio.Imaging.ProtectedLocations.SettingsError is { } error)
            MessageBox.Show(error + Environment.NewLine + Environment.NewLine + "Only folders from environment variables are protected until the file is fixed.", "Protected directories", MessageBoxButton.OK, MessageBoxImage.Warning);
        try { await Shell.StartupAsync(e.Args); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show("CharacterStudio could not start: " + ex.Message, "CharacterStudio", MessageBoxButton.OK, MessageBoxImage.Error);
            if (Shell.Windows.Count == 0) Shutdown(1);
        }
    }

    /// <summary>The per-user stores under %LOCALAPPDATA%\CharacterStudio. AGENTSTUDIO_RECENT_FILE (tests and portable setups) moves them
    /// into the folder of the named file.</summary>
    static AppShell CreateShell(Action onLastWindowClosed)
    {
        string? folder = Environment.GetEnvironmentVariable("AGENTSTUDIO_RECENT_FILE") is { Length: > 0 } configured
            ? Path.GetDirectoryName(Path.GetFullPath(configured)) : null;
        string In(string file, string fallback) => folder is null ? fallback : Path.Combine(folder, Path.GetFileName(file));
        var scriptSettings = new ScriptSettingsStore(In(ScriptSettingsStore.DefaultFile, ScriptSettingsStore.DefaultFile));
        string[] legacy = folder is null ? [RecentDocumentsStore.LegacyCharacterFile, RecentDocumentsStore.AgentStudioCharacterFile] : [Environment.GetEnvironmentVariable("AGENTSTUDIO_RECENT_FILE")!];
        var recent = new RecentDocumentsStore(In(RecentDocumentsStore.DefaultFile, RecentDocumentsStore.DefaultFile), legacy, () => scriptSettings.Current);
        var settings = new AppSettingsStore(In(AppSettingsStore.DefaultFile, AppSettingsStore.DefaultFile));
        return new AppShell(scriptSettings, recent, settings, new ShellDialogs(), onLastWindowClosed);
    }
}
