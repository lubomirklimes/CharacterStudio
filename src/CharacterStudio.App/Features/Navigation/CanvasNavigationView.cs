using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>
/// Canvas navigation of the Character Preview (Preview, every Edit tab and read-only ACS Inspect; both side-by-side viewports):
/// mouse wheel scrolls vertically, Shift + wheel horizontally, Ctrl + wheel zooms around the canvas point under the pointer, and a
/// middle-button drag pans with any tool. Zoom changes from the toolbar or keyboard keep the viewport center in place. Navigation
/// only moves scroll offsets and the view model's single <see cref="MainWindowViewModel.Zoom"/>; it never reaches a tool, the
/// selection, the project or the history.
/// </summary>
public partial class MainWindow
{
    readonly CanvasNavigation.WheelAccumulator zoomWheel = new();
    bool panning;
    ScrollViewer? panViewport;
    Point panStart;
    double panStartX, panStartY;
    Cursor? cursorBeforePan;
    bool startingPan;
    /// <summary>The zoom the viewports are laid out for (the previous value while a change is being applied).</summary>
    int laidOutZoom;
    /// <summary>Set by Ctrl + wheel just before it changes the zoom: the viewport, the pointer in it and the canvas point under it.</summary>
    (ScrollViewer Viewport, Point Cursor, Point Canvas)? pendingZoomAnchor;
    /// <summary>Offsets requested since the last layout pass. ScrollViewer applies ScrollTo… at the next layout, so a burst of wheel
    /// events between two passes must build on the requested offset, not on the stale one (otherwise fast wheel notches are lost).</summary>
    readonly Dictionary<ScrollViewer, (double? X, double? Y)> requestedOffsets = [];

    internal bool IsPanning => panning;
    /// <summary>A pointer gesture owns the mouse (stroke, selection or transform drag, layer or mouth drag, pan): no zoom meanwhile.</summary>
    bool PointerGestureActive => compareDragging || layerDragging || mouthDragging || panning || durationFrame >= 0;

    void InitializeCanvasNavigation()
    {
        foreach (var viewport in new[] { PreviewViewport, ReferenceViewport })
        {
            // Preview (tunneling) handlers run before the ScrollViewer's own wheel handling and before the tool canvases see a
            // middle button; marking the event handled is what keeps a notch from scrolling twice.
            viewport.PreviewMouseWheel += CanvasMouseWheel;
            viewport.PreviewMouseDown += PanMouseDown;
            viewport.PreviewMouseMove += PanMouseMove;
            viewport.PreviewMouseUp += PanMouseUp;
            // Capture lost to something else (another window, a dialog, a system gesture) ends the pan where it is.
            viewport.LostMouseCapture += (_, _) => { if (!startingPan) EndPan(cancel: false); };
        }
        LayoutUpdated += (_, _) => requestedOffsets.Clear();
        PreviewKeyDown += NavigationKeyDown;
        Deactivated += (_, _) => EndPan(cancel: false);
        laidOutZoom = model.Zoom;
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainWindowViewModel old) old.PropertyChanged -= OnNavigationPropertyChanged;
            if (e.NewValue is MainWindowViewModel next) { next.PropertyChanged += OnNavigationPropertyChanged; laidOutZoom = next.Zoom; }
        };
        model.PropertyChanged += OnNavigationPropertyChanged;
        InputBindings.Add(new KeyBinding(model.ZoomInCommand, Key.OemPlus, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(model.ZoomInCommand, Key.Add, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(model.ZoomOutCommand, Key.OemMinus, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(model.ZoomOutCommand, Key.Subtract, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(model.ActualSizeCommand, Key.D0, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(model.ActualSizeCommand, Key.NumPad0, ModifierKeys.Control));
    }

    FrameworkElement SurfaceOf(ScrollViewer viewport) => ReferenceEquals(viewport, ReferenceViewport) ? ReferenceSurface : CharacterSurface;

    // ---------------------------------------------------------------- wheel

    void CanvasMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Only the two canvas viewports subscribe, so the wheel over the palette, timeline, sliders, combo boxes or the Diagnostics list
        // keeps its own behavior. The viewports host no scrollable controls of their own.
        if (sender is not ScrollViewer viewport) return;
        HandleCanvasWheel(viewport, e.Delta, Keyboard.Modifiers, e.GetPosition(viewport));
        e.Handled = true;
    }

    /// <summary>One wheel event over a canvas viewport (test entry point: the modifiers and pointer are explicit).</summary>
    internal CanvasWheelAction HandleCanvasWheel(ScrollViewer viewport, int delta, ModifierKeys modifiers, Point pointer)
    {
        var action = CanvasNavigation.Classify(modifiers);
        if (action != CanvasWheelAction.Zoom) zoomWheel.Reset();
        switch (action)
        {
            case CanvasWheelAction.ScrollVertical:
                ScrollTo(viewport, null, CanvasNavigation.ClampOffset(OffsetY(viewport) + CanvasNavigation.ScrollDistance(delta, SystemParameters.WheelScrollLines), viewport.ExtentHeight, viewport.ViewportHeight));
                break;
            case CanvasWheelAction.ScrollHorizontal:
                ScrollTo(viewport, CanvasNavigation.ClampOffset(OffsetX(viewport) + CanvasNavigation.ScrollDistance(delta, SystemParameters.WheelScrollLines), viewport.ExtentWidth, viewport.ViewportWidth), null);
                break;
            case CanvasWheelAction.Zoom:
                if (ActiveEditor is not { } vm || PointerGestureActive) { zoomWheel.Reset(); break; }
                int notches = zoomWheel.Add(delta); if (notches == 0) break;
                ZoomAtPointer(viewport, pointer, CanvasNavigation.Step(vm.Zoom, notches));
                break;
        }
        return action;
    }

    double OffsetX(ScrollViewer v) => requestedOffsets.TryGetValue(v, out var r) && r.X is { } x ? x : v.HorizontalOffset;
    double OffsetY(ScrollViewer v) => requestedOffsets.TryGetValue(v, out var r) && r.Y is { } y ? y : v.VerticalOffset;

    void ScrollTo(ScrollViewer v, double? x, double? y)
    {
        requestedOffsets.TryGetValue(v, out var r);
        if (x is { } nx) { v.ScrollToHorizontalOffset(nx); r.X = nx; }
        if (y is { } ny) { v.ScrollToVerticalOffset(ny); r.Y = ny; }
        requestedOffsets[v] = r;
    }

    /// <summary>Changes the zoom so the canvas point under <paramref name="pointer"/> stays under it (as far as the scroll range allows).</summary>
    internal void ZoomAtPointer(ScrollViewer viewport, Point pointer, int zoom)
    {
        if (ActiveEditor is not { } vm || zoom == vm.Zoom || !CanvasNavigation.IsValidZoom(zoom)) return;
        // Apply scroll requests of this frame first, so the canvas point is read from the layout the offsets describe.
        if (requestedOffsets.ContainsKey(viewport)) viewport.UpdateLayout();
        var surface = SurfaceOf(viewport); var local = viewport.TranslatePoint(pointer, surface);
        pendingZoomAnchor = (viewport, pointer, new(local.X / vm.Zoom, local.Y / vm.Zoom));
        try { vm.Zoom = zoom; }
        finally { pendingZoomAnchor = null; }
    }

    // ---------------------------------------------------------------- zoom anchoring

    void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.Zoom) || sender is not MainWindowViewModel vm || !ReferenceEquals(vm, ActiveEditor)) return;
        int previous = laidOutZoom; laidOutZoom = vm.Zoom;
        if (!IsLoaded || previous <= 0) return;
        // Anchor: the pointer (Ctrl + wheel) or the center of the main viewport (toolbar, slider, keyboard). The canvas point is read
        // from the layout of the previous zoom, which is still in place: the surface size bindings have not been applied yet.
        var (viewport, cursor, canvas) = pendingZoomAnchor ?? CenterAnchor(PreviewViewport, previous);
        // Apply the new surface size now and lay out once, so the offsets below are set before anything is rendered at the new zoom.
        foreach (var surface in new[] { CharacterSurface, ReferenceSurface })
        {
            BindingOperations.GetBindingExpression(surface, WidthProperty)?.UpdateTarget();
            BindingOperations.GetBindingExpression(surface, HeightProperty)?.UpdateTarget();
        }
        CompareViewports.UpdateLayout();
        var origin = SurfaceOf(viewport).TranslatePoint(new Point(), viewport);
        double x = CanvasNavigation.AnchoredOffset(origin.X + viewport.HorizontalOffset, canvas.X, vm.Zoom, cursor.X, viewport.ExtentWidth, viewport.ViewportWidth);
        double y = CanvasNavigation.AnchoredOffset(origin.Y + viewport.VerticalOffset, canvas.Y, vm.Zoom, cursor.Y, viewport.ExtentHeight, viewport.ViewportHeight);
        ScrollTo(viewport, x, y);
        // Side by side: both viewports have the same layout; set the partner explicitly instead of waiting for ScrollChanged.
        if (vm.IsSideBySide) ScrollTo(ReferenceEquals(viewport, PreviewViewport) ? ReferenceViewport : PreviewViewport, x, y);
    }

    (ScrollViewer, Point, Point) CenterAnchor(ScrollViewer viewport, int zoom)
    {
        var center = new Point(viewport.ViewportWidth / 2, viewport.ViewportHeight / 2);
        // Scroll requests not laid out yet move the content by (requested − current); the layout itself is still that of the old zoom.
        var local = viewport.TranslatePoint(center + new Vector(OffsetX(viewport) - viewport.HorizontalOffset, OffsetY(viewport) - viewport.VerticalOffset), CharacterSurface);
        return (viewport, center, new(local.X / zoom, local.Y / zoom));
    }

    /// <summary>Canvas coordinate (canvas pixels, sub-pixel) displayed at a viewport position.</summary>
    internal Point CanvasPointAt(ScrollViewer viewport, Point pointer)
    {
        var local = viewport.TranslatePoint(pointer, SurfaceOf(viewport)); double z = Math.Max(1, ActiveEditor?.Zoom ?? 1);
        return new(local.X / z, local.Y / z);
    }

    // ---------------------------------------------------------------- middle-button pan

    void PanMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (panning) { e.Handled = true; return; } // other buttons do nothing while panning
        if (e.ChangedButton != MouseButton.Middle || sender is not ScrollViewer viewport) return;
        e.Handled = BeginPan(viewport, e.GetPosition(viewport));
    }

    /// <summary>Starts a pan unless another pointer gesture owns the mouse. The active tool is not changed or notified.</summary>
    internal bool BeginPan(ScrollViewer viewport, Point pointer)
    {
        if (panning) return true;
        if (compareDragging || layerDragging || mouthDragging || durationFrame >= 0 || (Mouse.Captured is { } captured && !ReferenceEquals(captured, viewport))) return false;
        panning = true; panViewport = viewport; panStart = pointer; panStartX = OffsetX(viewport); panStartY = OffsetY(viewport); zoomWheel.Reset();
        cursorBeforePan = Mouse.OverrideCursor; Mouse.OverrideCursor = Cursors.ScrollAll;
        // Capture keeps the pan alive outside the viewport. Without it (no active mouse source) the pan still follows moves over the
        // viewport and ends on the first move that finds the middle button released.
        startingPan = true;
        try { viewport.CaptureMouse(); } finally { startingPan = false; }
        return true;
    }

    void PanMouseMove(object sender, MouseEventArgs e)
    {
        if (!panning || panViewport is not { } viewport) return;
        // Without capture a release outside the viewport is never seen: the next move with the button up ends the pan. With capture the
        // release always arrives (or capture is lost), and synthetic moves raised by capture or layout changes are ignored.
        if (e.MiddleButton != MouseButtonState.Pressed && !viewport.IsMouseCaptured) { EndPan(cancel: false); return; }
        UpdatePan(e.GetPosition(viewport)); e.Handled = true;
    }

    internal void UpdatePan(Point pointer)
    {
        if (!panning || panViewport is not { } viewport) return;
        ScrollTo(viewport, CanvasNavigation.PanOffset(panStartX, panStart.X, pointer.X, viewport.ExtentWidth, viewport.ViewportWidth),
            CanvasNavigation.PanOffset(panStartY, panStart.Y, pointer.Y, viewport.ExtentHeight, viewport.ViewportHeight));
    }

    void PanMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!panning) return;
        if (e.ChangedButton == MouseButton.Middle) EndPan(cancel: false);
        e.Handled = true;
    }

    /// <summary>Ends a pan (button released, capture lost, window deactivated) or cancels it (Escape: back to the starting offsets).</summary>
    internal void EndPan(bool cancel)
    {
        if (!panning) return;
        panning = false; var viewport = panViewport; panViewport = null;
        Mouse.OverrideCursor = cursorBeforePan; cursorBeforePan = null;
        if (viewport == null) return;
        if (cancel) ScrollTo(viewport, panStartX, panStartY);
        if (ReferenceEquals(Mouse.Captured, viewport)) viewport.ReleaseMouseCapture();
    }

    void NavigationKeyDown(object sender, KeyEventArgs e)
    {
        if (panning && e.Key == Key.Escape) { EndPan(cancel: true); e.Handled = true; }
    }
}
