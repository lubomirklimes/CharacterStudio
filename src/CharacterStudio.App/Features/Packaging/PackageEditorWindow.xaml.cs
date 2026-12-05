using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using CharacterStudio.Core.Packaging;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>The Package editor: one CharacterPack document. It owns its <see cref="PackageWorkspaceViewModel"/> and disposes it when it
/// closes, after the package's unsaved-changes question (which also covers its scripts open in the Script editor). The document
/// shortcuts work anywhere in the window; text fields keep their own editing keys. The model's file pickers and questions are this
/// window's dialogs.</summary>
public partial class PackageEditorWindow : Window
{
    bool allowClose, closePrompt;

    public PackageEditorWindow(PackageWorkspaceViewModel model)
    {
        Model = model;
        InitializeComponent();
        DataContext = model;
        ConnectDialogs(model);
        Bind(model.NewCommand, Key.N, ModifierKeys.Control);
        Bind(model.OpenCommand, Key.O, ModifierKeys.Control);
        Bind(model.SaveCommand, Key.S, ModifierKeys.Control);
        Bind(model.SaveAsCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift);
        Bind(model.BuildCommand, Key.B, ModifierKeys.Control);
        Bind(model.ValidateDeepCommand, Key.F7);
        model.PropertyChanged += OnModelChanged;
        Closing += OnClosing;
        Closed += (_, _) => { model.PropertyChanged -= OnModelChanged; model.Dispose(); };
        UpdateTitle();
    }

    public PackageWorkspaceViewModel Model { get; }

    void Bind(ICommand command, Key key, ModifierKeys modifiers = ModifierKeys.None) => InputBindings.Add(new KeyBinding(command, key, modifiers));

    void OnModelChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(PackageWorkspaceViewModel.Title)) UpdateTitle(); }

    void UpdateTitle() => Title = Model.Title.Length > 0 ? $"{Model.Title} — Package Editor — CharacterStudio" : "Package Editor — CharacterStudio";

    /// <summary>Closes without the unsaved-changes question: only for a window the shell created that holds no document.</summary>
    internal void CloseUnprompted() { allowClose = true; Close(); }

    async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (allowClose) return;
        e.Cancel = true; if (closePrompt) return; closePrompt = true;
        try { if (await Model.RequestCloseAsync()) { allowClose = true; _ = Dispatcher.BeginInvoke(new Action(Close)); } }
        finally { closePrompt = false; }
    }

    // ─────────────── dialogs ───────────────

    void ConnectDialogs(PackageWorkspaceViewModel model)
    {
        model.PickOpenPath = () =>
        {
            var dialog = new OpenFileDialog { Title = "Open CharacterPack", Filter = "CharacterPack (*.charpack)|*.charpack|" + DocumentKinds.OpenFilter, CheckFileExists = true,
                InitialDirectory = DialogFolders.ForOpen(Path.GetDirectoryName(model.Document?.FilePath)) };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        model.PickSavePath = (title, fileName, folder) =>
        {
            var dialog = new SaveFileDialog { Title = title, Filter = "CharacterPack (*.charpack)|*.charpack", DefaultExt = PackageFiles.Extension, AddExtension = true, FileName = fileName,
                InitialDirectory = DialogFolders.ForOutput(folder) };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        model.PickFiles = (title, filter, multiple) =>
        {
            var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = multiple,
                InitialDirectory = DialogFolders.ForOpen(Path.GetDirectoryName(model.Document?.FilePath)) };
            return dialog.ShowDialog(this) == true ? dialog.FileNames : [];
        };
        model.UnsavedPrompt = title =>
        {
            var answer = MessageBox.Show(this, $"The package {title} has unsaved changes.\nYes: Save.\nNo: Discard the changes.\nCancel: Keep it open.",
                "Unsaved package — Save / Discard / Cancel", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            return Task.FromResult(answer switch { MessageBoxResult.Yes => UnsavedChoice.Save, MessageBoxResult.No => UnsavedChoice.Discard, _ => UnsavedChoice.Cancel });
        };
        model.Confirm = (message, title) => MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        model.Ask = (message, title) => MessageBox.Show(this, message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        { MessageBoxResult.Yes => true, MessageBoxResult.No => false, _ => null };
    }
}
