using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

namespace CharacterStudio.App;

/// <summary>The Script editor: every open CharacterScript document (standalone files and package scripts), the stage and the debugger,
/// composed of the toolbar, the workspace layout and the status bar; the keyboard shortcuts are window-wide (<see cref="ScriptEditorShortcuts"/>).
/// It owns its <see cref="ScriptWorkspaceViewModel"/> and disposes it when it closes, after the unsaved-changes questions.</summary>
public partial class ScriptEditorWindow : Window
{
    bool allowClose, closePrompt;

    public ScriptEditorWindow(ScriptWorkspaceViewModel model)
    {
        Model = model;
        InitializeComponent();
        DataContext = model;
        ScriptEditorShortcuts.Apply(InputBindings, model, () => Workspace.Explorer.FocusProcedures());
        model.PropertyChanged += OnModelChanged;
        Closing += OnClosing;
        Closed += (_, _) => { model.PropertyChanged -= OnModelChanged; model.Dispose(); };
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => model.Editor.Editor.Focus()));
        UpdateTitle();
    }

    public ScriptWorkspaceViewModel Model { get; }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(ScriptWorkspaceViewModel.Title)) UpdateTitle(); }

    void UpdateTitle() => Title = Model.Title.Length > 0 ? $"{Model.Title} — Script Editor — CharacterStudio" : "Script Editor — CharacterStudio";

    /// <summary>Closes without the unsaved-changes question: only for a window the shell created that holds no document.</summary>
    internal void CloseUnprompted() { allowClose = true; Close(); }

    async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (allowClose) return;
        e.Cancel = true; if (closePrompt) return; closePrompt = true;
        try { if (await Model.RequestCloseAsync()) { allowClose = true; _ = Dispatcher.BeginInvoke(new Action(Close)); } }
        finally { closePrompt = false; }
    }
}
