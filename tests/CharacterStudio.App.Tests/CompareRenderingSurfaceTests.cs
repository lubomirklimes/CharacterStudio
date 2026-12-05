using System.IO;
using System.Windows;
using System.Windows.Controls;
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
/// Regression for the Compare rendering defect after B1: switching from the Tools tab to Compare (or opening another document) did not
/// notify the canvas-surface visibility properties, so the playback picture stayed on screen and Blink, Onion skin and the difference
/// views never became visible although their statistics were correct. These tests check what the real window displays: the visibility
/// and source of the canvas images and the rendered pixels of the character surface.
/// </summary>
public sealed class CompareRenderingSurfaceTests
{
    // Two visibly different frames: red block top-left, blue block bottom-right.
    static RepairProject Project() => new(16, 12, [(["1111", "1111", "1111"], 1, 1), (["3333", "3333", "3333"], 10, 7)]);

    sealed class Surface(CharacterEditorWindow window)
    {
        public CharacterEditorViewModel Vm => (CharacterEditorViewModel)window.DataContext;
        public Image Playback => (Image)window.Named("CharacterImage");
        public Image Compare => (Image)window.Named("CompareImageView");
        public Image Stroke => (Image)window.Named("PaintPreviewView");
        public FrameworkElement Canvas => (FrameworkElement)window.Named("CharacterSurface");
        public void Layout() { var c = (FrameworkElement)window.Content; c.Measure(new Size(1400, 900)); c.Arrange(new Rect(0, 0, 1400, 900)); c.UpdateLayout(); }

        /// <summary>The pixels the character surface displays (all its layers, as composed by WPF).</summary>
        public byte[] Render()
        {
            Layout(); var e = Canvas; int w = (int)Math.Round(e.ActualWidth), h = (int)Math.Round(e.ActualHeight);
            // A VisualBrush draws the surface at the origin (RenderTargetBitmap.Render would keep its offset inside the window).
            var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var pixels = new byte[w * h * 4]; bitmap.CopyPixels(pixels, w * 4, 0); return pixels;
        }

        /// <summary>Asserts the comparison picture (not the playback picture) is the visible surface and shows the view model's image.</summary>
        public void AssertComparisonShown()
        {
            Layout();
            Assert.True(Compare.Visibility == Visibility.Visible, $"picture {Compare.Visibility}, ShowsComparePicture {Vm.ShowsComparePicture}, IsCompareVisible {Vm.IsCompareVisible}, edit {Vm.EditMode}, tab {Vm.EditTab}, stroke {Vm.IsPaintPreviewActive}, playback {Playback.Visibility}"); Assert.NotEqual(Visibility.Visible, Playback.Visibility);
            Assert.NotNull(Vm.CompareImage); Assert.Same(Vm.CompareImage, Compare.Source);
        }
    }

    static async Task<(CharacterEditorWindow Window, Surface Surface)> Open(string path)
    {
        // A real, shown (off-screen) window, so WPF renders its images as on the desktop.
        var window = new CharacterEditorWindow { Width = 1400, Height = 900, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show(); var s = new Surface(window); s.Layout();
        await s.Vm.OpenPathAsync(path); await s.Vm.SelectionTask; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); s.Vm.Zoom = 4; s.Layout();
        return (window, s);
    }

    static void Close(CharacterEditorWindow window, Surface s) { s.Vm.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard); window.Close(); }

    static int Differing(byte[] a, byte[] b) { int n = 0; for (int i = 0; i < a.Length; i += 4) if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2] || a[i + 3] != b[i + 3]) n++; return n; }

    [UiFact] public async Task SwitchingFromToolsToCompareShowsEveryViewOnTheCanvas()
    {
        using var p = Project(); var (window, s) = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName));
        try
        {
            var vm = s.Vm; vm.SelectedFrameIndex = 1;
            // The reported path: Edit opens on Tools (plain frame), then the Compare tab is chosen.
            vm.EditMode = true; Assert.Equal(EditTab.Tools, vm.EditTab); s.Layout(); Assert.Equal(Visibility.Visible, s.Playback.Visibility);
            vm.EditTab = EditTab.Compare; Assert.Equal(ReferenceChoice.Previous, vm.ReferenceChoice);
            var rendered = new Dictionary<string, byte[]>();
            foreach (var view in Enum.GetValues<CompareView>())
            {
                vm.CompareView = view; s.AssertComparisonShown(); rendered[view.ToString()] = s.Render();
            }
            vm.CompareView = CompareView.Current; var current = s.Render(); vm.CompareView = CompareView.Reference; var reference = s.Render();
            Assert.True(Differing(current, reference) > 100, $"Current and reference must look different on the canvas. size {s.Canvas.ActualWidth}x{s.Canvas.ActualHeight} opaque {Enumerable.Range(0, current.Length / 4).Count(i => current[i * 4 + 3] != 0)} img {s.Compare.ActualWidth}x{s.Compare.ActualHeight} src {vm.CompareImage?.PixelWidth} summary {vm.CompareSummary} ref {vm.ReferenceText} frame {vm.SelectedFrameIndex}");
            Assert.True(Differing(rendered["PixelDifference"], current) > 100); Assert.True(Differing(rendered["AlphaDifference"], current) > 100);
            Assert.True(Differing(rendered["IndexDifference"], current) > 100);
            // Side by side: the reference viewport becomes visible and shows the reference.
            vm.CompareView = CompareView.SideBySide; s.Layout();
            var side = (FrameworkElement)window.Named("ReferenceViewport"); Assert.Equal(Visibility.Visible, side.Visibility); Assert.True(side.ActualWidth > 0);
            Assert.Same(vm.ReferenceImage, ((Image)window.Named("ReferenceImageView")).Source);
            // Onion skin: every opacity, tint and swap give a different picture; 0 % and 100 % show one frame each.
            vm.CompareView = CompareView.OnionSkin; vm.OnionTint = false; var onion = new List<byte[]>();
            foreach (int opacity in new[] { 0, 25, 50, 75, 100 }) { vm.OnionOpacity = opacity; s.AssertComparisonShown(); onion.Add(s.Render()); }
            for (int i = 1; i < onion.Count; i++) Assert.True(Differing(onion[i - 1], onion[i]) > 50, $"Onion opacity step {i} did not change the canvas.");
            vm.OnionOpacity = 50; var plain = s.Render(); vm.OnionTint = true; var tinted = s.Render(); vm.CompareSwap = true; var swapped = s.Render();
            Assert.True(Differing(plain, tinted) > 50); Assert.True(Differing(tinted, swapped) > 50);
        }
        finally { Close(window, s); }
    }

    [UiFact] public async Task BlinkAlternatesTheDisplayedPixelsAtTheConfiguredInterval()
    {
        using var p = Project(); var (window, s) = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName));
        try
        {
            var vm = s.Vm; vm.SelectedFrameIndex = 1; vm.EditMode = true; vm.EditTab = EditTab.Compare;
            vm.CompareView = CompareView.Current; var current = s.Render(); vm.CompareView = CompareView.Reference; var reference = s.Render();
            vm.BlinkInterval = 150; vm.CompareView = CompareView.Blink; s.AssertComparisonShown(); Assert.True(vm.IsBlinking);
            var seen = new List<byte[]>();
            for (int i = 0; i < 8; i++) { await Task.Delay(90); seen.Add(s.Render()); }
            Assert.Contains(seen, r => Differing(r, current) == 0); Assert.Contains(seen, r => Differing(r, reference) == 0);
            int switches = Enumerable.Range(1, seen.Count - 1).Count(i => Differing(seen[i - 1], seen[i]) > 0); Assert.True(switches >= 2, $"Blink switched {switches} times in 720 ms.");
            // Still blinking after a tab round trip and after Preview → Edit; with a selection and a locked reference; at another zoom.
            vm.EditTab = EditTab.Repair; vm.EditTab = EditTab.Compare; s.AssertComparisonShown(); Assert.True(vm.IsBlinking);
            vm.EditMode = false; s.Layout(); Assert.Equal(Visibility.Visible, s.Playback.Visibility); Assert.False(vm.IsBlinking);
            vm.EditMode = true; s.AssertComparisonShown(); Assert.True(vm.IsBlinking);
            vm.SelectRectangle(0, 0, 8, 6); vm.SetReferenceFrame(0, 0); vm.Zoom = 2; await Task.Delay(400);
            var frames = new List<byte[]>(); for (int i = 0; i < 6; i++) { await Task.Delay(90); frames.Add(s.Render()); }
            Assert.True(frames.Distinct(new BytesComparer()).Count() >= 2, "Blink stopped alternating with a selection, a locked reference and zoom 2.");
        }
        finally { Close(window, s); }
    }

    [UiFact] public async Task ComparisonReturnsAfterAStrokeAndInReadOnlyInspectMode()
    {
        using var p = Project(); var (window, s) = await Open(Path.Combine(p.Directory, ProjectStore.ManifestName));
        try
        {
            var vm = s.Vm; vm.SelectedFrameIndex = 1; vm.EditMode = true; vm.ShowComparisonInTools = true; vm.CompareView = CompareView.PixelDifference;
            vm.CanvasTool = CanvasTool.Brush; vm.SelectedLayerIndex = 0; vm.ActivePaletteIndex = 2; s.AssertComparisonShown();
            // During a stroke only the stroke preview shows; after cancelling or committing the comparison picture is back.
            Assert.True(vm.BeginCanvasPointer(11.5, 8.5, false, false, 1)); s.Layout();
            Assert.Equal(Visibility.Visible, s.Stroke.Visibility); Assert.NotEqual(Visibility.Visible, s.Compare.Visibility);
            vm.CancelCanvasPointer(); s.AssertComparisonShown();
            Assert.True(vm.BeginCanvasPointer(11.5, 8.5, false, false, 1)); vm.EndCanvasPointer(11.5, 8.5); await vm.EditorTask; s.AssertComparisonShown();
            vm.ShowComparisonInTools = false; s.Layout(); Assert.Equal(Visibility.Visible, s.Playback.Visibility); Assert.NotEqual(Visibility.Visible, s.Compare.Visibility);
            vm.EditTab = EditTab.Compare; vm.CompareView = CompareView.Blink; s.AssertComparisonShown();
        }
        finally { Close(window, s); }
        // Read-only ACS: Inspect shows the comparison picture.
        string acs = Path.Combine(p.Root, "c.acs"); AcsCompiler.Compile(ProjectDocument.Open(p.Directory), acs);
        var (acsWindow, a) = await Open(acs);
        try
        {
            a.Vm.SelectedFrameIndex = 1; a.Vm.EditMode = true; a.Vm.CompareView = CompareView.OnionSkin; a.AssertComparisonShown();
            a.Vm.OnionOpacity = 0; var zero = a.Render(); a.Vm.OnionOpacity = 100; Assert.True(Differing(zero, a.Render()) > 50);
        }
        finally { Close(acsWindow, a); }
    }

    sealed class BytesComparer : IEqualityComparer<byte[]>
    {
        public bool Equals(byte[]? x, byte[]? y) => x != null && y != null && x.AsSpan().SequenceEqual(y);
        public int GetHashCode(byte[] obj) => obj.Length == 0 ? 0 : HashCode.Combine(obj.Length, obj[obj.Length / 2], obj[obj.Length / 3]);
    }
}
