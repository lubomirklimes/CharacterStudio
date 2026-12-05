using System.Windows;

namespace CharacterStudio.App;
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Only the real application persists recent files; windows created by tests keep an in-memory list.
        var recent = Environment.GetEnvironmentVariable("AGENTSTUDIO_RECENT_FILE") is { Length: > 0 } configured
            ? new RecentFilesStore(configured) : new RecentFilesStore(RecentFilesStore.DefaultFile, legacyFile: RecentFilesStore.LegacyDefaultFile);
        // Script workspace preferences live beside the recent-files list (a configured list keeps them beside it as well).
        string scriptSettings = Environment.GetEnvironmentVariable("AGENTSTUDIO_RECENT_FILE") is { Length: > 0 } list
            ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(list))!, "script-workspace.json") : ScriptSettingsStore.DefaultFile;
        MainWindow = new MainWindow(recent, new ScriptSettingsStore(scriptSettings)); MainWindow.Show();
        // A damaged protected-directory list is reported, never treated as "nothing protected" without notice.
        if (CharacterStudio.Imaging.ProtectedLocations.SettingsError is { } error)
            MessageBox.Show(MainWindow, error + Environment.NewLine + Environment.NewLine + "Only folders from environment variables are protected until the file is fixed.", "Protected directories", MessageBoxButton.OK, MessageBoxImage.Warning);
        if(e.Args.Length>0) await ((MainWindow)MainWindow).OpenPathAsync(e.Args[0]);
    }
}
