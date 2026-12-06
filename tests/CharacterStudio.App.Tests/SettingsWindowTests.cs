using System.IO;
using System.Windows.Automation;
using System.Windows.Controls;
using CharacterStudio.App;
using CharacterStudio.Imaging;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The Settings dialog edits the persistent protected-directory list (a temporary settings file here, never the user's).</summary>
public sealed class SettingsWindowTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-settings-ui-" + Guid.NewGuid().ToString("N"));
    string File => Path.Combine(root, "protected-directories.json");
    public SettingsWindowTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    [UiFact] public void AddRemoveAndSavePersistTheNormalizedListAndApplyIt()
    {
        string a = Path.Combine(root, "Corpus"), b = Path.Combine(root, "Sources");
        IReadOnlyList<string>? applied = null;
        var window = new SettingsWindow(File, list => applied = list);
        try
        {
            Assert.Empty(window.Directories); Assert.True(window.CanSave);
            Assert.True(window.AddDirectory(a + Path.DirectorySeparatorChar)); Assert.True(window.AddDirectory(b));
            Assert.True(window.AddDirectory(a.ToUpperInvariant())); // the same folder on Windows: not added twice
            Assert.Equal([a, b], window.Directories);
            Assert.False(window.AddDirectory("relative")); Assert.NotNull(window.Error); Assert.Equal(2, window.Directories.Count);
            window.RemoveDirectory(b);
            Assert.True(window.Save());
            Assert.Equal([a], applied);
            Assert.Equal([a], ProtectedLocations.LoadSettings(File));
            Assert.Equal("Add protected directory", AutomationProperties.GetName(Assert.IsType<Button>(window.Named("AddButton"))));
        }
        finally { window.Close(); }
        var reopened = new SettingsWindow(File);
        try { Assert.Equal([a], reopened.Directories); } finally { reopened.Close(); }
    }

    [UiFact] public void ADamagedListIsReportedAndNeverOverwritten()
    {
        System.IO.File.WriteAllText(File, "{ damaged");
        var window = new SettingsWindow(File, _ => throw new InvalidOperationException("must not apply"));
        try
        {
            Assert.False(window.CanSave); Assert.Contains("cannot be read", window.Error);
            Assert.False(window.Save());
            Assert.Equal("{ damaged", System.IO.File.ReadAllText(File));
        }
        finally { window.Close(); }
    }

    [UiFact] public void TheCharacterEditorUsesTheApplicationIconWithEverySize()
    {
        var window = new CharacterEditorWindow();
        try
        {
            var icon = Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapFrame>(window.Icon);
            Assert.Equal([16, 24, 32, 48, 64, 128, 256], icon.Decoder.Frames.Select(f => f.PixelWidth).Order());
            Assert.All(icon.Decoder.Frames, f => Assert.Equal(f.PixelWidth, f.PixelHeight));
        }
        finally { window.Close(); }
    }

    [UiFact] public void SettingsAreInTheApplicationMenuNotRepeatedInTheOpenMenu()
    {
        var window = new CharacterEditorWindow();
        try
        {
            // Settings lives in the application menu (☰) every editor shares; the Open dropdown no longer repeats it.
            Assert.DoesNotContain(window.BuildOpenMenu().Items.OfType<MenuItem>(), i => ReferenceEquals(i.Command, AppCommands.Settings) || Equals(i.Header, "_Settings…"));
            var appMenu = Assert.IsType<AppMenuButton>(window.Toolbar.AppMenu);
            Assert.Contains(appMenu.Menu.Items.OfType<MenuItem>(), i => ReferenceEquals(i.Command, AppCommands.Settings));
        }
        finally { window.Close(); }
    }
}
