using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>The Script workspace layout. Script shortcuts are bound here, so they apply only while the focus is inside the workspace and
/// never reach the Character workspace's commands.</summary>
public partial class ScriptWorkspaceView : UserControl
{
    ScriptWorkspaceViewModel? model;

    public ScriptWorkspaceView()
    {
        InitializeComponent();
        // Diagnostics is the first page of the bottom tab strip (the debugger panels own the strip).
        Layout.Children.Remove(DiagnosticsPanel);
        DebugPanels.Tabs.Items.Insert(0, new TabItem { Header = "Diagnostics", Content = DiagnosticsPanel, Name = "DiagnosticsTab" });
        DebugPanels.Tabs.SelectedIndex = 0;
        DebugPanels.Tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, DebugPanels.Tabs)) SaveLayout(); };
        DataContextChanged += (_, _) => Attach(DataContext as ScriptWorkspaceViewModel);
        // Small windows keep the editor usable: the side panels and the bottom panel give up space first.
        Layout.SizeChanged += (_, _) => FitPanels();
    }

    void FitPanels()
    {
        double width = Layout.ActualWidth, height = Layout.ActualHeight;
        if (width <= 0 || height <= 0) return;
        LeftColumn.MaxWidth = Math.Max(LeftColumn.MinWidth, width * 0.28);
        StageColumn.MaxWidth = Math.Max(StageColumn.MinWidth, width * 0.34);
        BottomRow.MaxHeight = Math.Max(BottomRow.MinHeight, height * 0.42);
    }

    void Attach(ScriptWorkspaceViewModel? next)
    {
        if (ReferenceEquals(model, next)) return;
        if (model is not null)
        {
            model.Session.Suspended -= OnSuspended;
            model.Editor.CaretMoved -= OnCaretMoved;
        }
        model = next;
        DiagnosticsPanel.DataContext = model;
        StagePane.InstanceProvider = null;
        InputBindings.Clear();
        if (model is null) return;
        var s = model.Settings;
        LeftColumn.Width = new GridLength(s.LeftPanelWidth); StageColumn.Width = new GridLength(s.StagePanelWidth); BottomRow.Height = new GridLength(s.BottomPanelHeight);
        DebugPanels.Tabs.SelectedIndex = Math.Min(s.BottomPanelTab, DebugPanels.Tabs.Items.Count - 1);
        model.Session.Suspended += OnSuspended;
        model.Editor.CaretMoved += OnCaretMoved;
        StagePane.InstanceProvider = () => model?.Session.Instance;
        model.PickOpenPath = PickOpen;
        model.PickSavePath = PickSave;
        model.UnsavedPrompt = AskUnsaved;

        var session = model.Session;
        Bind(model.DebugCommand, Key.F5);
        Bind(model.RunCommand, Key.F5, ModifierKeys.Control);
        Bind(session.StopCommand, Key.F5, ModifierKeys.Shift);
        Bind(session.RestartCommand, Key.F5, ModifierKeys.Control | ModifierKeys.Shift);
        Bind(model.ToggleBreakpointCommand, Key.F9);
        Bind(session.StepOverCommand, Key.F10);
        Bind(session.StepIntoCommand, Key.F11);
        Bind(session.StepOutCommand, Key.F11, ModifierKeys.Shift);
        Bind(model.NewCommand, Key.N, ModifierKeys.Control);
        Bind(model.OpenCommand, Key.O, ModifierKeys.Control);
        Bind(model.SaveCommand, Key.S, ModifierKeys.Control);
        Bind(model.SaveAsCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift);
        Bind(model.CloseCommand, Key.F4, ModifierKeys.Control);
    }

    void Bind(ICommand command, Key key, ModifierKeys modifiers = ModifierKeys.None) => InputBindings.Add(new KeyBinding(command, key, modifiers));

    /// <summary>A suspension shows the Call Stack page unless the user is looking at Locals, Globals or Watch.</summary>
    void OnSuspended(object? sender, EventArgs e)
    {
        if (DebugPanels.Tabs.SelectedItem is TabItem { Header: "Locals" or "Globals" or "Watch" or "Call Stack" }) return;
        DebugPanels.ShowTab("Call Stack");
    }

    void OnCaretMoved(object? sender, EventArgs e) => model?.SyncProcedure();

    void OnSplitterMoved(object sender, DragCompletedEventArgs e) => SaveLayout();

    void SaveLayout()
    {
        if (model is null || !IsLoaded) return;
        model.SavePanelSizes(LeftColumn.ActualWidth, StageColumn.ActualWidth, BottomRow.ActualHeight, DebugPanels.Tabs.SelectedIndex);
    }

    string? PickOpen()
    {
        var dialog = new OpenFileDialog { Title = "Open CharacterScript", Filter = ScriptDocument.FileFilter, CheckFileExists = true,
            InitialDirectory = DialogFolders.ForOpen(Path.GetDirectoryName(model?.ActiveDocument?.FilePath)) };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    string? PickSave(ScriptDocument document)
    {
        var dialog = new SaveFileDialog { Title = "Save CharacterScript", Filter = ScriptDocument.FileFilter, DefaultExt = ScriptDocument.Extension, AddExtension = true,
            FileName = document.FilePath is { } path ? Path.GetFileName(path) : document.Title,
            InitialDirectory = DialogFolders.ForOutput(Path.GetDirectoryName(document.FilePath)) };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    Task<UnsavedChoice> AskUnsaved(ScriptDocument document)
    {
        var answer = MessageBox.Show(Window.GetWindow(this), $"{document.Title} has unsaved changes.\nYes: Save.\nNo: Discard the changes.\nCancel: Keep it open.",
            "Unsaved script — Save / Discard / Cancel", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return Task.FromResult(answer switch { MessageBoxResult.Yes => UnsavedChoice.Save, MessageBoxResult.No => UnsavedChoice.Discard, _ => UnsavedChoice.Cancel });
    }
}
