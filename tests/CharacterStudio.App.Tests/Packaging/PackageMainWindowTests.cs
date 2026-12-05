using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>The main window's workspace switch (Character, Script, Package) and opening a <c>.charpack</c> in the Package workspace.</summary>
public sealed class PackageMainWindowTests
{
    [UiFact]
    public async Task WorkspaceTogglesSwitchHostsAndOpeningACharpackShowsThePackageWorkspace()
    {
        using var temp = new Temp();
        var content = PackageContent.New("org.example.window", "Window") with
        {
            Characters = [new PackageCharacter { Id = "owl", Bytes = Acs(OwlGuid) }],
            Scripts = [new PackageScript { Id = "intro", Bytes = Utf8("Version 1.0\r\n\r\nPublic Sub Main()\r\nEnd Sub\r\n") }],
        };
        string path = temp.Write("window.charpack", CharacterPackBuilder.Build(content).Bytes);
        var settings = new ScriptSettingsStore(temp.Path("settings.json"));
        var window = new MainWindow(null, settings);
        try
        {
            var grid = (FrameworkElement)window.FindName("WorkspaceGrid");
            var scriptHost = (ContentControl)window.FindName("ScriptWorkspaceHost");
            var packageHost = (ContentControl)window.FindName("PackageWorkspaceHost");
            var character = (ToggleButton)window.FindName("CharacterWorkspaceToggle");
            var script = (ToggleButton)window.FindName("ScriptWorkspaceToggle");
            var package = (ToggleButton)window.FindName("PackageWorkspaceToggle");
            Assert.True(window.IsCharacterWorkspace);
            Assert.Equal(Visibility.Visible, grid.Visibility);
            Assert.Equal(Visibility.Collapsed, packageHost.Visibility);
            Assert.Null(packageHost.Content);                                           // created when first shown

            package.IsChecked = true;
            Assert.True(window.IsPackageWorkspace);
            Assert.False(window.IsCharacterWorkspace || window.IsScriptWorkspace);
            Assert.Equal(Visibility.Visible, packageHost.Visibility);
            Assert.Equal(Visibility.Collapsed, grid.Visibility);
            Assert.Equal(Visibility.Collapsed, scriptHost.Visibility);
            Assert.IsType<PackageWorkspaceView>(packageHost.Content);
            Assert.Contains("Package", window.Title);
            Assert.Equal("Package", settings.Current.Workspace);

            script.IsChecked = true;
            Assert.True(window.IsScriptWorkspace);
            Assert.Equal(Visibility.Visible, scriptHost.Visibility);
            Assert.Equal(Visibility.Collapsed, packageHost.Visibility);
            Assert.IsType<ScriptWorkspaceView>(scriptHost.Content);

            character.IsChecked = true;
            Assert.True(window.IsCharacterWorkspace);
            Assert.Equal(Visibility.Visible, grid.Visibility);
            Assert.Equal(Visibility.Collapsed, scriptHost.Visibility);
            Assert.Equal(Visibility.Collapsed, packageHost.Visibility);
            Assert.Equal("Character", settings.Current.Workspace);

            await window.OpenPathAsync(path);
            Assert.True(window.IsPackageWorkspace);
            Assert.Equal(Visibility.Visible, packageHost.Visibility);
            Assert.Equal(System.IO.Path.GetFullPath(path), window.Packages.Document!.FilePath);
            Assert.False(window.Scripts.Session.IsActive);                              // opening a package never runs a script
            Assert.Contains(System.IO.Path.GetFullPath(path), settings.Current.RecentPackages);

            // opening a package script switches to the Script workspace (ShowScriptWorkspace)
            window.Packages.OpenScript(window.Packages.Document.Content.Scripts.Single());
            Assert.True(window.IsScriptWorkspace);
            Assert.True(window.Scripts.ActiveDocument!.IsEmbedded);
        }
        finally { window.Close(); }
    }
}
