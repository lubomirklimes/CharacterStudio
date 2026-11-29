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
        MainWindow = new MainWindow(recent); MainWindow.Show();
        if(e.Args.Length>0) await ((MainWindow)MainWindow).OpenPathAsync(e.Args[0]);
    }
}
