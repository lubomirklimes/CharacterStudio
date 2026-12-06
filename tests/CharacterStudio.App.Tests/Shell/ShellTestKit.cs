using System.Windows;

namespace CharacterStudio.App.Tests;

/// <summary>An application shell for tests: in-memory or temporary stores, silent dialogs, windows placed off screen.</summary>
sealed class ShellTestKit : IDisposable
{
    public SilentDialogs Dialogs { get; } = new();
    public string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "characterstudio-shell-" + Guid.NewGuid().ToString("N"));
    public AppShell Shell { get; }
    public int LastWindowClosed { get; private set; }

    /// <param name="persistent">Stores in files under <see cref="Root"/> (else in memory).</param>
    public ShellTestKit(bool persistent = false)
    {
        System.IO.Directory.CreateDirectory(Root);
        Shell = Create(persistent);
    }

    public AppShell Create(bool persistent = true)
    {
        var scripts = new ScriptSettingsStore(persistent ? Path("script-workspace.json") : null);
        var recent = new RecentDocumentsStore(persistent ? Path("recent-documents.json") : null);
        var settings = new AppSettingsStore(persistent ? Path("app-settings.json") : null);
        return new AppShell(scripts, recent, settings, Dialogs, () => LastWindowClosed++) { Present = OffScreen };
    }

    public string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);
    public string Write(string name, byte[] bytes) { string p = Path(name); System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!); System.IO.File.WriteAllBytes(p, bytes); return p; }
    public string Write(string name, string text) => Write(name, System.Text.Encoding.UTF8.GetBytes(text));

    public static void OffScreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -4000; window.Top = -4000; window.ShowActivated = false;
        TestDesktop.Show(window); // the window's own size, also on a desktop smaller than it
    }

    /// <summary>Closes every window of the shell, discarding unsaved work (the prompts answer Discard).</summary>
    public void CloseAll()
    {
        foreach (var editor in Shell.CharacterEditors) editor.Model.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard);
        if (Shell.ScriptEditor is { } s) s.Model.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        if (Shell.PackageEditor is { } p) p.Model.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        foreach (var window in Shell.Windows.ToArray()) window.Close();
    }

    public void Dispose()
    {
        CloseAll();
        try { System.IO.Directory.Delete(Root, true); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
    }

    public const string Script = "Version 1.0\r\n\r\nPublic Sub Main()\r\nEnd Sub\r\n";
}
