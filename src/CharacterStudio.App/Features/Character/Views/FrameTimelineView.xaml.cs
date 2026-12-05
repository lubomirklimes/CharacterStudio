using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CharacterStudio.App;

/// <summary>The source frame timeline: multi-selection kept in sync with the view model, drag and drop reordering of the selected
/// frames, duration drag on each card's right edge, and the batch duration field. All edits go through the view model.</summary>
public partial class FrameTimelineView : UserControl
{
    const string FramesFormat = "CharacterStudio.Frames";
    CharacterEditorViewModel? observed;
    bool syncingTimeline, refreshQueued;
    Point timelineDown;
    EditorFrameRow? dragFrame;
    ListBoxItem? dropTarget;
    int durationFrame = -1, durationStart;
    double durationDelta;

    public FrameTimelineView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Observe(DataContext as CharacterEditorViewModel);
        Loaded += (_, _) => { Observe(DataContext as CharacterEditorViewModel); RefreshSelection(); };
        SourceTimeline.Loaded += (_, _) => RefreshSelection();
        SourceTimeline.PreviewMouseLeftButtonDown += TimelineMouseDown;
        SourceTimeline.PreviewMouseMove += TimelineMouseMove;
        SourceTimeline.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (dragFrame != null && Keyboard.Modifiers == ModifierKeys.None && SourceTimeline.SelectedItems.Count > 1)
            { SourceTimeline.SelectedItems.Clear(); SourceTimeline.SelectedItems.Add(dragFrame); }
            dragFrame = null;
        };
        SourceTimeline.DragOver += TimelineDragOver; SourceTimeline.Drop += TimelineDrop;
        SourceTimeline.DragLeave += (_, _) => ClearDropTarget();
        SourceTimeline.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(SourceTimeline, e.OriginalSource as DependencyObject) is ListBoxItem item && !item.IsSelected)
            { SourceTimeline.SelectedItems.Clear(); item.IsSelected = true; }
        };
        Unloaded += (_, _) => Observe(null);
    }

    CharacterEditorViewModel? ActiveEditor => DataContext as CharacterEditorViewModel;

    /// <summary>A duration boundary is being dragged (the canvas does not start zoom or pan gestures meanwhile).</summary>
    internal bool IsDurationDragging => durationFrame >= 0;

    // ---------------------------------------------------------------- selection sync

    void Observe(CharacterEditorViewModel? next)
    {
        if (ReferenceEquals(observed, next)) return;
        if (observed != null) observed.PropertyChanged -= OnEditorPropertyChanged;
        observed = next;
        if (observed != null) { observed.PropertyChanged += OnEditorPropertyChanged; RefreshSelection(); }
    }

    void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CharacterEditorViewModel.FrameRows) or nameof(CharacterEditorViewModel.SelectedFrameIndex) or nameof(CharacterEditorViewModel.SelectedFrameRow)
            or nameof(CharacterEditorViewModel.TimelineSelection)) RefreshSelection();
    }

    /// <summary>Selector can clear its visual selection after an ItemsSource replacement even when its bound row/index did not change:
    /// repair after data binding settles.</summary>
    void RefreshSelection()
    {
        if (refreshQueued) return; refreshQueued = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            refreshQueued = false; var active = observed;
            if (active == null || !ReferenceEquals(active, DataContext)) return;
            if (!ReferenceEquals(SourceTimeline.DataContext, active) || SourceTimeline.Items.Count != active.FrameRows.Length) return;
            var wanted = active.TimelineSelection.DefaultIfEmpty(active.SelectedFrameIndex).Where(i => i >= 0 && i < active.FrameRows.Length).ToArray();
            if (!SourceTimeline.SelectedItems.OfType<EditorFrameRow>().Select(f => f.Index).Order().SequenceEqual(wanted.Order()))
            {
                syncingTimeline = true;
                try
                {
                    SourceTimeline.SelectedItems.Clear();
                    foreach (int index in wanted) SourceTimeline.SelectedItems.Add(active.FrameRows[index]);
                }
                finally { syncingTimeline = false; }
            }
            if (active.SelectedFrameRow is { } row) SourceTimeline.ScrollIntoView(row);
        }));
    }

    void TimelineSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingTimeline || ActiveEditor is not { } vm || vm.FrameRows.Length != SourceTimeline.Items.Count) return;
        if (SourceTimeline.SelectedItems.Count == 0) return;
        int lead = e.AddedItems.OfType<EditorFrameRow>().LastOrDefault()?.Index ?? SourceTimeline.SelectedItems.OfType<EditorFrameRow>().Last().Index;
        vm.SetTimelineSelection(SourceTimeline.SelectedItems.OfType<EditorFrameRow>().Select(f => f.Index), lead);
    }

    void BatchDurationClick(object sender, RoutedEventArgs e) => ActiveEditor?.ApplyBatchDuration();

    // ---------------------------------------------------------------- drag and drop reordering

    void TimelineMouseDown(object sender, MouseButtonEventArgs e)
    {
        dragFrame = null;
        if (FindParent<Thumb>(e.OriginalSource as DependencyObject) != null) return;
        if (ItemsControl.ContainerFromElement(SourceTimeline, e.OriginalSource as DependencyObject) is not ListBoxItem item || item.DataContext is not EditorFrameRow row) return;
        timelineDown = e.GetPosition(SourceTimeline); dragFrame = row;
        // Keep the group intact until click-up, so a drag of a selected card moves the group.
        if (item.IsSelected && Keyboard.Modifiers == ModifierKeys.None) { item.Focus(); e.Handled = true; }
    }

    static T? FindParent<T>(DependencyObject? value) where T : DependencyObject
    {
        while (value != null) { if (value is T found) return found; value = VisualTreeHelper.GetParent(value); }
        return null;
    }

    void TimelineMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragFrame == null || ActiveEditor?.CanTimelineEdit != true) return;
        Point now = e.GetPosition(SourceTimeline);
        if (Math.Abs(now.X - timelineDown.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - timelineDown.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragFrame = null;
        try { DragDrop.DoDragDrop(SourceTimeline, new DataObject(FramesFormat, SourceTimeline), DragDropEffects.Move); } finally { ClearDropTarget(); }
    }

    void ClearDropTarget()
    {
        if (dropTarget == null) return;
        dropTarget.ClearValue(BorderBrushProperty); dropTarget.ClearValue(BorderThicknessProperty); dropTarget = null;
    }

    void TimelineDragOver(object sender, DragEventArgs e)
    {
        ClearDropTarget(); e.Effects = DragDropEffects.None; e.Handled = true;
        if (!ReferenceEquals(e.Data.GetData(FramesFormat), SourceTimeline) || ActiveEditor?.CanTimelineEdit != true) return;
        if (ItemsControl.ContainerFromElement(SourceTimeline, e.OriginalSource as DependencyObject) is ListBoxItem item)
        {
            dropTarget = item; bool after = e.GetPosition(item).X > item.ActualWidth / 2;
            item.BorderBrush = (Brush)FindResource("AccentBrush"); item.BorderThickness = after ? new(0, 0, 3, 0) : new(3, 0, 0, 0);
        }
        e.Effects = DragDropEffects.Move;
    }

    async void TimelineDrop(object sender, DragEventArgs e)
    {
        if (!ReferenceEquals(e.Data.GetData(FramesFormat), SourceTimeline) || ActiveEditor is not { } vm) return;
        // DragLeave can clear the insertion marker immediately before Drop. Resolve the final hit afresh.
        var hit = SourceTimeline.InputHitTest(e.GetPosition(SourceTimeline)) as DependencyObject;
        var item = hit == null ? null : ItemsControl.ContainerFromElement(SourceTimeline, hit) as ListBoxItem;
        int boundary = item?.DataContext is EditorFrameRow row ? row.Index + (e.GetPosition(item).X > item.ActualWidth / 2 ? 1 : 0) : vm.FrameRows.Length;
        ClearDropTarget(); e.Handled = true; await vm.MoveTimelineFramesAsync(boundary);
    }

    // ---------------------------------------------------------------- duration drag (2 px = 10 ms)

    void DurationDragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is not Thumb { DataContext: EditorFrameRow row } || ActiveEditor?.CanTimelineEdit != true) return;
        ActiveEditor.SetTimelineSelection([row.Index], row.Index);
        durationFrame = row.Index; durationStart = row.Ticks; durationDelta = 0;
    }

    void DurationDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (durationFrame < 0) return; durationDelta += e.HorizontalChange;
        int ticks = Math.Clamp(durationStart + (int)Math.Round(durationDelta / 2), 0, 65535);
        ActiveEditor?.ShowDurationFeedback(ticks);
        if (sender is Thumb thumb)
        {
            thumb.ToolTip = $"{ticks} ticks · {ticks * 10} ms"; ToolTipService.SetIsEnabled(thumb, true);
            if (thumb.Parent is Grid card) card.Width = Math.Clamp(64 + ticks * 2, 88, 320);
        }
    }

    void DurationDragCompleted(object sender, DragCompletedEventArgs e)
    {
        int frame = durationFrame; durationFrame = -1;
        if (sender is Thumb thumb)
        {
            if (thumb.Parent is Grid card) card.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(EditorFrameRow.TimelineWidth)));
            thumb.ToolTip = "Drag duration boundary · 2 px = 10 ms";
        }
        if (frame >= 0 && !e.Canceled) ActiveEditor?.ApplyTimelineDuration([frame], Math.Clamp(durationStart + (int)Math.Round(durationDelta / 2), 0, 65535));
    }
}
