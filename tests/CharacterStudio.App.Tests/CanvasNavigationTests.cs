using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>
/// Canvas zoom, scrolling and navigation of the Character Preview: the zoom levels and wheel policy (pure), the single zoom state
/// behind the slider, buttons and value, and — in a real shown window — Ctrl + wheel zoom anchored at the pointer (checked on the
/// rendered viewport, not only on positions), Shift + wheel, plain wheel, middle-button pan, offset clamping, side-by-side sync,
/// read-only ACS Inspect, and that navigation never edits the project or reaches the active tool.
/// </summary>
public sealed class CanvasNavigationTests
{
    // ------------------------------------------------------------------ pure policy

    [Fact] public void ZoomLevelsGoFromTenPercentToIntegerMagnificationAndKeepTheFormerRange()
    {
        var levels = CanvasNavigation.Levels;
        Assert.Equal(0.1, CanvasNavigation.MinZoom); Assert.Equal(32, CanvasNavigation.MaxZoom);
        Assert.All(new double[] { 1, 2, 3, 4, 6, 8, 12, 16, 24, 32 }, l => Assert.Contains(l, levels)); // every former level is still a level
        for (int i = 1; i < levels.Length; i++) Assert.True(levels[i] > levels[i - 1]);
        // From 100 % up only integer factors (every canvas pixel an identical square); below it reductions down to 10 %.
        Assert.All(levels.Where(l => l >= 1), l => Assert.Equal(Math.Round(l), l));
        Assert.Equal(new double[] { 0.1, 0.125, 0.25, 0.5, 0.75 }, levels.Where(l => l < 1).Where(l => l != 1.0 / 3 && l != 2.0 / 3));
        int one = Array.IndexOf(levels, 1.0);
        Assert.Equal(new double[] { 2, 3, 4, 6, 8, 12, 16, 24, 32, 32 }, levels.Skip(one).Select(l => CanvasNavigation.Step(l, 1)));
        Assert.Equal(new double[] { 0.75, 1, 2, 3, 4, 6, 8, 12, 16, 24 }, levels.Skip(one).Select(l => CanvasNavigation.Step(l, -1)));
        Assert.Equal(6, CanvasNavigation.Step(5, 1)); Assert.Equal(4, CanvasNavigation.Step(5, -1)); Assert.Equal(one + 4, CanvasNavigation.StepIndex(6));
        Assert.Equal(one + 3, CanvasNavigation.StepIndex(5)); Assert.Equal(32, CanvasNavigation.Step(1, 99)); Assert.Equal(0.1, CanvasNavigation.Step(32, -99));
        Assert.Equal(0.1, CanvasNavigation.LevelAt(-4)); Assert.Equal(32, CanvasNavigation.LevelAt(40));
        Assert.Equal(["10 %", "67 %", "100 %", "3200 %"], new[] { 0.1, 2.0 / 3, 1, 32 }.Select(CanvasNavigation.Percent));
    }

    [Fact] public void FitChoosesTheLargestLevelThatShowsTheWholeCanvasDownToTenPercent()
    {
        Assert.Equal(0.5, CanvasNavigation.FitZoom(512, 512, 300, 400));               // a large character is reduced to fit
        Assert.Equal(2.0 / 3, CanvasNavigation.FitZoom(512, 512, 360, 600));
        Assert.Equal(4, CanvasNavigation.FitZoom(100, 80, 450, 400));                   // a small one is magnified by whole factors
        Assert.Equal(0.1, CanvasNavigation.FitZoom(4000, 4000, 100, 100));             // never below the smallest level
    }

    [Fact] public void WheelModifierCombinationsAreExplicit()
    {
        Assert.Equal(CanvasWheelAction.ScrollVertical, CanvasNavigation.Classify(ModifierKeys.None));
        Assert.Equal(CanvasWheelAction.ScrollHorizontal, CanvasNavigation.Classify(ModifierKeys.Shift));
        Assert.Equal(CanvasWheelAction.Zoom, CanvasNavigation.Classify(ModifierKeys.Control));
        foreach (var other in new[] { ModifierKeys.Alt, ModifierKeys.Windows, ModifierKeys.Control | ModifierKeys.Shift, ModifierKeys.Control | ModifierKeys.Alt, ModifierKeys.Shift | ModifierKeys.Alt })
            Assert.Equal(CanvasWheelAction.None, CanvasNavigation.Classify(other));
        // ScrollViewer default: 3 lines × 16 DIPs per notch; wheel away from the user (positive delta) scrolls up / left.
        Assert.Equal(-48, CanvasNavigation.ScrollDistance(120, 3)); Assert.Equal(48, CanvasNavigation.ScrollDistance(-120, 3)); Assert.Equal(8, CanvasNavigation.ScrollDistance(-20, 3));
        var wheel = new CanvasNavigation.WheelAccumulator();
        Assert.Equal(0, wheel.Add(60)); Assert.Equal(1, wheel.Add(60)); Assert.Equal(2, wheel.Add(240)); Assert.Equal(0, wheel.Add(40)); Assert.Equal(-1, wheel.Add(-120)); // a direction change drops the remainder
    }

    [Fact] public void AnchoredAndPanOffsetsAreClampedToTheScrollRange()
    {
        // Surface at 21 DIPs, canvas x 100 at 8× under the pointer at 300 → 21 + 800 − 300.
        Assert.Equal(521, CanvasNavigation.AnchoredOffset(21, 100, 8, 300, 4200, 600));
        Assert.Equal(0, CanvasNavigation.AnchoredOffset(21, 2, 8, 300, 4200, 600));        // left edge
        Assert.Equal(3600, CanvasNavigation.AnchoredOffset(21, 511, 8, 10, 4200, 600));   // right edge
        Assert.Equal(0, CanvasNavigation.AnchoredOffset(200, 50, 1, 10, 500, 600));       // content smaller than the viewport
        Assert.Equal(150, CanvasNavigation.PanOffset(200, 100, 150, 1000, 400));
        Assert.Equal(0, CanvasNavigation.PanOffset(20, 100, 500, 1000, 400)); Assert.Equal(600, CanvasNavigation.PanOffset(580, 500, 100, 1000, 400));
        Assert.Equal(4, CanvasNavigation.FitZoom(128, 96, 600, 400)); Assert.Equal(0.5, CanvasNavigation.FitZoom(512, 512, 300, 300)); Assert.Equal(32, CanvasNavigation.FitZoom(8, 8, 4000, 4000));
        Assert.Equal(0.75, CanvasNavigation.FitZoom(512, 512, 511.9, 900)); Assert.Equal(1, CanvasNavigation.FitZoom(512, 512, 1023, 1023)); Assert.Equal(2, CanvasNavigation.FitZoom(512, 512, 1024, 1024));
    }

    [UiFact] public void SliderValueButtonsAndZoomAreOneState()
    {
        using var vm = new CharacterEditorViewModel(); var changes = new List<string?>(); vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Equal(2, vm.Zoom); Assert.Equal(8, vm.ZoomStepIndex); Assert.Equal("200 %", vm.ZoomText); Assert.Same(CanvasNavigation.Levels, vm.ZoomOptions);
        vm.ZoomStepIndex = 13; Assert.Equal(12, vm.Zoom); Assert.Equal("1200 %", vm.ZoomText); Assert.Contains(nameof(vm.ZoomStepIndex), changes); Assert.Contains(nameof(vm.PreviewWidth), changes);
        changes.Clear(); vm.Zoom = 5; Assert.Equal(10, vm.ZoomStepIndex); Assert.Contains(nameof(vm.ZoomStepIndex), changes); Assert.Contains(nameof(vm.ZoomText), changes);
        vm.ZoomInCommand.Execute(null); Assert.Equal(6, vm.Zoom); vm.ZoomOutCommand.Execute(null); Assert.Equal(4, vm.Zoom);
        vm.ActualSizeCommand.Execute(null); Assert.Equal(1, vm.Zoom); Assert.False(vm.ActualSizeCommand.CanExecute(null)); Assert.True(vm.ZoomOutCommand.CanExecute(null));
        vm.ZoomOutCommand.Execute(null); Assert.Equal(0.75, vm.Zoom); Assert.Equal("75 %", vm.ZoomText);
        vm.Zoom = 0.1; Assert.False(vm.ZoomOutCommand.CanExecute(null)); Assert.Equal("10 %", vm.ZoomText);
        vm.Zoom = 32; Assert.Equal(32, vm.Zoom); Assert.False(vm.ZoomInCommand.CanExecute(null)); vm.ZoomInCommand.Execute(null); Assert.Equal(32, vm.Zoom);
        vm.Zoom = 33; vm.Zoom = 0; vm.Zoom = 0.05; vm.Zoom = -2; vm.Zoom = double.NaN; Assert.Equal(32, vm.Zoom); // outside the limits: ignored
        Assert.Contains("Ctrl + mouse wheel", vm.ZoomToolTip); Assert.Contains("Middle button", vm.ZoomToolTip);
    }

    // ------------------------------------------------------------------ real window

    const int Size = 512, ArtLeft = 160, ArtTop = 176, ArtSize = 160;
    /// <summary>Palette index of the pattern at canvas pixel (x, y): 1 red, 2 green, 3 blue; neighbors always differ.</summary>
    static int PatternIndex(int x, int y) => 1 + (x - ArtLeft + 2 * (y - ArtTop)) % 3;
    static readonly Color[] PatternColors = [Colors.Transparent, Color.FromRgb(255, 0, 0), Color.FromRgb(0, 255, 0), Color.FromRgb(0, 0, 255)];

    static RepairProject Project()
    {
        var rows = Enumerable.Range(0, ArtSize).Select(y => new string(Enumerable.Range(0, ArtSize).Select(x => (char)('0' + PatternIndex(x + ArtLeft, y + ArtTop))).ToArray())).ToArray();
        return new(Size, Size, [(rows, ArtLeft, ArtTop), (rows, ArtLeft, ArtTop)]);
    }

    sealed class Harness(CharacterEditorWindow window) : IDisposable
    {
        public CharacterEditorWindow Window => window;
        public CharacterCanvasView Canvas => window.CanvasView;
        public CharacterEditorViewModel Vm => (CharacterEditorViewModel)window.DataContext;
        public ScrollViewer Viewport => (ScrollViewer)window.Named("PreviewViewport");
        public ScrollViewer Reference => (ScrollViewer)window.Named("ReferenceViewport");
        public FrameworkElement Surface => (FrameworkElement)window.Named("CharacterSurface");
        public void Layout() { window.UpdateLayout(); var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false); Dispatcher.PushFrame(frame); window.UpdateLayout(); }
        /// <summary>Viewport position of the center of canvas pixel (x, y).</summary>
        public Point PixelCenter(ScrollViewer viewport, int x, int y) { var z = Vm.Zoom; var surface = ReferenceEquals(viewport, Reference) ? (FrameworkElement)window.Named("ReferenceSurface") : Surface; return surface.TranslatePoint(new((x + 0.5) * z, (y + 0.5) * z), viewport); }
        public Point CanvasAt(ScrollViewer viewport, Point p) => window.CanvasView.CanvasPointAt(viewport, p);

        /// <summary>The color the viewport actually displays at a viewport position (rendered by WPF).</summary>
        public Color Rendered(ScrollViewer viewport, Point p)
        {
            Layout(); int w = (int)Math.Ceiling(viewport.ActualWidth), h = (int)Math.Ceiling(viewport.ActualHeight);
            var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(viewport) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var px = new byte[4]; bitmap.CopyPixels(new Int32Rect((int)Math.Floor(p.X), (int)Math.Floor(p.Y), 1, 1), px, 4, 0); return Color.FromArgb(px[3], px[2], px[1], px[0]);
        }

        public void Dispose() { Vm.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard); window.Close(); }
    }

    /// <summary>Opening a document picks the largest zoom that shows the whole canvas, never above the former 2× default; the user's zoom
    /// then stays (layout changes do not re-fit), and the next document is fitted again.</summary>
    [UiFact] public async Task OpeningADocumentFitsTheCanvasUpToTwoTimes()
    {
        using var large = Project(); using var small = new RepairProject(8, 6, [(["11", "11"], 1, 1)]);
        using var h = await Open(Path.Combine(large.Directory, ProjectStore.ManifestName), 1100, 800);
        var vm = h.Vm;
        // 512 × 512 does not fit 2× or even 1× here: the largest fitting level below 100 % shows it whole.
        Assert.Equal(Math.Min(CharacterCanvasView.OpeningZoomLimit, vm.FitZoomFor(h.Viewport.ActualWidth - 44, h.Viewport.ActualHeight - 44)), vm.Zoom);
        Assert.True(vm.Zoom < 1);                                              // reduced: the whole canvas is visible
        Assert.True(h.Viewport.ScrollableWidth <= 0.5 && h.Viewport.ScrollableHeight <= 0.5);
        vm.Zoom = 6; h.Window.Width = 1200; h.Layout(); Assert.Equal(6, vm.Zoom); // manual zoom is kept
        await vm.OpenPathAsync(Path.Combine(small.Directory, ProjectStore.ManifestName)); await vm.SelectionTask; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); h.Layout();
        Assert.True(vm.FitZoomFor(h.Viewport.ActualWidth - 44, h.Viewport.ActualHeight - 44) > 2);
        Assert.Equal(2, vm.Zoom); // an 8 × 6 character would fit at 32×, but opening never zooms in beyond 2×
    }

    /// <summary>At the minimum window size the Edit workspace keeps a usable canvas: the task tabs take one line under the mode switch,
    /// each strip tab keeps one row of commands (its second row joins the first band), and the timeline toolbar keeps one row.</summary>
    [UiFact] public async Task EditLayoutKeepsTheCanvasVisibleAtTheMinimumWindowSize()
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName), 820, 600);
        Assert.True(h.Viewport.ActualHeight >= 150, $"Preview canvas height {h.Viewport.ActualHeight}");
        h.Vm.EditMode = true; h.Layout();
        Assert.True(h.Viewport.ActualHeight >= 100, $"Edit canvas height {h.Viewport.ActualHeight}");
        var tabs = UiTreeTabs(h.Window);
        Assert.Single(tabs.Select(t => Math.Round(t.TranslatePoint(new Point(), h.Window).Y)).Distinct()); // one line
        var switchBottom = ((FrameworkElement)h.Window.Named("ModeSwitch")).TranslatePoint(new Point(0, ((FrameworkElement)h.Window.Named("ModeSwitch")).ActualHeight), h.Window).Y;
        Assert.True(tabs[0].TranslatePoint(new Point(), h.Window).Y >= switchBottom - 1, "Narrow canvas: the task tabs sit under the mode switch.");
        foreach (var name in new[] { "ToolsContextRow", "CompareSelectionControls", "TransformMeasureRow", "MultiFrameControls", "DiagnosticsDisplayRow" })
            Assert.Equal(0, ((ToolBar)h.Window.Named(name)).Band);
        var bar = (FrameworkElement)h.Window.Named("TimelineToolBar");
        Assert.True(bar.ActualHeight < 44, $"Timeline toolbar height {bar.ActualHeight}");
        h.Window.Width = 1400; h.Layout();
        Assert.True(Math.Abs(h.Window.ActualWidth - 1400) < 0.5, $"Window width {h.Window.ActualWidth}, requested 1400");
        Assert.Equal(1, ((ToolBar)h.Window.Named("ToolsContextRow")).Band); // wide: both rows
        var modeSwitch = (FrameworkElement)h.Window.Named("ModeSwitch");
        Assert.True(tabs[0].TranslatePoint(new Point(), h.Window).Y < modeSwitch.TranslatePoint(new Point(0, modeSwitch.ActualHeight), h.Window).Y, "Wide canvas: the task tabs sit beside the switch.");
    }

    static RadioButton[] UiTreeTabs(Window window) => LogicalTreeHelper.GetChildren((DependencyObject)window.Named("EditTabs")).OfType<RadioButton>().ToArray();

    static async Task<Harness> Open(string path, double width = 1100, double height = 800)
    {
        var window = new CharacterEditorWindow { Width = width, Height = height, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        TestDesktop.Show(window); var h = new Harness(window); h.Layout(); // the requested size also on a desktop smaller than the window
        Assert.True(Math.Abs(window.ActualWidth - width) < 0.5 && Math.Abs(window.ActualHeight - height) < 0.5, $"Window {window.ActualWidth} × {window.ActualHeight}, requested {width} × {height}");
        await h.Vm.OpenPathAsync(path); await h.Vm.SelectionTask; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); h.Layout();
        return h;
    }

    /// <summary>Ctrl + wheel at a pointer: the inspected canvas pixel must stay under the pointer, in the layout and in the rendered picture.</summary>
    static void AssertZoomKeepsPixelUnderPointer(Harness h, ScrollViewer viewport, int x, int y, int notches, bool palette = true)
    {
        h.Layout(); var pointer = h.PixelCenter(viewport, x, y);
        if (pointer.X < 2 || pointer.Y < 2 || pointer.X > viewport.ViewportWidth - 2 || pointer.Y > viewport.ViewportHeight - 2)
        {
            // Bring the pixel into view first (off-center, so the anchor is not simply the viewport center).
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + pointer.X - viewport.ViewportWidth / 3); viewport.ScrollToVerticalOffset(viewport.VerticalOffset + pointer.Y - viewport.ViewportHeight / 3); h.Layout();
            pointer = h.PixelCenter(viewport, x, y);
        }
        var before = h.CanvasAt(viewport, pointer); double zoom = h.Vm.Zoom; var shown = h.Rendered(viewport, pointer);
        // Below 2x a centered surface can sit on a half pixel; from 2x every canvas pixel covers whole screen pixels.
        if (zoom >= 2 && palette) Assert.Equal(PatternColors[PatternIndex(x, y)], shown);
        Assert.Equal(CanvasWheelAction.Zoom, h.Canvas.HandleCanvasWheel(viewport, notches * CanvasNavigation.WheelDelta, ModifierKeys.Control, pointer)); h.Layout();
        Assert.Equal(CanvasNavigation.Step(zoom, notches), h.Vm.Zoom);
        var after = h.CanvasAt(viewport, pointer);
        // Exact up to layout rounding (< 1 screen pixel, i.e. 1/zoom canvas pixels) unless the scroll range clamps.
        bool clampedX = viewport.HorizontalOffset is 0 || Math.Abs(viewport.HorizontalOffset - viewport.ScrollableWidth) < 0.5, clampedY = viewport.VerticalOffset is 0 || Math.Abs(viewport.VerticalOffset - viewport.ScrollableHeight) < 0.5;
        if (!clampedX) Assert.True(Math.Abs(after.X - before.X) <= 1.0 / h.Vm.Zoom + 1e-6, $"x {before.X:0.###} → {after.X:0.###} at {h.Vm.Zoom}×");
        if (!clampedY) Assert.True(Math.Abs(after.Y - before.Y) <= 1.0 / h.Vm.Zoom + 1e-6, $"y {before.Y:0.###} → {after.Y:0.###} at {h.Vm.Zoom}×");
        if (!clampedX && !clampedY)
        {
            Assert.Equal(((int)Math.Floor(before.X), (int)Math.Floor(before.Y)), ((int)Math.Floor(after.X), (int)Math.Floor(after.Y)));
            if (zoom >= 2 && h.Vm.Zoom >= 2) Assert.Equal(shown, h.Rendered(viewport, pointer)); // the rendered canvas shows the same pixel
            if (h.Vm.Zoom >= 2 && palette) Assert.Equal(PatternColors[PatternIndex(x, y)], h.Rendered(viewport, pointer));
        }
        Assert.InRange(viewport.HorizontalOffset, 0, viewport.ScrollableWidth + 1e-6); Assert.InRange(viewport.VerticalOffset, 0, viewport.ScrollableHeight + 1e-6);
    }

    [UiTheory] [InlineData(1100, 800)] [InlineData(820, 600)]
    public async Task CtrlWheelZoomsAroundTheCanvasPixelUnderThePointer(int width, int height)
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName), width, height);
        var vm = h.Vm; vm.Zoom = 1; h.Layout();
        // Mouth-like (240, 242) and neck-like (256, 300) pixels of the pattern, zoomed in step by step to 32× and back.
        foreach (var (x, y) in new[] { (240, 242), (256, 300) })
        {
            vm.Zoom = 1; h.Layout();
            for (int i = 0; i < CanvasNavigation.Levels.Length - 1; i++) AssertZoomKeepsPixelUnderPointer(h, h.Viewport, x, y, 1);
            Assert.Equal(32, vm.Zoom);
            AssertZoomKeepsPixelUnderPointer(h, h.Viewport, x, y, 1); Assert.Equal(32, vm.Zoom); // at the limit: nothing changes
            for (int i = 0; i < 4; i++) AssertZoomKeepsPixelUnderPointer(h, h.Viewport, x, y, -1);
        }
        // Several notches in one event (fast wheel) and fractional deltas of a high-resolution wheel.
        vm.Zoom = 2; h.Layout(); AssertZoomKeepsPixelUnderPointer(h, h.Viewport, 300, 200, 3); Assert.Equal(6, vm.Zoom);
        var pointer = h.PixelCenter(h.Viewport, 300, 200);
        h.Canvas.HandleCanvasWheel(h.Viewport, 60, ModifierKeys.Control, pointer); Assert.Equal(6, vm.Zoom); h.Canvas.HandleCanvasWheel(h.Viewport, 60, ModifierKeys.Control, pointer); Assert.Equal(8, vm.Zoom);
        // Near the canvas edge the offsets clamp instead of exposing space beyond the scroll range.
        vm.Zoom = 4; h.Layout(); h.Viewport.ScrollToHorizontalOffset(0); h.Viewport.ScrollToVerticalOffset(0); h.Layout();
        h.Canvas.HandleCanvasWheel(h.Viewport, 120, ModifierKeys.Control, new Point(5, 5)); h.Layout(); Assert.Equal(0, h.Viewport.HorizontalOffset); Assert.Equal(0, h.Viewport.VerticalOffset);
        h.Viewport.ScrollToRightEnd(); h.Viewport.ScrollToBottom(); h.Layout(); var corner = new Point(h.Viewport.ViewportWidth - 3, h.Viewport.ViewportHeight - 3);
        h.Canvas.HandleCanvasWheel(h.Viewport, -120, ModifierKeys.Control, corner); h.Layout(); Assert.Equal(4, vm.Zoom);
        Assert.InRange(h.Viewport.HorizontalOffset, 0, h.Viewport.ScrollableWidth + 1e-6); Assert.InRange(h.Viewport.VerticalOffset, 0, h.Viewport.ScrollableHeight + 1e-6);
        // Toolbar zoom (slider, buttons) keeps the viewport center in place rather than jumping to the top-left corner.
        vm.Zoom = 8; h.Layout(); var center = new Point(h.Viewport.ViewportWidth / 2, h.Viewport.ViewportHeight / 2);
        var pixel = h.CanvasAt(h.Viewport, center); vm.ZoomInCommand.Execute(null); h.Layout();
        Assert.True((h.CanvasAt(h.Viewport, center) - pixel).Length < 0.2, $"center moved from {pixel} to {h.CanvasAt(h.Viewport, center)}");
        Assert.True(h.Viewport.HorizontalOffset > 0 && h.Viewport.VerticalOffset > 0);
    }

    [UiFact] public async Task WheelScrollsVerticallyShiftWheelHorizontallyAndOnlyOverTheCanvas()
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName));
        var vm = h.Vm; vm.Zoom = 4; h.Layout(); var v = h.Viewport; v.ScrollToHorizontalOffset(400); v.ScrollToVerticalOffset(400); h.Layout();
        double step = CanvasNavigation.ScrollDistance(-120, SystemParameters.WheelScrollLines);
        Assert.Equal(CanvasWheelAction.ScrollVertical, h.Canvas.HandleCanvasWheel(v, -120, ModifierKeys.None, new(50, 50))); h.Layout();
        Assert.Equal(400 + step, v.VerticalOffset, 3); Assert.Equal(400, v.HorizontalOffset, 3);
        Assert.Equal(CanvasWheelAction.ScrollHorizontal, h.Canvas.HandleCanvasWheel(v, -120, ModifierKeys.Shift, new(50, 50))); h.Layout();
        Assert.Equal(400 + step, v.HorizontalOffset, 3); Assert.Equal(400 + step, v.VerticalOffset, 3);
        h.Canvas.HandleCanvasWheel(v, 240, ModifierKeys.Shift, new(50, 50)); h.Layout(); Assert.Equal(400 - step, v.HorizontalOffset, 3);
        foreach (var other in new[] { ModifierKeys.Alt, ModifierKeys.Control | ModifierKeys.Shift }) { Assert.Equal(CanvasWheelAction.None, h.Canvas.HandleCanvasWheel(v, -120, other, new(50, 50))); h.Layout(); }
        Assert.Equal(400 - step, v.HorizontalOffset, 3); Assert.Equal(400 + step, v.VerticalOffset, 3); Assert.Equal(4, vm.Zoom);
        // Clamped at the ends of the scroll range.
        for (int i = 0; i < 200; i++) h.Canvas.HandleCanvasWheel(v, -120, ModifierKeys.None, new(50, 50)); h.Layout(); Assert.Equal(v.ScrollableHeight, v.VerticalOffset, 3);
        for (int i = 0; i < 200; i++) h.Canvas.HandleCanvasWheel(v, 120, ModifierKeys.Shift, new(50, 50)); h.Layout(); Assert.Equal(0, v.HorizontalOffset, 3);
        // A routed wheel over the canvas scrolls exactly once (the preview handler marks it handled, the ScrollViewer does not scroll again).
        v.ScrollToVerticalOffset(400); h.Layout(); var canvas = (UIElement)h.Window.Named("LayerCanvas");
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        canvas.RaiseEvent(args); Assert.True(args.Handled);
        if (!args.Handled) { args.RoutedEvent = UIElement.MouseWheelEvent; canvas.RaiseEvent(args); }
        h.Layout(); Assert.Equal(400 + step, v.VerticalOffset, 3);
        // The wheel over other controls (timeline, palette, Diagnostics list) is not the canvas's: the viewport does not move.
        var timeline = (UIElement)h.Window.Named("SourceTimeline"); var other2 = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        timeline.RaiseEvent(other2); h.Layout(); Assert.False(other2.Handled); Assert.Equal(400 + step, v.VerticalOffset, 3);
        Assert.False(vm.IsDirty); Assert.False(vm.UndoCommand.CanExecute(null));
    }

    [UiFact] public async Task MiddleButtonPansWithAnyToolWithoutEditingAndCancelRestores()
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName));
        var vm = h.Vm; vm.EditMode = true; vm.EditTab = EditTab.Tools; vm.CanvasTool = CanvasTool.Brush; vm.SelectedLayerIndex = 0; vm.ActivePaletteIndex = 2; vm.BrushSize = 5;
        vm.SelectRectangle(200, 200, 40, 30); vm.Zoom = 8; h.Layout();
        var v = h.Viewport; v.ScrollToHorizontalOffset(1200); v.ScrollToVerticalOffset(1300); h.Layout();
        var selection = vm.SelectionText; var image = vm.CurrentImage;
        foreach (var tool in new[] { CanvasTool.Brush, CanvasTool.Pencil, CanvasTool.Fill, CanvasTool.MoveLayer, CanvasTool.Rectangle, CanvasTool.Lasso })
        {
            vm.CanvasTool = tool; h.Layout(); double x0 = v.HorizontalOffset, y0 = v.VerticalOffset;
            Assert.True(h.Canvas.BeginPan(v, new(300, 300)), $"{tool}: captured {Mouse.Captured}"); Assert.True(h.Canvas.IsPanning);
            h.Canvas.UpdatePan(new(250, 220)); h.Layout(); Assert.Equal(x0 + 50, v.HorizontalOffset, 3); Assert.Equal(y0 + 80, v.VerticalOffset, 3);
            h.Canvas.UpdatePan(new(340, 330)); h.Layout(); Assert.Equal(x0 - 40, v.HorizontalOffset, 3); Assert.Equal(y0 - 30, v.VerticalOffset, 3);
            h.Canvas.EndPan(cancel: false); Assert.False(h.Canvas.IsPanning); Assert.Null(Mouse.OverrideCursor);
            Assert.Equal(tool, vm.CanvasTool); Assert.Equal(selection, vm.SelectionText); Assert.Null(vm.StrokePreview); Assert.False(vm.IsPaintPreviewActive);
        }
        // Escape (cancel) returns to the offsets the pan started from; lost capture ends it where it is.
        double sx = v.HorizontalOffset, sy = v.VerticalOffset;
        h.Canvas.BeginPan(v, new(300, 300)); h.Canvas.UpdatePan(new(100, 100)); h.Layout(); Assert.NotEqual(sx, v.HorizontalOffset);
        h.Canvas.EndPan(cancel: true); h.Layout(); Assert.Equal(sx, v.HorizontalOffset, 3); Assert.Equal(sy, v.VerticalOffset, 3);
        h.Canvas.BeginPan(v, new(300, 300)); h.Canvas.UpdatePan(new(5000, 5000)); h.Layout(); Assert.Equal(0, v.HorizontalOffset, 3); Assert.Equal(0, v.VerticalOffset, 3); // clamped
        v.ReleaseMouseCapture(); h.Canvas.EndPan(cancel: false); Assert.False(h.Canvas.IsPanning);
        // Ctrl + wheel is ignored while a pan owns the mouse.
        h.Canvas.BeginPan(v, new(300, 300)); h.Canvas.HandleCanvasWheel(v, 120, ModifierKeys.Control, new(300, 300)); Assert.Equal(8, vm.Zoom); h.Canvas.EndPan(false);
        // A routed middle-button press over the tool canvas is taken by the viewport (the brush never sees it).
        var canvas = (UIElement)h.Window.Named("CompareCanvas"); var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = UIElement.PreviewMouseDownEvent };
        vm.CanvasTool = CanvasTool.Brush; h.Layout(); canvas.RaiseEvent(down); Assert.True(down.Handled); h.Canvas.EndPan(false);
        Assert.Same(image, vm.CurrentImage); Assert.False(vm.IsDirty); Assert.False(vm.UndoCommand.CanExecute(null)); Assert.Equal(5, vm.BrushSize); Assert.Equal(2, vm.ActivePaletteIndex);
    }

    [UiFact] public async Task NavigationPreservesWorkspaceStateInEveryTabAndNeverEdits()
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName));
        var vm = h.Vm; vm.SelectedFrameIndex = 1; vm.EditMode = true; vm.EditTab = EditTab.Compare; vm.SetReferenceFrame(0, 0); vm.SelectRectangle(230, 236, 30, 20);
        vm.BrushSize = 9; vm.Zoom = 2; h.Layout();
        var reference = vm.ResolveReference(); var selection = vm.SelectionText;
        foreach (var tab in new[] { EditTab.Tools, EditTab.Compare, EditTab.Transform, EditTab.Repair, EditTab.Diagnostics })
        {
            vm.EditTab = tab; h.Layout(); var tool = vm.CanvasTool; bool transform = vm.IsTransformActive;
            // The selection overlay tints these pixels, so the rendered check compares before and after rather than the palette.
            AssertZoomKeepsPixelUnderPointer(h, h.Viewport, 245, 246, 2, palette: false);
            h.Canvas.HandleCanvasWheel(h.Viewport, -120, ModifierKeys.None, new(40, 40)); h.Canvas.HandleCanvasWheel(h.Viewport, -120, ModifierKeys.Shift, new(40, 40));
            h.Canvas.BeginPan(h.Viewport, new(200, 200)); h.Canvas.UpdatePan(new(150, 170)); h.Canvas.EndPan(false);
            AssertZoomKeepsPixelUnderPointer(h, h.Viewport, 245, 246, -2, palette: false); h.Layout();
            Assert.Equal(tab, vm.EditTab); Assert.Equal(tool, vm.CanvasTool); Assert.Equal(transform, vm.IsTransformActive);
            Assert.Equal(reference, vm.ResolveReference()); Assert.True(vm.ReferenceLocked); Assert.Equal(selection, vm.SelectionText); Assert.Equal(9, vm.BrushSize); Assert.Equal(1, vm.SelectedFrameIndex);
            // Pixel-coordinate mapping at this zoom: the pixel under a pointer is the one drawn there.
            foreach (int zoom in new[] { 1, 3, 12, 32 }) { vm.Zoom = zoom; h.Layout(); var at = h.PixelCenter(h.Viewport, 250, 250); h.Viewport.ScrollToHorizontalOffset(h.Viewport.HorizontalOffset); var c = h.CanvasAt(h.Viewport, at); Assert.Equal((250, 250), ((int)Math.Floor(c.X), (int)Math.Floor(c.Y))); }
            vm.Zoom = 2; h.Layout();
        }
        // Preview mode navigates too.
        vm.EditMode = false; h.Layout(); AssertZoomKeepsPixelUnderPointer(h, h.Viewport, 250, 260, 3); Assert.True(vm.IsPreviewMode);
        Assert.False(vm.IsDirty); Assert.False(vm.UndoCommand.CanExecute(null));
    }

    [UiFact] public async Task SideBySideViewportsZoomAndPanTogether()
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName), 1400, 860);
        var vm = h.Vm; vm.SelectedFrameIndex = 1; vm.EditMode = true; vm.EditTab = EditTab.Compare; vm.CompareView = CompareView.SideBySide; vm.Zoom = 2; h.Layout();
        Assert.True(vm.IsSideBySide); Assert.Equal(Visibility.Visible, h.Reference.Visibility); Assert.True(h.Reference.ActualWidth > 100);
        void AssertSynced() { h.Layout(); Assert.Equal(h.Viewport.HorizontalOffset, h.Reference.HorizontalOffset, 3); Assert.Equal(h.Viewport.VerticalOffset, h.Reference.VerticalOffset, 3); }
        // Ctrl + wheel over the reference viewport zooms at its pointer; both viewports keep the same pixel under the same position.
        AssertZoomKeepsPixelUnderPointer(h, h.Reference, 240, 242, 3); AssertSynced();
        var pointer = h.PixelCenter(h.Reference, 240, 242); var mirrored = h.CanvasAt(h.Viewport, pointer); Assert.Equal((240, 242), ((int)Math.Floor(mirrored.X), (int)Math.Floor(mirrored.Y)));
        AssertZoomKeepsPixelUnderPointer(h, h.Viewport, 256, 300, 2); AssertSynced();
        h.Canvas.BeginPan(h.Reference, new(100, 100)); h.Canvas.UpdatePan(new(60, 30)); h.Canvas.EndPan(false); AssertSynced();
        h.Canvas.HandleCanvasWheel(h.Viewport, -240, ModifierKeys.Shift, new(10, 10)); AssertSynced();
        h.Canvas.HandleCanvasWheel(h.Reference, -120, ModifierKeys.None, new(10, 10)); AssertSynced();
        Assert.False(vm.IsDirty);
    }

    [UiFact] public async Task ReadOnlyAcsInspectNavigates()
    {
        using var p = Project(); string acs = Path.Combine(p.Root, "c.acs"); AcsCompiler.Compile(ProjectDocument.Open(p.Directory), acs);
        using var h = await Open(acs); var vm = h.Vm; vm.SelectedFrameIndex = 1; vm.EditMode = true; vm.Zoom = 1; h.Layout();
        Assert.True(vm.IsInspectionOnly);
        foreach (var tab in new[] { EditTab.Compare, EditTab.Diagnostics })
        {
            vm.EditTab = tab; vm.Zoom = 1; h.Layout();
            for (int i = 0; i < 5; i++) AssertZoomKeepsPixelUnderPointer(h, h.Viewport, 240, 242, 1, palette: false); // ACS colors come from its own palette
            h.Canvas.BeginPan(h.Viewport, new(200, 200)); h.Canvas.UpdatePan(new(120, 160)); h.Canvas.EndPan(false);
            h.Canvas.HandleCanvasWheel(h.Viewport, -120, ModifierKeys.Shift, new(10, 10)); h.Canvas.HandleCanvasWheel(h.Viewport, -120, ModifierKeys.None, new(10, 10));
        }
        Assert.True(vm.IsInspectionOnly); Assert.False(vm.IsDirty);
    }

    // 1044 × 788: the largest window on a 1024 × 768 desktop; at 100 % scaling its Fit decision depends on the scroll bars of the current zoom.
    [UiTheory] [InlineData(1280, 850)] [InlineData(980, 680)] [InlineData(820, 600)] [InlineData(1044, 788)]
    public async Task ZoomToolbarReplacesTheComboBoxAndStaysReachableWhenNarrow(int width, int height)
    {
        using var p = Project(); using var h = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName), width, height); var vm = h.Vm;
        var transport = (Border)h.Window.Named("PreviewTransport");
        Assert.DoesNotContain(Descendants(transport).OfType<ComboBox>(), _ => true);
        var slider = (Slider)h.Window.Named("ZoomSlider"); var value = (TextBlock)h.Window.Named("ZoomValue");
        Assert.Equal(0, slider.Minimum); Assert.Equal(CanvasNavigation.Levels.Length - 1, slider.Maximum); Assert.True(slider.IsSnapToTickEnabled);
        slider.Value = 14; h.Layout(); Assert.Equal(16, vm.Zoom); Assert.Equal("1600 %", value.Text);
        vm.Zoom = 3; h.Layout(); Assert.Equal(9, slider.Value); Assert.Equal("300 %", value.Text);
        h.Canvas.HandleCanvasWheel(h.Viewport, 120, ModifierKeys.Control, new(100, 100)); h.Layout(); Assert.Equal(10, slider.Value); Assert.Equal("400 %", value.Text);
        var buttons = new[] { "ZoomOutButton", "ZoomInButton", "ActualSizeButton", "FitZoomButton" }.Select(n => (Button)h.Window.Named(n)).ToArray();
        Assert.Same(vm.ZoomOutCommand, buttons[0].Command); Assert.Same(vm.ZoomInCommand, buttons[1].Command); Assert.Same(vm.ActualSizeCommand, buttons[2].Command);
        foreach (var b in buttons.Cast<FrameworkElement>().Append(slider))
        {
            Assert.NotNull(b.ToolTip); Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(b)));
            // Every control is inside the transport (not clipped), at any window width.
            var right = b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), transport);
            Assert.True(b.ActualWidth > 0 && right.X <= transport.ActualWidth + 0.5 && right.Y <= transport.ActualHeight + 0.5, $"{b.Name} clipped: {right} in {transport.ActualWidth}×{transport.ActualHeight}");
        }
        Assert.Contains("Ctrl + mouse wheel", (string)slider.ToolTip);
        Assert.Same(CharacterEditorCommands.FitToViewport, buttons[3].Command); CharacterEditorCommands.FitToViewport.Execute(null, buttons[3]); h.Layout();
        Assert.Equal(vm.FitZoomFor(h.Viewport.ViewportWidth - 44, h.Viewport.ViewportHeight - 44), vm.Zoom);
        // Fit is the largest level that shows the whole canvas, below 100 % for a 512 px canvas in a small viewport: nothing scrolls.
        Assert.True(h.Viewport.ScrollableWidth <= 0.5 && h.Viewport.ScrollableHeight <= 0.5, $"{vm.Zoom}: {h.Viewport.ScrollableWidth} × {h.Viewport.ScrollableHeight}");
        if (h.Viewport.ViewportWidth < Size + 44 || h.Viewport.ViewportHeight < Size + 44) Assert.True(vm.Zoom < 1);
        Assert.Contains("Ctrl+9", (string)buttons[3].ToolTip);
        buttons[1].Command!.Execute(null); buttons[2].Command!.Execute(null); Assert.Equal(1, vm.Zoom);
        // Keyboard: Ctrl+Plus / Ctrl+Minus / Ctrl+0 are bound to the same commands.
        Assert.Contains(h.Window.InputBindings.OfType<KeyBinding>(), k => k.Key == Key.OemPlus && k.Modifiers == ModifierKeys.Control && ReferenceEquals(k.Command, vm.ZoomInCommand));
        Assert.Contains(h.Window.InputBindings.OfType<KeyBinding>(), k => k.Key == Key.OemMinus && k.Modifiers == ModifierKeys.Control && ReferenceEquals(k.Command, vm.ZoomOutCommand));
        Assert.Contains(h.Window.InputBindings.OfType<KeyBinding>(), k => k.Key == Key.D0 && k.Modifiers == ModifierKeys.Control && ReferenceEquals(k.Command, vm.ActualSizeCommand));
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()) { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
}
