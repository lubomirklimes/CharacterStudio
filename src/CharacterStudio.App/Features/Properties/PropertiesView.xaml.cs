using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CharacterStudio.App;

// Properties tab: character, selected animation, assets, source and diagnostics. Editing controls bind to the shared
// session (PropertiesViewModel.Workspace) and reuse its existing commands; this view only routes dialogs and shell actions.
public partial class PropertiesView : UserControl
{
    public PropertiesView() => InitializeComponent();
    PropertiesViewModel? Model => DataContext as PropertiesViewModel;

    /// <summary>Expands and scrolls to the selected-animation section (animation return editor).</summary>
    public void RevealAnimation()
    {
        AnimationSection.IsExpanded = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            AnimationSection.BringIntoView();
            if (ReturnModePicker.IsEnabled && ReturnModePicker.IsVisible) ReturnModePicker.Focus(); else AnimationSection.Focus();
        }));
    }

    /// <summary>Expands and scrolls to the character section (palette and names), used by check navigation.</summary>
    public void RevealCharacter(bool palette)
    {
        CharacterSection.IsExpanded = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (palette) PaletteSwatches.BringIntoView(); else CharacterSection.BringIntoView(); }));
    }
    /// <summary>Expands and scrolls to the Character Style section (metadata check navigation).</summary>
    public void RevealMetadata() { StyleSection.IsExpanded = true; _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => StyleSection.BringIntoView())); }
    // TTS and balloon fields: Enter or leaving the section applies (one Undo step); Esc reverts (the character name editor's convention).
    void TtsKeyDown(object sender, System.Windows.Input.KeyEventArgs e) => MetadataKey(e, m => m.CommitTts());
    void BalloonKeyDown(object sender, System.Windows.Input.KeyEventArgs e) => MetadataKey(e, m => m.CommitBalloon());
    void TtsLostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) { if (!(e.NewFocus is DependencyObject next && TtsEditor.IsAncestorOf(next)) && Model?.Workspace is CharacterEditorViewModel m) m.CommitTts(); }
    void BalloonLostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) { if (!(e.NewFocus is DependencyObject next && BalloonEditor.IsAncestorOf(next)) && Model?.Workspace is CharacterEditorViewModel m) m.CommitBalloon(); }
    void MetadataKey(System.Windows.Input.KeyEventArgs e, Func<CharacterEditorViewModel, bool> commit)
    {
        if (Model?.Workspace is not CharacterEditorViewModel model) return;
        if (e.Key == System.Windows.Input.Key.Enter) { commit(model); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.Escape) { model.RevertMetadataDrafts(); e.Handled = true; }
    }
    /// <summary>Expands and scrolls to the shared assets section.</summary>
    public void RevealAssets() { AssetsSection.IsExpanded = true; _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => AssetsSection.BringIntoView())); }
    async void DiagnosticClick(object sender, RoutedEventArgs e)
    {
        if (Model?.Workspace is CharacterEditorViewModel model && (sender as FrameworkElement)?.DataContext is DiagnosticRow row) await model.NavigateToDiagnosticAsync(row);
    }

    void CharacterInfoKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Model?.Workspace is not CharacterEditorViewModel model) return;
        if (e.Key == System.Windows.Input.Key.Enter) { model.CommitCharacterInfo(); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.Escape) { model.RevertCharacterInfo(); e.Handled = true; }
    }
    void CharacterInfoLostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject next && CharacterInfoEditor.IsAncestorOf(next)) return;
        if (Model?.Workspace is CharacterEditorViewModel model) model.CommitCharacterInfo();
    }
    void ImagesClick(object sender, RoutedEventArgs e)
    {
        if (Model?.Workspace is CharacterEditorViewModel model && model.CanManageImages)
            new ImageAssetsWindow(model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    void CopyPathClick(object sender, RoutedEventArgs e)
    {
        if (Model?.DocumentPath is { Length: > 0 } path) { try { Clipboard.SetText(path); } catch (System.Runtime.InteropServices.ExternalException) { } }
    }
    void OpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (Model?.DocumentPath is not { Length: > 0 } path) return;
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
