using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>The Script editor's layout: explorer, code pane, stage and the bottom panel (diagnostics and debugger) with persisted splitter
/// positions, and the file dialogs of the workspace. The keyboard shortcuts are bound by <see cref="ScriptEditorWindow"/>.</summary>
public partial class ScriptWorkspaceView : UserControl
{
    ScriptWorkspaceViewModel? model;

    public ScriptWorkspaceView()
    {
        InitializeComponent();
        DebugPanels.Tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, DebugPanels.Tabs)) SaveLayout(); };
        DataContextChanged += (_, _) => Attach(DataContext as ScriptWorkspaceViewModel);
        // Small windows keep the editor usable: the side panels and the bottom panel give up space first (the code keeps most of the height).
        Layout.SizeChanged += (_, _) => FitPanels();
    }

    void FitPanels()
    {
        double width = Layout.ActualWidth, height = Layout.ActualHeight;
        if (width <= 0 || height <= 0) return;
        LeftColumn.MaxWidth = Math.Max(LeftColumn.MinWidth, width * 0.25);
        StageColumn.MaxWidth = Math.Max(StageColumn.MinWidth, width * 0.30);
        BottomRow.MaxHeight = Math.Max(BottomRow.MinHeight, height * 0.30);
    }

    void Attach(ScriptWorkspaceViewModel? next)
    {
        if (ReferenceEquals(model, next)) return;
        model = next;
        StagePane.InstanceProvider = null;
        if (model is null) return;
        var s = model.Settings;
        LeftColumn.Width = new GridLength(s.LeftPanelWidth); StageColumn.Width = new GridLength(s.StagePanelWidth); BottomRow.Height = new GridLength(s.BottomPanelHeight);
        DebugPanels.Tabs.SelectedIndex = Math.Min(s.BottomPanelTab, DebugPanels.Tabs.Items.Count - 1);
        StagePane.InstanceProvider = () => model?.Session.Instance;
        model.PickOpenPath = PickOpen;
        model.PickSavePath = PickSave;
        model.UnsavedPrompt = AskUnsaved;
    }

    void OnSplitterMoved(object sender, DragCompletedEventArgs e) => SaveLayout();

    void SaveLayout()
    {
        if (model is null || !IsLoaded) return;
        model.SavePanelSizes(LeftColumn.ActualWidth, StageColumn.ActualWidth, BottomRow.ActualHeight, DebugPanels.Tabs.SelectedIndex);
    }

    string? PickOpen()
    {
        var dialog = new OpenFileDialog { Title = "Open CharacterScript", Filter = "CharacterScript (*.charscript)|*.charscript|" + DocumentKinds.OpenFilter, CheckFileExists = true,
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
