using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The Script editor window: its composition (toolbar groups, explorer, code pane, stage, bottom panel with Diagnostics, status
/// bar) and its window-wide keyboard shortcuts.</summary>
public sealed class ScriptingEditorWindowTests
{
    const string Script = """
        Version 1.0
        Dim Total As Long

        Public Sub Main()
            Dim k As Long
            k = 2
            Total = k
        End Sub
        """;

    sealed class Host : IDisposable
    {
        public Host()
        {
            Model = new ScriptWorkspaceViewModel(new ScriptSettingsStore(null), Frames, StageTestSupport.Options());
            Window = new ScriptEditorWindow(Model);
            Model.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
            Window.WindowStartupLocation = WindowStartupLocation.Manual;
            Window.Left = -4000; Window.Top = -4000; Window.ShowActivated = false; Window.ShowInTaskbar = false;
        }

        public ManualFrameSource Frames { get; } = new();
        public ScriptWorkspaceViewModel Model { get; }
        public ScriptEditorWindow Window { get; }

        public void Show() { Window.Show(); Window.UpdateLayout(); Flush(); }

        public void Dispose()
        {
            if (Model.Session.IsActive) Model.Session.Stop();
            Window.Close();
            Flush();
        }
    }

    static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static T Find<T>(DependencyObject root, string name) where T : FrameworkElement
        => Descendants(root).OfType<T>().FirstOrDefault(e => e.Name == name) ?? throw new InvalidOperationException($"{typeof(T).Name} {name} not found");

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    /// <summary>Presses a key (no modifiers) on <paramref name="target"/> the way the input system does: PreviewKeyDown, then KeyDown.</summary>
    static bool Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("not shown");
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (preview.Handled) return true;
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
        target.RaiseEvent(down);
        return down.Handled;
    }

    [UiFact]
    public void TheWindowComposesToolbarGroupsExplorerCodeStageBottomPanelAndStatus()
    {
        using var host = new Host();
        host.Model.New(new ScriptExample("First", "first.charscript", Script));
        host.Model.New(new ScriptExample("Second", "second.charscript", "Version 1.0\nPublic Sub Main()\n    Missing 1\nEnd Sub\n"));
        host.Show();
        var window = host.Window;

        Assert.IsType<ScriptWorkspaceView>(window.Workspace);
        Assert.NotNull(window.FindName("StartWindowButton"));

        // two flat toolbar groups divided by a strip separator: script files, then run and debug
        var toolbar = (ScriptToolbarView)window.FindName("Toolbar");
        var groups = Descendants(toolbar).OfType<StackPanel>().Where(b => b.Name is "FileCommands" or "RunCommands").Select(b => b.Name).ToArray();
        Assert.Equal(["FileCommands", "RunCommands"], groups);
        Assert.IsType<Separator>(((Panel)Find<StackPanel>(toolbar, "FileCommands").Parent).Children[1]);
        string[] Buttons(string group) => [.. Descendants(Find<StackPanel>(toolbar, group)).OfType<Button>().Select(b => b.Name)];
        Assert.Equal(["NewScriptButton", "OpenScriptButton", "SaveScriptButton", "SaveScriptAsButton", "ValidateButton"], Buttons("FileCommands"));
        Assert.Equal(["RunScriptButton", "DebugScriptButton", "PauseScriptButton", "StopScriptButton", "RestartScriptButton", "StepIntoButton", "StepOverButton", "StepOutButton", "ToggleBreakpointButton"],
            Buttons("RunCommands"));
        Assert.All(Descendants(toolbar).OfType<Button>(), b => Assert.False(string.IsNullOrEmpty(b.ToolTip as string), b.Name + " has no tool tip"));
        Assert.Contains(host.Model.Entries, e => e == "Main");
        Assert.Same(Find<ComboBox>(toolbar, "EntrySelector"), Descendants(Find<StackPanel>(toolbar, "RunCommands")).OfType<ComboBox>().Single());
        Assert.Equal(["_Save", "_As…"], new[] { Find<Button>(toolbar, "SaveScriptButton").Content, Find<Button>(toolbar, "SaveScriptAsButton").Content });

        // explorer, code pane, stage
        var documents = Find<ListBox>(window, "DocumentList");
        Assert.Equal(2, documents.Items.Count);
        Assert.Same(host.Model.ActiveDocument, documents.SelectedItem);
        Assert.Same(host.Model.Editor, Find<ContentPresenter>(window, "EditorHost").Content);
        Assert.NotNull(Find<ScriptStageView>(window, "StagePane").Stage);

        // the bottom panel: Diagnostics first, then the debugger pages
        var panels = Find<ScriptDebugPanelsView>(window, "DebugPanels");
        Assert.Equal(["Diagnostics", "Call Stack", "Locals", "Globals", "Watch", "Breakpoints", "Events"], panels.Tabs.Items.OfType<TabItem>().Select(t => (string)t.Header));
        panels.ShowTab("Diagnostics");
        window.UpdateLayout();
        Assert.Same(host.Model, Find<ScriptDiagnosticsView>(window, "DiagnosticsPanel").DataContext);
        Assert.NotEmpty(host.Model.Diagnostics);
        Assert.Equal(host.Model.Diagnostics.Count, Find<DataGrid>(window, "DiagnosticGrid").Items.Count);

        // status bar: active document, activity, run state and caret
        var status = (ScriptStatusBarView)window.FindName("StatusBar");
        Assert.Equal("second.charscript", Find<TextBlock>(status, "DocumentStatus").Text);
        Assert.Equal(host.Model.Status, Find<TextBlock>(status, "ActivityStatus").Text);
        Assert.Equal("Ready", host.Model.Session.StateText);
        Assert.Contains(Descendants(status).OfType<TextBlock>(), t => t.Text == "Ready");
        Assert.Equal("Ln 1, Col 1", Find<TextBlock>(status, "CaretStatus").Text);
        host.Model.Editor.GoToLine(3);
        Assert.StartsWith("Ln 3,", Find<TextBlock>(status, "CaretStatus").Text);

        host.Model.ActiveDocument!.Text += "\n";                                    // modified mark follows the document
        Assert.Equal("second.charscript *", Find<TextBlock>(status, "DocumentStatus").Text);
        Assert.StartsWith("second.charscript *", window.Title);
    }

    [UiFact]
    public void ShortcutsAreWindowWide()
    {
        using var host = new Host();
        var model = host.Model;
        KeyBinding Binding(Key key, ModifierKeys modifiers) => host.Window.InputBindings.OfType<KeyBinding>().Single(b => b.Key == key && b.Modifiers == modifiers);
        Assert.Same(model.NewCommand, Binding(Key.N, ModifierKeys.Control).Command);
        Assert.Same(model.OpenCommand, Binding(Key.O, ModifierKeys.Control).Command);
        Assert.Same(model.SaveCommand, Binding(Key.S, ModifierKeys.Control).Command);
        Assert.Same(model.SaveAsCommand, Binding(Key.S, ModifierKeys.Control | ModifierKeys.Shift).Command);
        Assert.Same(model.CloseCommand, Binding(Key.F4, ModifierKeys.Control).Command);
        Assert.Same(model.DebugCommand, Binding(Key.F5, ModifierKeys.None).Command);
        Assert.Same(model.RunCommand, Binding(Key.F5, ModifierKeys.Control).Command);
        Assert.Same(model.Session.StopCommand, Binding(Key.F5, ModifierKeys.Shift).Command);
        Assert.Same(model.Session.RestartCommand, Binding(Key.F5, ModifierKeys.Control | ModifierKeys.Shift).Command);
        Assert.Same(model.ToggleBreakpointCommand, Binding(Key.F9, ModifierKeys.None).Command);
        Assert.Same(model.Session.StepOverCommand, Binding(Key.F10, ModifierKeys.None).Command);
        Assert.Same(model.Session.StepIntoCommand, Binding(Key.F11, ModifierKeys.None).Command);
        Assert.Same(model.Session.StepOutCommand, Binding(Key.F11, ModifierKeys.Shift).Command);
        foreach (var (key, modifiers) in new[] { (Key.F, ModifierKeys.Control), (Key.H, ModifierKeys.Control), (Key.G, ModifierKeys.Control), (Key.F12, ModifierKeys.None), (Key.Space, ModifierKeys.Control) })
            Assert.False(Binding(key, modifiers).Command.CanExecute(null));            // editor commands need a document
        Assert.Empty(host.Window.Workspace.InputBindings);                             // bound once, at window level

        model.New(new ScriptExample("Main", "main.charscript", Script));
        host.Show();
        Assert.True(model.Validate()!.IsValid);
        var list = Find<ListBox>(host.Window, "DocumentList");                      // the focus is outside the code editor
        var panels = Find<ScriptDebugPanelsView>(host.Window, "DebugPanels");
        panels.ShowTab("Call Stack");
        host.Window.UpdateLayout();
        var grid = Find<DataGrid>(host.Window, "CallStackGrid");

        // F12 outside the editor: Go to Definition at the caret (Total on line 7 → its declaration on line 2)
        model.Editor.GoToLine(7);
        model.Editor.Editor.TextArea.Caret.Column = 6;
        Assert.True(Press(list, Key.F12));
        Assert.Equal(2, model.Editor.CaretLine);

        // F9 toggles a breakpoint on the caret line, F5 debugs, F10 steps, F5 continues: from the explorer and the debugger panels
        model.Editor.GoToLine(6);
        Assert.True(Press(list, Key.F9));
        Assert.Single(model.BreakpointsOf(model.ActiveDocument!).Items);
        Assert.True(Press(list, Key.F5));
        StageTestSupport.Pump(host.Frames, () => model.Session.IsSuspended);
        Assert.Equal(6, model.Session.CurrentLine);
        Assert.True(Press(grid, Key.F10));
        StageTestSupport.Pump(host.Frames, () => model.Session.IsSuspended);
        Assert.Equal(7, model.Session.CurrentLine);
        Assert.True(Press(grid, Key.F5));
        StageTestSupport.Pump(host.Frames, () => !model.Session.IsActive);
        Assert.Equal(ScriptSessionState.Completed, model.Session.State);

        // inside the code editor the window shortcuts still apply to keys AvalonEdit does not use
        model.Editor.GoToLine(5);
        Assert.True(Press(model.Editor.Editor.TextArea, Key.F9));
        Assert.Equal(2, model.BreakpointsOf(model.ActiveDocument!).Items.Count);
    }

    [UiFact]
    public void ProceduresFollowTheCaretAndCtrlShiftOMovesTheFocusToThem()
    {
        using var host = new Host();
        var model = host.Model;
        model.New(new ScriptExample("Main", "main.charscript", Script + "\n\nSub Helper()\nEnd Sub\n"));
        host.Show();
        Assert.True(model.Validate()!.IsValid);
        host.Window.UpdateLayout();
        var list = Find<ListBox>(host.Window, "ProcedureList");
        Assert.Equal(["Main", "Helper"], model.Procedures.Select(p => p.Name));

        model.Editor.GoToLine(6);                                                    // inside Main
        Assert.Equal("Main", model.SelectedProcedure?.Name);
        Assert.Same(model.SelectedProcedure, list.SelectedItem);
        model.Editor.GoToLine(2);                                                    // outside every procedure
        Assert.Null(model.SelectedProcedure);

        var goTo = host.Window.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.O && b.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(goTo.Command.CanExecute(null));
        goTo.Command.Execute(null);
        Assert.True(list.IsKeyboardFocusWithin);
        Assert.Equal("Main", model.SelectedProcedure?.Name);
        model.SelectedProcedure = model.Procedures[1];                                // moving through the list shows the procedure in the code
        Assert.Equal(10, model.Editor.CaretLine);
        Assert.True(list.IsKeyboardFocusWithin);                                     // and keeps the focus in the list
    }

    [UiFact]
    public void TheRunActivityIsClearedWhenTheRunEnds()
    {
        using var host = new Host();
        var model = host.Model;
        model.New(new ScriptExample("Main", "main.charscript", Script));
        host.Show();
        Assert.True(model.Validate()!.IsValid);
        model.RunCommand.Execute(null);
        StageTestSupport.Pump(host.Frames, () => !model.Session.IsActive);
        Assert.Equal(ScriptSessionState.Completed, model.Session.State);
        Assert.DoesNotContain("Running", model.Status, StringComparison.Ordinal);
        var status = (ScriptStatusBarView)host.Window.FindName("StatusBar");
        Assert.Contains(Descendants(status).OfType<TextBlock>(), t => t.Text == "Completed");
    }
}
