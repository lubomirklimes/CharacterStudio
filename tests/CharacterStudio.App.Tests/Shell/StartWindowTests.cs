using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The Start window: editor cards, recent documents, quick actions and footer, all through the application shell.</summary>
public sealed class StartWindowTests
{
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    static T Find<T>(DependencyObject root, string name) where T : FrameworkElement =>
        Descendants(root).OfType<T>().Single(e => e.Name == name);

    static StartWindow Show(ShellTestKit kit)
    {
        var start = kit.Shell.ShowStart();
        start.UpdateLayout();
        return start;
    }

    /// <summary>Clicks a button the way UI Automation does (the click runs its command).</summary>
    static async Task ClickAsync(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        await Dispatcher.Yield(DispatcherPriority.Background);
    }

    /// <summary>The rows of the recent list (one container per entry).</summary>
    static FrameworkElement[] RecentRows(StartWindow start)
    {
        var list = Find<ItemsControl>(start, "RecentList");
        list.UpdateLayout();
        return Enumerable.Range(0, list.Items.Count).Select(i => (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(i)).ToArray();
    }

    [UiFact]
    public void TheWindowShowsThreeEditorCardsBoundToTheirEditors()
    {
        using var kit = new ShellTestKit();
        var start = Show(kit);
        Assert.Same(start, kit.Shell.Start);
        Assert.Equal((1180, 790, 820, 600), ((int)Math.Round(start.Width), (int)Math.Round(start.Height), (int)start.MinWidth, (int)start.MinHeight));
        Assert.Equal(ResizeMode.CanResize, start.ResizeMode);
        foreach (var (name, kind, title) in new[] { ("CharacterCard", EditorKind.Character, "Character"), ("ScriptCard", EditorKind.Script, "Script"), ("PackageCard", EditorKind.Package, "Package") })
        {
            var card = Find<Button>(start, name);
            Assert.Same(start.Model.OpenEditorCommand, card.Command);
            Assert.Equal(kind, card.CommandParameter);
            Assert.Equal(title, card.Content);
            Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetHelpText(card)));
            Assert.True(card.IsEnabled && card.Focusable && card.ActualHeight > 0);
        }
        // quick actions
        Assert.Equal(EditorKind.Character, Find<Button>(start, "NewCharacterAction").CommandParameter);
        Assert.Equal(EditorKind.Script, Find<Button>(start, "NewScriptAction").CommandParameter);
        Assert.Equal(EditorKind.Package, Find<Button>(start, "NewPackageAction").CommandParameter);
        Assert.Same(start.Model.NewDocumentCommand, Find<Button>(start, "NewPackageAction").Command);
        Assert.Same(start.Model.OpenCommand, Find<Button>(start, "OpenAction").Command);
        // the documentation menu lists the published documents
        var link = Find<Button>(start, "DocumentationLink");
        var menu = link.ContextMenu!;
        menu.PlacementTarget = link;
        Assert.Equal(AppInfo.Documentation, menu.ItemsSource.Cast<AppInfo.DocumentationLink>());
    }

    [UiTheory]
    [InlineData(EditorKind.Character)]
    [InlineData(EditorKind.Script)]
    [InlineData(EditorKind.Package)]
    public async Task ClickingACardOpensItsEditorAndClosesTheStartWindow(EditorKind kind)
    {
        using var kit = new ShellTestKit();
        var start = Show(kit);
        await ClickAsync(Find<Button>(start, kind + "Card"));
        await start.Model.Pending;

        Assert.Null(kit.Shell.Start);
        Assert.False(start.IsVisible);
        switch (kind)
        {
            case EditorKind.Character:
                Assert.IsType<CharacterEditorWindow>(Assert.Single(kit.Shell.CharacterEditors));
                Assert.Null(kit.Shell.ScriptEditor); Assert.Null(kit.Shell.PackageEditor);
                break;
            case EditorKind.Script:
                var scripts = Assert.IsType<ScriptEditorWindow>(kit.Shell.ScriptEditor);
                Assert.NotNull(Assert.Single(scripts.Model.Documents));                 // a new script from the template
                Assert.Empty(kit.Shell.CharacterEditors); Assert.Null(kit.Shell.PackageEditor);
                break;
            default:
                Assert.IsType<PackageEditorWindow>(kit.Shell.PackageEditor);
                Assert.Empty(kit.Shell.CharacterEditors); Assert.Null(kit.Shell.ScriptEditor);
                break;
        }
        Assert.Equal(0, kit.LastWindowClosed);                                          // the editor keeps the application running
    }

    [UiFact]
    public void WithoutRecentDocumentsTheListShowsItsEmptyState()
    {
        using var kit = new ShellTestKit();
        var start = Show(kit);
        Assert.False(start.Model.HasRecentDocuments);
        Assert.Empty(RecentRows(start));
        Assert.Equal(Visibility.Visible, Find<StackPanel>(start, "EmptyState").Visibility);
    }

    [UiFact]
    public async Task TheListShowsTheFiveMostRecentDocuments()
    {
        using var kit = new ShellTestKit();
        var now = DateTime.UtcNow;
        string[] names = ["a.acs", "b.charscript", "c.charpack", "d.acs", "e.charscript", "f.charpack", "g.acs"];
        for (int i = names.Length - 1; i >= 0; i--) kit.Shell.Recent.Add(kit.Write(names[i], "x"), "", now.AddMinutes(-i));
        Assert.Equal(7, kit.Shell.Recent.Items.Count);

        var start = Show(kit);
        var rows = RecentRows(start);
        Assert.Equal(RecentDocumentsStore.StartListSize, rows.Length);
        Assert.Equal(names[..5], start.Model.RecentDocuments.Select(r => Path.GetFileName(r.Path)));
        Assert.Equal(Visibility.Collapsed, Find<StackPanel>(start, "EmptyState").Visibility);
        var first = Find<Button>(rows[0], "OpenRecent");
        Assert.True(first.IsEnabled);
        Assert.Same(start.Model.OpenRecentCommand, first.Command);
        Assert.Equal(Visibility.Collapsed, Find<Button>(rows[0], "RemoveMissing").Visibility);
        // every entry offers Remove from list
        var menu = first.ContextMenu!;
        menu.PlacementTarget = first;
        menu.IsOpen = true;
        await Dispatcher.Yield(DispatcherPriority.Background);
        try
        {
            var remove = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "_Remove from list"));
            Assert.Same(start.Model.RemoveRecentCommand, remove.Command);
            Assert.Same(start.Model.RecentDocuments[0], remove.CommandParameter);
        }
        finally { menu.IsOpen = false; }
    }

    [UiFact]
    public async Task AMissingDocumentIsDimmedCannotBeOpenedAndCanBeRemoved()
    {
        using var kit = new ShellTestKit();
        string kept = kit.Write("kept.charscript", ShellTestKit.Script), gone = kit.Write("gone.acs", "x");
        kit.Shell.Recent.Add(kept); kit.Shell.Recent.Add(gone);
        File.Delete(gone);

        var start = Show(kit);
        var rows = RecentRows(start);
        Assert.Equal(2, rows.Length);
        var missing = Find<Button>(rows[0], "OpenRecent");
        Assert.False(start.Model.RecentDocuments[0].Exists);
        Assert.False(missing.IsEnabled);
        Assert.Contains("missing", System.Windows.Automation.AutomationProperties.GetName(missing));
        Assert.Equal(Visibility.Visible, Find<Border>(rows[0], "MissingMarker").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<Border>(rows[1], "MissingMarker").Visibility);

        await ClickAsync(Find<Button>(rows[0], "RemoveMissing"));
        Assert.DoesNotContain(kit.Shell.Recent.Items, r => r.Path == Path.GetFullPath(gone));
        Assert.Single(start.Model.RecentDocuments);

        // an existing entry opens in its editor, and the Start window closes
        rows = RecentRows(start);
        await ClickAsync(Find<Button>(rows[0], "OpenRecent"));
        await start.Model.Pending;
        Assert.Equal("kept.charscript", Assert.IsType<ScriptEditorWindow>(kit.Shell.ScriptEditor).Model.ActiveDocument!.Title);
        Assert.Null(kit.Shell.Start);
    }

    [UiFact]
    public void OpenTheLastProjectOnStartupIsSavedInTheApplicationSettings()
    {
        using var kit = new ShellTestKit(persistent: true);
        var start = Show(kit);
        var toggle = Find<CheckBox>(start, "OpenLastToggle");
        Assert.False(toggle.IsChecked);                                                 // off by default
        toggle.IsChecked = true;
        Assert.True(kit.Shell.Settings.Current.OpenLastOnStartup);
        Assert.True(new AppSettingsStore(kit.Path("app-settings.json")).Current.OpenLastOnStartup);
        toggle.IsChecked = false;
        Assert.False(new AppSettingsStore(kit.Path("app-settings.json")).Current.OpenLastOnStartup);
    }

    [UiFact]
    public async Task AboutUsesTheShellDialogs()
    {
        using var kit = new ShellTestKit();
        var start = Show(kit);
        await ClickAsync(Find<Button>(start, "AboutLink"));
        Assert.Equal(1, kit.Dialogs.AboutShown);
        Assert.Same(start, kit.Shell.Start);                                            // About does not close the Start window
    }

    [UiTheory]
    [InlineData(820, 600, true)]
    [InlineData(1024, 768, false)]
    [InlineData(1280, 820, false)]
    public void TheLayoutFitsSupportedWindowSizes(int width, int height, bool compact)
    {
        using var kit = new ShellTestKit();
        for (int i = 0; i < 5; i++) kit.Shell.Recent.Add(kit.Write($"Characters\\A rather long character file name number {i}.acs", "x"));
        var start = Show(kit);
        start.Width = width; start.Height = height;
        start.UpdateLayout();
        Assert.Equal(compact, StartWindow.GetCompact(start));
        var client = (FrameworkElement)start.Content;
        var bounds = new Rect(0, 0, client.ActualWidth, client.ActualHeight);
        foreach (string name in new[] { "CharacterCard", "ScriptCard", "PackageCard", "NewCharacterAction", "OpenAction", "OpenLastToggle", "DocumentationLink", "AboutLink" })
        {
            var element = Find<FrameworkElement>(start, name);
            var box = element.TransformToAncestor(client).TransformBounds(new Rect(element.RenderSize));
            Assert.True(bounds.Contains(box), $"{name} {box} lies outside the client area {bounds} at {width}×{height}.");
        }
        var footer = Find<FrameworkElement>(start, "Footer").TransformToAncestor(client).Transform(new Point());
        var open = Find<FrameworkElement>(start, "OpenAction");
        Assert.True(open.TransformToAncestor(client).Transform(new Point(0, open.ActualHeight)).Y <= footer.Y, "Open… overlaps the footer.");
    }
}
