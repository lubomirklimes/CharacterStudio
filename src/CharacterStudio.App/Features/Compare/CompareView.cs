using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>Edit-workspace view plumbing: canvas pointer input (converted to sub-pixel canvas coordinates), overlays (selection and its
/// handles, transform guides and handles, reference placement, brush footprint), keyboard shortcuts, synchronized side-by-side scrolling
/// and zoom helpers. All state and calculations live in the view model; this only converts positions and draws outlines.</summary>
public partial class MainWindow
{
    bool compareDragging, syncingScroll;
    Point? hoverCanvas;
    readonly Dictionary<(int, BrushShape), Geometry> footprints = [];
    /// <summary>Handles are this many screen pixels wide at every zoom.</summary>
    const double HandleSize = 8;

    void InitializeCompareView()
    {
        CompareCanvas.MouseLeftButtonDown += CompareMouseDown;
        CompareCanvas.MouseMove += CompareMouseMove;
        CompareCanvas.MouseLeftButtonUp += CompareMouseUp;
        CompareCanvas.MouseLeave += (_, _) => { hoverCanvas = null; DrawCompareOverlay(); };
        // B5: the hovered pixel goes to the status bar (both canvases: the tool canvas and the layer canvas of Move layer).
        CharacterSurface.PreviewMouseMove += (_, e) =>
        {
            if (ActiveEditor is not { EditMode: true } vm) return;
            var p = e.GetPosition(CharacterSurface); double zoom = Math.Max(1, vm.Zoom); var (x, y) = CanvasPixel(new(p.X / zoom, p.Y / zoom)); vm.UpdateCanvasCursor(x, y);
        };
        CharacterSurface.MouseLeave += (_, _) => ActiveEditor?.ClearCanvasCursor();
        CompareCanvas.LostMouseCapture += (_, _) => { if (compareDragging) { compareDragging = false; ActiveEditor?.CancelCanvasPointer(); DrawCompareOverlay(); } };
        CompareCanvas.PreviewKeyDown += CompareKeyDown;
        PreviewViewport.ScrollChanged += (_, e) => SyncScroll(PreviewViewport, ReferenceViewport);
        ReferenceViewport.ScrollChanged += (_, e) => SyncScroll(ReferenceViewport, PreviewViewport);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainWindowViewModel old) old.PropertyChanged -= OnComparePropertyChanged;
            if (e.NewValue is MainWindowViewModel next) next.PropertyChanged += OnComparePropertyChanged;
        };
        if (ActiveEditor is { } vm) vm.PropertyChanged += OnComparePropertyChanged;
        PreviewKeyDown += WorkspaceKeyDown;
        model.BulkRepairReviewRequested += rows => new BulkRepairWindow(model, rows) { Owner = this }.ShowDialog();
        model.BulkReviewRequested += (review, rows) => new BulkRepairWindow(model, rows, review) { Owner = this }.ShowDialog();
        model.DiagnosticsPanelRequested += () => DetailsTabs.SelectedItem = DiagnosticsResultsTab;
        model.DiagnosticProfileEditorRequested += () => new DiagnosticProfileWindow(model) { Owner = this }.ShowDialog();
        model.ConfirmPrompt = text => Task.FromResult(MessageBox.Show(this, text, "CharacterStudio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        model.NamePrompt = (title, initial) =>
        {
            var dialog = new AnimationNameDialog(new(title, initial, "Save", name => string.IsNullOrWhiteSpace(name) ? "Enter a name." : name.Trim().Length > 80 ? "Use at most 80 characters." : null)) { Owner = this };
            return Task.FromResult(dialog.ShowDialog() == true ? dialog.AcceptedName : null);
        };
    }

    void OnComparePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.IsSideBySide):
                ReferenceViewportColumn.Width = ActiveEditor?.IsSideBySide == true ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                if (ActiveEditor?.IsSideBySide == true) Dispatcher.BeginInvoke(() => SyncScroll(PreviewViewport, ReferenceViewport), System.Windows.Threading.DispatcherPriority.Loaded);
                break;
            case nameof(MainWindowViewModel.Selection) or nameof(MainWindowViewModel.SelectionText) or nameof(MainWindowViewModel.GestureRectangle)
                or nameof(MainWindowViewModel.CompareBounds) or nameof(MainWindowViewModel.Zoom) or nameof(MainWindowViewModel.IsCompareVisible) or nameof(MainWindowViewModel.EditMode)
                or nameof(MainWindowViewModel.CompareImage) or nameof(MainWindowViewModel.StrokePreview) or nameof(MainWindowViewModel.CloneSource)
                or nameof(MainWindowViewModel.TransformGuides) or nameof(MainWindowViewModel.CanvasTool) or nameof(MainWindowViewModel.ExternalBounds)
                or nameof(MainWindowViewModel.ExternalVisibleBounds) or nameof(MainWindowViewModel.IsReferenceDragging) or nameof(MainWindowViewModel.BrushSize) or nameof(MainWindowViewModel.BrushShape)
                or nameof(MainWindowViewModel.EditTab) or nameof(MainWindowViewModel.LassoPoints) or nameof(MainWindowViewModel.ShowSelectionOutline) or nameof(MainWindowViewModel.DiagnosticBounds) or nameof(MainWindowViewModel.DiagnosticMarkers):
                DrawCompareOverlay(); break;
        }
        if (e.PropertyName is nameof(MainWindowViewModel.EditMode) or nameof(MainWindowViewModel.CanvasTool) && ActiveEditor is { EditMode: true } vm)
            Dispatcher.BeginInvoke(() => { if (vm.IsMoveLayerTool) LayerCanvas.Focus(); else CompareCanvas.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Canvas coordinates (sub-pixel) of the pointer.</summary>
    Point CanvasPoint(MouseEventArgs e)
    {
        var vm = ActiveEditor!; var p = e.GetPosition(CompareCanvas); double zoom = Math.Max(1, vm.Zoom);
        return new(p.X / zoom, p.Y / zoom);
    }

    (int X, int Y) CanvasPixel(Point p)
    {
        var size = ActiveEditor?.LoadedCharacter; int w = size?.Width ?? 1, h = size?.Height ?? 1;
        return (Math.Clamp((int)Math.Floor(p.X), 0, w - 1), Math.Clamp((int)Math.Floor(p.Y), 0, h - 1));
    }

    double Tolerance => HandleSize / Math.Max(1, ActiveEditor?.Zoom ?? 1);

    void CompareMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ActiveEditor is not { } vm) return;
        CompareCanvas.Focus(); var p = CanvasPoint(e);
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0, alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (!vm.BeginCanvasPointer(p.X, p.Y, shift, alt, Tolerance)) { DrawCompareOverlay(); return; }
        compareDragging = true; CompareCanvas.CaptureMouse(); e.Handled = true; DrawCompareOverlay();
    }

    void CompareMouseMove(object sender, MouseEventArgs e)
    {
        if (ActiveEditor is not { } vm) return;
        var p = CanvasPoint(e); hoverCanvas = p;
        if (compareDragging) vm.UpdateCanvasPointer(p.X, p.Y);
        else CompareCanvas.Cursor = CursorFor(vm, p);
        DrawCompareOverlay();
    }

    void CompareMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!compareDragging || ActiveEditor is not { } vm) return;
        compareDragging = false; var p = CanvasPoint(e); CompareCanvas.ReleaseMouseCapture(); vm.EndCanvasPointer(p.X, p.Y); DrawCompareOverlay(); e.Handled = true;
    }

    Cursor CursorFor(MainWindowViewModel vm, Point p)
    {
        static Cursor Of(SelectionHandle h) => h switch
        {
            SelectionHandle.Move => Cursors.SizeAll, SelectionHandle.Left or SelectionHandle.Right => Cursors.SizeWE, SelectionHandle.Top or SelectionHandle.Bottom => Cursors.SizeNS,
            SelectionHandle.TopLeft or SelectionHandle.BottomRight => Cursors.SizeNWSE, SelectionHandle.TopRight or SelectionHandle.BottomLeft => Cursors.SizeNESW, _ => Cursors.Cross,
        };
        switch (vm.CanvasTool)
        {
            case CanvasTool.Rectangle: return Of(vm.HitTestSelection(p.X, p.Y, Tolerance));
            case CanvasTool.PlaceReference: return Of(vm.HitTestReference(p.X, p.Y, Tolerance));
            case CanvasTool.TransformHandles:
                return vm.HitTestTransform(p.X, p.Y, Tolerance) switch
                {
                    TransformHandle.Move => Cursors.SizeAll, TransformHandle.Pivot => Cursors.Hand, TransformHandle.ScaleTopLeft or TransformHandle.ScaleBottomRight => Cursors.SizeNWSE,
                    TransformHandle.ScaleTopRight or TransformHandle.ScaleBottomLeft => Cursors.SizeNESW, _ => Cursors.Arrow,
                };
            case CanvasTool.Eyedropper: return Cursors.Pen;
            default: return Cursors.Cross;
        }
    }

    void CompareKeyDown(object sender, KeyEventArgs e)
    {
        if (ActiveEditor is not { } vm) return;
        int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        (int, int)? move = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => null };
        switch (e.Key)
        {
            case Key.Escape:
                if (compareDragging) { compareDragging = false; CompareCanvas.ReleaseMouseCapture(); vm.CancelCanvasPointer(); }
                else if (vm.IsTransformTab) vm.EscapeTransform();
                else vm.CancelCanvasPointer();
                DrawCompareOverlay(); e.Handled = true; break;
            case Key.PageUp: if (vm.PreviousCompareFrameCommand.CanExecute(null)) vm.PreviousCompareFrameCommand.Execute(null); e.Handled = true; break;
            case Key.PageDown: if (vm.NextCompareFrameCommand.CanExecute(null)) vm.NextCompareFrameCommand.Execute(null); e.Handled = true; break;
        }
        if (move is { } m && !e.Handled)
        {
            if (vm.IsTransformTab && vm.IsTransformActive) { vm.TransformOffsetX += m.Item1; vm.TransformOffsetY += m.Item2; e.Handled = true; }
            else if (vm.IsPlaceReferenceTool) e.Handled = vm.NudgeReference(m.Item1, m.Item2);
            else e.Handled = vm.NudgeSelection(m.Item1, m.Item2);
        }
    }

    /// <summary>Tool shortcuts of the Edit workspace (never while typing in a text field): V M P B E I G L U (Shift+U), [ ], Ctrl+A, Ctrl+Shift+A.</summary>
    void WorkspaceKeyDown(object sender, KeyEventArgs e)
    {
        if (ActiveEditor is not { EditMode: true } vm || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or ComboBox || compareDragging) return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Control && e.Key == Key.A && (CompareCanvas.IsKeyboardFocused || LayerCanvas.IsKeyboardFocused)) { if (vm.SelectAllCommand.CanExecute(null)) vm.SelectAllCommand.Execute(null); e.Handled = true; return; }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.A) { if (vm.ClearSelectionCommand.CanExecute(null)) vm.ClearSelectionCommand.Execute(null); e.Handled = true; return; }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.I) { if (vm.InvertSelectionCommand.CanExecute(null)) vm.InvertSelectionCommand.Execute(null); e.Handled = true; return; }
        if (modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        if (e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets) { vm.StepBrushSize(e.Key == Key.OemCloseBrackets ? 1 : -1); e.Handled = true; DrawCompareOverlay(); return; }
        CanvasTool? tool = (e.Key, modifiers) switch
        {
            (Key.V, ModifierKeys.None) => CanvasTool.MoveLayer, (Key.M, ModifierKeys.None) => CanvasTool.Rectangle, (Key.P, ModifierKeys.None) => CanvasTool.Pencil,
            (Key.B, ModifierKeys.None) => CanvasTool.Brush, (Key.E, ModifierKeys.None) => CanvasTool.Eraser, (Key.I, ModifierKeys.None) => CanvasTool.Eyedropper,
            (Key.G, ModifierKeys.None) => CanvasTool.Fill, (Key.L, ModifierKeys.None) => CanvasTool.Line, (Key.U, ModifierKeys.None) => CanvasTool.RectangleShape,
            (Key.U, ModifierKeys.Shift) => CanvasTool.FilledRectangle, (Key.W, ModifierKeys.None) => CanvasTool.SelectColor, (Key.W, ModifierKeys.Shift) => CanvasTool.MagicWand,
            (Key.O, ModifierKeys.None) => CanvasTool.Lasso, _ => null,
        };
        if (tool is not { } chosen) return;
        // Bitmap tools exist for editable projects only; a read-only ACS keeps its selection tools.
        if (vm.IsInspectionOnly && chosen is not (CanvasTool.Rectangle or CanvasTool.SelectColor or CanvasTool.MagicWand or CanvasTool.Lasso)) return;
        vm.CanvasTool = chosen; e.Handled = true;
    }

    /// <summary>Selection and its handles, drag rectangle, difference bounds, transform guides and handles, the reference placement,
    /// the clone source and brush footprint, drawn at the current zoom over both viewports.</summary>
    void DrawCompareOverlay()
    {
        foreach (var canvas in new[] { CompareCanvas, ReferenceCanvas }) canvas.Children.Clear();
        if (ActiveEditor is not { EditMode: true } vm) return;
        double z = vm.Zoom;
        void Outline(BoundsRect r, Brush stroke, double thickness, DoubleCollection? dash = null, bool both = true)
        {
            if (r.IsEmpty) return;
            foreach (var canvas in both ? new[] { CompareCanvas, ReferenceCanvas } : [CompareCanvas])
            {
                var shape = new Rectangle { Width = r.Width * z, Height = r.Height * z, Stroke = stroke, StrokeThickness = thickness, StrokeDashArray = dash, IsHitTestVisible = false };
                Canvas.SetLeft(shape, r.Left * z); Canvas.SetTop(shape, r.Top * z); canvas.Children.Add(shape);
            }
        }
        void Handle(double x, double y, Brush stroke, Brush fill, bool round = false)
        {
            Shape h = round ? new Ellipse() : new Rectangle(); h.Width = h.Height = HandleSize; h.Stroke = stroke; h.Fill = fill; h.StrokeThickness = 1.2; h.IsHitTestVisible = false;
            Canvas.SetLeft(h, x * z - HandleSize / 2); Canvas.SetTop(h, y * z - HandleSize / 2); CompareCanvas.Children.Add(h);
        }
        void Line(double x0, double y0, double x1, double y1, Brush stroke, DoubleCollection? dash = null, double thickness = 1)
            => CompareCanvas.Children.Add(new Line { X1 = x0 * z, Y1 = y0 * z, X2 = x1 * z, Y2 = y1 * z, Stroke = stroke, StrokeThickness = thickness, StrokeDashArray = dash, IsHitTestVisible = false });
        void Cross(double x, double y, Brush stroke, double size)
        {
            CompareCanvas.Children.Add(new Line { X1 = x * z - size, Y1 = y * z, X2 = x * z + size, Y2 = y * z, Stroke = stroke, StrokeThickness = 1.5, IsHitTestVisible = false });
            CompareCanvas.Children.Add(new Line { X1 = x * z, Y1 = y * z - size, X2 = x * z, Y2 = y * z + size, Stroke = stroke, StrokeThickness = 1.5, IsHitTestVisible = false });
        }
        double width = vm.PreviewWidth / z, height = vm.PreviewHeight / z;
        // Selection: blue dashes; its handles (white squares) only with the rectangle selection tool, so they are never mistaken for transform handles.
        if (vm.Selection is { } s && vm.ShowSelectionOutline)
        {
            Outline(s.Bounds, s.IsRectangle ? Brushes.DodgerBlue : new SolidColorBrush(Color.FromArgb(150, 30, 144, 255)), s.IsRectangle ? 1.5 : 1, s.IsRectangle ? [4, 2] : [2, 3]);
            if (vm.CanvasTool == CanvasTool.Rectangle && vm.GestureRectangle.IsEmpty)
            {
                var b = s.Bounds; double cx = (b.Left + b.Right) / 2.0, cy = (b.Top + b.Bottom) / 2.0;
                foreach (var (x, y) in new[] { (b.Left, b.Top), (b.Right, b.Top), (b.Left, b.Bottom), (b.Right, b.Bottom), ((double)b.Left, cy), ((double)b.Right, cy), (cx, (double)b.Top), (cx, (double)b.Bottom) })
                    Handle(x, y, Brushes.DodgerBlue, Brushes.White);
            }
        }
        Outline(vm.GestureRectangle, Brushes.DodgerBlue, 1, [2, 2]);
        if (vm.LassoPoints is { Count: > 1 } lasso)
        {
            var line = new Polyline { Stroke = Brushes.DodgerBlue, StrokeThickness = 1.2, StrokeDashArray = [3, 2], IsHitTestVisible = false };
            foreach (var (lx, ly) in lasso) line.Points.Add(new(lx * z, ly * z));
            line.Points.Add(new(lasso[0].X * z, lasso[0].Y * z)); CompareCanvas.Children.Add(line);
        }
        Outline(vm.CompareBounds, new SolidColorBrush(Color.FromRgb(0xE0, 0x21, 0x8A)), 1);
        // A5/A6: the selected finding's bounds, padded so the outline never covers the evidence pixels themselves.
        if (!vm.DiagnosticBounds.IsEmpty) { var d = vm.DiagnosticBounds; Outline(new(d.Left - 1, d.Top - 1, d.Right + 1, d.Bottom + 1), new SolidColorBrush(Color.FromRgb(0xFF, 0x1E, 0x2B)), 1.5, [3, 2], false); }
        // Phase 5G: the stored point (magenta cross) and the computed estimate (cyan circle), both in pixel coordinates drawn at pixel centers.
        foreach (var marker in vm.DiagnosticMarkers)
            if (marker.Kind == "stored") Cross(marker.X + 0.5, marker.Y + 0.5, new SolidColorBrush(Color.FromRgb(0xD0, 0x1F, 0xC8)), 10);
            else Handle(marker.X + 0.5, marker.Y + 0.5, new SolidColorBrush(Color.FromRgb(0x00, 0x9C, 0xB8)), new SolidColorBrush(Color.FromArgb(70, 0, 0xC8, 0xE8)), true);
        foreach (var guide in vm.TransformGuides)
        {
            switch (guide.Kind)
            {
                case "measured": Outline(guide.Rect, Brushes.Gray, 1, [3, 3]); break;
                case "transformed": Outline(guide.Rect, new SolidColorBrush(Color.FromRgb(0x1D, 0x8A, 0x4A)), 1.5); break;
                case "reference": Outline(guide.Rect, new SolidColorBrush(Color.FromRgb(0x2F, 0x7D, 0xE1)), 1, [6, 3]); break;
                case "measurement": Outline(guide.Rect, Brushes.DarkOrange, 1, [2, 2]); break;
                case "anchor": Cross(guide.Rect.Left + 0.5, guide.Rect.Top, Brushes.MediumVioletRed, 12); Line(0, guide.Rect.Top, width, guide.Rect.Top, Brushes.MediumVioletRed, [5, 3]); break;
            }
        }
        // Transform handles: green corner squares on the transformed bounds and an orange pivot circle (Transform tab only).
        if (vm.IsTransformTab && vm.IsTransformActive)
        {
            var t = vm.TransformedBounds;
            if (!t.IsEmpty) foreach (var (x, y) in new[] { (t.Left, t.Top), (t.Right, t.Top), (t.Left, t.Bottom), (t.Right, t.Bottom) }) Handle(x, y, new SolidColorBrush(Color.FromRgb(0x1D, 0x8A, 0x4A)), Brushes.White);
            if (vm.TransformPivot is { } pivot) { Handle(pivot.X, pivot.Y, Brushes.DarkOrange, new SolidColorBrush(Color.FromArgb(90, 255, 140, 0)), true); Cross(pivot.X, pivot.Y, Brushes.DarkOrange, 6); }
        }
        // External reference: placed bounds (purple), its visible bounds' center and baseline guides; handles with the Place Reference tool.
        if (vm.HasExternalReference && vm.IsCompareTab)
        {
            var r = vm.ExternalBounds; var purple = new SolidColorBrush(Color.FromRgb(0x7B, 0x3F, 0xC4));
            if (vm.IsReferenceDragging && vm.ExternalSourceImage is { } ghost)
            {
                var image = new Image { Source = ghost, Width = r.Width * z, Height = r.Height * z, Opacity = 0.45, IsHitTestVisible = false, Stretch = Stretch.Fill };
                Canvas.SetLeft(image, r.Left * z); Canvas.SetTop(image, r.Top * z); CompareCanvas.Children.Add(image);
            }
            Outline(r, purple, 1, [5, 2], false);
            if (vm.ExternalVisibleBounds is { IsEmpty: false } v && !vm.IsReferenceDragging)
            {
                Line((v.Left + v.Right) / 2.0, v.Top, (v.Left + v.Right) / 2.0, v.Bottom, purple, [2, 3]);
                Line(v.Left - 8, v.Bottom, v.Right + 8, v.Bottom, purple, [2, 3]);
            }
            if (vm.IsPlaceReferenceTool) foreach (var (x, y) in new[] { (r.Left, r.Top), (r.Right, r.Top), (r.Left, r.Bottom), (r.Right, r.Bottom) }) Handle(x, y, purple, Brushes.White);
        }
        if (vm.StrokePreview is { } preview)
        {
            var image = new Image { Source = preview, Width = vm.PreviewWidth, Height = vm.PreviewHeight, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor); CompareCanvas.Children.Add(image);
        }
        if (vm.CloneSource is { } c)
        {
            var mark = new Ellipse { Width = Math.Max(8, z * 2), Height = Math.Max(8, z * 2), Stroke = Brushes.OrangeRed, StrokeThickness = 1.5, IsHitTestVisible = false };
            Canvas.SetLeft(mark, (c.X + 0.5) * z - mark.Width / 2); Canvas.SetTop(mark, (c.Y + 0.5) * z - mark.Height / 2); CompareCanvas.Children.Add(mark);
        }
        // Brush footprint: the exact pixels one dab covers, outlined at the hovered pixel.
        if (vm.ShowsBrushFootprint && hoverCanvas is { } hover)
        {
            var (px, py) = CanvasPixel(hover); var (diameter, shape) = vm.BrushFootprint;
            var path = new Path { Data = Footprint(diameter, shape), Stroke = Brushes.Black, StrokeThickness = 1, IsHitTestVisible = false, RenderTransform = new MatrixTransform(z, 0, 0, z, px * z, py * z) };
            var halo = new Path { Data = path.Data, Stroke = Brushes.White, StrokeThickness = 3, Opacity = 0.7, IsHitTestVisible = false, RenderTransform = path.RenderTransform };
            // The geometry is scaled by the zoom, so strokes are divided by it to stay 1 (and 3) screen pixels wide.
            path.StrokeThickness = 1.0 / Math.Max(1, z); halo.StrokeThickness = 3.0 / Math.Max(1, z);
            CompareCanvas.Children.Add(halo); CompareCanvas.Children.Add(path);
        }
    }

    /// <summary>Outline of one dab's pixels (relative to the center pixel), cached per size and shape.</summary>
    Geometry Footprint(int diameter, BrushShape shape)
    {
        if (footprints.TryGetValue((diameter, shape), out var cached)) return cached;
        var cells = CanvasMask.Footprint(diameter, shape).ToHashSet(); var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            foreach (var (x, y) in cells)
            {
                void Edge(double x0, double y0, double x1, double y1) { g.BeginFigure(new(x0, y0), false, false); g.LineTo(new(x1, y1), true, false); }
                if (!cells.Contains((x, y - 1))) Edge(x, y, x + 1, y);
                if (!cells.Contains((x, y + 1))) Edge(x, y + 1, x + 1, y + 1);
                if (!cells.Contains((x - 1, y))) Edge(x, y, x, y + 1);
                if (!cells.Contains((x + 1, y))) Edge(x + 1, y, x + 1, y + 1);
            }
        }
        geometry.Freeze(); if (footprints.Count > 64) footprints.Clear(); footprints[(diameter, shape)] = geometry; return geometry;
    }

    void SyncScroll(ScrollViewer from, ScrollViewer to)
    {
        if (syncingScroll || ActiveEditor?.IsSideBySide != true) return;
        syncingScroll = true;
        try { to.ScrollToHorizontalOffset(from.HorizontalOffset); to.ScrollToVerticalOffset(from.VerticalOffset); }
        finally { syncingScroll = false; }
    }

    void FitZoomClick(object sender, RoutedEventArgs e) => FitZoom();

    /// <summary>Largest zoom level at which the canvas fits the viewport (side by side: half of it); 44 DIPs are the surface padding and border.</summary>
    public void FitZoom()
    {
        if (ActiveEditor is not { LoadedCharacter: not null } vm) return;
        vm.Zoom = vm.FitZoomFor(PreviewViewport.ViewportWidth - 44, PreviewViewport.ViewportHeight - 44);
    }
}
