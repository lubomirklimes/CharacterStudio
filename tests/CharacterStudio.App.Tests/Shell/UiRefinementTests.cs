using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The frameless Start window (Cancel, Escape, dragging), the shared application menu of the editors and the shared
/// theme dictionaries.</summary>
public sealed class UiRefinementTests
{
    [UiFact]
    public void TheStartWindowIsFramelessWithAShadowAndMovesWithItsHeader()
    {
        using var kit = new ShellTestKit();
        var start = kit.Shell.ShowStart();
        var chrome = WindowChrome.GetWindowChrome(start);
        Assert.NotNull(chrome);
        Assert.Equal(0, chrome.CaptionHeight);                                                          // no title bar
        Assert.True(chrome.GlassFrameThickness.Bottom > 0);                                            // the desktop keeps the window shadow
        Assert.True(start.Header.Background is not null);                                              // the whole header takes the drag
        Assert.Equal(WindowStartupLocation.Manual, start.WindowStartupLocation);                        // placed by the shell (tests) or centered on the active monitor
        Assert.True(start.MinWidth >= 820 && start.MinHeight >= 600);
    }

    [UiFact]
    public async Task CancelAndEscapeCloseOnlyTheStartWindowAndTheLastWindowEndsTheApplication()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        var editor = shell.ShowScriptEditor();
        var start = shell.ShowStart();
        var cancel = UiTree.Named(start, "CancelButton") as Button;
        Assert.NotNull(cancel);
        Assert.True(cancel!.IsCancel);
        Assert.Same(start.Model.CancelCommand, cancel.Command);
        Assert.Contains(start.InputBindings.OfType<KeyBinding>(), b => b.Key == Key.Escape && ReferenceEquals(b.Command, start.Model.CancelCommand));

        start.Model.CancelCommand.Execute(null);
        await PackageFixtures.Until(() => shell.Start is null);
        Assert.Contains(editor, shell.Windows);                                                         // the editor stays open
        Assert.Equal(0, kit.LastWindowClosed);

        editor.Close();
        await PackageFixtures.Until(() => shell.Windows.Count == 0);
        var alone = shell.ShowStart();
        alone.Model.CancelCommand.Execute(null);                                                        // Escape / Cancel with nothing else open
        await PackageFixtures.Until(() => shell.Start is null);
        Assert.Equal(2, kit.LastWindowClosed);                                                          // the application exits normally
    }

    [UiFact]
    public void EveryEditorHasTheSharedApplicationMenuWithSettingsAndAbout()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        Window[] editors = [shell.ShowEditor(EditorKind.Character), shell.ShowScriptEditor(), shell.ShowPackageEditor()];
        foreach (var editor in editors)
        {
            var menu = Descendants(editor).OfType<AppMenuButton>().Single();
            var items = menu.Menu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal([AppCommands.ShowStart, AppCommands.OpenDocument, AppCommands.Settings, AppCommands.About], items.Select(i => i.Command));
            menu.MenuButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(menu.Menu.IsOpen);
            var about = items[3];
            Assert.True(AppCommands.About.CanExecute(null, (IInputElement)about.CommandTarget));            // handled by the window's shell binding
            AppCommands.About.Execute(null, (IInputElement)about.CommandTarget);
            menu.Menu.IsOpen = false;
        }
        Assert.Equal(3, kit.Dialogs.AboutShown);
    }

    [UiFact]
    public void SharedThemeDictionariesAreLoadedOncePerThread()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        var character = shell.ShowEditor(EditorKind.Character); var script = shell.ShowScriptEditor(); var package = shell.ShowPackageEditor(); shell.ShowStart();
        int loaded = SharedResourceDictionary.LoadedCount;
        Assert.InRange(loaded, 2, 12);                                                                   // a handful of distinct dictionaries, not one per view
        static IEnumerable<ResourceDictionary> All(ResourceDictionary d) => d.MergedDictionaries.SelectMany(m => All(m).Prepend(m));
        static ResourceDictionary Styles(FrameworkElement e) => All(e.Resources).OfType<SharedResourceDictionary>()
            .First(d => d.Source?.OriginalString.EndsWith("WorkspaceStyles.xaml", StringComparison.OrdinalIgnoreCase) == true).MergedDictionaries.Single();
        Assert.Same(Styles(character), Styles(script));
        Assert.Same(Styles(script), Styles(package));
        _ = new CharacterEditorWindow(shell);                                                           // another window reuses them
        Assert.Equal(loaded, SharedResourceDictionary.LoadedCount);
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
