using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Automation;

namespace CharacterStudio.App;

// Frame Editor component. Its editing state lives in the shell session partials (Features/FrameEditor/*Editing.cs);
// this view owns markup, modal routing and the commit gestures for simple fields (Enter / leaving a field applies, Esc reverts).
public partial class FrameEditorView : UserControl
{
    public FrameEditorView() => InitializeComponent();
    CharacterEditorViewModel? Model => DataContext as CharacterEditorViewModel;

    /// <summary>Sound › +: chooses a WAV, adds it as a new sound and assigns it to the selected frame (one Undo step).</summary>
    async void AddFrameSoundClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanAddFrameSound: true } vm) return;
        var owner = Window.GetWindow(this);
        if (AssetEditor.PickWave(owner, "Add a sound from a WAV file to this frame", "Add sound") is not { } file) return;
        if (await vm.AddSoundAssetAsync(file.Bytes, file.Name, true) == null) AssetEditor.ShowRefusal(owner, vm.SoundStatusText, "Add sound");
    }

    /// <summary>Expands and scrolls to the sound, exit-route and branch editor so other panels can link to it.</summary>
    public void RevealFrameControls() => Reveal(EditorSection.Transitions);
    /// <summary>Expands the requested section, scrolls it to the top of the editor and focuses its first field.</summary>
    public void Reveal(EditorSection section)
    {
        Expander expander = section == EditorSection.MouthOverlays ? MouthOverlaysSection : FrameControlsExpander;
        expander.IsExpanded = true;
        UpdateLayout();
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            // Put the section header at the top of the viewport rather than merely somewhere on screen.
            var top = expander.TranslatePoint(new Point(0, 0), FrameEditorViewport).Y;
            FrameEditorViewport.ScrollToVerticalOffset(Math.Max(0, FrameEditorViewport.VerticalOffset + top - 4));
            Control? focus = section switch
            {
                EditorSection.MouthOverlays => MouthImagePicker.IsEnabled ? MouthImagePicker : FirstShapeButton(),
                EditorSection.Branches => AddBranchButton,
                _ => ExitTargetPicker,
            };
            if (focus is { IsEnabled: true, IsVisible: true }) focus.Focus(); else expander.Focus();
        }));
    }
    /// <summary>The button of the shape being edited (focus target when the overlay fields are read-only).</summary>
    Button? FirstShapeButton() => MouthShapeButtons.ItemContainerGenerator.ContainerFromIndex(Model is { } m ? (int)m.MouthEditorShape : 0) is DependencyObject item ? FindChild<Button>(item) : null;
    static T? FindChild<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is { } nested) return nested;
        }
        return null;
    }

    // ---- Layers ----
    /// <summary>Add layer: choose which image the new layer shows (the selected layer is not changed).</summary>
    void AddLayerClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanAddLayer: true } model || sender is not FrameworkElement anchor) return;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AutomationProperties.SetName(menu, "Add layer image");
        menu.Items.Add(new MenuItem { Header = "Add layer showing…", IsEnabled = false });
        foreach (string id in model.ImageAssetIds)
        {
            var item = new MenuItem { Header = id };
            item.Click += (_, _) => model.AddLayerWithImage(id);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    void LayerDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(LayerList, (DependencyObject)e.OriginalSource) is not ListBoxItem) return;
        if (Model is { CanOpenPixelEditor: true }) PixelEditorClick(sender, e);
    }
    void MouthShapeClick(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && (sender as FrameworkElement)?.Tag is CharacterRuntime.Acs.MouthShape shape) model.MouthEditorShape = shape;
    }

    void DurationKeyDown(object sender, KeyEventArgs e)
    {
        if (Model is not { } model) return;
        if (e.Key == Key.Enter) { model.CommitDurationDraft(); e.Handled = true; }
        else if (e.Key == Key.Escape) { model.RevertDurationDraft(); e.Handled = true; }
    }
    void DurationLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Model?.CommitDurationDraft();

    void LayerKeyDown(object sender, KeyEventArgs e)
    {
        if (Model is not { } model || e.OriginalSource is not TextBox) return;
        if (e.Key == Key.Enter) { model.CommitLayerDraft(); e.Handled = true; }
        else if (e.Key == Key.Escape) { model.RevertLayerDraft(); e.Handled = true; }
    }
    // Commit once focus leaves the placement fields (moving between X and Y keeps one draft).
    void LayerLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject next && IsWithin(next, (DependencyObject)sender)) return;
        Model?.CommitLayerDraft();
    }
    void LayerImageChosen(object sender, SelectionChangedEventArgs e)
    {
        // Only a user choice applies; selection changes made while loading a frame do not.
        if (Model is { } model && (LayerImagePicker.IsDropDownOpen || LayerImagePicker.IsKeyboardFocusWithin))
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => model.CommitLayerDraft()));
    }
    static bool IsWithin(DependencyObject node, DependencyObject ancestor)
    {
        for (var current = node; current != null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    void ImagesClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is CharacterEditorViewModel model && model.CanManageImages)
            new ImageAssetsWindow(model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    // ---- Mouth overlays toolbar ----
    /// <summary>The same Image Assets library as the Layers toolbar, opened on the selected shape's image; "Use for mouth" puts a choice in the draft.</summary>
    void MouthImagesClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanManageImages: true } model) return;
        var window = new ImageAssetsWindow(model, model.MouthEditorImageId, model.CanEditMouthOverlays ? model.MouthEditorShape : null) { Owner = Window.GetWindow(this) };
        window.ShowDialog();
        if (window.ChosenMouthImage is { } id) model.ChooseMouthImage(id);
    }
    void ImportMouthClick(object sender, RoutedEventArgs e) => ShowMouthImport(Model?.MouthEditorShape);
    void ImportMouthSetClick(object sender, RoutedEventArgs e) => ShowMouthImport(null);
    void ShowMouthImport(CharacterRuntime.Acs.MouthShape? shape)
    {
        if (Model is not { CanImportMouthOverlays: true } model) return;
        var window = new MouthOverlayImportWindow(model, shape) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true && model.PreviewMouthShapeCommand.CanExecute(null)) model.PreviewMouthShapeCommand.Execute(null);
    }
    void MouthPixelsClick(object sender, RoutedEventArgs e)
    {
        if (Model?.CreateMouthImagePixelSession() is { } session)
            new PixelEditorWindow(session) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    void CopyMouthSetClick(object sender, RoutedEventArgs e) => Model?.CopyMouthOverlaySet();
    async void PasteMouthSetClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanPasteMouthSet: true, MouthClipboard: { } set } model) return;
        var review = model.ReviewMouthSetTargets(set, [model.SelectedFrameIndex], CharacterStudio.Core.MouthOverlayApplyMode.Replace, 0, 0).FirstOrDefault();
        bool sameFrame = set.Animation == model.SelectedAnimationIndex && set.Frame == model.SelectedFrameIndex;
        if (review is { Editable: true } && (review.ExistingDiffers || !review.SameGeometry && !sameFrame))
        {
            string text = (review.ExistingDiffers ? $"This frame already has {review.ExistingShapes} overlay(s); they will be replaced.\n" : "")
                + (!review.SameGeometry && !sameFrame ? "This frame's layers or offsets differ from the copied frame, so the copied positions may not fit this pose.\n" : "")
                + "\nPaste the overlay set? (One Undo step.)";
            if (MessageBox.Show(Window.GetWindow(this), text, "Paste mouth overlay set", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        }
        await model.PasteMouthOverlaySetAsync();
    }
    void ApplyMouthSetClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanApplyMouthSetToFrames: true } model || model.MouthSetForApplication is not { } set) return;
        var scope = model.TimelineSelection.Length > 1 ? MouthTargetScope.SelectedFrames : MouthTargetScope.NextFrame;
        new MouthOverlayApplyWindow(model, set, scope) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    async void ClearMouthSetClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { CanClearMouthSet: true } model) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Remove all {model.DefinedMouthShapeCount} mouth overlays from this frame? The images stay in the library. (One Undo step.)",
            "Clear mouth overlays", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await model.ClearMouthOverlaySetAsync();
    }
    async void ShiftMouthSetClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model || (sender as FrameworkElement)?.Tag is not string tag) return;
        var parts = tag.Split(','); int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        await model.ShiftMouthOverlaySetAsync(int.Parse(parts[0]) * step, int.Parse(parts[1]) * step);
    }

    void PixelEditorClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is CharacterEditorViewModel model && model.CreatePixelEditorSession() is { } session)
            new PixelEditorWindow(session) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
