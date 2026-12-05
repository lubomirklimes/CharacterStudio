using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

// Playback testing panel. Request/sequence/PCM/mouth state lives in the shell session partials
// (Features/Playback/*Playback.cs) because it drives the shared render loop; this view only routes gestures.
public partial class PlaybackView : UserControl
{
    Point dragStart;
    RequestStep? dragStep;
    CharacterEditorViewModel? observed;
    ListCollectionView? pickerView;
    bool syncingPicker;
    public PlaybackView()
    {
        InitializeComponent();
        // Keep the newest history entry visible as events arrive.
        ((System.Collections.Specialized.INotifyCollectionChanged)HistoryList.Items).CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && HistoryList.Items.Count > 0)
                HistoryList.ScrollIntoView(HistoryList.Items[^1]);
        };
        DataContextChanged += (_, _) => Observe(DataContext as CharacterEditorViewModel);
        // The editable ComboBox marks Enter/Escape handled during tunneling, so listen to handled events too.
        RequestPicker.AddHandler(PreviewKeyDownEvent, new KeyEventHandler(RequestPickerKeyDown), true);
        Loaded += (_, _) =>
        {
            Observe(DataContext as CharacterEditorViewModel);
            if (RequestPicker.Template.FindName("PART_EditableTextBox", RequestPicker) is TextBox box) { box.TextChanged -= RequestPickerTextChanged; box.TextChanged += RequestPickerTextChanged; }
        };
    }
    CharacterEditorViewModel? Model => DataContext as CharacterEditorViewModel;

    // ---- Animation picker: alphabetical, editable, live case-insensitive substring filter. The ACS order is untouched. ----
    void Observe(CharacterEditorViewModel? model)
    {
        if (ReferenceEquals(observed, model)) return;
        if (observed != null) observed.PropertyChanged -= ModelChanged;
        observed = model;
        if (observed != null) { observed.PropertyChanged += ModelChanged; RebuildPicker(); }
    }
    void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CharacterEditorViewModel.AnimationNames)) RebuildPicker();
        else if (e.PropertyName == nameof(CharacterEditorViewModel.RequestAnimationIndex)) ShowPickerTarget();
    }
    void RebuildPicker()
    {
        if (observed == null) return;
        pickerView = new ListCollectionView(observed.AnimationNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList());
        syncingPicker = true;
        try { RequestPicker.ItemsSource = pickerView; } finally { syncingPicker = false; }
        ShowPickerTarget();
    }
    /// <summary>Shows the current request target and clears any filter.</summary>
    void ShowPickerTarget()
    {
        if (observed == null || pickerView == null) return;
        syncingPicker = true;
        try
        {
            pickerView.Filter = null;
            string? name = observed.AnimationNames.ElementAtOrDefault(observed.RequestAnimationIndex);
            RequestPicker.SelectedItem = name;
            RequestPicker.Text = name ?? "";
        }
        finally { syncingPicker = false; }
    }
    void RequestPickerTextChanged(object sender, TextChangedEventArgs e)
    {
        if (syncingPicker || pickerView == null) return;
        string text = RequestPicker.Text;
        // Selecting an item also changes the text; only typed text filters.
        if (RequestPicker.SelectedItem is string selected && selected.Equals(text, StringComparison.Ordinal)) return;
        var box = sender as TextBox; int caret = box?.CaretIndex ?? text.Length;
        syncingPicker = true;
        try
        {
            pickerView.Filter = text.Length == 0 ? null : o => ((string)o).Contains(text, StringComparison.OrdinalIgnoreCase);
            RequestPicker.SelectedItem = null; RequestPicker.Text = text;
            if (box != null) box.CaretIndex = Math.Min(caret, text.Length);
        }
        finally { syncingPicker = false; }
        RequestPicker.IsDropDownOpen = !pickerView.IsEmpty;
        // Opening the drop-down selects all editable text; restore the caret so typing continues the filter.
        if (box != null) { box.SelectionLength = 0; box.CaretIndex = Math.Min(caret, box.Text.Length); }
    }
    void RequestPickerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingPicker || observed == null || RequestPicker.SelectedItem is not string name) return;
        int index = Array.IndexOf(observed.AnimationNames, name);
        if (index >= 0) observed.RequestAnimationIndex = index;
    }
    void RequestPickerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && pickerView != null && observed != null)
        {
            // Enter accepts the highlighted item when it matches the text, else an exact match, else the first filtered animation.
            string? choice = RequestPicker.SelectedItem as string;
            if (choice == null || !choice.Equals(RequestPicker.Text, StringComparison.OrdinalIgnoreCase))
                choice = pickerView.Cast<string>().FirstOrDefault(n => n.Equals(RequestPicker.Text, StringComparison.OrdinalIgnoreCase)) ?? pickerView.Cast<string>().FirstOrDefault();
            if (choice != null)
            {
                int index = Array.IndexOf(observed.AnimationNames, choice);
                if (index >= 0) observed.RequestAnimationIndex = index;
                RequestPicker.IsDropDownOpen = false; ShowPickerTarget(); e.Handled = true;
            }
        }
        else if (e.Key == Key.Escape) { RequestPicker.IsDropDownOpen = false; ShowPickerTarget(); }
    }
    void RequestPickerClosed(object? sender, EventArgs e) { if (RequestPicker.SelectedItem == null) ShowPickerTarget(); else if (pickerView?.Filter != null) ShowPickerTarget(); }
    void RequestPickerLostFocus(object sender, KeyboardFocusChangedEventArgs e) { if (!RequestPicker.IsKeyboardFocusWithin && !RequestPicker.IsDropDownOpen) ShowPickerTarget(); }

    // ---- Drag-and-drop reordering of the configured sequence, mapped onto the same MoveSequenceStep used by the toolbar. ----
    void SequencePointerDown(object sender, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(SequenceList);
        dragStep = (ItemsControl.ContainerFromElement(SequenceList, (DependencyObject)e.OriginalSource) as ListBoxItem)?.DataContext as RequestStep;
    }
    void SequencePointerMove(object sender, MouseEventArgs e)
    {
        if (dragStep == null || e.LeftButton != MouseButtonState.Pressed || Model is not { CanEditSequenceSteps: true }) return;
        var delta = e.GetPosition(SequenceList) - dragStart;
        if (Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        var step = dragStep; dragStep = null;
        DragDrop.DoDragDrop(SequenceList, new DataObject(typeof(RequestStep), step), DragDropEffects.Move);
    }
    void SequenceDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(RequestStep)) && Model is { CanEditSequenceSteps: true } ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }
    void SequenceDrop(object sender, DragEventArgs e)
    {
        if (Model is not { } model || e.Data.GetData(typeof(RequestStep)) is not RequestStep step) return;
        int from = model.RequestSequence.IndexOf(step);
        int to = ItemsControl.ContainerFromElement(SequenceList, (DependencyObject)e.OriginalSource) is ListBoxItem target
            ? SequenceList.ItemContainerGenerator.IndexFromContainer(target) : model.RequestSequence.Count - 1;
        model.MoveSequenceStep(from, to);
        e.Handled = true;
    }

    // ---- Lip-sync: a pose button shows that shape immediately using the existing manual-pose command. ----
    void MouthPoseClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model || (sender as FrameworkElement)?.Tag is not MouthShape shape) return;
        model.SelectedMouthShape = shape;
        if (model.MouthCommand.CanExecute(null)) model.MouthCommand.Execute(null);
    }

    // Links into the editor sections: the inspector that hosts this panel selects the tab and reveals the section.
    void EditFrameControlsClick(object sender, RoutedEventArgs e) => EditorNavigation.RequestSection(this, EditorSection.Transitions);
    void EditReturnClick(object sender, RoutedEventArgs e) => EditorNavigation.RequestSection(this, EditorSection.AnimationReturn);
    void EditMouthOverlaysClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        model.PrepareMouthOverlayNavigation();
        EditorNavigation.RequestSection(this, EditorSection.MouthOverlays);
    }
}
