using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>The Package editor window: its composition (contents tree, the centre panel that follows the selection, the properties column,
/// the results), the window-wide document shortcuts, and the rule that questions about open package scripts never create a Script editor.</summary>
public sealed class PackageEditorWindowTests
{
    const string Script = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    O.Show\r\nEnd Sub\r\n";

    static string WritePackage(Temp temp) => temp.Write("window.charpack", CharacterPackBuilder.Build(PackageContent.New("org.example.window", "Window") with
    {
        Characters = [new PackageCharacter { Id = "owl", Bytes = Acs(OwlGuid) }],
        Scripts = [new PackageScript { Id = "intro", Bytes = Utf8(Script) }],
        Resources = [new PackageResource { Id = "badge", Type = "image/png", Bytes = Png() }, new PackageResource { Id = "note", Type = "text/plain", Bytes = Utf8("Hello") }],
    }).Bytes);

    /// <summary>A Package editor shown off screen with silent questions; <paramref name="ensureScripts"/> counts Script editor creations.</summary>
    static (PackageEditorWindow Window, PackageWorkspaceViewModel Model) Open(Func<ScriptWorkspaceViewModel> ensureScripts, Func<ScriptWorkspaceViewModel?>? openScripts = null)
    {
        var model = new PackageWorkspaceViewModel(new ScriptSettingsStore(null), ensureScripts, openScripts ?? (() => null));
        var window = new PackageEditorWindow(model) { Width = 1024, Height = 768 };
        ShellTestKit.OffScreen(window);
        model.Confirm = (_, _) => true; model.Ask = (_, _) => true;
        model.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        return (window, model);
    }

    static void Settle(Window window)
    {
        for (int i = 0; i < 3; i++) { window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); window.UpdateLayout(); }
    }

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    static PackageTreeNode Node(PackageWorkspaceViewModel model, PackageNodeKind kind) => Flatten(model.Tree).First(n => n.Kind == kind);
    static IEnumerable<PackageTreeNode> Flatten(IEnumerable<PackageTreeNode> nodes) => nodes.SelectMany(n => Flatten(n.Children).Prepend(n));

    [UiFact]
    public async Task WindowComposesTheTreeAndTheCentrePanelFollowsTheSelection()
    {
        using var temp = new Temp();
        var (window, model) = Open(() => throw new InvalidOperationException("no Script editor expected"));
        try
        {
            var ws = window.Workspace;
            Settle(window);
            Assert.Equal(Visibility.Visible, ws.EmptyHint.Visibility);                       // no package yet
            Assert.False(ws.PropertiesVisible);

            Assert.True(await model.OpenAsync(WritePackage(temp)), model.Status);
            Settle(window);
            Assert.Single(Descendants<PackageContentsTreeView>(window));
            Assert.Single(Descendants<PackageResultsPanel>(window));
            Assert.NotEmpty(Descendants<TreeViewItem>(ws.Contents));

            FrameworkElement[] panels = [ws.EmptyHint, ws.GroupHint, ws.MetadataPanel, ws.CharacterPanel, ws.ScriptPanel, ws.ResourcePanel, ws.LocalizationPanel];
            void Shows(FrameworkElement expected, bool properties)
            {
                Settle(window);
                foreach (var panel in panels) Assert.Equal(ReferenceEquals(panel, expected) ? Visibility.Visible : Visibility.Collapsed, panel.Visibility);
                Assert.Equal(properties, ws.PropertiesVisible);
            }

            Shows(ws.MetadataPanel, properties: true);                                         // the package node is selected after opening
            model.Select(model.Document!.Content.Characters[0].Key);
            Shows(ws.CharacterPanel, properties: true);
            Assert.NotNull(ws.CharacterPanel.PreviewStage);                                    // the runtime stage previews the character
            model.Select(model.Document.Content.Scripts[0].Key);
            Shows(ws.ScriptPanel, properties: true);
            Assert.Null(ws.CharacterPanel.PreviewStage);
            model.Select(model.Document.Content.Resources.Single(r => r.Id == "badge").Key);
            Shows(ws.ResourcePanel, properties: true);
            Assert.NotNull(ws.ResourcePanel.ResourceImage.Source);
            model.Select(model.Document.Content.Resources.Single(r => r.Id == "note").Key);
            Shows(ws.ResourcePanel, properties: true);
            Assert.Null(ws.ResourcePanel.ResourceImage.Source);
            Assert.Equal(Visibility.Visible, ws.ResourcePanel.ResourceText.Visibility);
            model.SelectedNode = Node(model, PackageNodeKind.Localization);
            Shows(ws.LocalizationPanel, properties: false);                                    // no properties: the table gets the width
            Assert.Equal(["Id", "Type", "neutral", "en"], ws.LocalizationPanel.LocalizationGrid.Columns.Select(c => (string)c.Header));
            model.SelectedNode = Node(model, PackageNodeKind.Scripts);
            Shows(ws.GroupHint, properties: false);
            model.Select(null);
            Shows(ws.MetadataPanel, properties: true);
        }
        finally { window.Close(); }
    }

    [UiFact]
    public async Task DocumentShortcutsAreBoundOnTheWindowAndWorkFromTextFields()
    {
        using var temp = new Temp();
        var (window, model) = Open(() => throw new InvalidOperationException("no Script editor expected"));
        try
        {
            var gestures = window.InputBindings.OfType<KeyBinding>().Select(b => (b.Key, b.Modifiers, b.Command)).ToArray();
            Assert.Contains((Key.N, ModifierKeys.Control, (ICommand)model.NewCommand), gestures);
            Assert.Contains((Key.O, ModifierKeys.Control, (ICommand)model.OpenCommand), gestures);
            Assert.Contains((Key.S, ModifierKeys.Control, (ICommand)model.SaveCommand), gestures);
            Assert.Contains((Key.S, ModifierKeys.Control | ModifierKeys.Shift, (ICommand)model.SaveAsCommand), gestures);
            Assert.Contains((Key.B, ModifierKeys.Control, (ICommand)model.BuildCommand), gestures);
            Assert.Contains((Key.F7, ModifierKeys.None, (ICommand)model.ValidateDeepCommand), gestures);
            Assert.Empty(window.Workspace.InputBindings);

            Assert.True(await model.OpenAsync(WritePackage(temp)), model.Status);
            model.Select(model.Document!.Content.Characters[0].Key);
            Settle(window);
            var id = Descendants<TextBox>(window.Workspace.PropertiesPanel).Single(t => AutomationPropertiesName(t) == "Character id");
            Assert.True(id.Focus());

            // a text field keeps Enter: the draft is committed as one edit
            id.Text = "owl2";
            Press(id, Key.Enter);
            Assert.Equal("owl2", model.Document.Content.Characters[0].Id);

            // F7 typed in a text field reaches the window: the draft is committed and the package validated (deep)
            id.Text = "owl3";
            Press(id, Key.F7);
            Assert.Equal("owl3", model.Document.Content.Characters[0].Id);
            await Until(() => model.ValidationSummary.StartsWith("Deep", StringComparison.Ordinal));
        }
        finally { window.Close(); }
    }

    static string AutomationPropertiesName(DependencyObject d) => System.Windows.Automation.AutomationProperties.GetName(d);

    static void Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target)!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    [UiFact]
    public async Task WithoutAnOpenScriptEditorSavingBuildingAndClosingNeverCreateOne()
    {
        using var temp = new Temp();
        int created = 0;
        var frames = new ManualFrameSource();
        using var scripts = new ScriptWorkspaceViewModel(new ScriptSettingsStore(null), frames, StageTestSupport.Options());
        var (window, model) = Open(() => { created++; return scripts; }, () => null);
        try
        {
            Assert.True(await model.OpenAsync(WritePackage(temp)), model.Status);
            model.Edit(c => c with { Metadata = c.Metadata with { Version = "1.0.1" } }, "version");
            Assert.True(model.Document!.IsModified);
            Assert.True(await model.SaveAsync(saveAs: false), model.Status);
            Assert.False(model.Document.IsModified);
            var built = await model.BuildAsync(temp.Path("out", "window-release.charpack"));
            Assert.True(built is { Succeeded: true }, model.Status + Environment.NewLine + model.BuildLog);
            await model.ValidateAsync(CharacterRuntime.Pack.PackValidationLevel.Deep);
            Assert.False(model.AddScriptFromWorkspaceCommand.CanExecute(null));               // no Script editor: nothing to copy from
            Assert.True(await model.RequestCloseAsync());
            Assert.Equal(0, created);

            // opening a script is what creates (shows) the Script editor
            Assert.True(await model.OpenAsync(WritePackage(temp)), model.Status);
            model.OpenScript(model.Document!.Content.Scripts[0]);
            Assert.Equal(1, created);
        }
        finally { window.Close(); }
    }
}
